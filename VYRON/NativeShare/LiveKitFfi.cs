using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Google.Protobuf;
using LiveKit.Proto;

namespace Vyron.NativeShare;

/// <summary>
/// v6.44 — Ponte para o livekit_ffi.dll (o núcleo nativo oficial do LiveKit, em Rust — o mesmo usado pelos SDKs de
/// Python e Unity). Toda conversa é em Protobuf: um pedido (FfiRequest) → uma resposta (FfiResponse) na hora, e os
/// resultados demorados (conectar, publicar...) chegam depois como eventos (FfiEvent) com o mesmo async_id.
/// Regras do livekit_ffi que importam aqui:
///  • os eventos chegam numa thread do Rust: o callback só copia os bytes e enfileira (nunca trava);
///  • depois do ConnectCallback é OBRIGATÓRIO mandar ReadyForRoomEvent, senão a sala é fechada por tempo esgotado;
///  • cada resposta e cada "handle" recebido é liberado com livekit_ffi_drop_handle.
/// Um por processo (o livekit_ffi é global). Usado só no processo separado da tela nativa ("VYRON.exe --native-share").
/// </summary>
internal sealed class LiveKitFfi : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void EventCallback(IntPtr data, UIntPtr len);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void InitializeFn(EventCallback cb, [MarshalAs(UnmanagedType.I1)] bool captureLogs, IntPtr sdk, IntPtr sdkVersion);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate ulong RequestFn(IntPtr data, UIntPtr len, out IntPtr resPtr, out UIntPtr resLen);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] delegate bool DropHandleFn(ulong handle);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void DisposeFn();

    static LiveKitFfi? _instance;
    readonly IntPtr _lib;
    readonly RequestFn _request;
    readonly DropHandleFn _drop;
    readonly DisposeFn? _dispose;
    readonly EventCallback _callback;   // guardado: o Rust chama este ponteiro até o fim do processo
    readonly BlockingCollection<FfiEvent> _events = new(new ConcurrentQueue<FfiEvent>());
    readonly ConcurrentDictionary<ulong, TaskCompletionSource<FfiEvent>> _waiting = new();
    readonly Thread _dispatcher;
    long _nextAsync = 1L << 40;   // os async_id escolhidos por nós (longe dos números que o livekit_ffi usa)
    bool _disposed;

    /// <summary>Evento de sala (participante entrou, faixa assinada, desconectou...).</summary>
    public event Action<RoomEvent>? RoomEvent;
    /// <summary>Quadro recebido (só usado no teste automático).</summary>
    public event Action<VideoStreamEvent>? VideoStreamEvent;
    /// <summary>Erro grave dentro do livekit_ffi.</summary>
    public event Action<string>? Panic;
    /// <summary>Linhas de registro do próprio livekit_ffi (nível, texto).</summary>
    public event Action<string, string>? Log;

    LiveKitFfi(string dllPath, bool captureLogs)
    {
        _lib = NativeLibrary.Load(dllPath);
        T Fn<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_lib, name));
        var init = Fn<InitializeFn>("livekit_ffi_initialize");
        _request = Fn<RequestFn>("livekit_ffi_request");
        _drop = Fn<DropHandleFn>("livekit_ffi_drop_handle");
        _dispose = NativeLibrary.TryGetExport(_lib, "livekit_ffi_dispose", out var d) ? Marshal.GetDelegateForFunctionPointer<DisposeFn>(d) : null;
        _callback = OnEvent;
        _dispatcher = new Thread(Dispatch) { IsBackground = true, Name = "livekit-ffi-eventos" };
        _dispatcher.Start();
        IntPtr sdk = Marshal.StringToCoTaskMemUTF8("vyron"), ver = Marshal.StringToCoTaskMemUTF8(typeof(LiveKitFfi).Assembly.GetName().Version?.ToString(3) ?? "0");
        try { init(_callback, captureLogs, sdk, ver); }
        finally { Marshal.FreeCoTaskMem(sdk); Marshal.FreeCoTaskMem(ver); }
    }

    /// <summary>Carrega o livekit_ffi.dll (uma vez por processo).</summary>
    public static LiveKitFfi Load(string dllPath, bool captureLogs = false) => _instance ??= new LiveKitFfi(dllPath, captureLogs);

    void OnEvent(IntPtr data, UIntPtr len)
    {
        // thread do Rust: só copia e enfileira
        try
        {
            var bytes = new byte[checked((int)len.ToUInt64())];
            Marshal.Copy(data, bytes, 0, bytes.Length);
            _events.Add(FfiEvent.Parser.ParseFrom(bytes));
        }
        catch { }
    }

    void Dispatch()
    {
        foreach (var ev in _events.GetConsumingEnumerable())
        {
            try
            {
                if (AsyncIdOf(ev) is ulong id && _waiting.TryRemove(id, out var tcs)) { tcs.TrySetResult(ev); continue; }
                switch (ev.MessageCase)
                {
                    case FfiEvent.MessageOneofCase.RoomEvent: RoomEvent?.Invoke(ev.RoomEvent); break;
                    case FfiEvent.MessageOneofCase.VideoStreamEvent: VideoStreamEvent?.Invoke(ev.VideoStreamEvent); break;
                    case FfiEvent.MessageOneofCase.Panic:
                        Panic?.Invoke(ev.Panic.Message);
                        foreach (var w in _waiting.Values) w.TrySetException(new InvalidOperationException("livekit_ffi: " + ev.Panic.Message));
                        break;
                    case FfiEvent.MessageOneofCase.Logs:
                        foreach (var r in ev.Logs.Records) Log?.Invoke(r.Level.ToString(), r.Message);
                        break;
                }
            }
            catch { }
        }
    }

    static ulong? AsyncIdOf(FfiEvent ev) => ev.MessageCase switch
    {
        FfiEvent.MessageOneofCase.Connect => ev.Connect.AsyncId,
        FfiEvent.MessageOneofCase.Disconnect => ev.Disconnect.AsyncId,
        FfiEvent.MessageOneofCase.PublishTrack => ev.PublishTrack.AsyncId,
        FfiEvent.MessageOneofCase.UnpublishTrack => ev.UnpublishTrack.AsyncId,
        _ => null,
    };

    /// <summary>Um async_id novo (registrado ANTES do pedido: o evento pode chegar antes de a resposta voltar).</summary>
    public (ulong Id, Task<FfiEvent> Done) NewAsync(TimeSpan timeout)
    {
        var id = (ulong)Interlocked.Increment(ref _nextAsync);
        var tcs = new TaskCompletionSource<FfiEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting[id] = tcs;
        var cts = new CancellationTokenSource(timeout);
        cts.Token.Register(() => { if (_waiting.TryRemove(id, out var t)) t.TrySetException(new TimeoutException("O LiveKit não respondeu a tempo.")); cts.Dispose(); });
        return (id, tcs.Task);
    }

    /// <summary>Pedido síncrono. Lança se o livekit_ffi recusar.</summary>
    public FfiResponse Request(FfiRequest req)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var data = req.ToByteArray();
        var pin = GCHandle.Alloc(data, GCHandleType.Pinned);
        ulong handle;
        IntPtr resPtr; UIntPtr resLen;
        try { handle = _request(pin.AddrOfPinnedObject(), (UIntPtr)data.Length, out resPtr, out resLen); }
        finally { pin.Free(); }
        if (handle == 0) throw new InvalidOperationException("O livekit_ffi recusou o pedido " + req.MessageCase + ".");
        try
        {
            var bytes = new byte[checked((int)resLen.ToUInt64())];
            Marshal.Copy(resPtr, bytes, 0, bytes.Length);
            return FfiResponse.Parser.ParseFrom(bytes);
        }
        finally { _drop(handle); }
    }

    /// <summary>Libera um handle recebido (sala, faixa, fonte, buffer...).</summary>
    public void Drop(ulong handle) { if (handle != 0 && !_disposed) { try { _drop(handle); } catch { } } }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _dispose?.Invoke(); } catch { }
        _events.CompleteAdding();
        foreach (var w in _waiting.Values) w.TrySetCanceled();
    }
}
