using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace Vyron;

/// <summary>
/// v6.32 — Janela "em camadas" (UpdateLayeredWindow): uma imagem com transparência por pixel, por cima de tudo.
/// Desenha direto numa seção DIB (sem cópias) e roda com DPI por monitor (coordenadas reais, em pixels).
/// </summary>
internal abstract class LayeredWin : NativeWindow, IDisposable
{
    protected Bitmap? Canvas;            // aponta para a memória da DIB (32 bits, alfa pré-multiplicado)
    IntPtr _memDc, _dib, _oldBmp;
    protected Rectangle Bounds;          // em pixels da tela
    readonly bool _clickThrough, _activatable;

    protected LayeredWin(bool clickThrough, bool activatable) { _clickThrough = clickThrough; _activatable = activatable; }

    protected void Create(Rectangle bounds)
    {
        Bounds = bounds;
        if (Handle == IntPtr.Zero)
        {
            var old = IntPtr.Zero;
            try { old = SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch { }   // PER_MONITOR_AWARE_V2
            try
            {
                var cp = new CreateParams
                {
                    Caption = "VYRON", X = bounds.X, Y = bounds.Y, Width = bounds.Width, Height = bounds.Height,
                    Style = unchecked((int)WS_POPUP),
                    ExStyle = WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_TOPMOST | (_clickThrough ? WS_EX_TRANSPARENT : 0) | (_activatable ? 0 : WS_EX_NOACTIVATE),
                };
                CreateHandle(cp);
            }
            finally { if (old != IntPtr.Zero) try { SetThreadDpiAwarenessContext(old); } catch { } }
        }
        EnsureSurface(bounds.Width, bounds.Height);
    }

    void EnsureSurface(int w, int h)
    {
        if (Canvas != null && Canvas.Width == w && Canvas.Height == h) return;
        FreeSurface();
        var bi = new BITMAPINFO { biSize = Marshal.SizeOf<BITMAPINFO>(), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
        var screen = GetDC(IntPtr.Zero);
        try
        {
            _dib = CreateDIBSection(screen, ref bi, 0, out var bits, IntPtr.Zero, 0);
            if (_dib == IntPtr.Zero) throw new InvalidOperationException("Sem memória para a camada da caneta.");
            _memDc = CreateCompatibleDC(screen);
            _oldBmp = SelectObject(_memDc, _dib);
            Canvas = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, bits);
        }
        finally { ReleaseDC(IntPtr.Zero, screen); }
    }

    void FreeSurface()
    {
        Canvas?.Dispose(); Canvas = null;
        if (_memDc != IntPtr.Zero) { SelectObject(_memDc, _oldBmp); DeleteDC(_memDc); _memDc = IntPtr.Zero; }
        if (_dib != IntPtr.Zero) { DeleteObject(_dib); _dib = IntPtr.Zero; }
    }

    /// <summary>Mostra na tela o que está em <see cref="Canvas"/>.</summary>
    protected void Present()
    {
        if (Handle == IntPtr.Zero || Canvas == null) return;
        var screen = GetDC(IntPtr.Zero);
        try
        {
            var dst = new POINT { X = Bounds.X, Y = Bounds.Y };
            var size = new SIZE { cx = Canvas.Width, cy = Canvas.Height };
            var src = new POINT();
            var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            UpdateLayeredWindow(Handle, screen, ref dst, ref size, _memDc, ref src, 0, ref blend, 2 /* ULW_ALPHA */);
        }
        finally { ReleaseDC(IntPtr.Zero, screen); }
    }

    protected void ShowWin(bool activate)
    {
        if (Handle == IntPtr.Zero) return;
        ShowWindow(Handle, activate ? 5 /* SW_SHOW */ : 4 /* SW_SHOWNOACTIVATE */);
        SetWindowPos(Handle, new IntPtr(-1) /* HWND_TOPMOST */, 0, 0, 0, 0, 0x0001u | 0x0002u | (activate ? 0u : 0x0010u) /* NOSIZE|NOMOVE|NOACTIVATE */);
        if (activate) SetForegroundWindow(Handle);
    }

    protected void HideWin() { if (Handle != IntPtr.Zero) ShowWindow(Handle, 0); }

    protected void SetClickThrough(bool on)
    {
        if (Handle == IntPtr.Zero) return;
        var ex = GetWindowLong(Handle, -20);
        ex = on ? ex | WS_EX_TRANSPARENT : ex & ~WS_EX_TRANSPARENT;
        SetWindowLong(Handle, -20, ex);
    }

    /// <summary>Retângulo (em pixels reais) do monitor onde está o mouse.</summary>
    protected static Rectangle MonitorUnderCursor()
    {
        var old = IntPtr.Zero;
        try { old = SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch { }
        try
        {
            GetCursorPos(out var p);
            var mon = MonitorFromPoint(p, 2 /* NEAREST */);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(mon, ref mi)) return Rectangle.FromLTRB(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Right, mi.rcMonitor.Bottom);
            return Screen.PrimaryScreen!.Bounds;
        }
        finally { if (old != IntPtr.Zero) try { SetThreadDpiAwarenessContext(old); } catch { } }
    }

    public virtual void Dispose()
    {
        if (Handle != IntPtr.Zero) DestroyHandle();
        FreeSurface();
    }

    // ── Win32 ──
    protected const int WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_TOPMOST = 0x8, WS_EX_NOACTIVATE = 0x8000000;
    const uint WS_POPUP = 0x80000000;
    [StructLayout(LayoutKind.Sequential)] protected struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
    [StructLayout(LayoutKind.Sequential)] struct BITMAPINFO { public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant; public int bmiColors; }
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int idx);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int idx, int v);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT p, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO mi);
}

/// <summary>
/// v6.32 — Caneta na tela (como o ZoomIt): desenha por cima de qualquer programa, no monitor onde está o mouse.
/// Quem grava/transmite a tela inteira pega o desenho junto. Ferramentas: caneta, marca-texto, seta, retângulo e
/// círculo; 6 cores; 3 espessuras; desfazer; limpar. Esc (ou o atalho de novo) sai — apagando ou mantendo o desenho
/// na tela (sem atrapalhar o mouse) conforme a escolha no Estúdio.
/// </summary>
internal sealed class ScreenInk : LayeredWin
{
    public enum Tool { Pen, Marker, Arrow, Rect, Ellipse }
    sealed class Stroke { public Tool Tool; public Color Color; public float Width; public readonly List<PointF> Pts = new(); }

    public static readonly (string Name, Color Color)[] Colors =
    {
        ("vermelho", Color.FromArgb(239, 68, 68)), ("amarelo", Color.FromArgb(250, 204, 21)), ("verde", Color.FromArgb(34, 197, 94)),
        ("azul", Color.FromArgb(59, 130, 246)), ("branco", Color.White), ("preto", Color.FromArgb(17, 17, 17)),
    };

    readonly List<Stroke> _strokes = new();
    Stroke? _cur;
    Bitmap? _done;                     // traços terminados (refeito só ao desfazer/limpar)
    readonly System.Windows.Forms.Timer _frame = new() { Interval = 15 };
    bool _dirty, _drawing, _visible;
    float _scale = 1f;
    public Tool CurrentTool { get; set; } = Tool.Pen;
    public Color CurrentColor { get; set; } = Colors[0].Color;
    public int SizeLevel { get; set; } = 1;   // 0 fina, 1 média, 2 grossa
    public bool KeepOnExit { get; set; }

    /// <summary>Entrou/saiu do modo desenho (o Estúdio mostra o estado).</summary>
    public event Action<bool>? DrawingChanged;

    public bool Drawing => _drawing;
    public bool HasInk => _strokes.Count > 0;

    public ScreenInk() : base(clickThrough: false, activatable: true)
    {
        _frame.Tick += (_, _) => { if (_dirty) { _dirty = false; Render(); } };
    }

    public void Toggle() { if (_drawing) Stop(); else Start(); }

    public void Start()
    {
        var mon = MonitorUnderCursor();
        bool moved = Canvas == null || mon != Bounds;
        if (moved && _strokes.Count > 0 && Canvas != null) { _strokes.Clear(); }   // outro monitor: começa limpo
        Create(mon);
        _scale = Math.Max(1f, mon.Height / 1080f);
        if (moved) RebuildDone();
        _drawing = true;
        SetClickThrough(false);
        Render();
        ShowWin(activate: true);
        _visible = true;
        _frame.Start();
        DrawingChanged?.Invoke(true);
    }

    public void Stop()
    {
        if (!_drawing) return;
        _drawing = false; _cur = null;
        try { Capture(false); } catch { }
        if (!KeepOnExit) { _strokes.Clear(); RebuildDone(); }
        if (_strokes.Count == 0) { HideWin(); _visible = false; _frame.Stop(); }
        else { SetClickThrough(true); Render(); }
        DrawingChanged?.Invoke(false);
    }

    public void Clear()
    {
        _strokes.Clear(); _cur = null; RebuildDone();
        if (_drawing) Render();
        else if (_visible) { HideWin(); _visible = false; _frame.Stop(); }
    }

    public void Undo() { if (_strokes.Count == 0) return; _strokes.RemoveAt(_strokes.Count - 1); RebuildDone(); Render(); if (!_drawing && _strokes.Count == 0) Clear(); }

    // ── desenho ──
    float WidthFor(Tool t) => (t == Tool.Marker ? new[] { 14f, 22f, 34f } : new[] { 3f, 5f, 9f })[Math.Clamp(SizeLevel, 0, 2)] * _scale;

    void RebuildDone()
    {
        if (Canvas == null) return;
        if (_done == null || _done.Width != Canvas.Width || _done.Height != Canvas.Height)
        {
            _done?.Dispose();
            _done = new Bitmap(Canvas.Width, Canvas.Height, PixelFormat.Format32bppPArgb);
        }
        using var g = Graphics.FromImage(_done);
        g.Clear(Color.Transparent);
        Quality(g);
        foreach (var s in _strokes) DrawStroke(g, s);
    }

    static void Quality(Graphics g) { g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; }

    static void DrawStroke(Graphics g, Stroke s)
    {
        if (s.Pts.Count == 0) return;
        var color = s.Tool == Tool.Marker ? Color.FromArgb(110, s.Color) : s.Color;
        using var pen = new Pen(color, s.Width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        var a = s.Pts[0]; var b = s.Pts[^1];
        switch (s.Tool)
        {
            case Tool.Pen:
            case Tool.Marker:
                if (s.Tool == Tool.Marker) { pen.StartCap = pen.EndCap = LineCap.Square; }
                if (s.Pts.Count == 1) { using var br = new SolidBrush(color); g.FillEllipse(br, a.X - s.Width / 2, a.Y - s.Width / 2, s.Width, s.Width); }
                else g.DrawLines(pen, s.Pts.ToArray());
                break;
            case Tool.Arrow:
                if (Dist(a, b) < 2) break;
                pen.CustomEndCap = new AdjustableArrowCap(3.2f, 3.6f, true);
                g.DrawLine(pen, a, b);
                break;
            case Tool.Rect:
                g.DrawRectangle(pen, Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
                break;
            case Tool.Ellipse:
                g.DrawEllipse(pen, Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
                break;
        }
    }

    static float Dist(PointF a, PointF b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    void Render()
    {
        if (Canvas == null) return;
        using (var g = Graphics.FromImage(Canvas))
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            // no modo desenho, um fundo quase invisível (alfa 1) faz a janela receber o mouse em toda a tela
            g.Clear(_drawing ? Color.FromArgb(1, 0, 0, 0) : Color.Transparent);
            g.CompositingMode = CompositingMode.SourceOver;
            if (_done != null) g.DrawImageUnscaled(_done, 0, 0);
            Quality(g);
            if (_cur != null) DrawStroke(g, _cur);
            if (_drawing) DrawToolbar(g);
        }
        Present();
    }

    // ── barra de ferramentas (no alto, no meio) ──
    readonly List<(RectangleF R, Action Do, Func<bool> On, Action<Graphics, RectangleF> Paint)> _buttons = new();

    RectangleF _bar;
    void LayoutToolbar()
    {
        _buttons.Clear();
        float s = _scale, bw = 40 * s, gap = 6 * s, sep = 14 * s;
        var tools = new (Tool T, Action<Graphics, RectangleF> P)[]
        {
            (Tool.Pen, (g, r) => Icon(g, r, (gg, c) => { using var p = Pn(c); gg.DrawBezier(p, r.X + r.Width * .2f, r.Bottom - r.Height * .3f, r.X + r.Width * .4f, r.Y + r.Height * .2f, r.X + r.Width * .6f, r.Bottom - r.Height * .2f, r.Right - r.Width * .2f, r.Y + r.Height * .3f); })),
            (Tool.Marker, (g, r) => Icon(g, r, (gg, c) => { using var p = new Pen(Color.FromArgb(150, c), r.Height * .28f); gg.DrawLine(p, r.X + r.Width * .2f, r.Y + r.Height / 2, r.Right - r.Width * .2f, r.Y + r.Height / 2); })),
            (Tool.Arrow, (g, r) => Icon(g, r, (gg, c) => { using var p = Pn(c); p.CustomEndCap = new AdjustableArrowCap(3, 3, true); gg.DrawLine(p, r.X + r.Width * .22f, r.Bottom - r.Height * .25f, r.Right - r.Width * .25f, r.Y + r.Height * .28f); })),
            (Tool.Rect, (g, r) => Icon(g, r, (gg, c) => { using var p = Pn(c); gg.DrawRectangle(p, r.X + r.Width * .24f, r.Y + r.Height * .3f, r.Width * .52f, r.Height * .4f); })),
            (Tool.Ellipse, (g, r) => Icon(g, r, (gg, c) => { using var p = Pn(c); gg.DrawEllipse(p, r.X + r.Width * .26f, r.Y + r.Height * .26f, r.Width * .48f, r.Height * .48f); })),
        };
        float total = tools.Length * (bw + gap) + sep + Colors.Length * (bw * .7f + gap) + sep + 3 * (bw + gap) + sep + 3 * (bw * 1.6f + gap);
        float x = (Canvas!.Width - total) / 2, y = 14 * s;
        _bar = new RectangleF(x - 10 * s, y - 8 * s, total + 14 * s, bw + 16 * s);
        foreach (var (t, p) in tools) { var tt = t; _buttons.Add((new RectangleF(x, y, bw, bw), () => CurrentTool = tt, () => CurrentTool == tt, p)); x += bw + gap; }
        x += sep;
        foreach (var (_, c) in Colors)
        {
            var cc = c; float d = bw * .7f;
            _buttons.Add((new RectangleF(x, y + (bw - d) / 2, d, d), () => CurrentColor = cc, () => CurrentColor.ToArgb() == cc.ToArgb(),
                (g, r) => { using var b = new SolidBrush(cc); g.FillEllipse(b, r.X + 3 * s, r.Y + 3 * s, r.Width - 6 * s, r.Height - 6 * s); }));
            x += d + gap;
        }
        x += sep;
        for (int i = 0; i < 3; i++)
        {
            int lv = i;
            _buttons.Add((new RectangleF(x, y, bw, bw), () => SizeLevel = lv, () => SizeLevel == lv,
                (g, r) => { using var b = new SolidBrush(Color.White); float d = (4 + lv * 4) * s; g.FillEllipse(b, r.X + (r.Width - d) / 2, r.Y + (r.Height - d) / 2, d, d); }));
            x += bw + gap;
        }
        x += sep;
        foreach (var (label, act) in new (string, Action)[] { ("Desfazer", Undo), ("Limpar", Clear), ("Sair", Stop) })
        {
            var l = label;
            _buttons.Add((new RectangleF(x, y, bw * 1.6f, bw), act, () => false, (g, r) => Text(g, r, l)));
            x += bw * 1.6f + gap;
        }
    }

    Pen Pn(Color c) => new(c, 2.4f * _scale) { StartCap = LineCap.Round, EndCap = LineCap.Round };
    void Icon(Graphics g, RectangleF r, Action<Graphics, Color> paint) => paint(g, CurrentColor.ToArgb() == Color.FromArgb(17, 17, 17).ToArgb() ? Color.White : CurrentColor);
    void Text(Graphics g, RectangleF r, string t)
    {
        using var f = new Font("Segoe UI Semibold", 13f * _scale, GraphicsUnit.Pixel);
        using var b = new SolidBrush(Color.White);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(t, f, b, r, sf);
    }

    void DrawToolbar(Graphics g)
    {
        if (Canvas == null) return;
        LayoutToolbar();
        using (var path = Round(_bar, 12 * _scale)) using (var b = new SolidBrush(Color.FromArgb(225, 20, 21, 26))) g.FillPath(b, path);
        foreach (var (r, _, on, paint) in _buttons)
        {
            if (on()) { using var path = Round(RectangleF.Inflate(r, 2 * _scale, 2 * _scale), 8 * _scale); using var b = new SolidBrush(Color.FromArgb(229, 34, 46)); g.FillPath(b, path); }
            paint(g, r);
        }
    }

    static GraphicsPath Round(RectangleF r, float k)
    {
        var p = new GraphicsPath(); float d = k * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }

    // ── mouse e teclado ──
    void Capture(bool on) { if (on) SetCapture(Handle); else ReleaseCapture(); }

    protected override void WndProc(ref Message m)
    {
        const int WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_RBUTTONUP = 0x205, WM_KEYDOWN = 0x100, WM_SETCURSOR = 0x20, WM_MOUSEACTIVATE = 0x21;
        switch (m.Msg)
        {
            case WM_MOUSEACTIVATE: m.Result = new IntPtr(1); return;   // MA_ACTIVATE
            case WM_SETCURSOR:
                if (_drawing) { SetCursor(LoadCursor(IntPtr.Zero, new IntPtr(32515) /* IDC_CROSS */)); m.Result = new IntPtr(1); return; }
                break;
            case WM_LBUTTONDOWN:
                if (!_drawing) break;
                {
                    var p = Pt(m.LParam);
                    foreach (var (r, act, _, _) in _buttons) if (r.Contains(p)) { act(); if (_drawing) Render(); return; }
                    _cur = new Stroke { Tool = CurrentTool, Color = CurrentColor, Width = WidthFor(CurrentTool) };
                    _cur.Pts.Add(p);
                    Capture(true); _dirty = true;
                }
                return;
            case WM_MOUSEMOVE:
                if (_cur != null)
                {
                    var p = Pt(m.LParam);
                    if (_cur.Tool is Tool.Pen or Tool.Marker) { if (Dist(_cur.Pts[^1], p) >= 1.5f) _cur.Pts.Add(p); }
                    else { if (_cur.Pts.Count == 1) _cur.Pts.Add(p); else _cur.Pts[^1] = p; }
                    _dirty = true;
                }
                return;
            case WM_LBUTTONUP:
                if (_cur != null)
                {
                    var s = _cur; _cur = null; Capture(false);
                    if (s.Tool is Tool.Pen or Tool.Marker || (s.Pts.Count > 1 && Dist(s.Pts[0], s.Pts[^1]) > 3))
                    {
                        _strokes.Add(s);
                        if (_done != null) { using var g = Graphics.FromImage(_done); Quality(g); DrawStroke(g, s); }
                    }
                    _dirty = true;
                }
                return;
            case WM_RBUTTONUP: if (_drawing) Undo(); return;
            case WM_KEYDOWN:
                if (_drawing) { OnKey((Keys)m.WParam.ToInt32()); return; }
                break;
        }
        base.WndProc(ref m);
    }

    void OnKey(Keys k)
    {
        bool ctrl = (Control.ModifierKeys & Keys.Control) != 0;
        switch (k)
        {
            case Keys.Escape: Stop(); return;
            case Keys.Z when ctrl: Undo(); return;
            case Keys.Delete: case Keys.E: Clear(); return;
            case Keys.P: CurrentTool = Tool.Pen; break;
            case Keys.H: CurrentTool = Tool.Marker; break;
            case Keys.A: CurrentTool = Tool.Arrow; break;
            case Keys.Q: CurrentTool = Tool.Rect; break;
            case Keys.C: CurrentTool = Tool.Ellipse; break;
            case Keys.R: CurrentColor = Colors[0].Color; break;
            case Keys.Y: CurrentColor = Colors[1].Color; break;
            case Keys.G: CurrentColor = Colors[2].Color; break;
            case Keys.B: CurrentColor = Colors[3].Color; break;
            case Keys.W: CurrentColor = Colors[4].Color; break;
            case Keys.K: CurrentColor = Colors[5].Color; break;
            case Keys.D1: SizeLevel = 0; break;
            case Keys.D2: SizeLevel = 1; break;
            case Keys.D3: SizeLevel = 2; break;
            default: return;
        }
        Render();
    }

    static PointF Pt(IntPtr lp) { int v = unchecked((int)lp.ToInt64()); return new PointF((short)(v & 0xFFFF), (short)((v >> 16) & 0xFFFF)); }

    public override void Dispose()
    {
        _frame.Stop(); _frame.Dispose();
        _done?.Dispose(); _done = null;
        base.Dispose();
    }

    [DllImport("user32.dll")] static extern IntPtr SetCapture(IntPtr h);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SetCursor(IntPtr c);
    [DllImport("user32.dll")] static extern IntPtr LoadCursor(IntPtr inst, IntPtr id);
}

/// <summary>v6.32 — Contagem antes de gravar / entrar ao vivo: um número grande no meio da tela (não pega o mouse).</summary>
internal sealed class CountdownOverlay : LayeredWin
{
    public CountdownOverlay() : base(clickThrough: true, activatable: false) { }

    public void ShowNumber(int n, string label)
    {
        var mon = MonitorUnderCursor();
        float s = Math.Max(1f, mon.Height / 1080f);
        int w = (int)(260 * s), h = (int)(260 * s);
        Create(new Rectangle(mon.X + (mon.Width - w) / 2, mon.Y + (mon.Height - h) / 2, w, h));
        using (var g = Graphics.FromImage(Canvas!))
        {
            g.CompositingMode = CompositingMode.SourceCopy; g.Clear(Color.Transparent); g.CompositingMode = CompositingMode.SourceOver;
            g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAlias;
            using (var b = new SolidBrush(Color.FromArgb(215, 15, 16, 20))) g.FillEllipse(b, 4, 4, w - 8, h - 8);
            using (var p = new Pen(Color.FromArgb(229, 34, 46), 8 * s)) g.DrawEllipse(p, 8 * s, 8 * s, w - 16 * s, h - 16 * s);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using (var f = new Font("Segoe UI", 110 * s, FontStyle.Bold, GraphicsUnit.Pixel)) using (var b = new SolidBrush(Color.White))
                g.DrawString(n.ToString(), f, b, new RectangleF(0, -14 * s, w, h), sf);
            using (var f = new Font("Segoe UI Semibold", 20 * s, GraphicsUnit.Pixel)) using (var b = new SolidBrush(Color.FromArgb(200, 255, 255, 255)))
                g.DrawString(label, f, b, new RectangleF(0, h * 0.68f, w, 30 * s), sf);
        }
        Present();
        ShowWin(activate: false);
    }

    public void HideNow() => HideWin();
}
