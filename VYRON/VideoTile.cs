using System.Drawing.Drawing2D;

namespace Vyron;

/// <summary>
/// v3.0 — Bloco de participante no estilo Discord: cantos arredondados, avatar grande quando a câmera está
/// desligada, anel verde enquanto a pessoa fala, crachá com nome/mic no canto inferior esquerdo e,
/// para telas compartilhadas, o cartão "AO VIVO" com o botão "Assistir transmissão".
/// O TRTC desenha o vídeo dentro de <see cref="Surface"/>.
/// </summary>
public sealed class VideoTile : Panel
{
    static readonly Color TileBack = Color.FromArgb(24, 25, 30);   // v3.9: VYRON
    const int Ring = 3, Radius = 8;

    readonly NameBadge _badge = new();
    readonly ModernButton _watch = new("Assistir transmissão", ButtonKind.Secondary) { AutoSize = true, Height = 38, Visible = false };
    string _name;
    bool _speaking, _muted, _deafened, _videoOn, _live, _watching;

    public Panel Surface { get; }
    public string UserId { get; }
    public bool IsLocal { get; }
    public bool IsScreenShare { get; }
    public int Seed { get; set; }
    public string? AvatarUrl { get; set; }
    /// <summary>Ordem de entrada na sala (usada para ordenar a grade).</summary>
    public long Order { get; set; }

    public event EventHandler? RequestFocusView;
    public event EventHandler? WatchRequested;
    public event Action<VideoTile, Point>? ContextRequested;
    /// <summary>v5.0.1: botão silenciar / barra de volume sobre a tela transmitida.</summary>
    public event Action<bool>? AudioMuteToggled;
    public event Action<int>? AudioVolumeChanged;

    TileAudioBar? _audio;
    System.Windows.Forms.Timer? _hoverTimer;
    // v5.4: sair da transmissão sem sair da sala, e quantos estão assistindo
    readonly ModernButton _leave = new("Sair da transmissão", ButtonKind.Secondary) { AutoSize = true, Height = 32, Visible = false };
    readonly ViewerBadge _viewersBadge = new() { Visible = false };
    readonly QualityBadge _quality = new() { Visible = false };   // v6.20: "Chegando: 1920×1080 • 30 fps • 6,1 Mbps"
    public event EventHandler? StopWatchRequested;
    // v5.8.1: parar a SUA transmissão sem sair da sala (botão no próprio bloco da sua tela)
    readonly ModernButton _stopShare = new("Parar transmissão", ButtonKind.Danger) { AutoSize = true, Height = 32, Visible = false };
    public event EventHandler? StopShareRequested;

    public VideoTile(string userId, bool local = false, bool screenShare = false) : this(userId, userId, 0, local, screenShare) { }

    public VideoTile(string userId, string displayName, int seed, bool local, bool screenShare)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        UserId = userId; IsLocal = local; IsScreenShare = screenShare; Seed = seed; _name = displayName;
        BackColor = Color.Black; Padding = new Padding(Ring); Margin = Padding.Empty;
        MinimumSize = new Size(120, 68); Size = new Size(360, 202);
        Surface = new Panel { Dock = DockStyle.Fill, BackColor = Color.Black, Visible = false, Cursor = Cursors.Hand };
        Controls.Add(Surface); Controls.Add(_badge); Controls.Add(_watch); Controls.Add(_leave); Controls.Add(_viewersBadge); Controls.Add(_stopShare); Controls.Add(_quality);
        _badge.BringToFront(); _watch.BringToFront(); _leave.BringToFront(); _viewersBadge.BringToFront(); _quality.BringToFront();
        _stopShare.Visible = local && screenShare; _stopShare.BringToFront();
        _stopShare.Click += (_, _) => StopShareRequested?.Invoke(this, EventArgs.Empty);
        _leave.Click += (_, _) => StopWatchRequested?.Invoke(this, EventArgs.Empty);
        _watch.Click += (_, _) => WatchRequested?.Invoke(this, EventArgs.Empty);
        UpdateBadge();

        foreach (var c in new Control[] { this, Surface, _badge })
        {
            c.DoubleClick += (_, _) => RequestFocusView?.Invoke(this, EventArgs.Empty);
            c.MouseUp += (s, e) => { if (e.Button == MouseButtons.Right) ContextRequested?.Invoke(this, ((Control)s!).PointToScreen(e.Location)); };
        }
        AvatarCache.Loaded += Invalidate;
        AvatarCache.Tick += OnAvatarTick;   // v4.1: avatar animado na sala
    }

    public string DisplayName { get => _name; set { _name = value; UpdateBadge(); Invalidate(); } }
    public bool Speaking { get => _speaking; set { if (_speaking == value) return; _speaking = value; Invalidate(); } }
    public bool Muted { get => _muted; set { if (_muted == value) return; _muted = value; UpdateBadge(); } }
    public bool Deafened { get => _deafened; set { if (_deafened == value) return; _deafened = value; UpdateBadge(); } }
    /// <summary>v6.39: a pessoa está com o PC no limite (o nome ganha "⚠ PC no limite").</summary>
    public bool Hot { get => _hot; set { if (_hot == value) return; _hot = value; UpdateBadge(); } }
    bool _hot;

    /// <summary>true quando há vídeo sendo desenhado no Surface.</summary>
    public bool VideoOn { get => _videoOn; set { _videoOn = value; Surface.Visible = value; _quality.Visible = value && _quality.HasText; UpdateWatch(); Invalidate(); } }

    /// <summary>Tela compartilhada disponível, mas você ainda não está assistindo.</summary>
    public bool Live { get => _live; set { _live = value; UpdateWatch(); Invalidate(); } }
    public bool Watching { get => _watching; set { _watching = value; if (!value && !IsLocal) SetQualityText("", ""); UpdateWatch(); Invalidate(); } }

    /// <summary>v6.20: o que está chegando (ou saindo, na sua tela) de verdade; vazio esconde.</summary>
    public void SetQualityText(string text, string tip)
    {
        _quality.Set(text, tip);
        bool show = text.Length > 0 && _videoOn;
        if (_quality.Visible != show) _quality.Visible = show;
        PositionChildren();
    }

    /// <summary>v5.0.1: mostra os controles de som quando o mouse passa sobre a tela (só telas de outras pessoas).</summary>
    public void EnableAudioControls(bool muted, int volume, int max)
    {
        if (IsLocal) return;
        if (_audio == null)
        {
            _audio = new TileAudioBar { Visible = false };
            _audio.MuteToggled += m => AudioMuteToggled?.Invoke(m);
            _audio.VolumeChanged += v => AudioVolumeChanged?.Invoke(v);
            Controls.Add(_audio); _audio.BringToFront();
            // o vídeo é desenhado numa janela nativa que "engole" o mouse: confere a posição do cursor
            _hoverTimer = new System.Windows.Forms.Timer { Interval = 150 };
            _hoverTimer.Tick += (_, _) => UpdateAudioHover();
            _hoverTimer.Start();
        }
        _audio.SetState(muted, volume, max);
        PositionChildren();
    }

    public void SetAudioState(bool muted, int volume, int max) => _audio?.SetState(muted, volume, max);

    DateTime _flashUntil = DateTime.MinValue;
    /// <summary>v5.2: mostra os controles de som por 6 s (ao começar a assistir: o som começa mudo).</summary>
    public void FlashAudioControls() { _flashUntil = DateTime.UtcNow.AddSeconds(6); UpdateAudioHover(); }

    void UpdateAudioHover()
    {
        if (_audio == null || IsDisposed || !IsHandleCreated) return;
        bool show = false;
        if (Visible && _videoOn && Form.ActiveForm != null)
        {
            var p = PointToClient(Cursor.Position);
            show = ClientRectangle.Contains(p) || (_audio.Visible && (Control.MouseButtons & MouseButtons.Left) != 0 && _audio.Bounds.Contains(p));
            show |= DateTime.UtcNow < _flashUntil;
        }
        if (_audio.Visible != show) { _audio.Visible = show; if (show) { PositionChildren(); _audio.BringToFront(); } }
        bool leave = show && _watching && IsScreenShare && !IsLocal;
        if (_leave.Visible != leave) { _leave.Visible = leave; if (leave) { PositionChildren(); _leave.BringToFront(); } }
    }

    /// <summary>v5.4: quem está assistindo esta tela (o número aparece no canto; os nomes, ao passar o mouse).</summary>
    public void SetViewers(IReadOnlyList<string> names)
    {
        _viewersBadge.SetNames(names);
        _viewersBadge.Visible = IsScreenShare && names.Count > 0;
        if (_viewersBadge.Visible) { PositionChildren(); _viewersBadge.BringToFront(); }
    }

    void UpdateWatch()
    {
        _watch.Visible = IsScreenShare && !IsLocal && _live && !_watching;
        PositionChildren();
    }

    void UpdateBadge()
    {
        var label = IsScreenShare ? $"{_name} • tela" : IsLocal ? _name : _name;
        if (_hot) label += " • ⚠ PC no limite";
        _badge.Set(label, _muted, _deafened, IsScreenShare);
        PositionChildren();
    }

    void PositionChildren()
    {
        _badge.Location = new Point(Ring + 8, Height - Ring - 8 - _badge.Height);
        if (_watch.Visible) _watch.Location = new Point((Width - _watch.Width) / 2, Height / 2 + 6);
        _leave.Location = new Point(Width - Ring - 8 - _leave.Width, Ring + 8);
        _stopShare.Location = new Point(Width - Ring - 8 - _stopShare.Width, Ring + 8);
        _viewersBadge.Location = new Point(Ring + 8, Ring + 8);
        _quality.Location = new Point(Ring + 8 + (_viewersBadge.Visible ? _viewersBadge.Width + 6 : 0), Ring + 8);
        _quality.MaxWidth = Math.Max(80, Width - Ring * 2 - 16 - (_viewersBadge.Visible ? _viewersBadge.Width + 6 : 0) - (_leave.Visible ? _leave.Width + 8 : 0) - (_stopShare.Visible ? _stopShare.Width + 8 : 0));
        if (_audio != null)
        {
            _audio.Width = Math.Clamp(Width / 3, 170, 260);
            _audio.Location = new Point(Width - Ring - 8 - _audio.Width, Height - Ring - 8 - _audio.Height);
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        using (var path = ModernTheme.RoundRect(new RectangleF(0, 0, Width, Height), Radius))
        {
            Region?.Dispose();
            Region = new Region(path);
        }
        PositionChildren();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Color.Black);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var full = new RectangleF(0, 0, Width - 1, Height - 1);
        ModernTheme.FillRound(g, IsScreenShare ? Color.FromArgb(14, 15, 18) : TileBack, full, Radius);

        if (!_videoOn)
        {
            if (IsScreenShare)
            {
                // cartão "AO VIVO"
                var title = IsLocal ? "Você está transmitindo a sua tela" : $"{_name} está transmitindo";
                var pill = new Rectangle(Width / 2 - 30, Height / 2 - 52, 60, 20);
                ModernTheme.FillRound(g, ModernTheme.Red, pill, 4);
                ModernTheme.DrawCenter(g, "AO VIVO", ModernTheme.Bold(8f), pill, Color.White);
                ModernTheme.DrawCenter(g, title, ModernTheme.Semibold(11f), new Rectangle(8, Height / 2 - 26, Width - 16, 26), ModernTheme.Text);
            }
            else
            {
                int d = Math.Clamp((int)(Math.Min(Width, Height) * .36f), 40, 120);
                Avatar.Draw(g, new Rectangle((Width - d) / 2, (Height - d) / 2, d, d), _name, Seed, AvatarUrl, animate: !Motion.Reduced);   // v7.91
                if (_speaking)
                {
                    using var halo = new Pen(ModernTheme.Accent, 3f);   // v3.9: cor do tema
                    g.DrawEllipse(halo, (Width - d) / 2 - 4, (Height - d) / 2 - 4, d + 8, d + 8);
                }
            }
        }

        if (_speaking)
        {
            using var path = ModernTheme.RoundRect(new RectangleF(1.5f, 1.5f, Width - 4, Height - 4), Radius - 1);
            using var pen = new Pen(ModernTheme.Accent, Ring);
            g.DrawPath(pen, path);
        }
    }

    void OnAvatarTick() { if (Visible && !Motion.Reduced && !_videoOn && !IsScreenShare && AvatarCache.IsAnimated(AvatarUrl)) Invalidate(); }
    protected override void Dispose(bool disposing) { if (disposing) { AvatarCache.Loaded -= Invalidate; AvatarCache.Tick -= OnAvatarTick; _hoverTimer?.Dispose(); } base.Dispose(disposing); }

    /// <summary>Crachá no canto do bloco: ícones de mic/fone desligados + nome.</summary>
    sealed class NameBadge : Control
    {
        string _text = "";
        bool _muted, _deafened, _screen;

        public NameBadge()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Height = 24; BackColor = ModernTheme.MenuBg;
        }

        public void Set(string text, bool muted, bool deafened, bool screen)
        {
            _text = text; _muted = muted; _deafened = deafened; _screen = screen;
            int icons = (_muted ? 18 : 0) + (_deafened ? 18 : 0) + (_screen ? 18 : 0);
            Width = Math.Min(280, TextRenderer.MeasureText(text, ModernTheme.Semibold(9.5f)).Width + 14 + icons);
            using var path = ModernTheme.RoundRect(new RectangleF(0, 0, Width, Height), 4);
            Region?.Dispose(); Region = new Region(path);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            int x = 6;
            if (_screen) { ModernTheme.DrawCenter(g, ModernTheme.Glyph.Screen, ModernTheme.Icon(9f), new Rectangle(x, 0, 16, Height), ModernTheme.TextNormal); x += 18; }
            if (_deafened) { ModernTheme.DrawCenter(g, ModernTheme.Glyph.Headphone, ModernTheme.Icon(9f), new Rectangle(x, 0, 16, Height), ModernTheme.Red); x += 18; }
            if (_muted) { ModernTheme.DrawCenter(g, ModernTheme.Glyph.MicOff, ModernTheme.Icon(9f), new Rectangle(x, 0, 16, Height), ModernTheme.Red); x += 18; }
            ModernTheme.DrawText(g, _text, ModernTheme.Semibold(9.5f), new Rectangle(x, 0, Width - x - 4, Height), Color.White);
        }
    }
}

/// <summary>Botão circular dos controles da chamada (câmera, tela, mic, convidar, desligar).</summary>
internal sealed class RoundButton : Control
{
    bool _hover, _active, _strike;
    string _glyph;
    readonly ToolTip _tip = ModernTheme.Tooltip();

    public string Glyph { get => _glyph; set { _glyph = value; Invalidate(); } }
    /// <summary>Estado ligado (fundo branco, ícone escuro), ex.: câmera ligada.</summary>
    public bool Active { get => _active; set { _active = value; Invalidate(); } }
    /// <summary>Desligado com traço vermelho, ex.: microfone mutado.</summary>
    public bool Strike { get => _strike; set { _strike = value; Invalidate(); } }
    public bool Danger { get; init; }

    public RoundButton(string glyph, string tooltip, int size = 56)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        _glyph = glyph; Size = new Size(size, size); Cursor = Cursors.Hand; BackColor = Color.Black;
        _tip.SetToolTip(this, tooltip);
    }

    public void SetTooltip(string text) => _tip.SetToolTip(this, text);

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(ModernTheme.BackOf(Parent));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Color bg, fg;
        if (Danger) { bg = _hover ? ModernTheme.RedButtonHover : ModernTheme.RedButton; fg = Color.White; }
        else if (_active) { bg = _hover ? Color.FromArgb(220, 221, 222) : Color.White; fg = Color.FromArgb(30, 31, 34); }
        else { bg = _hover ? ModernTheme.Selected : ModernTheme.Panel; fg = _strike ? ModernTheme.Red : ModernTheme.TextNormal; }
        if (!Enabled) { bg = ModernTheme.Blend(bg, Color.Black, .5f); fg = ModernTheme.Blend(fg, Color.Black, .5f); }
        using (var b = new SolidBrush(bg)) g.FillEllipse(b, 0, 0, Width - 1, Height - 1);
        ModernTheme.DrawCenter(g, _glyph, ModernTheme.Icon(Width * .3f), ClientRectangle, fg);
        if (_strike && !_active)
        {
            float m = Width * .3f;
            using var cut = new Pen(bg, 5f);
            using var pen = new Pen(ModernTheme.Red, 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(cut, m, m, Width - m, Height - m);
            g.DrawLine(pen, m, m, Width - m, Height - m);
        }
    }

    protected override void Dispose(bool disposing) { if (disposing) _tip.Dispose(); base.Dispose(disposing); }
}

/// <summary>
/// Palco preto da chamada: grade automática 16:9 (1, 2, 2×2, 3×3...), modo foco (um bloco grande +
/// faixa de miniaturas) e a barra de controles centralizada embaixo.
/// </summary>
internal sealed class VoiceStage : Panel
{
    const int Gap = 8, ControlsHeight = 88, StripHeight = 112;
    readonly List<VideoTile> _tiles = new();
    readonly FlowLayoutPanel _controls = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, BackColor = Color.Black, Padding = Padding.Empty };
    readonly Label _status = new() { AutoSize = true, ForeColor = ModernTheme.Muted, BackColor = Color.Black, Location = new Point(14, 10) };
    long _order;

    public VideoTile? FocusedTile { get; private set; }
    /// <summary>v5.7.2: modo "ocupar tudo" (duplo clique): o bloco em foco usa o palco inteiro e as miniaturas somem.</summary>
    public bool Theater { get; private set; }
    public IReadOnlyList<VideoTile> Tiles => _tiles;

    public VoiceStage()
    {
        Dock = DockStyle.Fill; BackColor = Color.Black; DoubleBuffered = true;
        _status.Font = ModernTheme.F(9.5f);
        Controls.Add(_controls); Controls.Add(_status);
        Resize += (_, _) => DoLayout();
        _controls.SizeChanged += (_, _) => DoLayout();
    }

    public void SetStatus(string text, Color? color = null) { _status.Text = text; _status.ForeColor = color ?? ModernTheme.Muted; }

    public void AddControl(Control c) { c.Margin = new Padding(8, 0, 8, 0); _controls.Controls.Add(c); }

    public void Add(VideoTile t)
    {
        if (_tiles.Contains(t)) return;
        t.Order = ++_order;
        // v5.8.1: o duplo clique (ocupar todo o espaço) vem do MainForm pelo GlobalMouse — o vídeo nativo engole os cliques
        _tiles.Add(t); Controls.Add(t);
        t.CreateControl(); t.Surface.CreateControl();
        DoLayout();
    }

    public void Remove(VideoTile t)
    {
        if (!_tiles.Remove(t)) return;
        if (FocusedTile == t) { FocusedTile = null; Theater = false; }
        Controls.Remove(t); t.Dispose();
        DoLayout();
    }

    public void Clear()
    {
        foreach (var t in _tiles.ToList()) { Controls.Remove(t); t.Dispose(); }
        _tiles.Clear(); FocusedTile = null; Theater = false; DoLayout();
    }

    public void ToggleFocus(VideoTile t) { FocusedTile = FocusedTile == t && !Theater ? null : t; Theater = false; DoLayout(); }
    public void Focus(VideoTile t) { FocusedTile = t; Theater = false; DoLayout(); }
    /// <summary>Liga/desliga o modo "ocupar tudo" para o bloco (duplo clique de novo volta para a grade).</summary>
    public void ToggleTheater(VideoTile t)
    {
        if (FocusedTile == t && Theater) { FocusedTile = null; Theater = false; }
        else { FocusedTile = t; Theater = true; }
        DoLayout();
    }
    /// <summary>Liga o modo "ocupar tudo" (volta da miniatura flutuante).</summary>
    public void SetTheater(VideoTile t) { if (!_tiles.Contains(t)) return; FocusedTile = t; Theater = true; DoLayout(); }
    /// <summary>Esc: sai do modo "ocupar tudo".</summary>
    public bool ExitTheater() { if (!Theater) return false; Theater = false; FocusedTile = null; DoLayout(); return true; }

    IEnumerable<VideoTile> Ordered() => _tiles.OrderByDescending(t => t.IsScreenShare).ThenByDescending(t => t.IsLocal).ThenBy(t => t.Order);

    void DoLayout()
    {
        _controls.Location = new Point((Width - _controls.Width) / 2, Height - ControlsHeight + (ControlsHeight - _controls.Height) / 2);
        var area = new Rectangle(Gap * 2, Gap * 2 + 20, Width - Gap * 4, Height - ControlsHeight - Gap * 2 - 20);
        if (area.Width < 50 || area.Height < 50 || _tiles.Count == 0) return;
        SuspendLayout();
        var ordered = Ordered().ToList();
        if (FocusedTile != null && Theater)
        {
            // ocupa todo o espaço do palco (acima da barra de controles); os outros participantes ficam escondidos
            var full = new Rectangle(Gap, Gap, Width - Gap * 2, Height - ControlsHeight - Gap);
            foreach (var t in ordered) t.Visible = t == FocusedTile;
            FocusedTile.Bounds = full;
            FocusedTile.BringToFront(); _controls.BringToFront();
            ResumeLayout();
            return;
        }
        foreach (var t in ordered) if (!t.Visible) t.Visible = true;
        if (FocusedTile != null && ordered.Count > 1)
        {
            var others = ordered.Where(t => t != FocusedTile).ToList();
            var main = new Rectangle(area.X, area.Y, area.Width, area.Height - StripHeight - Gap);
            FocusedTile.Bounds = Fit(main);
            int th = StripHeight, tw = th * 16 / 9;
            int total = others.Count * tw + (others.Count - 1) * Gap;
            if (total > area.Width) { tw = Math.Max(120, (area.Width - (others.Count - 1) * Gap) / others.Count); th = tw * 9 / 16; total = others.Count * tw + (others.Count - 1) * Gap; }
            int x = area.X + (area.Width - total) / 2, y = area.Bottom - th;
            foreach (var t in others) { t.Bounds = new Rectangle(x, y, tw, th); x += tw + Gap; }
        }
        else
        {
            if (FocusedTile != null && ordered.Count == 1) FocusedTile = null;
            int n = ordered.Count, bestCols = 1; double bestW = 0;
            for (int c = 1; c <= n; c++)
            {
                int r = (int)Math.Ceiling(n / (double)c);
                double w = Math.Min((area.Width - Gap * (c - 1)) / (double)c, (area.Height - Gap * (r - 1)) / (double)r * 16 / 9);
                if (w > bestW) { bestW = w; bestCols = c; }
            }
            int cols = bestCols, rows = (int)Math.Ceiling(n / (double)cols);
            int tw = (int)bestW, th = tw * 9 / 16;
            int gridH = rows * th + (rows - 1) * Gap;
            int y = area.Y + (area.Height - gridH) / 2;
            for (int r = 0; r < rows; r++)
            {
                var row = ordered.Skip(r * cols).Take(cols).ToList();
                int rowW = row.Count * tw + (row.Count - 1) * Gap;
                int x = area.X + (area.Width - rowW) / 2;
                foreach (var t in row) { t.Bounds = new Rectangle(x, y, tw, th); x += tw + Gap; }
                y += th + Gap;
            }
        }
        ResumeLayout();
    }

    static Rectangle Fit(Rectangle box)
    {
        int w = box.Width, h = w * 9 / 16;
        if (h > box.Height) { h = box.Height; w = h * 16 / 9; }
        return new Rectangle(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
    }
}

/// <summary>v5.4: "olho + número" de quem está assistindo uma tela; os nomes aparecem ao passar o mouse.</summary>
internal sealed class ViewerBadge : Control
{
    readonly ToolTip _tip = new();
    int _count;

    public ViewerBadge()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Size = new Size(54, 24); BackColor = ModernTheme.MenuBg; Cursor = Cursors.Default;
    }

    public void SetNames(IReadOnlyList<string> names)
    {
        _count = names.Count;
        Width = 36 + TextRenderer.MeasureText(_count.ToString(), ModernTheme.Semibold(9.5f)).Width;
        using (var path = ModernTheme.RoundRect(new RectangleF(0, 0, Width, Height), 6)) { Region?.Dispose(); Region = new Region(path); }
        var list = names.Take(15).ToList();
        var text = (_count == 1 ? "1 pessoa assistindo" : $"{_count} pessoas assistindo") + "\n" + string.Join("\n", list) + (names.Count > list.Count ? $"\n+{names.Count - list.Count}" : "");
        _tip.SetToolTip(this, text);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        ModernTheme.DrawCenter(g, ModernTheme.Glyph.Eye, ModernTheme.Icon(10f), new Rectangle(6, 0, 18, Height), ModernTheme.Red);
        ModernTheme.DrawText(g, _count.ToString(), ModernTheme.Semibold(9.5f), new Rectangle(26, 0, Width - 28, Height), Color.White);
    }

    protected override void Dispose(bool disposing) { if (disposing) _tip.Dispose(); base.Dispose(disposing); }
}

/// <summary>v6.20 — selo com o que está chegando/saindo de verdade (resolução, quadros, Mbps) e o motivo quando piora.</summary>
internal sealed class QualityBadge : Control
{
    readonly ToolTip _tip = new() { AutoPopDelay = 20000 };
    string _text = "";
    int _maxWidth = 400;

    public QualityBadge()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Size = new Size(120, 24); BackColor = ModernTheme.MenuBg; Cursor = Cursors.Default;
    }

    public bool HasText => _text.Length > 0;
    public int MaxWidth { get => _maxWidth; set { if (_maxWidth == value) return; _maxWidth = value; Fit(); } }

    public void Set(string text, string tip)
    {
        if (text == _text && _tip.GetToolTip(this) == tip) return;
        _text = text; _tip.SetToolTip(this, tip);
        Fit(); Invalidate();
    }

    void Fit()
    {
        int w = Math.Min(_maxWidth, TextRenderer.MeasureText(_text, ModernTheme.F(9f)).Width + 16);
        if (w != Width) Width = Math.Max(40, w);
        using var path = ModernTheme.RoundRect(new RectangleF(0, 0, Width, Height), 6);
        Region?.Dispose(); Region = new Region(path);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        bool bad = _text.Contains(" • a ");
        TextRenderer.DrawText(g, _text, ModernTheme.F(9f), new Rectangle(8, 0, Width - 12, Height), bad ? Color.FromArgb(250, 168, 26) : Color.White,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }

    protected override void Dispose(bool disposing) { if (disposing) _tip.Dispose(); base.Dispose(disposing); }
}
