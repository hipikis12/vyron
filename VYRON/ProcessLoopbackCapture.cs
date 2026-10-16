using System.Runtime.InteropServices;
using System.Threading;

namespace Vyron;

/// <summary>
/// v4.2 — Captura o som do PC (o que toca nos alto-falantes) EXCETO o do próprio VYRON e dos processos filhos dele
/// (inclui o WebView2 da chamada). Assim, ao transmitir a tela com áudio, a voz dos outros da chamada não volta para eles.
/// Usa a captura por processo do Windows (WASAPI "process loopback", Windows 10 2004 / build 19041 ou mais novo).
/// Entrega PCM 16 bits, estéreo, 48 kHz (ou 44,1 kHz se o Windows não aceitar 48), em blocos, na thread de captura.
/// </summary>
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]   // interop COM: nada pode ser renomeado
internal sealed class ProcessLoopbackCapture : IDisposable
{
    public static bool IsSupported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041);

    public int SampleRate { get; private set; } = 48000;
    public const int Channels = 2;

    /// <summary>(bytes PCM, taxa de amostragem) — chamado na thread de captura.</summary>
    public event Action<byte[], int>? DataAvailable;
    public event Action<string>? Failed;

    Thread? _thread;
    volatile bool _stop;

    /// <summary>Começa a capturar todo o som do PC menos o deste processo (e filhos).</summary>
    public void StartExcludingSelf() => Start(System.Environment.ProcessId, exclude: true);

    public void Start(int processId, bool exclude)
    {
        if (_thread != null) return;
        _stop = false;
        _thread = new Thread(() => Run(processId, exclude)) { IsBackground = true, Name = "VYRON - som do PC" };
        _thread.SetApartmentState(ApartmentState.MTA);   // a ativação assíncrona do WASAPI completa numa thread MTA
        _thread.Start();
    }

    public void Stop()
    {
        _stop = true;
        var t = _thread; _thread = null;
        try { t?.Join(1500); } catch { }
    }

    public void Dispose() => Stop();

    // ── captura ────────────────────────────────────────────────
    void Run(int processId, bool exclude)
    {
        IAudioClient? client = null;
        IAudioCaptureClient? capture = null;
        using var ready = new AutoResetEvent(false);
        try
        {
            client = Activate(processId, exclude);
            int hr = 0;
            foreach (var rate in new[] { 48000, 44100 })
            {
                var fmt = new WAVEFORMATEX
                {
                    wFormatTag = 1, nChannels = Channels, nSamplesPerSec = (uint)rate, wBitsPerSample = 16,
                    nBlockAlign = Channels * 2, nAvgBytesPerSec = (uint)(rate * Channels * 2), cbSize = 0
                };
                hr = client.Initialize(0 /* SHARED */, AUDCLNT_STREAMFLAGS_LOOPBACK | AUDCLNT_STREAMFLAGS_EVENTCALLBACK | AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM | AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY,
                    200000 /* 20 ms */, 0, ref fmt, IntPtr.Zero);
                if (hr >= 0) { SampleRate = rate; break; }
                // a interface já pode ter ficado "inicializada pela metade": ativa de novo para tentar a outra taxa
                Release(ref client);
                client = Activate(processId, exclude);
            }
            Marshal.ThrowExceptionForHR(hr);
            Marshal.ThrowExceptionForHR(client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle()));
            var iid = typeof(IAudioCaptureClient).GUID;
            Marshal.ThrowExceptionForHR(client.GetService(ref iid, out var svc));
            capture = (IAudioCaptureClient)svc;
            Marshal.ThrowExceptionForHR(client.Start());

            int blockAlign = Channels * 2;
            while (!_stop)
            {
                if (!ready.WaitOne(100)) continue;
                while (!_stop)
                {
                    if (capture.GetNextPacketSize(out var packet) < 0 || packet == 0) break;
                    if (capture.GetBuffer(out var data, out var frames, out var flags, out _, out _) < 0) break;
                    int bytes = (int)frames * blockAlign;
                    var chunk = new byte[bytes];
                    if ((flags & AUDCLNT_BUFFERFLAGS_SILENT) == 0 && bytes > 0) Marshal.Copy(data, chunk, 0, bytes);
                    capture.ReleaseBuffer(frames);
                    if (bytes > 0) DataAvailable?.Invoke(chunk, SampleRate);
                }
            }
            client.Stop();
        }
        catch (Exception ex) { if (!_stop) Failed?.Invoke(ex.Message); }
        finally
        {
            if (capture != null) { try { Marshal.ReleaseComObject(capture); } catch { } }
            Release(ref client);
        }
    }

    static void Release(ref IAudioClient? client)
    {
        if (client != null) { try { Marshal.ReleaseComObject(client); } catch { } }
        client = null;
    }

    /// <summary>Ativa o dispositivo virtual "VAD\Process_Loopback" para o processo (incluir ou excluir a árvore dele).</summary>
    static IAudioClient Activate(int processId, bool exclude)
    {
        var p = new AUDIOCLIENT_ACTIVATION_PARAMS
        {
            ActivationType = 1,                                   // AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK
            TargetProcessId = (uint)processId,
            ProcessLoopbackMode = exclude ? 1 : 0                 // EXCLUDE_TARGET_PROCESS_TREE / INCLUDE_TARGET_PROCESS_TREE
        };
        IntPtr paramsPtr = Marshal.AllocHGlobal(Marshal.SizeOf<AUDIOCLIENT_ACTIVATION_PARAMS>());
        IntPtr propPtr = Marshal.AllocHGlobal(Marshal.SizeOf<PROPVARIANT_BLOB>());
        try
        {
            Marshal.StructureToPtr(p, paramsPtr, false);
            var prop = new PROPVARIANT_BLOB { vt = 65 /* VT_BLOB */, cbSize = (uint)Marshal.SizeOf<AUDIOCLIENT_ACTIVATION_PARAMS>(), pBlobData = paramsPtr };
            Marshal.StructureToPtr(prop, propPtr, false);

            using var done = new ManualResetEventSlim(false);
            var handler = new CompletionHandler(done);
            ActivateAudioInterfaceAsync(VirtualProcessLoopback, typeof(IAudioClient).GUID, propPtr, handler, out var op);
            if (!done.Wait(5000)) throw new TimeoutException("O Windows não respondeu à captura do som do PC.");
            op.GetActivateResult(out var hr, out var iface);
            Marshal.ThrowExceptionForHR(hr);
            try { Marshal.ReleaseComObject(op); } catch { }
            return (IAudioClient)iface;
        }
        finally
        {
            Marshal.FreeHGlobal(propPtr);
            Marshal.FreeHGlobal(paramsPtr);
        }
    }

    // ── interop ────────────────────────────────────────────────
    const string VirtualProcessLoopback = "VAD\\Process_Loopback";
    const uint AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000, AUDCLNT_STREAMFLAGS_EVENTCALLBACK = 0x00040000,
               AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM = 0x80000000, AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY = 0x08000000;
    const uint AUDCLNT_BUFFERFLAGS_SILENT = 0x2;

    [DllImport("Mmdevapi.dll", ExactSpelling = true, PreserveSig = false)]
    static extern void ActivateAudioInterfaceAsync([MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath,
        [MarshalAs(UnmanagedType.LPStruct)] Guid riid, IntPtr activationParams,
        IActivateAudioInterfaceCompletionHandler completionHandler, out IActivateAudioInterfaceAsyncOperation activationOperation);

    [StructLayout(LayoutKind.Sequential)]
    struct AUDIOCLIENT_ACTIVATION_PARAMS { public int ActivationType; public uint TargetProcessId; public int ProcessLoopbackMode; }

    [StructLayout(LayoutKind.Sequential)]
    struct PROPVARIANT_BLOB { public ushort vt; public ushort r1, r2, r3; public uint cbSize; public IntPtr pBlobData; }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    internal struct WAVEFORMATEX
    {
        public ushort wFormatTag; public ushort nChannels; public uint nSamplesPerSec; public uint nAvgBytesPerSec;
        public ushort nBlockAlign; public ushort wBitsPerSample; public ushort cbSize;
    }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IActivateAudioInterfaceAsyncOperation
    {
        void GetActivateResult(out int activateResult, [MarshalAs(UnmanagedType.IUnknown)] out object activatedInterface);
    }

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IActivateAudioInterfaceCompletionHandler
    {
        void ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation);
    }

    /// <summary>Marca o objeto como "ágil" (o Windows chama a conclusão de outra thread).</summary>
    [ComImport, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAgileObject { }

    [ComVisible(true)]
    sealed class CompletionHandler : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        readonly ManualResetEventSlim _done;
        public CompletionHandler(ManualResetEventSlim done) => _done = done;
        public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation) { try { _done.Set(); } catch { } }
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, uint streamFlags, long hnsBufferDuration, long hnsPeriodicity, [In] ref WAVEFORMATEX format, IntPtr audioSessionGuid);
        [PreserveSig] int GetBufferSize(out uint bufferFrames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint paddingFrames);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, IntPtr closestMatch);
        [PreserveSig] int GetMixFormat(out IntPtr deviceFormat);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr eventHandle);
        [PreserveSig] int GetService([In] ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint numFramesToRead, out uint flags, out ulong devicePosition, out ulong qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint numFramesRead);
        [PreserveSig] int GetNextPacketSize(out uint numFramesInNextPacket);
    }
}
