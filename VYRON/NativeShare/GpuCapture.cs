using System.Runtime.InteropServices;

namespace Vyron.NativeShare;

/// <summary>
/// v6.48 — Etapa 2b: captura do monitor TODA na placa de vídeo, sem passar pela memória do PC.
///  1) Desktop Duplication do Windows (a mesma tecnologia do ddagrab do FFmpeg, que funcionou em todos os testes) entrega a
///     imagem do monitor como textura na placa (BGRA);
///  2) cópia para uma textura nossa (na placa) e, a cada quadro, o "processador de vídeo" da placa converte BGRA → NV12
///     (o formato que o codificador quer) direto numa textura NV12 — também na placa;
///  3) essa textura vai para o codificador do Windows (MfH264Encoder no modo Direct3D), sem cópia.
/// Ritmo fixo (ex.: 60 quadros/s): se a tela não mudou, repete a última imagem (o codificador gasta quase nada com isso).
/// Sem o cursor do mouse nesta etapa (o Desktop Duplication entrega o cursor à parte; desenhar fica para depois).
///
/// Interop: COM "cru" por ponteiros de função; os números de cada método seguem a ordem dos cabeçalhos oficiais
/// (conferida com dxgi.idl, dxgi1_2.idl e d3d11.idl): ex. ID3D11DeviceContext::CopyResource = 47,
/// ID3D11VideoContext::VideoProcessorBlt = 53, IDXGIOutput1::DuplicateOutput = 22.
/// </summary>
internal sealed unsafe class GpuCapture : IDisposable
{
    // ── IIDs (conferidos nos .idl) ──
    static readonly Guid IID_IDXGIFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");
    static readonly Guid IID_IDXGIOutput1 = new("00cddea8-939b-4b83-a340-a685226666cc");
    static readonly Guid IID_ID3D11Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    static readonly Guid IID_ID3D11VideoDevice = new("10ec4d5b-975a-4689-b9e4-d0aac30fe333");
    static readonly Guid IID_ID3D11VideoContext = new("61f21c45-3c0e-4a74-9cea-67100d9ad5e4");
    static readonly Guid IID_ID3D10Multithread = new("9b7e4e00-342c-4106-a19f-4f2704f689f0");

    const int DXGI_ERROR_NOT_FOUND = unchecked((int)0x887A0002), DXGI_ERROR_WAIT_TIMEOUT = unchecked((int)0x887A0027),
              DXGI_ERROR_ACCESS_LOST = unchecked((int)0x887A0026), E_ACCESSDENIED = unchecked((int)0x80070005);
    const uint FMT_BGRA = 0x57, FMT_NV12 = 0x67;
    const uint BIND_SHADER_RESOURCE = 0x8, BIND_RENDER_TARGET = 0x20, BIND_VIDEO_ENCODER = 0x400;
    public const int Ring = 16;  // texturas NV12 em giro (o codificador ainda pode estar lendo as anteriores)

    [StructLayout(LayoutKind.Sequential)]
    struct Texture2DDesc { public uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality, Usage, BindFlags, CpuAccessFlags, MiscFlags; }
    [StructLayout(LayoutKind.Sequential)]
    struct VpContentDesc { public uint InputFrameFormat, InNum, InDen, InputWidth, InputHeight, OutNum, OutDen, OutputWidth, OutputHeight, Usage; }
    [StructLayout(LayoutKind.Sequential)]
    struct VpInputViewDesc { public uint FourCC, ViewDimension, MipSlice, ArraySlice; }
    [StructLayout(LayoutKind.Sequential)]
    struct VpOutputViewDesc { public uint ViewDimension, MipSlice, FirstArraySlice, ArraySize; }
    [StructLayout(LayoutKind.Sequential)]
    struct VpStream
    {
        public int Enable; public uint OutputIndex, InputFrameOrField, PastFrames, FutureFrames;
        public IntPtr PastSurfaces, InputSurface, FutureSurfaces, PastSurfacesRight, InputSurfaceRight, FutureSurfacesRight;
    }

    [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(in Guid riid, out IntPtr factory);
    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags, IntPtr levels, uint numLevels, uint sdkVersion, out IntPtr device, out int level, out IntPtr context);

    // ── COM por ponteiro ──
    static IntPtr* Vt(IntPtr p) => *(IntPtr**)p;
    static int QI(IntPtr p, Guid iid, out IntPtr o) { IntPtr r; int hr = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Vt(p)[0])(p, &iid, &r); o = r; return hr; }
    static void Rel(ref IntPtr p) { if (p != IntPtr.Zero) { ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Vt(p)[2])(p); p = IntPtr.Zero; } }
    static void AddRef(IntPtr p) => ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Vt(p)[1])(p);
    static void Check(int hr, string what) { if (hr < 0) throw new COMException($"{what} falhou (0x{hr:X8})", hr); }

    IntPtr _device, _context, _videoDevice, _videoContext, _output1, _dup, _desk, _vpEnum, _vp, _inView;
    readonly IntPtr[] _nv12 = new IntPtr[Ring], _outViews = new IntPtr[Ring];
    int _next;
    public int Width { get; private set; }
    public int Height { get; private set; }
    public string AdapterName { get; private set; } = "";
    public uint VendorId { get; private set; }
    /// <summary>ID3D11Device (para o codificador usar a mesma placa).</summary>
    public IntPtr Device => _device;
    public long NewFrames, RepeatedFrames;

    public static Action<string>? Trace;
    static void T(string s) { try { Trace?.Invoke(s); } catch { } }

    /// <summary>Abre a placa do monitor escolhido (índice global entre todas as placas, como o ddagrab).</summary>
    public GpuCapture(int monitor)
    {
        T("CreateDXGIFactory1");
        Check(CreateDXGIFactory1(IID_IDXGIFactory1, out var factory), "CreateDXGIFactory1");
        IntPtr adapter = IntPtr.Zero, output = IntPtr.Zero;
        try
        {
            int global = 0;
            for (uint a = 0; output == IntPtr.Zero; a++)
            {
                IntPtr ad;
                int hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Vt(factory)[12])(factory, a, &ad);   // EnumAdapters1
                if (hr == DXGI_ERROR_NOT_FOUND) break;
                Check(hr, "EnumAdapters1");
                for (uint o = 0; ; o++)
                {
                    IntPtr op;
                    hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Vt(ad)[7])(ad, o, &op);   // EnumOutputs
                    if (hr < 0) break;
                    if (global++ == monitor) { adapter = ad; output = op; break; }
                    Rel(ref op);
                }
                if (output == IntPtr.Zero) Rel(ref ad);
            }
            if (output == IntPtr.Zero) throw new InvalidOperationException($"Monitor {monitor + 1} não encontrado.");
            byte* desc = stackalloc byte[320];
            if (((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Vt(adapter)[10])(adapter, desc) >= 0)   // GetDesc1
            {
                AdapterName = new string((char*)desc).TrimEnd('\0');
                VendorId = *(uint*)(desc + 256);
            }
            T("placa: " + AdapterName);

            // placa de vídeo com suporte a vídeo (processador de vídeo) e BGRA
            Check(D3D11CreateDevice(adapter, 0 /* UNKNOWN: a placa informada */, IntPtr.Zero, 0x20 | 0x800, IntPtr.Zero, 0, 7, out _device, out var level, out _context), "D3D11CreateDevice");
            T($"D3D11 ok (nível 0x{level:X})");
            if (QI(_device, IID_ID3D10Multithread, out var mt) >= 0)
            {
                ((delegate* unmanaged[Stdcall]<IntPtr, int, int>)Vt(mt)[5])(mt, 1);   // SetMultithreadProtected(TRUE): o codificador usa a mesma placa
                Rel(ref mt);
            }
            Check(QI(_device, IID_ID3D11VideoDevice, out _videoDevice), "ID3D11VideoDevice");
            Check(QI(_context, IID_ID3D11VideoContext, out _videoContext), "ID3D11VideoContext");
            Check(QI(output, IID_IDXGIOutput1, out _output1), "IDXGIOutput1");
        }
        finally { Rel(ref output); Rel(ref adapter); Rel(ref factory); }
        OpenDuplication();
    }

    /// <summary>(Re)abre o Desktop Duplication. Lança COMException com E_ACCESSDENIED quando o Windows bloqueia (tela de permissão).</summary>
    public void OpenDuplication()
    {
        Rel(ref _dup);
        IntPtr dup;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)Vt(_output1)[22])(_output1, _device, &dup), "DuplicateOutput");
        _dup = dup;
        uint* d = stackalloc uint[9];   // DXGI_OUTDUPL_DESC: ModeDesc(Width, Height, RefreshN, RefreshD, Format, Scanline, Scaling), Rotation, InSystemMemory
        ((delegate* unmanaged[Stdcall]<IntPtr, uint*, void>)Vt(_dup)[7])(_dup, d);
        int w = (int)d[0] & ~1, h = (int)d[1] & ~1;   // NV12 precisa de largura/altura pares
        T($"Desktop Duplication {d[0]}×{d[1]} (formato 0x{d[4]:X}, rotação {d[7]})");
        if (w != Width || h != Height || _vp == IntPtr.Zero) Resize(w, h);
    }

    void Resize(int w, int h)
    {
        FreeSurfaces();
        Width = w; Height = h;
        // nossa cópia da tela (BGRA) e as texturas NV12 em giro
        var bd = new Texture2DDesc { Width = (uint)w, Height = (uint)h, MipLevels = 1, ArraySize = 1, Format = FMT_BGRA, SampleCount = 1, BindFlags = BIND_RENDER_TARGET | BIND_SHADER_RESOURCE };
        IntPtr t;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Texture2DDesc*, IntPtr, IntPtr*, int>)Vt(_device)[5])(_device, &bd, IntPtr.Zero, &t), "CreateTexture2D (BGRA)");
        _desk = t;
        uint nvBind = BIND_RENDER_TARGET | BIND_VIDEO_ENCODER;
        for (int i = 0; i < Ring; i++)
        {
            var nd = new Texture2DDesc { Width = (uint)w, Height = (uint)h, MipLevels = 1, ArraySize = 1, Format = FMT_NV12, SampleCount = 1, BindFlags = nvBind };
            int hr = ((delegate* unmanaged[Stdcall]<IntPtr, Texture2DDesc*, IntPtr, IntPtr*, int>)Vt(_device)[5])(_device, &nd, IntPtr.Zero, &t);
            if (hr < 0 && nvBind != BIND_RENDER_TARGET) { nvBind = BIND_RENDER_TARGET; nd.BindFlags = nvBind; hr = ((delegate* unmanaged[Stdcall]<IntPtr, Texture2DDesc*, IntPtr, IntPtr*, int>)Vt(_device)[5])(_device, &nd, IntPtr.Zero, &t); }
            Check(hr, "CreateTexture2D (NV12)");
            _nv12[i] = t;
        }
        T($"texturas {w}×{h} ok (NV12 bind 0x{nvBind:X})");
        // processador de vídeo BGRA → NV12
        var cd = new VpContentDesc { InputFrameFormat = 0, InNum = 60, InDen = 1, InputWidth = (uint)w, InputHeight = (uint)h, OutNum = 60, OutDen = 1, OutputWidth = (uint)w, OutputHeight = (uint)h, Usage = 1 /* OPTIMAL_SPEED */ };
        IntPtr en, vp;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, VpContentDesc*, IntPtr*, int>)Vt(_videoDevice)[10])(_videoDevice, &cd, &en), "CreateVideoProcessorEnumerator");
        _vpEnum = en;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, IntPtr*, int>)Vt(_videoDevice)[4])(_videoDevice, _vpEnum, 0, &vp), "CreateVideoProcessor");
        _vp = vp;
        var iv = new VpInputViewDesc { FourCC = 0, ViewDimension = 1 };
        IntPtr view;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, VpInputViewDesc*, IntPtr*, int>)Vt(_videoDevice)[8])(_videoDevice, _desk, _vpEnum, &iv, &view), "CreateVideoProcessorInputView");
        _inView = view;
        for (int i = 0; i < Ring; i++)
        {
            var ov = new VpOutputViewDesc { ViewDimension = 1 };
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, VpOutputViewDesc*, IntPtr*, int>)Vt(_videoDevice)[9])(_videoDevice, _nv12[i], _vpEnum, &ov, &view), "CreateVideoProcessorOutputView");
            _outViews[i] = view;
        }
        // entrada: RGB 0–255; saída: YCbCr BT.709, 16–235 (o normal de vídeo)
        uint inCs = 0, outCs = 0x4 | 0x10;
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint*, void>)Vt(_videoContext)[28])(_videoContext, _vp, 0, &inCs);   // SetStreamColorSpace
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint*, void>)Vt(_videoContext)[15])(_videoContext, _vp, &outCs);            // SetOutputColorSpace
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, void>)Vt(_videoContext)[27])(_videoContext, _vp, 0, 0);        // SetStreamFrameFormat(PROGRESSIVE)
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, int, void>)Vt(_videoContext)[37])(_videoContext, _vp, 0, 0);         // SetStreamAutoProcessingMode(FALSE)
        T("processador de vídeo ok");
    }

    /// <summary>
    /// Espera até <paramref name="timeoutMs"/> por uma imagem nova do monitor e devolve a textura NV12 do próximo quadro
    /// (com uma referência a mais: quem recebe chama <see cref="Release"/>). Sem imagem nova, repete a última.
    /// Lança COMException com DXGI_ERROR_ACCESS_LOST quando o Windows tira a captura (reabra com <see cref="OpenDuplication"/>).
    /// </summary>
    public IntPtr NextFrame(int timeoutMs)
    {
        if (!Grab(timeoutMs)) RepeatedFrames++;
        return ConvertFrame();
    }

    /// <summary>
    /// Espera até <paramref name="timeoutMs"/> por uma imagem nova do monitor e guarda (na placa). Devolve false se não veio
    /// nada novo. Pode ser chamado várias vezes antes de <see cref="ConvertFrame"/> (fica a mais recente).
    /// </summary>
    public bool Grab(int timeoutMs)
    {
        if (_dup == IntPtr.Zero) throw new COMException("A captura está fechada.", DXGI_ERROR_ACCESS_LOST);
        IntPtr res;
        byte* info = stackalloc byte[64];
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, byte*, IntPtr*, int>)Vt(_dup)[8])(_dup, (uint)Math.Max(0, timeoutMs), info, &res);   // AcquireNextFrame
        if (hr == DXGI_ERROR_WAIT_TIMEOUT) return false;
        {
            Check(hr, "AcquireNextFrame");
            try
            {
                if (QI(res, IID_ID3D11Texture2D, out var tex) >= 0)
                {
                    // a imagem do Windows só vale até ReleaseFrame: copia para a nossa (na placa)
                    var td = default(Texture2DDesc);
                    ((delegate* unmanaged[Stdcall]<IntPtr, Texture2DDesc*, void>)Vt(tex)[10])(tex, &td);   // ID3D11Texture2D::GetDesc
                    if ((int)td.Width >= Width && (int)td.Height >= Height)
                    {
                        if (td.Width == Width && td.Height == Height) ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, void>)Vt(_context)[47])(_context, _desk, tex);   // CopyResource
                        else
                        {
                            uint* box = stackalloc uint[6] { 0, 0, 0, (uint)Width, (uint)Height, 1 };
                            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, uint, IntPtr, uint, uint*, void>)Vt(_context)[46])(_context, _desk, 0, 0, 0, 0, tex, 0, box);   // CopySubresourceRegion
                        }
                        NewFrames++;
                    }
                    Rel(ref tex);
                }
            }
            finally
            {
                Rel(ref res);
                ((delegate* unmanaged[Stdcall]<IntPtr, int>)Vt(_dup)[14])(_dup);   // ReleaseFrame
            }
        }
        return true;
    }

    /// <summary>Converte a última imagem guardada para NV12 (na placa) e devolve a textura com uma referência a mais (<see cref="Release"/>).</summary>
    public IntPtr ConvertFrame()
    {
        // BGRA → NV12 na placa
        int slot = _next; _next = (_next + 1) % Ring;
        var st = new VpStream { Enable = 1, InputSurface = _inView };
        Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, uint, uint, VpStream*, int>)Vt(_videoContext)[53])(_videoContext, _vp, _outViews[slot], 0, 1, &st), "VideoProcessorBlt");
        AddRef(_nv12[slot]);
        return _nv12[slot];
    }

    public static void Release(IntPtr texture) { var t = texture; Rel(ref t); }

    public static bool IsAccessLost(Exception ex) => ex is COMException c && c.HResult == DXGI_ERROR_ACCESS_LOST;
    public static bool IsAccessDenied(Exception ex) => ex is COMException c && (c.HResult == E_ACCESSDENIED || c.HResult == unchecked((int)0x887A0022) /* DXGI_ERROR_NOT_CURRENTLY_AVAILABLE */);

    void FreeSurfaces()
    {
        for (int i = 0; i < Ring; i++) { Rel(ref _outViews[i]); Rel(ref _nv12[i]); }
        Rel(ref _inView); Rel(ref _vp); Rel(ref _vpEnum); Rel(ref _desk);
    }

    public void Dispose()
    {
        Rel(ref _dup);
        FreeSurfaces();
        Rel(ref _output1); Rel(ref _videoContext); Rel(ref _videoDevice); Rel(ref _context); Rel(ref _device);
    }
}
