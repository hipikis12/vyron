using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Vyron;

/// <summary>
/// v5.1 — Barra de título própria da janela principal (como a do Discord): logo VYRON à esquerda e, à direita,
/// o ícone verde de atualização (quando há uma pronta), minimizar, maximizar/restaurar e fechar.
/// Arrastar, encaixar nas bordas (Aero Snap), duplo clique para maximizar e o menu do botão direito continuam
/// sendo do Windows: a barra só "deixa passar" o mouse para a janela fora dos botões.
/// </summary>
internal sealed class TitleBar : Control
{
    public const int BarHeight = 32;
    enum Btn { None, Update, Min, Max, Close }

    Btn _hover, _down;
    readonly ToolTip _tip = new();
    Btn _tipFor;

    public event Action? UpdateClicked;

    public TitleBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Dock = DockStyle.Top; Height = BarHeight; BackColor = ModernTheme.Rail;
        AppUpdater.ReadyChanged += OnUpdateReady;
    }

    void OnUpdateReady() { if (!IsDisposed) Invalidate(); }

    bool ShowUpdate => AppUpdater.ReadyVersion != null;

    Rectangle RectOf(Btn b)
    {
        const int w = 46;
        return b switch
        {
            Btn.Close => new Rectangle(Width - w, 0, w, Height),
            Btn.Max => new Rectangle(Width - 2 * w, 0, w, Height),
            Btn.Min => new Rectangle(Width - 3 * w, 0, w, Height),
            Btn.Update => ShowUpdate ? new Rectangle(Width - 3 * w - 40, 0, 40, Height) : Rectangle.Empty,
            _ => Rectangle.Empty
        };
    }

    Btn HitButton(Point p)
    {
        foreach (var b in new[] { Btn.Close, Btn.Max, Btn.Min, Btn.Update })
            if (RectOf(b).Contains(p)) return b;
        return Btn.None;
    }

    Form? Host => FindForm();
    bool Maximized => Host?.WindowState == FormWindowState.Maximized;

    // fora dos botões a barra é "transparente" para o mouse: a janela trata como título (arrastar, encaixar, duplo clique)
    protected override void WndProc(ref Message m)
    {
        const int WM_NCHITTEST = 0x0084, HTTRANSPARENT = -1;
        if (m.Msg == WM_NCHITTEST)
        {
            long lp = m.LParam.ToInt64();
            var p = PointToClient(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)));
            bool resizeEdge = !Maximized && p.Y < 5;
            if (resizeEdge || HitButton(p) == Btn.None) { m.Result = (IntPtr)HTTRANSPARENT; return; }
        }
        base.WndProc(ref m);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var b = HitButton(e.Location);
        if (b != _hover) { _hover = b; Invalidate(); UpdateTip(); }
        base.OnMouseMove(e);
    }

    void UpdateTip()
    {
        if (_hover == _tipFor) return;
        _tipFor = _hover;
        var text = _hover switch
        {
            Btn.Update => $"Atualização {AppUpdater.ReadyVersion} pronta — clique para reiniciar e instalar",
            Btn.Min => "Minimizar", Btn.Max => Maximized ? "Restaurar" : "Maximizar", Btn.Close => "Fechar", _ => null
        };
        _tip.SetToolTip(this, text);
    }

    protected override void OnMouseLeave(EventArgs e) { _hover = Btn.None; _down = Btn.None; UpdateTip(); Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _down = HitButton(e.Location); Invalidate(); } base.OnMouseDown(e); }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        var b = HitButton(e.Location);
        var down = _down; _down = Btn.None; Invalidate();
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || b != down || Host is not Form f) return;
        switch (b)
        {
            case Btn.Close: f.Close(); break;
            case Btn.Min: f.WindowState = FormWindowState.Minimized; break;
            case Btn.Max: f.WindowState = Maximized ? FormWindowState.Normal : FormWindowState.Maximized; break;
            case Btn.Update: UpdateClicked?.Invoke(); break;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(ModernTheme.Rail);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        bool active = Host != null && Form.ActiveForm == Host;

        VyronLogo.DrawMark(g, new RectangleF(12, 7, 20, 18), glow: false);
        ModernTheme.DrawText(g, VyronLogo.Name, ModernTheme.Bold(9f), new Rectangle(38, 0, 120, Height), active ? ModernTheme.Interactive : ModernTheme.Muted);

        if (ShowUpdate)
        {
            var r = RectOf(Btn.Update);
            if (_hover == Btn.Update) ModernTheme.FillRound(g, ModernTheme.Hover, new RectangleF(r.X + 4, r.Y + 4, r.Width - 8, r.Height - 8), 4);
            ModernTheme.DrawCenter(g, ModernTheme.Glyph.Download, ModernTheme.Icon(12f), r, ModernTheme.Green);
            using var dot = new SolidBrush(ModernTheme.Green);   // bolinha de "novo"
            g.FillEllipse(dot, r.Right - 13, r.Y + 7, 6, 6);
        }

        foreach (var b in new[] { Btn.Min, Btn.Max, Btn.Close })
        {
            var r = RectOf(b);
            bool hov = _hover == b, pressed = hov && _down == b;
            if (hov)
            {
                var back = b == Btn.Close ? (pressed ? Color.FromArgb(241, 112, 122) : Color.FromArgb(232, 17, 35)) : (pressed ? ModernTheme.Selected : ModernTheme.Hover);
                using var br = new SolidBrush(back); g.FillRectangle(br, r);
            }
            var glyph = b switch { Btn.Min => "", Btn.Max => Maximized ? "" : "", _ => "" };
            var color = hov && b == Btn.Close ? Color.White : hov ? ModernTheme.Text : active ? ModernTheme.Interactive : ModernTheme.Muted;
            ModernTheme.DrawCenter(g, glyph, ModernTheme.Icon(8f), r, color);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { AppUpdater.ReadyChanged -= OnUpdateReady; _tip.Dispose(); }
        base.Dispose(disposing);
    }
}

/// <summary>
/// v5.1 — Tira a barra de título do Windows mantendo a borda de redimensionar, a sombra, as animações e o Aero Snap
/// (a área do título passa a ser do app, onde fica a <see cref="TitleBar"/>).
/// </summary>
internal static class CustomFrame
{
    const int WM_NCCALCSIZE = 0x0083, WM_NCHITTEST = 0x0084;
    const int HTCLIENT = 1, HTCAPTION = 2, HTTOP = 12, HTTOPLEFT = 13, HTTOPRIGHT = 14;

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MARGINS { public int Left, Right, Top, Bottom; }
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hWnd);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr hWnd, ref MARGINS m);

    /// <summary>Chamar no HandleCreated: o Windows recalcula a moldura sem o título.</summary>
    public static void Init(Form f)
    {
        try
        {
            var m = new MARGINS { Top = 1 };   // mantém a sombra/borda fina do Windows
            DwmExtendFrameIntoClientArea(f.Handle, ref m);
        }
        catch { }
        SetWindowPos(f.Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0020 /* NOSIZE|NOMOVE|NOZORDER|FRAMECHANGED */);
    }

    /// <summary>Para usar no WndProc da janela: chama o padrão do Windows e ajusta o título/maximizado.</summary>
    public static void WndProc(Form f, ref Message m, WndProcHandler baseProc, int titleHeight)
    {
        if (m.Msg == WM_NCCALCSIZE && m.WParam != IntPtr.Zero)
        {
            var before = Marshal.PtrToStructure<RECT>(m.LParam);
            baseProc(ref m);                                // o Windows calcula bordas laterais/inferior normalmente
            var after = Marshal.PtrToStructure<RECT>(m.LParam);
            // maximizada, a janela passa da tela pela espessura da borda: desconta para o conteúdo não sumir em cima
            after.Top = before.Top + (IsZoomed(m.HWnd) ? GetSystemMetrics(33 /* SM_CYFRAME */) + GetSystemMetrics(92 /* SM_CXPADDEDBORDER */) : 0);
            Marshal.StructureToPtr(after, m.LParam, false);
            m.Result = IntPtr.Zero;
            return;
        }
        baseProc(ref m);
        if (m.Msg != WM_NCHITTEST || (int)m.Result != HTCLIENT) return;
        long lp = m.LParam.ToInt64();
        var p = f.PointToClient(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)));
        if (p.Y < 0 || p.Y >= titleHeight) return;
        if (!IsZoomed(m.HWnd) && p.Y < 5) m.Result = (IntPtr)(p.X < 10 ? HTTOPLEFT : p.X > f.ClientSize.Width - 10 ? HTTOPRIGHT : HTTOP);
        else m.Result = (IntPtr)HTCAPTION;
    }

    public delegate void WndProcHandler(ref Message m);
}
