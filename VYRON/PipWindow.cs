namespace Vyron;

/// <summary>
/// v5.8.1 — Miniatura flutuante da transmissão que você está assistindo quando vai para um canal de texto.
/// Fica no canto da janela do VYRON (por cima dela, não de outros programas), pode ser arrastada pela barra de cima,
/// e o duplo clique volta para a sala com a tela grande. O X fecha a miniatura (você continua assistindo na sala).
/// </summary>
internal sealed class PipWindow : Form
{
    public Panel Surface { get; } = new() { Dock = DockStyle.Fill, BackColor = Color.Black };
    readonly Panel _bar = new() { Dock = DockStyle.Top, Height = 28, BackColor = ModernTheme.MenuBg };
    readonly Label _title = new() { AutoSize = false, Dock = DockStyle.Fill, ForeColor = ModernTheme.TextNormal, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 0, 0, 0), AutoEllipsis = true };
    readonly IconButton _back = new(ModernTheme.Glyph.Screen, "Voltar para a sala (ou duplo clique)", 24) { GlyphSize = 9f, Dock = DockStyle.Right };
    readonly IconButton _close = new(ModernTheme.Glyph.Close, "Fechar a miniatura", 24) { GlyphSize = 8f, Dock = DockStyle.Right };
    readonly Form _owner;
    static Point? _savedOffset;   // posição escolhida (relativa ao canto da janela), lembrada durante o uso do app

    public event Action? ReturnRequested;
    public event Action? CloseRequested;

    public PipWindow(Form owner, string title)
    {
        _owner = owner;
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
        BackColor = Color.Black; Size = new Size(384, 216 + 28); MinimumSize = new Size(240, 160);
        _title.Text = "🔴 " + title; _title.Font = ModernTheme.Semibold(9f); _title.BackColor = ModernTheme.MenuBg;
        _back.Back = ModernTheme.MenuBg; _back.HoverBack = ModernTheme.Selected; _close.Back = ModernTheme.MenuBg; _close.HoverBack = ModernTheme.Selected;
        _bar.Controls.Add(_title); _bar.Controls.Add(_back); _bar.Controls.Add(_close);
        Controls.Add(Surface); Controls.Add(_bar);
        _back.Click += (_, _) => ReturnRequested?.Invoke();
        _close.Click += (_, _) => CloseRequested?.Invoke();
        foreach (var c in new Control[] { _bar, _title }) { DarkWindow.MakeDraggable(c, this); c.DoubleClick += (_, _) => ReturnRequested?.Invoke(); }
        Surface.DoubleClick += (_, _) => ReturnRequested?.Invoke();   // sem vídeo ainda; com vídeo quem avisa é o GlobalMouse
        Move += (_, _) => { if (Visible && _owner.Visible) _savedOffset = new Point(_owner.Right - Right, _owner.Bottom - Bottom); };
        _owner.Move += OwnerMoved; _owner.Resize += OwnerMoved; _owner.VisibleChanged += OwnerMoved;
        GlobalMouse.Subscribe(OnDoubleClick);
        DarkWindow.RoundCorners(this);
    }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x80; /* WS_EX_TOOLWINDOW: fora do Alt+Tab */ cp.ClassStyle |= 0x20000; return cp; }
    }

    protected override bool ShowWithoutActivation => true;   // aparecer não tira o foco do campo de mensagem

    public void ShowAtCorner()
    {
        Owner = _owner;
        PlaceInCorner();
        Show();
    }

    void PlaceInCorner()
    {
        var off = _savedOffset ?? new Point(24, 96);
        var screen = Screen.FromControl(_owner).WorkingArea;
        int x = Math.Clamp(_owner.Right - off.X - Width, screen.Left, screen.Right - Width);
        int y = Math.Clamp(_owner.Bottom - off.Y - Height, screen.Top, screen.Bottom - Height);
        Location = new Point(x, y);
    }

    void OwnerMoved(object? s, EventArgs e)
    {
        if (IsDisposed) return;
        if (_owner.WindowState == FormWindowState.Minimized || !_owner.Visible) { Hide(); return; }
        if (!Visible) Show();
        PlaceInCorner();
    }

    void OnDoubleClick(Point screen)
    {
        if (!IsDisposed && Visible && Bounds.Contains(screen) && GlobalMouse.IsOver(Handle, screen)) ReturnRequested?.Invoke();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { GlobalMouse.Unsubscribe(OnDoubleClick); _owner.Move -= OwnerMoved; _owner.Resize -= OwnerMoved; _owner.VisibleChanged -= OwnerMoved; }
        base.Dispose(disposing);
    }
}
