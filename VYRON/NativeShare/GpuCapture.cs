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
/// v6.49: o tamanho que sai (Width×Height) fica FIXO o tempo todo; se o monitor muda de resolução (jogo entrando/saindo de
/// tela cheia), o processador de vídeo encaixa a imagem nova nesse tamanho (com faixas pretas se a proporção mudar). Assim o
/// codificador e quem assiste não precisam recomeçar. E quando o Windows tira a captura, só a captura é reaberta
/// (OpenDuplication): a placa e o codificador continuam os mesmos.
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
    // v6.57: cursor (cópia com o cursor por cima) e janela (Windows.Graphics.Capture)
    IntPtr _compose, _inViewCompose, _curStaging;
    readonly bool _drawCursor;
    bool _curVisible, _hasShape;
    int _curX, _curY;
    byte[]? _curShape;
    [StructLayout(LayoutKind.Sequential)] struct ShapeInfo { public uint Type, Width, Height, Pitch; public int HotX, HotY; }
    ShapeInfo _curInfo;
    const int CurMax = 256;   // cursor maior que isso é cortado
    readonly IntPtr[] _nv12 = new IntPtr[Ring], _outViews = new IntPtr[Ring];
    int _next;
    /// <summary>Tamanho que sai (fixo desde a abertura).</summary>
    public int Width { get; private set; }
    public int Height { get; private set; }
    /// <summary>Tamanho atual do monitor (pode mudar).</summary>
    public int SourceWidth { get; private set; }
    public int SourceHeight { get; private set; }

    public string AdapterName { get; private set; } = "";
    public uint VendorId { get; private set; }
    /// <summary>ID3D11Device (para o codificador usar a mesma placa).</summary>
    public IntPtr Device => _device;
    public long NewFrames, RepeatedFrames;

    public static Action<string>? Trace;
    static void T(string s) { try { Trace?.Invoke(s); } catch { } }

    /// <summary>Abre a placa do monitor escolhido (índice global entre todas as placas, como o ddagrab).</summary>
    /// <summary>v6.50: true = monitor mudou de tamanho e <see cref="FixedSize"/> está desligado (o chamador refaz tudo).</summary>
    public sealed class SizeChangedException : Exception { public SizeChangedException(string m) : base(m) { } }
    /// <summary>true = encaixa a imagem no tamanho do começo; false = avisa (SizeChangedException) para refazer o codificador.</summary>
    public bool FixedSize { get; }
    readonly int _maxW, _maxH;
    int _firstSrcW, _firstSrcH;

    /// <param name="maxWidth">v6.55: limite do que sai (0 = sem limite) — plano Grátis até 720p, processador até 1280×720.
    /// O processador de vídeo da placa reduz a imagem (sem custo para o processador do PC).</param>
    /// <param name="cursor">v6.57: desenha o cursor do mouse na imagem.</param>
    /// <param name="window">v6.57: transmitir só esta janela (Windows.Graphics.Capture); <paramref name="monitor"/> escolhe a placa.</param>
    /// <param name="cropWindow">v6.60 (Windows 10): a janela é recortada da imagem do monitor (sem a borda amarela, mas o
    /// que ficar por cima dela também aparece).</param>
    public GpuCapture(int monitor, bool fixedSize = true, int maxWidth = 0, int maxHeight = 0, bool cursor = true, IntPtr window = default, bool cropWindow = false)
    {
        FixedSize = fixedSize || window != IntPtr.Zero; _maxW = maxWidth; _maxH = maxHeight; _drawCursor = cursor;
        _hwnd = cropWindow ? IntPtr.Zero : window; _cropHwnd = cropWindow ? window : IntPtr.Zero;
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
            {   // v6.60: canto do monitor na área de trabalho (para recortar a janela)
                byte* od = stackalloc byte[96];
                if (((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Vt(output)[7])(output, od) >= 0) { _monX = *(int*)(od + 64); _monY = *(int*)(od + 68); }   // IDXGIOutput::GetDesc
            }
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
            // v6.53: a "prioridade alta na placa" (v6.49–v6.52) foi removida: travou o PC da RX 5600 XT e não ajudou na NVIDIA.
            Check(QI(_device, IID_ID3D11VideoDevice, out _videoDevice), "ID3D11VideoDevice");
            Check(QI(_context, IID_ID3D11VideoContext, out _videoContext), "ID3D11VideoContext");
            Check(QI(output, IID_IDXGIOutput1, out _output1), "IDXGIOutput1");
        }
        finally { Rel(ref output); Rel(ref adapter); Rel(ref factory); }
        if (_hwnd != IntPtr.Zero) InitWindow(); else OpenDuplication();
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
        _monW = (int)d[0]; _monH = (int)d[1];
        if (_cropHwnd != IntPtr.Zero)
        {
            // v6.60: recorte da janela — o que sai começa no tamanho da janela
            var c = CropRect();
            if (c.W >= 64 && c.H >= 64) { _offX = c.X; _offY = c.Y; SetupSize(c.W, c.H); return; }
            if (Width == 0) throw new InvalidOperationException("A janela está minimizada ou fora do monitor.");
            return;
        }
        T($"Desktop Duplication {d[0]}×{d[1]} (formato 0x{d[4]:X}, rotação {d[7]})");
        if (Width != 0 && !FixedSize && (w != _firstSrcW || h != _firstSrcH)) throw new SizeChangedException($"o monitor mudou para {w}×{h}");
        SetupSize(w, h);
    }

    /// <summary>Primeira vez: cria o que sai (tamanho fixo); depois, só a cópia de entrada quando o tamanho de origem muda.</summary>
    void SetupSize(int w, int h)
    {
        if (Width == 0)
        {
            // 1ª vez: o tamanho que sai = o do monitor agora (v6.55: reduzido ao limite, mantendo a proporção)
            _firstSrcW = w; _firstSrcH = h;
            double k = 1;
            if (_maxW > 0 && w > _maxW) k = Math.Min(k, (double)_maxW / w);
            if (_maxH > 0 && h > _maxH) k = Math.Min(k, (double)_maxH / h);
            CreateRing(Math.Max(2, (int)(w * k) & ~1), Math.Max(2, (int)(h * k) & ~1));
        }
        if (w != SourceWidth || h != SourceHeight || _vp == IntPtr.Zero) CreateSource(w, h);
    }

    /// <summary>Texturas NV12 que vão para o codificador (tamanho fixo).</summary>
    void CreateRing(int w, int h)
    {
        Width = w; Height = h;
        uint nvBind = BIND_RENDER_TARGET | BIND_VIDEO_ENCODER;
        IntPtr t;
        for (int i = 0; i < Ring; i++)
        {
            var nd = new Texture2DDesc { Width = (uint)w, Height = (uint)h, MipLevels = 1, ArraySize = 1, Format = FMT_NV12, SampleCount = 1, BindFlags = nvBind };
            int hr = ((delegate* unmanaged[Stdcall]<IntPtr, Texture2DDesc*, IntPtr, IntPtr*, int>)Vt(_device)[5])(_device, &nd, IntPtr.Zero, &t);
            if (hr < 0 && nvBind != BIND_RENDER_TARGET) { nvBind = BIND_RENDER_TARGET; nd.BindFlags = nvBind; hr = ((delegate* unmanaged[Stdcall]<IntPtr, Texture2DDesc*, IntPtr, IntPtr*, int>)Vt(_device)[5])(_device, &nd, IntPtr.Zero, &t); }
            Check(hr, "CreateTexture2D (NV12)");
            _nv12[i] = t;
        }
        T($"texturas NV12 {w}×{h} ok (bind 0x{nvBind:X})");
    }

    /// <summary>Nossa cópia do monitor (BGRA, no tamanho atual dele) e o processador de vídeo que encaixa no tamanho fixo.</summary>
    void CreateSource(int w, int h)
    {
        FreeSource();
        SourceWidth = w; SourceHeight = h;
        var bd = new Texture2DDesc { Width = (uint)w, Height = (uint)h, MipLevels = 1, ArraySize = 1, Format = FMT_BGRA, SampleCount = 1, BindFlags = BIND_RENDER_TARGET | BIND_SHADER_RESOURCE };
        IntPtr t;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Texture2DDesc*, IntPtr, IntPtr*, int>)Vt(_device)[5])(_device, &bd, IntPtr.Zero, &t), "CreateTexture2D (BGRA)");
        _desk = t;
        // v6.57: cópia para desenhar o cursor por cima (a original fica limpa para o próximo quadro)
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Texture2DDesc*, IntPtr, IntPtr*, int>)Vt(_device)[5])(_device, &bd, IntPtr.Zero, &t), "CreateTexture2D (cursor)");
        _compose = t;
        BuildVp(Width, Height, _nv12, out _vpEnum, out _vp, out _inView, out _inViewCompose, _outViews);
        if (LowWidth > 0) BuildVp(LowWidth, LowHeight, _lowRing, out _lowEnum, out _lowVp, out _lowIn, out _lowInCompose, _lowOutViews);   // v6.58
    }

    /// <summary>
    /// Processador de vídeo BGRA (tamanho da origem) → NV12 (tamanho fixo de saída), com encaixe mantendo a proporção
    /// (faixas pretas quando a proporção é diferente). v6.58: o mesmo para a camada leve (outro tamanho de saída).
    /// </summary>
    void BuildVp(int outW, int outH, IntPtr[] ring, out IntPtr en, out IntPtr vp, out IntPtr inDesk, out IntPtr inCompose, IntPtr[] outViews)
    {
        int w = SourceWidth, h = SourceHeight;
        var cd = new VpContentDesc { InputFrameFormat = 0, InNum = 60, InDen = 1, InputWidth = (uint)w, InputHeight = (uint)h, OutNum = 60, OutDen = 1, OutputWidth = (uint)outW, OutputHeight = (uint)outH, Usage = 1 /* OPTIMAL_SPEED */ };
        IntPtr e, p, view;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, VpContentDesc*, IntPtr*, int>)Vt(_videoDevice)[10])(_videoDevice, &cd, &e), "CreateVideoProcessorEnumerator");
        en = e;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, IntPtr*, int>)Vt(_videoDevice)[4])(_videoDevice, e, 0, &p), "CreateVideoProcessor");
        vp = p;
        var iv = new VpInputViewDesc { FourCC = 0, ViewDimension = 1 };
        Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, VpInputViewDesc*, IntPtr*, int>)Vt(_videoDevice)[8])(_videoDevice, _desk, e, &iv, &view), "CreateVideoProcessorInputView");
        inDesk = view;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, VpInputViewDesc*, IntPtr*, int>)Vt(_videoDevice)[8])(_videoDevice, _compose, e, &iv, &view), "CreateVideoProcessorInputView (cursor)");
        inCompose = view;
        for (int i = 0; i < Ring; i++)
        {
            var ov = new VpOutputViewDesc { ViewDimension = 1 };
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, VpOutputViewDesc*, IntPtr*, int>)Vt(_videoDevice)[9])(_videoDevice, ring[i], e, &ov, &view), "CreateVideoProcessorOutputView");
            outViews[i] = view;
        }
        // entrada: RGB 0–255; saída: YCbCr BT.709, 16–235 (o normal de vídeo)
        uint inCs = 0, outCs = 0x4 | 0x10;
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint*, void>)Vt(_videoContext)[28])(_videoContext, p, 0, &inCs);   // SetStreamColorSpace
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint*, void>)Vt(_videoContext)[15])(_videoContext, p, &outCs);            // SetOutputColorSpace
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, void>)Vt(_videoContext)[27])(_videoContext, p, 0, 0);        // SetStreamFrameFormat(PROGRESSIVE)
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, int, void>)Vt(_videoContext)[37])(_videoContext, p, 0, 0);         // SetStreamAutoProcessingMode(FALSE)
        // v6.49: encaixe mantendo a proporção
        int dw = outW, dh = (int)((long)outW * h / w);
        if (dh > outH) { dh = outH; dw = (int)((long)outH * w / h); }
        dw &= ~1; dh &= ~1;
        int dx = ((outW - dw) / 2) & ~1, dy = ((outH - dh) / 2) & ~1;
        int* src = stackalloc int[4] { 0, 0, w, h };
        int* dst = stackalloc int[4] { dx, dy, dx + dw, dy + dh };
        int* all = stackalloc int[4] { 0, 0, outW, outH };
        float* black = stackalloc float[4] { 0f, 0f, 0f, 1f };   // RGBA
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, int, int*, void>)Vt(_videoContext)[30])(_videoContext, p, 0, 1, src);   // SetStreamSourceRect
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, int, int*, void>)Vt(_videoContext)[31])(_videoContext, p, 0, 1, dst);   // SetStreamDestRect
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int, int*, void>)Vt(_videoContext)[13])(_videoContext, p, 1, all);            // SetOutputTargetRect
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int, float*, void>)Vt(_videoContext)[14])(_videoContext, p, 0, black);        // SetOutputBackgroundColor (RGB)
        T($"processador de vídeo ok: {w}×{h} → {outW}×{outH} (área {dw}×{dh} em {dx},{dy})");
    }

    // ── v6.58: camada leve (para quem assiste com PC ou internet fraca) ──
    readonly IntPtr[] _lowRing = new IntPtr[Ring], _lowOutViews = new IntPtr[Ring];
    IntPtr _lowEnum, _lowVp, _lowIn, _lowInCompose;
    int _lowNext;
    bool _lastCompose;
    public int LowWidth { get; private set; }
    public int LowHeight { get; private set; }

    /// <summary>Liga a camada leve com no máximo esta altura (mantendo a proporção do que sai). false = não deu (segue sem ela).</summary>
    public bool EnableLow(int maxHeight)
    {
        if (LowWidth > 0 || Height <= maxHeight) return LowWidth > 0;
        int h = maxHeight & ~1, w = (int)((long)Width * h / Height) & ~1;
        try
        {
            uint nvBind = BIND_RENDER_TARGET | BIND_VIDEO_ENCODER;
            for (int i = 0; i < Ring; i++)
            {
                var nd = new Texture2DDesc { Width = (uint)w, Height = (uint)h, MipLevels = 1, ArraySize = 1, Format = FMT_NV12, SampleCount = 1, BindFlags = nvBind };
                IntPtr t;
                int hr = ((delegate* unmanaged[Stdcall]<IntPtr, Texture2DDesc*, IntPtr, IntPtr*, int>)Vt(_device)[5])(_device, &nd, IntPtr.Zero, &t);
                if (hr < 0 && nvBind != BIND_RENDER_TARGET) { nvBind = BIND_RENDER_TARGET; nd.BindFlags = nvBind; hr = ((delegate* unmanaged[Stdcall]<IntPtr, Texture2DDesc*, IntPtr, IntPtr*, int>)Vt(_device)[5])(_device, &nd, IntPtr.Zero, &t); }
                Check(hr, "CreateTexture2D (NV12 leve)");
                _lowRing[i] = t;
            }
            LowWidth = w; LowHeight = h;
            if (_desk != IntPtr.Zero) BuildVp(w, h, _lowRing, out _lowEnum, out _lowVp, out _lowIn, out _lowInCompose, _lowOutViews);
            return true;
        }
        catch (Exception ex)
        {
            T("camada leve: " + ex.Message);
            FreeLow(); for (int i = 0; i < Ring; i++) Rel(ref _lowRing[i]);
            LowWidth = LowHeight = 0;
            return false;
        }
    }

    /// <summary>Converte a mesma imagem do último <see cref="ConvertFrame"/> para a camada leve (com o cursor, se ele estava).</summary>
    public IntPtr ConvertLow()
    {
        if (LowWidth == 0 || _lowVp == IntPtr.Zero) return IntPtr.Zero;
        int slot = _lowNext; _lowNext = (_lowNext + 1) % Ring;
        var st = new VpStream { Enable = 1, InputSurface = _lastCompose ? _lowInCompose : _lowIn };
        Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, uint, uint, VpStream*, int>)Vt(_videoContext)[53])(_videoContext, _lowVp, _lowOutViews[slot], 0, 1, &st), "VideoProcessorBlt (leve)");
        AddRef(_lowRing[slot]);
        return _lowRing[slot];
    }

    void FreeLow()
    {
        for (int i = 0; i < Ring; i++) Rel(ref _lowOutViews[i]);
        Rel(ref _lowIn); Rel(ref _lowInCompose); Rel(ref _lowVp); Rel(ref _lowEnum);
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
        if (_hwnd != IntPtr.Zero) return GrabWindow();
        if (_dup == IntPtr.Zero) throw new COMException("A captura está fechada.", DXGI_ERROR_ACCESS_LOST);
        IntPtr res;
        byte* info = stackalloc byte[64];
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, byte*, IntPtr*, int>)Vt(_dup)[8])(_dup, (uint)Math.Max(0, timeoutMs), info, &res);   // AcquireNextFrame
        if (hr == DXGI_ERROR_WAIT_TIMEOUT) return false;
        {
            Check(hr, "AcquireNextFrame");
            try
            {
                // v6.57: cursor do mouse (posição e desenho vêm à parte da imagem)
                if (_drawCursor)
                {
                    if (*(long*)(info + 8) != 0) { _curX = *(int*)(info + 28); _curY = *(int*)(info + 32); _curVisible = *(int*)(info + 36) != 0; }
                    uint shapeSize = *(uint*)(info + 44);
                    if (shapeSize > 0)
                    {
                        if (_curShape == null || _curShape.Length < shapeSize) _curShape = new byte[shapeSize];
                        uint req; ShapeInfo si;
                        fixed (byte* sb = _curShape)
                            if (((delegate* unmanaged[Stdcall]<IntPtr, uint, byte*, uint*, ShapeInfo*, int>)Vt(_dup)[11])(_dup, (uint)_curShape.Length, sb, &req, &si) >= 0) { _curInfo = si; _hasShape = true; }   // GetFramePointerShape
                    }
                }
                if (QI(res, IID_ID3D11Texture2D, out var tex) >= 0)
                {
                    // a imagem do Windows só vale até ReleaseFrame: copia para a nossa (na placa)
                    var td = default(Texture2DDesc);
                    ((delegate* unmanaged[Stdcall]<IntPtr, Texture2DDesc*, void>)Vt(tex)[10])(tex, &td);   // ID3D11Texture2D::GetDesc
                    if (_cropHwnd != IntPtr.Zero) { CopyCrop(tex); Rel(ref tex); goto done; }   // v6.60: só a área da janela
                    // a resolução mudou sem o Windows tirar a captura → refaz só a nossa cópia e o encaixe
                    if (((int)td.Width & ~1) != SourceWidth || ((int)td.Height & ~1) != SourceHeight)
                    {
                        T($"monitor mudou para {td.Width}×{td.Height}");
                        if (!FixedSize && (((int)td.Width & ~1) != _firstSrcW || ((int)td.Height & ~1) != _firstSrcH)) throw new SizeChangedException($"o monitor mudou para {td.Width}×{td.Height}");
                        CreateSource((int)td.Width & ~1, (int)td.Height & ~1);
                    }
                    if ((int)td.Width >= SourceWidth && (int)td.Height >= SourceHeight)
                    {
                        if (td.Width == SourceWidth && td.Height == SourceHeight) ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, void>)Vt(_context)[47])(_context, _desk, tex);   // CopyResource
                        else
                        {
                            uint* box = stackalloc uint[6] { 0, 0, 0, (uint)SourceWidth, (uint)SourceHeight, 1 };
                            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, uint, IntPtr, uint, uint*, void>)Vt(_context)[46])(_context, _desk, 0, 0, 0, 0, tex, 0, box);   // CopySubresourceRegion
                        }
                        NewFrames++;
                    }
                    Rel(ref tex);
                }
                done:;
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
        // BGRA → NV12 na placa (v6.57: com o cursor desenhado numa cópia, quando ligado)
        int slot = _next; _next = (_next + 1) % Ring;
        _lastCompose = _drawCursor && _hwnd == IntPtr.Zero && ComposeCursor();
        var input = _lastCompose ? _inViewCompose : _inView;
        var st = new VpStream { Enable = 1, InputSurface = input };
        Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, uint, uint, VpStream*, int>)Vt(_videoContext)[53])(_videoContext, _vp, _outViews[slot], 0, 1, &st), "VideoProcessorBlt");
        AddRef(_nv12[slot]);
        return _nv12[slot];
    }

    public static void Release(IntPtr texture) { var t = texture; Rel(ref t); }

    // ── v6.57: cursor do mouse ──────────────────────────────────
    /// <summary>
    /// Copia a imagem para a cópia "com cursor" e desenha o cursor nela: o pedaço embaixo do cursor vem para a memória
    /// (no máximo 256×256), é misturado com o desenho do cursor (colorido, monocromático ou com máscara, como o Windows faz)
    /// e volta para a placa. Devolve false quando não há cursor para desenhar (usa a imagem limpa).
    /// </summary>
    bool ComposeCursor()
    {
        if (!_curVisible || !_hasShape || _curShape == null || _compose == IntPtr.Zero) return false;
        var si = _curInfo;
        int cw = (int)si.Width, ch = si.Type == 1 ? (int)si.Height / 2 : (int)si.Height;
        int x0 = _curX - _offX, y0 = _curY - _offY;   // v6.60: no recorte, relativo à janela
        int cx0 = Math.Max(0, x0), cy0 = Math.Max(0, y0);
        int cx1 = Math.Min(SourceWidth, Math.Min(x0 + cw, cx0 + CurMax)), cy1 = Math.Min(SourceHeight, Math.Min(y0 + ch, cy0 + CurMax));
        if (cx1 <= cx0 || cy1 <= cy0) return false;
        int w = cx1 - cx0, h = cy1 - cy0;
        if (_curStaging == IntPtr.Zero)
        {
            var sd = new Texture2DDesc { Width = CurMax, Height = CurMax, MipLevels = 1, ArraySize = 1, Format = FMT_BGRA, SampleCount = 1, Usage = 3 /* STAGING */, CpuAccessFlags = 0x20000 | 0x10000 /* READ | WRITE */ };
            IntPtr t;
            if (((delegate* unmanaged[Stdcall]<IntPtr, Texture2DDesc*, IntPtr, IntPtr*, int>)Vt(_device)[5])(_device, &sd, IntPtr.Zero, &t) < 0) { _hasShape = false; return false; }
            _curStaging = t;
        }
        var copy = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, uint, IntPtr, uint, uint*, void>)Vt(_context)[46];   // CopySubresourceRegion
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, void>)Vt(_context)[47])(_context, _compose, _desk);                        // CopyResource
        uint* box = stackalloc uint[6] { (uint)cx0, (uint)cy0, 0, (uint)cx1, (uint)cy1, 1 };
        copy(_context, _curStaging, 0, 0, 0, 0, _desk, 0, box);
        Mapped m;
        if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, int, uint, Mapped*, int>)Vt(_context)[14])(_context, _curStaging, 0, 3 /* READ_WRITE */, 0, &m) < 0) return false;
        try
        {
            fixed (byte* shape = _curShape)
            {
                int pitch = (int)si.Pitch;
                for (int yy = 0; yy < h; yy++)
                {
                    uint* row = (uint*)((byte*)m.Data + (long)yy * m.RowPitch);
                    int sy = cy0 - y0 + yy;
                    for (int xx = 0; xx < w; xx++)
                    {
                        int sx = cx0 - x0 + xx;
                        uint d = row[xx];
                        if (si.Type == 2)   // colorido com transparência
                        {
                            uint c = *(uint*)(shape + sy * pitch + sx * 4), a = c >> 24;
                            if (a == 255) d = c | 0xFF000000u;
                            else if (a > 0)
                            {
                                uint ia = 255 - a;
                                uint b = ((c & 0xFF) * a + (d & 0xFF) * ia) / 255, g = (((c >> 8) & 0xFF) * a + ((d >> 8) & 0xFF) * ia) / 255, r = (((c >> 16) & 0xFF) * a + ((d >> 16) & 0xFF) * ia) / 255;
                                d = 0xFF000000u | (r << 16) | (g << 8) | b;
                            }
                        }
                        else if (si.Type == 4)   // colorido com máscara: alfa 0xFF = inverte a tela, 0 = troca
                        {
                            uint c = *(uint*)(shape + sy * pitch + sx * 4);
                            d = (c >> 24) == 0xFF ? (d ^ c) | 0xFF000000u : c | 0xFF000000u;
                        }
                        else   // monocromático: máscara E em cima, máscara OU-exclusivo embaixo
                        {
                            byte bit = (byte)(0x80 >> (sx & 7));
                            bool and = (shape[sy * pitch + (sx >> 3)] & bit) != 0, xor = (shape[(sy + ch) * pitch + (sx >> 3)] & bit) != 0;
                            d = ((d & (and ? 0xFFFFFFFFu : 0xFF000000u)) ^ (xor ? 0x00FFFFFFu : 0u)) | 0xFF000000u;
                        }
                        row[xx] = d;
                    }
                }
            }
        }
        finally { ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, void>)Vt(_context)[15])(_context, _curStaging, 0); }   // Unmap
        uint* back = stackalloc uint[6] { 0, 0, 0, (uint)w, (uint)h, 1 };
        copy(_context, _compose, 0, (uint)cx0, (uint)cy0, 0, _curStaging, 0, back);
        return true;
    }

    // ── v6.57: uma janela (Windows.Graphics.Capture, Windows 10 2004+) ──
    // COM "cru" por ponteiros, na ordem do windows.graphics.capture.idl: IInspectable tem 6 métodos (0–5), os do
    // interface começam no 6. Ex.: IDirect3D11CaptureFramePool: Recreate 6, TryGetNextFrame 7, CreateCaptureSession 10.
    static readonly Guid IID_IGraphicsCaptureItemInterop = new("3628e81b-3cac-4c60-b7f4-23ce0e0c3356");
    static readonly Guid IID_IGraphicsCaptureItem = new("79c3f95b-31f7-4ec2-a464-632ef5d30760");
    static readonly Guid IID_IFramePoolStatics2 = new("589b103f-6bbc-5df5-a991-02e28b3b66d5");
    static readonly Guid IID_IGraphicsCaptureSession2 = new("2c39ae40-7d2e-5044-804e-8b6799d4cf9e");
    static readonly Guid IID_IDirect3DDevice = new("a37624ab-8d5f-4650-9d3e-9eae3d9bc670");
    static readonly Guid IID_IDirect3DDxgiInterfaceAccess = new("a9b3d012-3df2-4ee3-b8d1-8695f457d3c1");
    static readonly Guid IID_IClosable = new("30d5a829-7fa4-4026-83bb-d75bae4ea99e");
    static readonly Guid IID_IDXGIDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    [StructLayout(LayoutKind.Sequential)] struct SizeInt32 { public int W, H; }
    [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr activatableClassId, in Guid iid, out IntPtr factory);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int length, out IntPtr hstring);
    [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr hstring);
    [DllImport("combase.dll")] static extern int RoInitialize(int initType);
    [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);
    [DllImport("user32.dll")] static extern int IsWindow(IntPtr hwnd);

    /// <summary>A janela transmitida foi fechada.</summary>
    public sealed class WindowClosedException : Exception { public WindowClosedException() : base("A janela transmitida foi fechada.") { } }

    readonly IntPtr _hwnd;
    // v6.60: recorte da janela (Windows 10 sem a borda)
    readonly IntPtr _cropHwnd;
    int _monX, _monY, _monW, _monH, _offX, _offY;
    static readonly Guid IID_IGraphicsCaptureSession3 = new("f2cdd966-22ae-5ea1-9596-3a289344c3be");
    [StructLayout(LayoutKind.Sequential)] struct WinRect { public int L, T, R, B; }
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out WinRect value, int size);
    [DllImport("user32.dll")] static extern int IsIconic(IntPtr hwnd);

    /// <summary>Área da janela dentro do monitor (sem a sombra), já cortada nas bordas do monitor e com tamanho par.</summary>
    (int X, int Y, int W, int H) CropRect()
    {
        if (IsIconic(_cropHwnd) != 0 || DwmGetWindowAttribute(_cropHwnd, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out var r, 16) != 0) return default;
        int x0 = Math.Max(0, r.L - _monX), y0 = Math.Max(0, r.T - _monY);
        int x1 = Math.Min(_monW, r.R - _monX), y1 = Math.Min(_monH, r.B - _monY);
        int w = (x1 - x0) & ~1, h = (y1 - y0) & ~1;
        return w <= 0 || h <= 0 ? default : (x0, y0, w, h);
    }

    /// <summary>Copia só a área da janela da imagem do monitor (a janela mudou de tamanho: encaixa no tamanho do começo).</summary>
    void CopyCrop(IntPtr tex)
    {
        if (IsWindow(_cropHwnd) == 0) throw new WindowClosedException();
        var c = CropRect();
        if (c.W < 16 || c.H < 16) return;   // minimizada ou fora deste monitor: fica a última imagem
        if (c.W != SourceWidth || c.H != SourceHeight) CreateSource(c.W, c.H);
        _offX = c.X; _offY = c.Y;
        uint* box = stackalloc uint[6] { (uint)c.X, (uint)c.Y, 0, (uint)(c.X + c.W), (uint)(c.Y + c.H), 1 };
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, uint, IntPtr, uint, uint*, void>)Vt(_context)[46])(_context, _desk, 0, 0, 0, 0, tex, 0, box);
        NewFrames++;
    }
    IntPtr _wrtDevice, _item, _pool, _session;
    SizeInt32 _poolSize;

    static IntPtr Factory(string cls, Guid iid)
    {
        Check(WindowsCreateString(cls, cls.Length, out var hs), "WindowsCreateString");
        try { Check(RoGetActivationFactory(hs, iid, out var f), "RoGetActivationFactory " + cls); return f; }
        finally { WindowsDeleteString(hs); }
    }

    void InitWindow()
    {
        RoInitialize(1);   // multithread (se já estiver, tudo bem)
        Check(QI(_device, IID_IDXGIDevice, out var dxgi), "IDXGIDevice");
        try
        {
            Check(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out var insp), "CreateDirect3D11DeviceFromDXGIDevice");
            try { Check(QI(insp, IID_IDirect3DDevice, out _wrtDevice), "IDirect3DDevice"); } finally { Rel(ref insp); }
        }
        finally { Rel(ref dxgi); }
        var interop = Factory("Windows.Graphics.Capture.GraphicsCaptureItem", IID_IGraphicsCaptureItemInterop);
        try
        {
            var iid = IID_IGraphicsCaptureItem; IntPtr item;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, Guid*, IntPtr*, int>)Vt(interop)[3])(interop, _hwnd, &iid, &item), "a janela para captura (CreateForWindow)");
            _item = item;
        }
        finally { Rel(ref interop); }
        SizeInt32 size;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, SizeInt32*, int>)Vt(_item)[7])(_item, &size), "tamanho da janela");   // get_Size
        if (size.W < 64 || size.H < 64) throw new InvalidOperationException("A janela está minimizada ou pequena demais para transmitir.");   // v6.58.1
        var statics = Factory("Windows.Graphics.Capture.Direct3D11CaptureFramePool", IID_IFramePoolStatics2);
        try
        {
            IntPtr pool;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int, int, SizeInt32, IntPtr*, int>)Vt(statics)[6])(statics, _wrtDevice, 87 /* B8G8R8A8 */, 2, size, &pool), "CreateFreeThreaded");
            _pool = pool; _poolSize = size;
        }
        finally { Rel(ref statics); }
        IntPtr session;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)Vt(_pool)[10])(_pool, _item, &session), "CreateCaptureSession");
        _session = session;
        if (QI(_session, IID_IGraphicsCaptureSession2, out var s2) >= 0)
        {
            ((delegate* unmanaged[Stdcall]<IntPtr, byte, int>)Vt(s2)[7])(s2, (byte)(_drawCursor ? 1 : 0));   // put_IsCursorCaptureEnabled
            Rel(ref s2);
        }
        // v6.60: sem a borda amarela (Windows 11; no Windows 10 o Windows não deixa e segue com a borda)
        if (QI(_session, IID_IGraphicsCaptureSession3, out var s3) >= 0)
        {
            int hrB = ((delegate* unmanaged[Stdcall]<IntPtr, byte, int>)Vt(s3)[7])(s3, 0);   // put_IsBorderRequired(false)
            T("sem borda: " + (hrB >= 0 ? "sim" : $"não (0x{hrB:X8})"));
            Rel(ref s3);
        }
        Check(((delegate* unmanaged[Stdcall]<IntPtr, int>)Vt(_session)[6])(_session), "StartCapture");
        T($"janela {size.W}×{size.H}");
        SetupSize(size.W & ~1, size.H & ~1);
    }

    bool GrabWindow()
    {
        if (IsWindow(_hwnd) == 0) throw new WindowClosedException();
        IntPtr frame;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Vt(_pool)[7])(_pool, &frame), "TryGetNextFrame");
        if (frame == IntPtr.Zero) return false;
        try
        {
            SizeInt32 cs;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, SizeInt32*, int>)Vt(frame)[8])(frame, &cs), "ContentSize");
            if (cs.W != _poolSize.W || cs.H != _poolSize.H)
            {
                // a janela mudou de tamanho: o próximo quadro já vem no tamanho novo (este ainda usa o antigo)
                if (cs.W >= 2 && cs.H >= 2 && ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int, int, SizeInt32, int>)Vt(_pool)[6])(_pool, _wrtDevice, 87, 2, cs) >= 0) _poolSize = cs;
            }
            IntPtr surf;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Vt(frame)[6])(frame, &surf), "Surface");
            try
            {
                Check(QI(surf, IID_IDirect3DDxgiInterfaceAccess, out var acc), "IDirect3DDxgiInterfaceAccess");
                try
                {
                    var iid = IID_ID3D11Texture2D; IntPtr tex;
                    Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Vt(acc)[3])(acc, &iid, &tex), "GetInterface");
                    try
                    {
                        var td = default(Texture2DDesc);
                        ((delegate* unmanaged[Stdcall]<IntPtr, Texture2DDesc*, void>)Vt(tex)[10])(tex, &td);
                        int w = Math.Min(cs.W, (int)td.Width) & ~1, h = Math.Min(cs.H, (int)td.Height) & ~1;
                        if (w < 2 || h < 2) return false;   // minimizada
                        if (w != SourceWidth || h != SourceHeight) CreateSource(w, h);
                        uint* box = stackalloc uint[6] { 0, 0, 0, (uint)w, (uint)h, 1 };
                        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, uint, IntPtr, uint, uint*, void>)Vt(_context)[46])(_context, _desk, 0, 0, 0, 0, tex, 0, box);
                        NewFrames++;
                    }
                    finally { Rel(ref tex); }
                }
                finally { Rel(ref acc); }
            }
            finally { Rel(ref surf); }
        }
        finally { CloseWinRt(ref frame); }
        return true;
    }

    static void CloseWinRt(ref IntPtr p)
    {
        if (p == IntPtr.Zero) return;
        if (QI(p, IID_IClosable, out var c) >= 0) { ((delegate* unmanaged[Stdcall]<IntPtr, int>)Vt(c)[6])(c); Rel(ref c); }   // IClosable::Close
        Rel(ref p);
    }

    void CloseWindowCapture()
    {
        CloseWinRt(ref _session);
        CloseWinRt(ref _pool);
        Rel(ref _item);
        Rel(ref _wrtDevice);
    }

    // ── v6.55: PC sem codificador na placa → a imagem NV12 (já reduzida pela placa) vem para a memória e o codificador
    // do Windows por software faz o H.264. Uma cópia pequena por quadro (1280×720 NV12 = 1,4 MB).
    IntPtr _staging;
    int _stagingW, _stagingH;
    [StructLayout(LayoutKind.Sequential)] struct Mapped { public IntPtr Data; public uint RowPitch, DepthPitch; }

    /// <summary>Copia a textura NV12 (de <see cref="ConvertFrame"/>) para <paramref name="dest"/> (Width×Height×1,5 bytes).</summary>
    public void ReadNv12(IntPtr nv12, byte[] dest)
    {
        if (_staging == IntPtr.Zero || _stagingW != Width || _stagingH != Height)
        {
            Rel(ref _staging);
            var sd = new Texture2DDesc { Width = (uint)Width, Height = (uint)Height, MipLevels = 1, ArraySize = 1, Format = FMT_NV12, SampleCount = 1, Usage = 3 /* STAGING */, CpuAccessFlags = 0x20000 /* READ */ };
            IntPtr t;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, Texture2DDesc*, IntPtr, IntPtr*, int>)Vt(_device)[5])(_device, &sd, IntPtr.Zero, &t), "CreateTexture2D (cópia para a memória)");
            _staging = t; _stagingW = Width; _stagingH = Height;
        }
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, void>)Vt(_context)[47])(_context, _staging, nv12);   // CopyResource
        Mapped m;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, int, uint, Mapped*, int>)Vt(_context)[14])(_context, _staging, 0, 1 /* READ */, 0, &m), "Map");   // ID3D11DeviceContext::Map
        try
        {
            int w = Width, h = Height, pitch = (int)m.RowPitch;
            fixed (byte* d = dest)
            {
                byte* src = (byte*)m.Data;
                for (int y = 0; y < h; y++) Buffer.MemoryCopy(src + (long)y * pitch, d + (long)y * w, w, w);              // Y
                byte* uv = src + (long)pitch * h;                                                                          // UV logo depois do Y
                for (int y = 0; y < h / 2; y++) Buffer.MemoryCopy(uv + (long)y * pitch, d + (long)w * h + (long)y * w, w, w);
            }
        }
        finally { ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, void>)Vt(_context)[15])(_context, _staging, 0); }   // Unmap
    }

    /// <summary>v7.17: a placa de vídeo que desenha este monitor ("\\.\DISPLAY2"): nome, fabricante e memória própria (MB). null = não achou.</summary>
    public static (string Name, uint Vendor, long DedicatedMb)? AdapterOf(string deviceName)
    {
        if (CreateDXGIFactory1(IID_IDXGIFactory1, out var factory) < 0) return null;
        try
        {
            byte* od = stackalloc byte[96];
            byte* ad1 = stackalloc byte[320];   // DXGI_ADAPTER_DESC1
            (string, uint, long)? first = null;
            for (uint a = 0; ; a++)
            {
                IntPtr ad;
                if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Vt(factory)[12])(factory, a, &ad) < 0) return first;   // EnumAdapters1
                try
                {
                    (string, uint, long)? info = null;
                    if (((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Vt(ad)[10])(ad, ad1) >= 0)   // GetDesc1
                        info = (new string((char*)ad1).TrimEnd('\0'), *(uint*)(ad1 + 256), (long)(*(nuint*)(ad1 + 272) / 1048576));
                    first ??= info;
                    for (uint o = 0; ; o++)
                    {
                        IntPtr op;
                        if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Vt(ad)[7])(ad, o, &op) < 0) break;   // EnumOutputs
                        string name = "";
                        if (((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Vt(op)[7])(op, od) >= 0) name = new string((char*)od).TrimEnd('\0');
                        Rel(ref op);
                        if (string.Equals(name, deviceName, StringComparison.OrdinalIgnoreCase)) return info;
                    }
                }
                finally { Rel(ref ad); }
            }
        }
        finally { Rel(ref factory); }
    }

    /// <summary>v6.55: número do monitor (na ordem do Desktop Duplication/ddagrab) pelo nome do Windows ("\\.\DISPLAY2"). -1 = não achou.</summary>
    public static int OutputIndexOf(string deviceName)
    {
        if (CreateDXGIFactory1(IID_IDXGIFactory1, out var factory) < 0) return -1;
        try
        {
            int global = 0;
            byte* desc = stackalloc byte[96];   // DXGI_OUTPUT_DESC: DeviceName[32] (WCHAR), RECT, BOOL, rotação, HMONITOR
            for (uint a = 0; ; a++)
            {
                IntPtr ad;
                if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Vt(factory)[12])(factory, a, &ad) < 0) return -1;   // EnumAdapters1
                try
                {
                    for (uint o = 0; ; o++)
                    {
                        IntPtr op;
                        if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Vt(ad)[7])(ad, o, &op) < 0) break;   // EnumOutputs
                        string name = "";
                        if (((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Vt(op)[7])(op, desc) >= 0) name = new string((char*)desc).TrimEnd('\0');   // IDXGIOutput::GetDesc
                        Rel(ref op);
                        if (string.Equals(name, deviceName, StringComparison.OrdinalIgnoreCase)) return global;
                        global++;
                    }
                }
                finally { Rel(ref ad); }
            }
        }
        finally { Rel(ref factory); }
    }

    public static bool IsAccessLost(Exception ex) => ex is COMException c && c.HResult == DXGI_ERROR_ACCESS_LOST;
    public static bool IsAccessDenied(Exception ex) => ex is COMException c && (c.HResult == E_ACCESSDENIED || c.HResult == unchecked((int)0x887A0022) /* DXGI_ERROR_NOT_CURRENTLY_AVAILABLE */);

    void FreeSource()
    {
        for (int i = 0; i < Ring; i++) Rel(ref _outViews[i]);
        FreeLow();
        Rel(ref _inView); Rel(ref _inViewCompose); Rel(ref _compose); Rel(ref _vp); Rel(ref _vpEnum); Rel(ref _desk);
    }

    public void Dispose()
    {
        Rel(ref _dup);
        CloseWindowCapture();
        FreeSource();
        for (int i = 0; i < Ring; i++) { Rel(ref _nv12[i]); Rel(ref _lowRing[i]); }
        Rel(ref _staging); Rel(ref _curStaging);
        Rel(ref _output1); Rel(ref _videoContext); Rel(ref _videoDevice); Rel(ref _context); Rel(ref _device);
    }
}
