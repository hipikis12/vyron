using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Vyron.NativeShare.Mf;

namespace Vyron.NativeShare;

/// <summary>
/// v6.47 — Codificador H.264 do próprio Windows (Media Foundation), dentro do app. Com placa de vídeo, o Windows entrega o
/// codificador do fabricante (NVIDIA NVENC, AMD AMF, Intel Quick Sync) como um "MFT" — a imagem sai em H.264 sem usar o
/// processador. A diferença para o FFmpeg (etapa 1): aqui dá para, NO MEIO da transmissão,
///  • trocar a taxa (o que o LiveKit diz que a rede aguenta agora) e
///  • pedir uma imagem completa na hora (quando alguém entra ou perde pacotes).
/// Entrada: quadros NV12 na memória (vêm da captura do FFmpeg). Saída: quadros H.264 Annex B.
/// Tudo do Media Foundation roda numa thread própria (MTA). Codificadores da placa são "assíncronos" (pedem entrada e
/// avisam saída por eventos); o do Windows por software (usado no teste automático) é síncrono — os dois são tratados.
/// </summary>
internal sealed class MfH264Encoder : IDisposable
{
    public sealed record Info(string Name, bool Hardware, bool Async);

    readonly int _width, _height, _fps;
    readonly bool _hardware;
    readonly Thread _thread;
    readonly ManualResetEventSlim _ready = new(false);
    readonly AutoResetEvent _signal = new(false);
    readonly object _gate = new();
    readonly Queue<(byte[]? Frame, IntPtr Texture, long Time)> _queue = new();
    readonly IntPtr _d3dDevice;   // v6.48: placa de vídeo (ID3D11Device) — a imagem chega como textura, sem cópia
    IntPtr _dxgiManager;
    readonly ConcurrentBag<byte[]> _pool = new();
    volatile bool _stop;
    volatile int _wantBitrate;     // bits/s pedidos (0 = sem mudança)
    volatile bool _wantKey;
    int _appliedBitrate;
    string? _startError;
    long _dropped;

    /// <summary>Quadro H.264 pronto (thread do codificador): dados Annex B e o horário do quadro (100 ns).</summary>
    public event Action<byte[], long>? Output;
    /// <summary>Erro grave depois de começar (thread do codificador).</summary>
    public event Action<string>? Failed;

    public Info? Encoder { get; private set; }
    /// <summary>Passos da abertura (para o registro e para o teste automático achar onde parou).</summary>
    public static Action<string>? Trace;
    static void T(string step) { try { Trace?.Invoke(step); } catch { } }
    /// <summary>SPS/PPS que o codificador informou no formato de saída (alguns só mandam aqui, não no 1º quadro).</summary>
    public byte[]? SequenceHeader { get; private set; }
    public int FrameBytes => _width * _height * 3 / 2;
    public int Fps => _fps;
    public long Dropped => Interlocked.Read(ref _dropped);
    public int AppliedBitrate => _appliedBitrate;

    /// <summary>O que o codificador aceitou de verdade (lido de volta depois de configurar): modo e taxa.</summary>
    public string RateInfo { get; private set; } = "";
    /// <summary>Recebe a imagem como textura da placa (Direct3D).</summary>
    public bool Direct3D => _d3dDevice != IntPtr.Zero;

    /// <summary>
    /// v7.17.1: "velocidade × qualidade" do codificador (CODECAPI_AVEncCommonQualityVsSpeed: 0 = mais rápido … 100 = melhor
    /// imagem; -1 = o padrão do codificador). Mais rápido = menos trabalho na placa (NVIDIA/AMD/Intel escolhem um modo mais
    /// leve) e MUITO menos processador no codificador por software. Vale para os codificadores abertos depois.
    /// </summary>
    public static int QualityVsSpeed = -1;
    readonly int _speed = QualityVsSpeed;

    public MfH264Encoder(int width, int height, int fps, int bitrate, bool hardware, IntPtr d3dDevice = default)
    {
        if (d3dDevice != IntPtr.Zero) { Marshal.AddRef(d3dDevice); _d3dDevice = d3dDevice; }
        if (width % 2 != 0 || height % 2 != 0) throw new ArgumentException("Largura e altura precisam ser pares.");
        _width = width; _height = height; _fps = Math.Max(1, fps); _hardware = hardware; _appliedBitrate = bitrate;
        _thread = new Thread(Run) { IsBackground = true, Name = "mf-h264", Priority = ThreadPriority.AboveNormal };   // v6.48
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    /// <summary>Espera o codificador abrir. Devolve o erro, ou null.</summary>
    public string? WaitReady(TimeSpan timeout) => _ready.Wait(timeout) ? _startError : "O codificador do Windows não abriu a tempo.";

    /// <summary>Um buffer do tamanho de um quadro NV12 (reaproveitado).</summary>
    public byte[] Rent() => _pool.TryTake(out var b) && b.Length == FrameBytes ? b : new byte[FrameBytes];

    /// <summary>Entrega um quadro NV12 (o buffer passa a ser do codificador). Se ele estiver atrasado, descarta o mais velho.</summary>
    public void Encode(byte[] nv12, long time100ns)
    {
        lock (_gate)
        {
            while (_queue.Count >= 2) { Discard(_queue.Dequeue()); Interlocked.Increment(ref _dropped); }
            _queue.Enqueue((nv12, IntPtr.Zero, time100ns));
        }
        _signal.Set();
    }

    /// <summary>v6.48: entrega uma textura NV12 da placa (com uma referência que passa a ser do codificador).</summary>
    public void EncodeTexture(IntPtr nv12Texture, long time100ns)
    {
        lock (_gate)
        {
            while (_queue.Count >= 2) { Discard(_queue.Dequeue()); Interlocked.Increment(ref _dropped); }
            _queue.Enqueue((null, nv12Texture, time100ns));
        }
        _signal.Set();
    }

    void Discard((byte[]? Frame, IntPtr Texture, long Time) f)
    {
        if (f.Frame != null) _pool.Add(f.Frame);
        if (f.Texture != IntPtr.Zero) Marshal.Release(f.Texture);
    }

    /// <summary>Nova taxa (bits/s), aplicada antes do próximo quadro.</summary>
    public void SetBitrate(int bps) { _wantBitrate = Math.Max(200_000, bps); _signal.Set(); }
    /// <summary>Imagem completa (IDR) no próximo quadro.</summary>
    public void ForceKeyframe() { _wantKey = true; _signal.Set(); }

    /// <summary>Codificadores H.264 disponíveis (da placa ou por software). Precisa do Media Foundation iniciado.</summary>
    static List<(IMFActivate Act, Info Info)> Enumerate(bool hardware)
    {
        var input = new MftRegisterTypeInfo { Major = MfApi.MediaTypeVideo, Sub = MfApi.FormatNV12 };
        var output = new MftRegisterTypeInfo { Major = MfApi.MediaTypeVideo, Sub = MfApi.FormatH264 };
        uint flags = (hardware ? MfApi.EnumHardware | MfApi.EnumAsync : MfApi.EnumSync) | MfApi.EnumSortAndFilter;
        var list = new List<(IMFActivate, Info)>();
        if (MfApi.MFTEnumEx(MfApi.VideoEncoderCategory, flags, ref input, ref output, out var arr, out var count) < 0 || arr == IntPtr.Zero) return list;
        try
        {
            for (int i = 0; i < count; i++)
            {
                var p = Marshal.ReadIntPtr(arr, i * IntPtr.Size);
                if (p == IntPtr.Zero) continue;
                var act = (IMFActivate)Marshal.GetObjectForIUnknown(p);
                Marshal.Release(p);
                string name = ReadString(act, MfApi.FriendlyName) ?? "Codificador H.264";
                bool hw = ReadString(act, MfApi.HardwareUrl) != null;
                list.Add((act, new Info(name, hw, hardware)));
            }
        }
        finally { Marshal.FreeCoTaskMem(arr); }
        return list;
    }

    static string? ReadString(IMFActivate a, Guid key)
    {
        var k = key;
        if (a.GetAllocatedString(ref k, out var p, out _) < 0 || p == IntPtr.Zero) return null;
        try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
    }

    /// <summary>Nomes dos codificadores da placa neste PC (para o registro).</summary>
    public static List<string> HardwareNames()
    {
        var names = new List<string>();
        var t = new Thread(() =>
        {
            try
            {
                if (MfApi.MFStartup(MfApi.Version, 0) < 0) return;
                try { foreach (var (a, i) in Enumerate(true)) { names.Add(i.Name); Marshal.ReleaseComObject(a); } }
                finally { MfApi.MFShutdown(); }
            }
            catch { }
        });
        t.SetApartmentState(ApartmentState.MTA); t.Start(); t.Join(10000);
        return names;
    }

    // ── thread do codificador ─────────────────────────────────
    IMFActivate? _activate;
    IMFTransform? _mft;
    ICodecAPI? _codec;
    IMFMediaEventGenerator? _events;
    MftOutputStreamInfo _outInfo;
    bool _async;
    int _needInput;
    // v7.92: eventos do codificador da placa chegam por aviso (BeginGetEvent), não por consulta a cada 2 ms (~500 acordadas/s)
    int _pendIn, _pendOut, _evError;
    bool _armed;
    EventSink? _sink;

    sealed class EventSink : IMFAsyncCallback
    {
        readonly MfH264Encoder _o;
        public EventSink(MfH264Encoder o) => _o = o;
        public int GetParameters(out uint flags, out uint queue) { flags = 0; queue = 0; return unchecked((int)0x80004001); }   // E_NOTIMPL: fila padrão
        public int Invoke(IntPtr result) { _o.OnEvent(result); return 0; }
    }

    void Arm()
    {
        _sink ??= new EventSink(this);
        var p = Marshal.GetComInterfaceForObject(_sink, typeof(IMFAsyncCallback));
        try { int hr = _events!.BeginGetEvent(p, IntPtr.Zero); if (hr < 0 && !_stop) { _evError = hr; _signal.Set(); } }
        finally { Marshal.Release(p); }
    }

    void OnEvent(IntPtr result)
    {
        try
        {
            int hr = _events!.EndGetEvent(result, out var pe);
            if (hr < 0) { if (!_stop) { _evError = hr; _signal.Set(); } return; }   // fechando: MF_E_SHUTDOWN
            var ev = (IMFMediaEvent)Marshal.GetObjectForIUnknown(pe);
            Marshal.Release(pe);
            ev.GetEventType(out var type); ev.GetStatus(out var status);
            Marshal.ReleaseComObject(ev);
            if (status < 0) _evError = status;
            else if (type == MfApi.EventNeedInput) Interlocked.Increment(ref _pendIn);
            else if (type == MfApi.EventHaveOutput) Interlocked.Increment(ref _pendOut);
            _signal.Set();
            if (!_stop) Arm();
        }
        catch (Exception ex) { if (!_stop) { _evError = ex.HResult < 0 ? ex.HResult : unchecked((int)0x80004005); _signal.Set(); } }
    }

    void Run()
    {
        bool started = false;
        try
        {
            T("MFStartup");
            MfApi.Check(MfApi.MFStartup(MfApi.Version, 0), "MFStartup");
            started = true;
            Open();
            _ready.Set();
            Loop();
        }
        catch (Exception ex)
        {
            T("erro: " + ex.Message);
            if (!_ready.IsSet) { _startError = ex.Message; _ready.Set(); }
            else if (!_stop) Failed?.Invoke(ex.Message);
        }
        finally
        {
            Close();
            if (started) { try { MfApi.MFShutdown(); } catch { } }
        }
    }

    void Open()
    {
        T("procurando codificadores");
        var found = Enumerate(_hardware);
        T($"{found.Count} codificador(es): " + string.Join(", ", found.Select(f => f.Info.Name)));
        if (found.Count == 0) throw new InvalidOperationException(_hardware ? "Nenhum codificador H.264 da placa de vídeo no Windows." : "Nenhum codificador H.264 do Windows.");
        string? lastError = null;
        foreach (var (act, info) in found)
        {
            if (_mft != null) { Marshal.ReleaseComObject(act); continue; }
            try
            {
                OpenOne(act);
                _activate = act; Encoder = info with { Async = _async };
            }
            catch (Exception ex)
            {
                T("falhou: " + ex.Message);
                lastError = info.Name + ": " + ex.Message;
                CloseTransform();
                try { act.ShutdownObject(); } catch { }
                Marshal.ReleaseComObject(act);
            }
        }
        if (_mft == null) throw new InvalidOperationException("O codificador do Windows não aceitou a configuração. " + lastError);
    }

    void OpenOne(IMFActivate act)
    {
        var iid = typeof(IMFTransform).GUID;
        T("ActivateObject");
        MfApi.Check(act.ActivateObject(ref iid, out var p), "ActivateObject");
        _mft = (IMFTransform)Marshal.GetObjectForIUnknown(p);
        Marshal.Release(p);

        // codificador da placa: assíncrono, precisa ser "destravado" antes de qualquer outra coisa
        _async = false;
        if (_mft.GetAttributes(out var attrs) >= 0 && attrs != null)
        {
            var k = MfApi.TransformAsync;
            if (attrs.GetUINT32(ref k, out var isAsync) >= 0 && isAsync != 0)
            {
                _async = true;
                var u = MfApi.TransformAsyncUnlock; MfApi.Check(attrs.SetUINT32(ref u, 1), "destravar o codificador");
            }
            var ll = MfApi.LowLatency; attrs.SetUINT32(ref ll, 1);
            Marshal.ReleaseComObject(attrs);
        }
        T("atributos ok (assíncrono: " + _async + ")");
        if (_d3dDevice != IntPtr.Zero)
        {
            // v6.48: o codificador usa a MESMA placa da captura (a imagem chega como textura)
            if (_dxgiManager == IntPtr.Zero)
            {
                MfApi.Check(MfApi.MFCreateDXGIDeviceManager(out var token, out var mgr), "MFCreateDXGIDeviceManager");
                int hrReset;
                unsafe { hrReset = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, int>)(*(IntPtr**)mgr)[7])(mgr, _d3dDevice, token); }   // IMFDXGIDeviceManager::ResetDevice
                if (hrReset < 0) { Marshal.Release(mgr); MfApi.Check(hrReset, "ResetDevice"); }
                _dxgiManager = mgr;
            }
            MfApi.Check(_mft.ProcessMessage(MfApi.MsgSetD3DManager, (UIntPtr)(ulong)_dxgiManager), "o codificador aceitar a placa (SET_D3D_MANAGER)");
            T("codificador ligado à placa da captura");
        }
        _codec = _mft as ICodecAPI;
        T("ICodecAPI: " + (_codec != null));
        // antes dos formatos (alguns codificadores só leem o modo de taxa aqui)
        Codec(MfApi.RateControlMode, 0u);   // CBR
        Codec(MfApi.MeanBitRate, (uint)_appliedBitrate);
        Codec(MfApi.BufferSize, (uint)(_appliedBitrate / 4));   // v6.53: ~0,25 s de "folga" — picos menores (antes 0,5 s)
        Codec(MfApi.LowLatency, true);
        Codec(MfApi.BPictureCount, 0u);
        Codec(MfApi.GopSize, (uint)(_fps * 10));   // segurança: uma imagem completa a cada 10 s mesmo sem pedido
        if (_speed >= 0) Codec(MfApi.QualityVsSpeed, (uint)Math.Clamp(_speed, 0, 100));   // v7.17.1: PC fraco/no limite → mais rápido

        T("parâmetros ok");
        // saída H.264 (High; se não aceitar, Main)
        int hr = -1;
        foreach (var profile in new uint[] { 100, 77 })
        {
            var ot = NewType(MfApi.FormatH264);
            Set(ot, MfApi.MT_AvgBitrate, (uint)_appliedBitrate);
            Set(ot, MfApi.MT_Mpeg2Profile, profile);
            hr = _mft.SetOutputType(0, ot, 0);
            Marshal.ReleaseComObject(ot);
            if (hr >= 0) break;
        }
        MfApi.Check(hr, "formato de saída H.264");
        T("formato de saída ok");
        // entrada NV12
        var it = NewType(MfApi.FormatNV12);
        hr = _mft.SetInputType(0, it, 0);
        Marshal.ReleaseComObject(it);
        MfApi.Check(hr, "formato de entrada NV12");
        T("formato de entrada ok");
        // v6.48: alguns codificadores (AMD) esquecem o modo de taxa ao receber o formato — configura de novo e lê de volta
        Codec(MfApi.RateControlMode, 0u);
        Codec(MfApi.MeanBitRate, (uint)_appliedBitrate);
        Codec(MfApi.MaxBitRate, (uint)_appliedBitrate);
        Codec(MfApi.BufferSize, (uint)(_appliedBitrate / 4));
        RateInfo = $"modo {Read(MfApi.RateControlMode) ?? "?"} (0 = taxa constante), taxa {Read(MfApi.MeanBitRate) ?? "?"} bps, máximo {Read(MfApi.MaxBitRate) ?? "?"}, folga {Read(MfApi.BufferSize) ?? "?"}";
        T("taxa: " + RateInfo);
        T("pedindo GetOutputStreamInfo");
        int hrInfo = _mft.GetOutputStreamInfo(0, out var outInfo);
        T($"GetOutputStreamInfo: 0x{hrInfo:X8}");
        MfApi.Check(hrInfo, "GetOutputStreamInfo");
        _outInfo = outInfo;
        T($"saída: flags 0x{_outInfo.Flags:X} tamanho {_outInfo.Size}");
        ReadSequenceHeader();
        T("cabeçalho: " + (SequenceHeader?.Length ?? 0) + " bytes");
        _mft.ProcessMessage(MfApi.MsgBeginStreaming, UIntPtr.Zero);
        _mft.ProcessMessage(MfApi.MsgStartOfStream, UIntPtr.Zero);
        T("streaming ok");
        _events = _async ? (IMFMediaEventGenerator)_mft : null;
        T("pronto");
    }

    IMFMediaType NewType(Guid subtype)
    {
        MfApi.Check(MfApi.MFCreateMediaType(out var t), "MFCreateMediaType");
        var k = MfApi.MT_MajorType; var v = MfApi.MediaTypeVideo; t.SetGUID(ref k, ref v);
        k = MfApi.MT_Subtype; v = subtype; t.SetGUID(ref k, ref v);
        k = MfApi.MT_FrameSize; t.SetUINT64(ref k, MfApi.Pack((uint)_width, (uint)_height));
        k = MfApi.MT_FrameRate; t.SetUINT64(ref k, MfApi.Pack((uint)_fps, 1));
        k = MfApi.MT_PixelAspectRatio; t.SetUINT64(ref k, MfApi.Pack(1, 1));
        Set(t, MfApi.MT_InterlaceMode, 2);   // progressivo
        return t;
    }

    static void Set(IMFMediaType t, Guid key, uint value) { var k = key; t.SetUINT32(ref k, value); }

    string? Read(Guid api)
    {
        if (_codec == null) return null;
        var k = api;
        try { return _codec.GetValue(ref k, out var v) >= 0 ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : null; } catch { return null; }
    }

    bool Codec(Guid api, object value)
    {
        if (_codec == null) return false;
        var k = api; var v = value;
        try { return _codec.SetValue(ref k, ref v) >= 0; } catch { return false; }
    }

    void ReadSequenceHeader()
    {
        if (_mft == null || _mft.GetOutputCurrentType(0, out var t) < 0 || t == null) return;
        T("formato atual lido");
        try
        {
            var k = MfApi.MT_MpegSequenceHeader;
            int hrs = t.GetBlobSize(ref k, out var size);
            T($"GetBlobSize: 0x{hrs:X8} {size}");
            if (hrs >= 0 && size > 0 && size < 4096)
            {
                var b = new byte[size];
                if (t.GetBlob(ref k, b, size, out var got) >= 0) SequenceHeader = b.AsSpan(0, (int)got).ToArray();
            }
        }
        finally { Marshal.ReleaseComObject(t); }
    }

    void Loop()
    {
        var mft = _mft!;
        while (!_stop)
        {
            ApplyCommands();
            if (_async)
            {
                // eventos do codificador da placa: "quero entrada" / "tenho saída" — avisados pelo Media Foundation (OnEvent)
                if (!_armed) { _armed = true; Arm(); }
                int err = _evError; if (err < 0) MfApi.Check(err, "evento do codificador");
                for (int n = Interlocked.Exchange(ref _pendOut, 0); n > 0 && !_stop; n--) DrainOne();
                _needInput += Interlocked.Exchange(ref _pendIn, 0);
                bool fed = false;
                if (_needInput > 0 && TryTake(out var f)) { Feed(f); _needInput--; fed = true; }
                if (!fed) _signal.WaitOne(50);   // acorda com evento, quadro novo ou comando
            }
            else
            {
                if (!TryTake(out var f)) { _signal.WaitOne(20); continue; }
                Feed(f);
                while (!_stop && DrainOne()) { }
            }
        }
        _ = mft;
    }

    bool TryTake(out (byte[]? Frame, IntPtr Texture, long Time) f)
    {
        lock (_gate)
        {
            if (_queue.Count > 0) { f = _queue.Dequeue(); return true; }
        }
        f = default; return false;
    }

    void ApplyCommands()
    {
        int want = _wantBitrate;
        if (want > 0 && want != _appliedBitrate)
        {
            _wantBitrate = 0;
            if (Codec(MfApi.MeanBitRate, (uint)want)) { _appliedBitrate = want; Codec(MfApi.MaxBitRate, (uint)want); Codec(MfApi.BufferSize, (uint)(want / 4)); }
        }
        if (_wantKey) { _wantKey = false; Codec(MfApi.ForceKeyFrame, 1u); }
    }

    void Feed((byte[]? Frame, IntPtr Texture, long Time) f)
    {
        IMFMediaBuffer? buf = null;
        IMFSample? sample = null;
        try
        {
            if (f.Texture != IntPtr.Zero)
            {
                // v6.48: a textura da placa vai direto (sem cópia)
                MfApi.Check(MfApi.MFCreateDXGISurfaceBuffer(MfApi.IID_ID3D11Texture2D, f.Texture, 0, 0, out buf), "MFCreateDXGISurfaceBuffer");
                var unk = Marshal.GetIUnknownForObject(buf);
                try
                {
                    unsafe
                    {
                        var iid = MfApi.IID_IMF2DBuffer;
                        IntPtr b2;
                        if (((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)(*(IntPtr**)unk)[0])(unk, &iid, &b2) >= 0 && b2 != IntPtr.Zero)   // QueryInterface
                        {
                            uint len;
                            if (((delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)(*(IntPtr**)b2)[7])(b2, &len) >= 0) buf.SetCurrentLength(len);   // IMF2DBuffer::GetContiguousLength
                            Marshal.Release(b2);
                        }
                    }
                }
                finally { Marshal.Release(unk); }
            }
            else
            {
                var frame = f.Frame!;
                MfApi.Check(MfApi.MFCreateMemoryBuffer((uint)frame.Length, out buf), "MFCreateMemoryBuffer");
                MfApi.Check(buf.Lock(out var p, out _, out _), "Lock");
                Marshal.Copy(frame, 0, p, frame.Length);
                buf.Unlock();
                buf.SetCurrentLength((uint)frame.Length);
            }
            MfApi.Check(MfApi.MFCreateSample(out sample), "MFCreateSample");
            sample.AddBuffer(buf);
            sample.SetSampleTime(f.Time);
            sample.SetSampleDuration(10_000_000L / _fps);
            int hr = _mft!.ProcessInput(0, sample, 0);
            if (hr == MfApi.E_NotAccepting) Interlocked.Increment(ref _dropped);
            else MfApi.Check(hr, "ProcessInput");
        }
        finally
        {
            if (sample != null) Marshal.ReleaseComObject(sample);
            if (buf != null) Marshal.ReleaseComObject(buf);
            Discard(f);
        }
    }

    /// <summary>Tira um quadro pronto do codificador. false = ele precisa de mais entrada.</summary>
    bool DrainOne()
    {
        var mft = _mft!;
        bool provides = (_outInfo.Flags & MfApi.OutputProvidesSamples) != 0;
        IMFSample? own = null; IMFMediaBuffer? ownBuf = null;
        var db = new MftOutputDataBuffer { StreamId = 0 };
        try
        {
            if (!provides)
            {
                MfApi.Check(MfApi.MFCreateSample(out own), "MFCreateSample");
                MfApi.Check(MfApi.MFCreateMemoryBuffer((uint)Math.Max(_outInfo.Size, (uint)FrameBytes), out ownBuf), "MFCreateMemoryBuffer");
                own.AddBuffer(ownBuf);
                db.Sample = Marshal.GetComInterfaceForObject(own, typeof(IMFSample));
            }
            int hr = mft.ProcessOutput(0, 1, ref db, out _);
            if (db.Events != IntPtr.Zero) { Marshal.Release(db.Events); db.Events = IntPtr.Zero; }
            if (hr == MfApi.E_NeedMoreInput) return false;
            if (hr == MfApi.E_StreamChange)
            {
                // o codificador mudou o formato de saída: aceita o que ele propõe e continua
                if (mft.GetOutputAvailableType(0, 0, out var t) >= 0 && t != null) { mft.SetOutputType(0, t, 0); Marshal.ReleaseComObject(t); }
                mft.GetOutputStreamInfo(0, out _outInfo);
                ReadSequenceHeader();
                return true;
            }
            MfApi.Check(hr, "ProcessOutput");
            if (db.Sample == IntPtr.Zero) return true;
            var sample = provides ? (IMFSample)Marshal.GetObjectForIUnknown(db.Sample) : own!;
            try
            {
                sample.GetSampleTime(out var time);
                MfApi.Check(sample.ConvertToContiguousBuffer(out var b), "ConvertToContiguousBuffer");
                try
                {
                    MfApi.Check(b.Lock(out var p, out _, out var len), "Lock");
                    var data = new byte[len];
                    Marshal.Copy(p, data, 0, (int)len);
                    b.Unlock();
                    if (len > 0) Output?.Invoke(data, time);
                }
                finally { Marshal.ReleaseComObject(b); }
            }
            finally { if (provides) Marshal.ReleaseComObject(sample); }
            return true;
        }
        finally
        {
            if (db.Sample != IntPtr.Zero) Marshal.Release(db.Sample);
            if (ownBuf != null) Marshal.ReleaseComObject(ownBuf);
            if (own != null) Marshal.ReleaseComObject(own);
        }
    }

    void CloseTransform()
    {
        if (_mft != null)
        {
            try { _mft.ProcessMessage(MfApi.MsgEndOfStream, UIntPtr.Zero); } catch { }
            try { _mft.ProcessMessage(MfApi.MsgEndStreaming, UIntPtr.Zero); } catch { }
            // v6.49: solta a placa só depois de parar (antes soltava com quadros ainda dentro do codificador)
            if (_dxgiManager != IntPtr.Zero) { try { _mft.ProcessMessage(MfApi.MsgSetD3DManager, UIntPtr.Zero); } catch { } }
            try { Marshal.ReleaseComObject(_mft); } catch { }
        }
        _mft = null; _codec = null; _events = null;
    }

    void Close()
    {
        var t0 = Environment.TickCount64;
        CloseTransform();
        if (_dxgiManager != IntPtr.Zero) { Marshal.Release(_dxgiManager); _dxgiManager = IntPtr.Zero; }
        lock (_gate) { while (_queue.Count > 0) Discard(_queue.Dequeue()); }
        if (_activate != null) { try { _activate.ShutdownObject(); } catch { } try { Marshal.ReleaseComObject(_activate); } catch { } _activate = null; }
        T($"fechado em {Environment.TickCount64 - t0} ms");
    }

    /// <summary>v6.49: false = a thread do codificador não terminou a tempo (então a placa NÃO pode ser fechada: ele ainda a usa).</summary>
    public bool Exited { get; private set; }

    int _disposed;
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _stop = true; _signal.Set();
        if (!_thread.Join(5000)) { T("a thread não terminou em 5 s"); return; }   // travou: não solta nada que ela ainda use
        Exited = true;
        if (_d3dDevice != IntPtr.Zero) Marshal.Release(_d3dDevice);
        _ready.Dispose();
    }
}
