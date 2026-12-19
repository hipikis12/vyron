// VYRON v7.92 — Etapa 5: câmera do PC para o motor nativo.
//
// Com a voz nativa a página só assiste (não publica). A câmera é aberta aqui pelo Media Foundation (leitor de fontes, a
// câmera padrão do Windows, como a página usa), em NV12 — com o processamento avançado ligado, o próprio Windows
// converte de MJPG/YUY2 — no maior modo até 1080p com ~30 quadros (o mesmo teto da página). Cada quadro vai para o motor
// (vy_camera_push), que codifica em VP8 com simulcast e publica com a mesma identidade da voz.
//
// Teste sem câmera: com o arquivo "vyron-camera-teste.txt" ao lado do VYRON.exe, no lugar da câmera entra uma imagem
// gerada (faixas em movimento, 1280×720 a 30 quadros). Só existe na pasta de teste; o app instalado não tem esse arquivo.
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Runtime.InteropServices;
using Vyron.NativeShare.Mf;

namespace Vyron.NativeVoice;

[ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFSourceReader
{
    [PreserveSig] int GetStreamSelection(uint stream, out int selected);
    [PreserveSig] int SetStreamSelection(uint stream, int selected);
    [PreserveSig] int GetNativeMediaType(uint stream, uint index, out IMFMediaType type);
    [PreserveSig] int GetCurrentMediaType(uint stream, out IMFMediaType type);
    [PreserveSig] int SetCurrentMediaType(uint stream, IntPtr reserved, IMFMediaType type);
    [PreserveSig] int SetCurrentPosition(ref Guid format, IntPtr position);
    [PreserveSig] int ReadSample(uint stream, uint flags, out uint actualStream, out uint streamFlags, out long timestamp, out IMFSample? sample);
    [PreserveSig] int Flush(uint stream);
    [PreserveSig] int GetServiceForStream(uint stream, ref Guid service, ref Guid riid, out IntPtr obj);
    [PreserveSig] int GetPresentationAttribute(uint stream, ref Guid attribute, IntPtr value);
}

[ComImport, Guid("7dc9d5f9-9ed9-44ec-9bbf-0600bb589fbb"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMF2DBuffer
{
    [PreserveSig] int Lock2D(out IntPtr scan0, out int pitch);
    [PreserveSig] int Unlock2D();
    [PreserveSig] int GetScanline0AndPitch(out IntPtr scan0, out int pitch);
    [PreserveSig] int IsContiguousFormat(out int contiguous);
    [PreserveSig] int GetContiguousLength(out uint length);
    [PreserveSig] int ContiguousCopyTo(IntPtr dest, uint length);
    [PreserveSig] int ContiguousCopyFrom(IntPtr src, uint length);
}

/// <summary>Câmera aberta e mandando quadros ao motor. Uma por vez (Start/Stop pela sala).</summary>
public sealed class CameraCapture : IDisposable
{
    [DllImport("mfplat.dll")] static extern int MFCreateAttributes(out IMFAttributes attrs, uint size);
    [DllImport("mf.dll")] static extern int MFEnumDeviceSources(IMFAttributes attrs, out IntPtr activates, out uint count);
    [DllImport("mfreadwrite.dll")] static extern int MFCreateSourceReaderFromMediaSource(IntPtr source, IMFAttributes? attrs, out IMFSourceReader reader);

    static Guid SourceType = new("c60ac5fe-252a-478f-a0ef-bc8fa5f7cad3");       // MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE
    static Guid SourceVidcap = new("8ac3587a-4ae7-42d8-99e0-0a6013eef90f");     // ..._SOURCE_TYPE_VIDCAP_GUID
    static Guid AdvancedVideo = new("0f81da2c-b537-4672-a8b2-a681b17307a3");    // MF_SOURCE_READER_ENABLE_ADVANCED_VIDEO_PROCESSING
    static Guid DeviceName = new("60d0e559-52f8-4fa2-bbce-acdb34a8ec01");      // MF_DEVSOURCE_ATTRIBUTE_FRIENDLY_NAME
    static Guid IID_IMFMediaSource = new("279a808d-aec7-40c8-9c6b-a6b492c78a66");
    const uint FirstVideo = 0xFFFFFFFC;
    const uint FlagError = 1, FlagEnd = 2;

    public static string TestFlagPath => Path.Combine(AppContext.BaseDirectory, "vyron-camera-teste.txt");
    public static bool TestPattern => File.Exists(TestFlagPath);

    public int Width { get; private set; }
    public int Height { get; private set; }
    public int Fps { get; private set; }
    public string Name { get; private set; } = "";
    public long Frames => Interlocked.Read(ref _frames);
    /// <summary>A câmera parou sozinha (desligada do PC, outro programa tomou). Chega na thread da câmera.</summary>
    public event Action<string>? Failed;

    IMFActivate? _act;
    IMFSourceReader? _reader;
    Thread? _thread;
    volatile bool _stop;
    long _frames;
    bool _mf;
    readonly Stopwatch _clock = Stopwatch.StartNew();

    CameraCapture() { }

    /// <summary>Abre a câmera padrão (ou a imagem de teste). Erro = exceção com o motivo em português.</summary>
    public static CameraCapture Open()
    {
        var c = new CameraCapture();
        if (TestPattern) { c.Width = 1280; c.Height = 720; c.Fps = 30; c.Name = "imagem de teste"; return c; }
        MfApi.Check(MfApi.MFStartup(MfApi.Version, 0), "Media Foundation");
        c._mf = true;
        try { c.OpenDevice(); return c; }
        catch { c.Dispose(); throw; }
    }

    void OpenDevice()
    {
        MfApi.Check(MFCreateAttributes(out var a, 1), "atributos");
        MfApi.Check(a.SetGUID(ref SourceType, ref SourceVidcap), "atributos");
        MfApi.Check(MFEnumDeviceSources(a, out var arr, out var n), "lista de câmeras");
        try
        {
            if (n == 0) throw new InvalidOperationException("nenhuma câmera encontrada no PC");
            for (int i = 0; i < n; i++)
            {
                var p = Marshal.ReadIntPtr(arr, i * IntPtr.Size);
                if (i == 0) _act = (IMFActivate)Marshal.GetObjectForIUnknown(p);
                Marshal.Release(p);
            }
        }
        finally { Marshal.FreeCoTaskMem(arr); }
        var fn = DeviceName;
        if (_act!.GetAllocatedString(ref fn, out var s, out _) >= 0) { Name = Marshal.PtrToStringUni(s) ?? ""; Marshal.FreeCoTaskMem(s); }
        var iid = IID_IMFMediaSource;
        MfApi.Check(_act.ActivateObject(ref iid, out var src), "abrir a câmera (pode estar em uso por outro programa)");
        try
        {
            MfApi.Check(MFCreateAttributes(out var ra, 2), "atributos");
            ra.SetUINT32(ref AdvancedVideo, 1);
            var ll = MfApi.LowLatency; ra.SetUINT32(ref ll, 1);
            MfApi.Check(MFCreateSourceReaderFromMediaSource(src, ra, out var r), "leitor da câmera");
            _reader = r;
        }
        finally { Marshal.Release(src); }
        PickMode();
    }

    /// <summary>O maior modo até 1080p com pelo menos ~24 quadros (de preferência 30), pedido em NV12.</summary>
    void PickMode()
    {
        int bw = 0, bh = 0, bf = 0; uint bnum = 30, bden = 1;
        for (uint i = 0; ; i++)
        {
            if (_reader!.GetNativeMediaType(FirstVideo, i, out var t) < 0) break;
            var fs = MfApi.MT_FrameSize; var fr = MfApi.MT_FrameRate;
            if (t.GetUINT64(ref fs, out var size) < 0) continue;
            int w = (int)(size >> 32), h = (int)(size & 0xFFFFFFFF);
            uint num = 30, den = 1;
            if (t.GetUINT64(ref fr, out var rate) >= 0) { num = (uint)(rate >> 32); den = Math.Max(1u, (uint)(rate & 0xFFFFFFFF)); }
            int fps = (int)Math.Round((double)num / den);
            if (h > 1080 || w > 1920 || fps < 24) continue;
            int f30 = Math.Min(fps, 30);
            if (h > bh || (h == bh && f30 > bf)) { bw = w; bh = h; bf = f30; bnum = num; bden = den; }
        }
        if (bh == 0) { bw = 640; bh = 480; bf = 30; }
        MfApi.Check(MfApi.MFCreateMediaType(out var mt), "formato");
        var mj = MfApi.MT_MajorType; var vid = MfApi.MediaTypeVideo; mt.SetGUID(ref mj, ref vid);
        var st = MfApi.MT_Subtype; var nv12 = MfApi.FormatNV12; mt.SetGUID(ref st, ref nv12);
        var fsk = MfApi.MT_FrameSize; mt.SetUINT64(ref fsk, ((ulong)bw << 32) | (uint)bh);
        if (bf > 30) { bnum = 30; bden = 1; }
        var frk = MfApi.MT_FrameRate; mt.SetUINT64(ref frk, ((ulong)bnum << 32) | bden);
        MfApi.Check(_reader!.SetCurrentMediaType(FirstVideo, IntPtr.Zero, mt), $"modo {bw}×{bh} da câmera");
        Width = bw; Height = bh; Fps = Math.Max(1, bf);
    }

    /// <summary>Começa a mandar quadros ao motor (thread própria).</summary>
    public void Start()
    {
        _thread = new Thread(_reader == null ? PatternLoop : ReadLoop) { IsBackground = true, Name = "VYRON - câmera", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    void ReadLoop()
    {
        string? why = null;
        try
        {
            while (!_stop)
            {
                int hr = _reader!.ReadSample(FirstVideo, 0, out _, out var flags, out _, out var sample);
                if (hr < 0) { why = $"a câmera parou (0x{hr:X8})"; break; }
                if ((flags & (FlagError | FlagEnd)) != 0) { why = "a câmera foi desligada ou outro programa a pegou"; break; }
                if (sample == null) continue;
                try { PushSample(sample); }
                finally { Marshal.ReleaseComObject(sample); }
            }
        }
        catch (Exception ex) { why = ex.Message; }
        if (why != null && !_stop) Failed?.Invoke(why);
    }

    void PushSample(IMFSample sample)
    {
        if (sample.ConvertToContiguousBuffer(out var buf) < 0) return;
        try
        {
            if (buf is IMF2DBuffer b2 && b2.Lock2D(out var scan0, out var pitch) >= 0)
            {
                try { if (pitch > 0) Push(scan0, pitch); }
                finally { b2.Unlock2D(); }
                return;
            }
            if (buf.Lock(out var p, out _, out var len) < 0) return;
            try { if (len >= Width * Height * 3 / 2) Push(p, Width); }
            finally { buf.Unlock(); }
        }
        finally { Marshal.ReleaseComObject(buf); }
    }

    void Push(IntPtr y, int pitch)
    {
        var uv = y + pitch * Height;
        if (VyronCore.CameraPush(y, uv, Width, Height, pitch, pitch, _clock.Elapsed.Ticks / 10)) Interlocked.Increment(ref _frames);
    }

    /// <summary>Imagem de teste: faixas coloridas andando + um quadrado que pisca a cada segundo (dá para ver se está ao vivo).</summary>
    void PatternLoop()
    {
        int w = Width, h = Height, frame = 0;
        var data = new byte[w * h * 3 / 2];
        var gh = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            var next = _clock.Elapsed;
            var step = TimeSpan.FromSeconds(1.0 / Fps);
            while (!_stop)
            {
                int shift = frame * 8;
                for (int r = 0; r < h; r++)
                {
                    int row = r * w;
                    for (int x = 0; x < w; x++) data[row + x] = (byte)(40 + ((x + shift) / 80 % 2) * 120 + r * 60 / h);
                }
                bool blink = frame / Fps % 2 == 0;
                for (int r = 60; r < 220; r++) for (int x = 60; x < 220; x++) data[r * w + x] = blink ? (byte)235 : (byte)16;
                int uvOff = w * h;
                for (int r = 0; r < h / 2; r++)
                    for (int x = 0; x < w / 2; x++)
                    {
                        int band = (x * 2 + shift) / 160 % 4;
                        data[uvOff + r * w + x * 2] = (byte)(band switch { 0 => 90, 1 => 200, 2 => 128, _ => 60 });
                        data[uvOff + r * w + x * 2 + 1] = (byte)(band switch { 0 => 240, 1 => 100, 2 => 60, _ => 128 });
                    }
                Push(gh.AddrOfPinnedObject(), w);
                frame++;
                next += step;
                var wait = next - _clock.Elapsed;
                if (wait > TimeSpan.Zero) Thread.Sleep(wait); else next = _clock.Elapsed;
            }
        }
        finally { gh.Free(); }
    }

    public void Dispose()
    {
        _stop = true;
        if (_thread != null && _thread != Thread.CurrentThread) _thread.Join(2000);
        if (_reader != null) { try { Marshal.ReleaseComObject(_reader); } catch { } _reader = null; }
        if (_act != null) { try { _act.ShutdownObject(); Marshal.ReleaseComObject(_act); } catch { } _act = null; }
        if (_mf) { _mf = false; MfApi.MFShutdown(); }
    }
}
