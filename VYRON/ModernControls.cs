using System.IO;
using System.Drawing.Drawing2D;
using System.Net.Http;

namespace Vyron;

internal enum ButtonKind { Primary, Secondary, Danger, Success, Link }

/// <summary>Botão no estilo Discord: preenchimento arredondado, hover, sem borda nem foco pontilhado.</summary>
internal sealed class ModernButton : System.Windows.Forms.Button
{
    ButtonKind _kind;
    bool _hover, _down;
    // v5.9.1: estado "executando" — bloqueia novos cliques e mostra um spinner animado
    bool _busy; float _spin; long _busySince; System.Windows.Forms.Timer? _spinTimer; Cursor? _cursorBefore;

    /// <summary>Enquanto true, o botão ignora cliques e (depois de ~150 ms) mostra um spinner com <see cref="BusyText"/>.</summary>
    public bool Busy
    {
        get => _busy;
        set
        {
            if (_busy == value) return;
            _busy = value;
            if (value)
            {
                _busySince = Environment.TickCount64; _spin = 0;
                _cursorBefore = Cursor; Cursor = Cursors.AppStarting;
                _spinTimer ??= NewSpinTimer();
                if (!Motion.Reduced) _spinTimer.Start();   // v7.92: reduzir animações — o círculo de carregando fica parado
            }
            else
            {
                _spinTimer?.Stop();
                Cursor = _cursorBefore ?? Cursors.Hand;
            }
            Invalidate();
        }
    }
    /// <summary>Texto mostrado enquanto ocupado (ex.: "Procurando..."). Vazio = mantém o texto normal.</summary>
    public string? BusyText { get; set; }
    bool SpinnerVisible => _busy && Environment.TickCount64 - _busySince >= 150;

    System.Windows.Forms.Timer NewSpinTimer()
    {
        var t = new System.Windows.Forms.Timer { Interval = 30 };
        t.Tick += (_, _) => { _spin = (_spin + 14) % 360; if (SpinnerVisible) Invalidate(); };
        return t;
    }

    protected override void OnClick(EventArgs e) { if (_busy) return; base.OnClick(e); }
    protected override void Dispose(bool disposing) { if (disposing) { _spinTimer?.Stop(); _spinTimer?.Dispose(); _spinTimer = null; } base.Dispose(disposing); }

    public ButtonKind Kind { get => _kind; set { _kind = value; Invalidate(); } }
    public int Radius { get; set; } = 4;

    public ModernButton() : this("", ButtonKind.Secondary) { }

    public ModernButton(string text, ButtonKind kind = ButtonKind.Secondary)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Text = text; _kind = kind; FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand; Height = 38; Font = ModernTheme.Semibold(10f); ForeColor = Color.White;
        Padding = new Padding(16, 0, 16, 0); MinimumSize = new Size(60, 32);
    }

    protected override bool ShowFocusCues => false;
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }

    (Color bg, Color fg) Colors()
    {
        bool h = (_hover || _down) && !_busy;
        return _kind switch
        {
            ButtonKind.Primary => (h ? ModernTheme.AccentHover : ModernTheme.Accent, ModernTheme.AccentText),
            ButtonKind.Danger => (h ? ModernTheme.RedButtonHover : ModernTheme.RedButton, Color.White),
            ButtonKind.Success => (h ? ModernTheme.GreenButtonHover : ModernTheme.GreenButton, Color.White),
            ButtonKind.Link => (Color.Transparent, ModernTheme.Text),
            _ => (h ? ModernTheme.SecondaryHover : ModernTheme.Secondary, ModernTheme.OnSecondary)   // v6.1: legível nos visuais claros
        };
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var s = TextRenderer.MeasureText(Text, Font);
        return new Size(s.Width + Padding.Horizontal, Math.Max(Height, 32));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(ModernTheme.BackOf(Parent));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var (bg, fg) = Colors();
        if (!Enabled) { bg = bg.A == 0 ? bg : ModernTheme.Blend(bg, ModernTheme.BackOf(Parent), .5f); fg = ModernTheme.Blend(fg, ModernTheme.BackOf(Parent), .5f); }
        if (bg.A > 0) ModernTheme.FillRound(g, bg, new RectangleF(0, 0, Width - 1, Height - 1), Radius);
        if (SpinnerVisible)
        {
            // spinner + texto centralizados juntos
            fg = ModernTheme.Blend(fg, bg.A > 0 ? bg : ModernTheme.BackOf(Parent), .15f);
            var label = string.IsNullOrEmpty(BusyText) ? Text : BusyText!;
            const TextFormatFlags tf = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            int sp = Math.Min(14, Height - 12), gap = label.Length > 0 ? 8 : 0;
            int tw = label.Length > 0 ? TextRenderer.MeasureText(g, label, Font, Size.Empty, tf).Width : 0;
            int x0 = Math.Max(8, (Width - (sp + gap + tw)) / 2);
            var sr = new RectangleF(x0, (Height - sp) / 2f, sp, sp);
            using (var track = new Pen(Color.FromArgb(55, fg), 2f)) g.DrawEllipse(track, sr);
            using (var arc = new Pen(fg, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(arc, sr, _spin, 100);
            if (tw > 0) TextRenderer.DrawText(g, label, Font, new Rectangle(x0 + sp + gap, 0, Math.Max(0, Width - (x0 + sp + gap) - 6), Height), fg, tf);
            return;
        }
        var font = _kind == ButtonKind.Link && _hover ? ModernTheme.F(Font.Size, FontStyle.Underline) : Font;
        TextRenderer.DrawText(g, Text, font, ClientRectangle, fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

/// <summary>Botão de ícone (glifo de fonte) com hover arredondado, estado ativo e risco vermelho para "mutado".</summary>
internal sealed class IconButton : Control
{
    bool _hover;
    string _glyph;
    bool _strike, _active;
    readonly ToolTip? _tip;

    public string Glyph { get => _glyph; set { _glyph = value; Invalidate(); } }
    public float GlyphSize { get; set; } = 13f;
    /// <summary>Desenha o glifo em vermelho com um traço diagonal (mic/fone desligado).</summary>
    public bool Strike { get => _strike; set { _strike = value; Invalidate(); } }
    /// <summary>Fundo selecionado permanente (ex.: lista de membros visível).</summary>
    public bool Active { get => _active; set { _active = value; Invalidate(); } }
    public Color? HoverColor { get; set; }
    public Color? HoverBack { get; set; }
    public Color? GlyphColor { get; set; }
    /// <summary>Cor de fundo fixa (quando o controle fica sobre uma área pintada, ex.: o campo do composer).</summary>
    public Color? Back { get; set; }
    /// <summary>v7.05: fundo sempre pintado (botão "Enviar" no destaque, "+" redondo) e o raio dos cantos.</summary>
    public Color? Fill { get; set; }
    public float Radius { get; set; } = 4;

    public IconButton(string glyph, string? tooltip = null, int size = 32)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        _glyph = glyph; Size = new Size(size, size); Cursor = Cursors.Hand; Margin = new Padding(0);
        if (tooltip != null) { _tip = ModernTheme.Tooltip(); _tip.SetToolTip(this, tooltip); }
    }

    public void SetTooltip(string text) => _tip?.SetToolTip(this, text);

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var back = Back ?? ModernTheme.BackOf(Parent);
        g.Clear(back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (Fill is Color fc) ModernTheme.FillRound(g, fc, new RectangleF(0, 0, Width - 1, Height - 1), Radius);
        if (_hover || _active) ModernTheme.FillRound(g, HoverBack ?? ModernTheme.Selected, new RectangleF(0, 0, Width - 1, Height - 1), Radius);
        var color = _strike ? ModernTheme.Red : _hover ? (HoverColor ?? ModernTheme.TextNormal) : (GlyphColor ?? ModernTheme.Interactive);
        if (!Enabled) color = ModernTheme.Blend(color, back, .55f);
        ModernTheme.DrawCenter(g, _glyph, ModernTheme.Icon(GlyphSize), ClientRectangle, color);
        if (_strike)
        {
            using var bgPen = new Pen(_hover || _active ? ModernTheme.Selected : back, 4f);
            using var pen = new Pen(ModernTheme.Red, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            float m = Width * .24f;
            g.DrawLine(bgPen, m, m, Width - m, Height - m);
            g.DrawLine(pen, m, m, Width - m, Height - m);
        }
    }
}

/// <summary>Campo de texto sem borda dentro de um fundo arredondado (#1E1F22), como os inputs do Discord.</summary>
internal sealed class InputBox : Panel
{
    bool _error;
    Color _fill;
    public TextBox Box { get; } = new() { BorderStyle = BorderStyle.None };
    Control? _trailing;

    public bool Error { get => _error; set { _error = value; Invalidate(); } }
    public Color Fill { get => _fill; set { _fill = value; BackColor = value; Box.BackColor = value; Invalidate(); } }
    /// <summary>v7.05: raio dos cantos (o Mergulho Cósmico usa cantos mais redondos).</summary>
    public float Radius { get; set; } = 4;
    /// <summary>v7.05: contorno fino (null = sem contorno).</summary>
    public Color? Border { get; set; }

    public InputBox(string placeholder = "", bool password = false, bool multiline = false)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        _fill = ModernTheme.InputDark;
        BackColor = _fill; // filhos (ex.: botão de olho) usam a cor do campo como fundo
        Height = multiline ? 96 : 40; Margin = new Padding(0, 0, 0, 4); Cursor = Cursors.IBeam;
        Box.BackColor = _fill; Box.ForeColor = ModernTheme.TextNormal; Box.Font = ModernTheme.F(11f);
        Box.PlaceholderText = placeholder; Box.UseSystemPasswordChar = password; Box.Multiline = multiline;
        if (multiline) { Box.ScrollBars = ScrollBars.Vertical; DarkWindow.DarkScroll(Box); }
        Controls.Add(Box);
        Click += (_, _) => Box.Focus();
        Box.TextChanged += (_, _) => { if (_error) Error = false; };
    }

    public override string Text { get => Box.Text; set => Box.Text = value ?? ""; }

    /// <summary>Adiciona um controle à direita dentro do campo (ex.: botão de mostrar senha).</summary>
    public void SetTrailing(Control c) { _trailing = c; Controls.Add(c); PerformLayout(); }

    /// <summary>Espaço à esquerda do texto (para um prefixo como "#").</summary>
    public int LeftInset { get; set; } = 10;

    protected override void OnLayout(LayoutEventArgs e)
    {
        int right = 10;
        if (_trailing != null)
        {
            _trailing.Location = new Point(Width - _trailing.Width - 6, (Height - _trailing.Height) / 2);
            right = _trailing.Width + 10;
        }
        if (Box.Multiline) Box.SetBounds(LeftInset, 9, Width - LeftInset - right, Height - 16);
        else Box.SetBounds(LeftInset, (Height - Box.Height) / 2, Width - LeftInset - right, Box.Height);
        base.OnLayout(e);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(ModernTheme.BackOf(Parent));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        ModernTheme.FillRound(g, _fill, new RectangleF(0, 0, Width - 1, Height - 1), Radius);
        if (Border is Color bc && !_error)
        {
            using var bp = ModernTheme.RoundRect(new RectangleF(.5f, .5f, Width - 2, Height - 2), Radius);
            using var bpen = new Pen(bc, 1f);
            g.DrawPath(bpen, bp);
        }
        if (_error)
        {
            using var path = ModernTheme.RoundRect(new RectangleF(.5f, .5f, Width - 2, Height - 2), Radius);
            using var pen = new Pen(ModernTheme.Red, 1.2f);
            g.DrawPath(pen, path);
        }
    }

    protected override void OnPaint(PaintEventArgs e) { }
}

/// <summary>Interruptor on/off verde, como nas configurações do Discord.</summary>
internal sealed class ToggleSwitch : Control
{
    bool _checked;
    public event EventHandler? CheckedChanged;
    public bool Checked { get => _checked; set { if (_checked == value) return; _checked = value; Invalidate(); CheckedChanged?.Invoke(this, EventArgs.Empty); } }

    public ToggleSwitch()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Size = new Size(40, 24); Cursor = Cursors.Hand;
    }

    protected override void OnClick(EventArgs e) { Checked = !Checked; base.OnClick(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(ModernTheme.BackOf(Parent));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        ModernTheme.FillRound(g, _checked ? ModernTheme.GreenButton : ModernTheme.Offline, new RectangleF(0, 0, Width - 1, Height - 1), (Height - 1) / 2f);
        float d = Height - 6, x = _checked ? Width - d - 4 : 3;
        using var b = new SolidBrush(Color.White);
        g.FillEllipse(b, x, 3, d - 1, d - 1);
    }
}

/// <summary>Base para listas desenhadas à mão (rail, canais, membros): double buffer, rolagem pela roda e barra fina.</summary>
internal abstract class ScrollCanvas : Control
{
    protected int ScrollY;
    protected int ContentHeight;
    bool _hover;

    protected ScrollCanvas()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnMouseWheel(MouseEventArgs e) { ScrollBy(-e.Delta / 120 * 44); base.OnMouseWheel(e); }
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnResize(EventArgs e) { ClampScroll(); base.OnResize(e); }

    protected void ScrollBy(int delta)
    {
        int max = Math.Max(0, ContentHeight - Height);
        int n = Math.Clamp(ScrollY + delta, 0, max);
        if (n == ScrollY) return;
        ScrollY = n; Invalidate();
    }

    protected void ClampScroll() => ScrollY = Math.Clamp(ScrollY, 0, Math.Max(0, ContentHeight - Height));

    protected void DrawScrollThumb(Graphics g, Color? color = null)
    {
        if (!_hover || ContentHeight <= Height || Height <= 0) return;
        float ratio = Height / (float)ContentHeight;
        float h = Math.Max(24, Height * ratio);
        float y = (Height - h) * (ScrollY / (float)Math.Max(1, ContentHeight - Height));
        ModernTheme.FillRound(g, color ?? ModernTheme.Rail, new RectangleF(Width - 6, y + 2, 4, h - 4), 2);
    }
}

/// <summary>Avatar circular: imagem (AvatarUrl) quando disponível, senão iniciais sobre a cor padrão; bolinha de status recortada.</summary>
internal static class Avatar
{
    /// <param name="animate">v4.1: GIF animado toca (cartão de perfil, mouse em cima); senão mostra o 1º quadro.</param>
    public static void Draw(Graphics g, Rectangle r, string? name, int seed, string? avatarUrl = null, string? status = null, Color? cutout = null, bool animate = false)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var img = AvatarCache.Get(avatarUrl);
        if (img != null)
        {
            using var path = new GraphicsPath();
            path.AddEllipse(r);
            var state = g.Save();
            g.SetClip(path);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            AvatarCache.DrawCover(g, img, r, animate);
            g.Restore(state);
        }
        else
        {
            using var b = new SolidBrush(ModernTheme.AvatarColor(seed));
            g.FillEllipse(b, r);
            var font = ModernTheme.Semibold(Math.Max(7f, r.Width * .30f));
            ModernTheme.DrawCenter(g, ModernTheme.Initials(name), font, r, Color.White);
        }
        if (status == null) return;
        int d = Math.Max(10, (int)(r.Width * .40f));
        var dot = new Rectangle(r.Right - d + 2, r.Bottom - d + 2, d, d);
        using (var cut = new SolidBrush(cutout ?? ModernTheme.Panel)) g.FillEllipse(cut, dot);
        var inner = Rectangle.Inflate(dot, -3, -3);
        DrawStatus(g, inner, status, cutout ?? ModernTheme.Panel);
    }

    /// <summary>Ícone de status no formato do Discord: círculo (online), lua (ausente), traço (não perturbe), anel (offline).</summary>
    public static void DrawStatus(Graphics g, Rectangle r, string? status, Color background)
    {
        var c = ModernTheme.StatusColor(status);
        using var b = new SolidBrush(c);
        using var bg = new SolidBrush(background);
        g.FillEllipse(b, r);
        switch ((status ?? "").ToLowerInvariant())
        {
            case "away":
                g.FillEllipse(bg, r.X - r.Width * .12f, r.Y - r.Height * .12f, r.Width * .62f, r.Height * .62f);
                break;
            case "busy":
                g.FillRectangle(bg, r.X + r.Width * .2f, r.Y + r.Height * .4f, r.Width * .6f, Math.Max(2f, r.Height * .22f));
                break;
            case "online":
                break;
            default:
                g.FillEllipse(bg, r.X + r.Width * .28f, r.Y + r.Height * .28f, r.Width * .44f, r.Height * .44f);
                break;
        }
    }
}

/// <summary>
/// Cache de imagens de avatar baixadas por URL; avisa quando uma imagem termina de carregar.
/// v4.1: GIFs animados ficam com todos os quadros (avatar e ícone de servidor animados, como no Discord);
/// o evento Tick avisa ~16x por segundo para quem está mostrando uma animação redesenhar.
/// </summary>
internal static class AvatarCache
{
    static readonly Dictionary<string, Image?> Images = new();
    static readonly HttpClient Http = NetFix.Client(TimeSpan.FromSeconds(15));
    // GIF animado: tempo de cada quadro (ms) e a duração total; o MemoryStream precisa ficar vivo junto com a imagem
    static readonly Dictionary<Image, (int[] Delays, int Total, MemoryStream Source)> Timing = new();
    static System.Windows.Forms.Timer? _timer;
    public static event Action? Loaded;
    /// <summary>v4.1: batida da animação (só roda se existir algum GIF animado carregado).</summary>
    public static event Action? Tick;

    public static Image? Get(string? url)
    {
        url = ClientSession.MediaUrl(url);   // v3.4: "/media/avatars/x.png" → endereço completo do servidor
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https")) return null;
        lock (Images)
        {
            if (Images.TryGetValue(url, out var img)) return img;
            Images[url] = null;
        }
        _ = Load(url);
        return null;
    }

    /// <summary>A imagem dessa URL (já carregada) é um GIF animado?</summary>
    public static bool IsAnimated(string? url)
    {
        url = ClientSession.MediaUrl(url);
        if (string.IsNullOrWhiteSpace(url)) return false;
        Image? img; lock (Images) Images.TryGetValue(url, out img);
        return IsAnimated(img);
    }

    public static bool IsAnimated(Image? img) { if (img == null) return false; lock (Timing) return Timing.ContainsKey(img); }

    static readonly Dictionary<string, int> Fails = new();

    static async Task Load(string url)
    {
        try
        {
            var bytes = await Http.GetByteArrayAsync(url);
            var img = Decode(bytes, out _);
            lock (Images) { Images[url] = img; Fails.Remove(url); }
            var form = Application.OpenForms.Count > 0 ? Application.OpenForms[0] : null;
            if (form != null && form.IsHandleCreated) form.BeginInvoke(() => { if (IsAnimated(img)) EnsureTimer(); Loaded?.Invoke(); });
        }
        catch (Exception ex)
        {
            // v7.92: antes a falha ficava guardada até reiniciar o app (ícone do servidor só com as iniciais para sempre,
            // mesmo que fosse só a rede lenta ao abrir). Agora fica no registro e tenta de novo: 30 s, 2 min, 10 min.
            int n; lock (Images) { Fails.TryGetValue(url, out n); Fails[url] = ++n; }
            if (n == 1) ErrorReporter.Crumb("imagem", $"não carregou {url}: {ex.GetType().Name}: {ex.Message}");
            if (n <= 3)
            {
                await Task.Delay(TimeSpan.FromSeconds(n == 1 ? 30 : n == 2 ? 120 : 600));
                lock (Images) { if (Images.TryGetValue(url, out var cur) && cur == null) Images.Remove(url); }   // o próximo desenho pede de novo
                var form = Application.OpenForms.Count > 0 ? Application.OpenForms[0] : null;
                if (form != null && form.IsHandleCreated) form.BeginInvoke(() => Loaded?.Invoke());
            }
        }
    }

    /// <summary>
    /// Abre a imagem: GIF com vários quadros fica inteiro (animado); as outras viram um bitmap de até 128 px.
    /// Chame EnsureTimer() na thread da interface se animated = true.
    /// </summary>
    public static Image Decode(byte[] bytes, out bool animated)
    {
        var ms = new MemoryStream(bytes);
        Image src;
        try { src = Image.FromStream(ms); }
        catch (ArgumentException)
        {
            // v7.92: formato que o Windows Forms não abre (WebP, AVIF, HEIC…): o decodificador do Windows (WIC) abre e
            // vira PNG (só o primeiro quadro)
            ms.Dispose();
            var dec = System.Windows.Media.Imaging.BitmapDecoder.Create(new MemoryStream(bytes),
                System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(dec.Frames[0]));
            ms = new MemoryStream(); enc.Save(ms); ms.Position = 0;
            src = Image.FromStream(ms);
        }
        int frames = 1;
        try { frames = src.GetFrameCount(System.Drawing.Imaging.FrameDimension.Time); } catch { }
        if (frames > 1)
        {
            var delays = new int[frames];
            try
            {
                var raw = src.GetPropertyItem(0x5100)?.Value;   // PropertyTagFrameDelay (centésimos de segundo, 4 bytes por quadro)
                for (int i = 0; i < frames; i++)
                {
                    int cs = raw != null && raw.Length >= (i + 1) * 4 ? BitConverter.ToInt32(raw, i * 4) : 10;
                    delays[i] = (cs < 2 ? 10 : cs) * 10;   // como os navegadores: 0/1 viram 100 ms
                }
            }
            catch { for (int i = 0; i < frames; i++) delays[i] = 100; }
            lock (Timing) Timing[src] = (delays, delays.Sum(), ms);
            animated = true;
            return src;
        }
        animated = false;
        try
        {
            int side = Math.Min(128, Math.Max(src.Width, src.Height));
            return new Bitmap(src, new Size(side, side * src.Height / Math.Max(1, src.Width)));
        }
        finally { src.Dispose(); ms.Dispose(); }
    }

    /// <summary>Esquece uma imagem animada que não vai mais ser usada (prévia do avatar escolhido).</summary>
    public static void Forget(Image img) { lock (Timing) { if (Timing.Remove(img, out var t)) t.Source.Dispose(); } }

    /// <summary>v7.17: com o VYRON atrás de um jogo/minimizado, a batida da animação para (o quadro atual fica).</summary>
    public static bool Paused
    {
        get => _paused;
        set { if (_paused == value) return; _paused = value; if (_timer != null) _timer.Enabled = !value; }
    }
    static bool _paused;

    /// <summary>Liga a batida da animação (thread da interface).</summary>
    public static void EnsureTimer()
    {
        if (_timer != null) { if (!_paused) _timer.Enabled = true; return; }
        _timer = new System.Windows.Forms.Timer { Interval = FastMs };
        _timer.Tick += (_, _) =>
        {
            // v7.91: ninguém desenhou um GIF animado em ~1 s (saiu da tela, mouse saiu, janela fechada) → a batida
            // cai para 1×/s só para conferir; o próximo desenho animado (mouse em cima, cartão aberto) volta na hora.
            _drawn = false;
            Tick?.Invoke();
            if (_drawn) _idleTicks = 0;
            else if (++_idleTicks >= 16 && _timer.Interval != SlowMs) _timer.Interval = SlowMs;
        };
        if (!_paused) _timer.Start();
    }

    const int FastMs = 60, SlowMs = 1000;
    static bool _drawn;
    static int _idleTicks;

    /// <summary>v7.91: um GIF animado acabou de ser desenhado tocando — a batida fica (ou volta) rápida.</summary>
    static void Drawing()
    {
        _drawn = true; _idleTicks = 0;
        if (_timer != null && _timer.Interval != FastMs) _timer.Interval = FastMs;
    }

    /// <summary>Escolhe o quadro do GIF: animate = pelo relógio; senão o primeiro.</summary>
    public static void SelectFrame(Image img, bool animate)
    {
        (int[] Delays, int Total, MemoryStream Source) t;
        lock (Timing) { if (!Timing.TryGetValue(img, out t)) return; }
        int frame = 0;
        if (animate && t.Total > 0)
        {
            long now = System.Environment.TickCount64 % t.Total, acc = 0;
            for (int i = 0; i < t.Delays.Length; i++) { acc += t.Delays[i]; if (now < acc) { frame = i; break; } }
        }
        try { img.SelectActiveFrame(System.Drawing.Imaging.FrameDimension.Time, frame); } catch { }
    }

    /// <summary>Desenha preenchendo o quadrado (corta o centro de imagens não quadradas), no quadro certo.</summary>
    public static void DrawCover(Graphics g, Image img, Rectangle r, bool animate)
    {
        if (animate && IsAnimated(img)) Drawing();   // v7.91
        SelectFrame(img, animate);
        int side = Math.Min(img.Width, img.Height);
        var src = new Rectangle((img.Width - side) / 2, (img.Height - side) / 2, side, side);
        g.DrawImage(img, r, src, GraphicsUnit.Pixel);
    }
}

/// <summary>v5.9.1: ajuda para botões que executam algo demorado (rede, atualização):
/// bloqueia cliques repetidos e mostra o spinner enquanto a tarefa roda.</summary>
internal static class BusyUi
{
    static readonly HashSet<Control> Running = new();

    /// <summary>Liga o clique a uma tarefa assíncrona com o botão em estado "executando".</summary>
    public static void ClickBusy(this Control c, Func<Task> act, string? busyText = null) =>
        c.Click += async (_, _) => await c.RunBusy(act, busyText);

    /// <summary>Roda a tarefa com o controle ocupado (ModernButton: spinner; outros: desabilitado). Ignora se já estiver rodando.</summary>
    public static async Task RunBusy(this Control c, Func<Task> act, string? busyText = null)
    {
        if (!Running.Add(c)) return;
        var mb = c as ModernButton; bool wasEnabled = c.Enabled;
        if (mb != null) { mb.BusyText = busyText; mb.Busy = true; } else c.Enabled = false;
        try { await act(); }
        finally
        {
            Running.Remove(c);
            if (!c.IsDisposed) { if (mb != null) mb.Busy = false; else c.Enabled = wasEnabled; }
        }
    }

    public static async Task<T> RunBusy<T>(this Control c, Func<Task<T>> act, string? busyText = null)
    {
        T result = default!;
        await c.RunBusy(async () => { result = await act(); }, busyText);
        return result;
    }
}

/// <summary>v5.9.1: caixa de seleção no tema do VYRON — fundo escuro arredondado, borda que acende no foco,
/// seta própria e lista com itens maiores e destaque na cor do app.</summary>
internal sealed class ModernCombo : ComboBox
{
    bool _hover, _open;
    const int WM_PAINT = 0x000F;

    public ModernCombo()
    {
        DropDownStyle = ComboBoxStyle.DropDownList; FlatStyle = FlatStyle.Flat;
        DrawMode = DrawMode.OwnerDrawVariable; ItemHeight = 23;
        BackColor = ModernTheme.InputDark; ForeColor = ModernTheme.TextNormal; Font = ModernTheme.F(10f);
        IntegralHeight = false; MaxDropDownItems = 10; Cursor = Cursors.Hand;
    }

    protected override void OnMeasureItem(MeasureItemEventArgs e) { e.ItemHeight = 30; base.OnMeasureItem(e); }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        var g = e.Graphics;
        bool edit = (e.State & DrawItemState.ComboBoxEdit) != 0;
        bool sel = (e.State & DrawItemState.Selected) != 0 && !edit;
        using (var bb = new SolidBrush(ModernTheme.MenuBg)) g.FillRectangle(bb, e.Bounds);
        if (sel)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(e.Bounds.X + 4, e.Bounds.Y + 2, e.Bounds.Width - 9, e.Bounds.Height - 4);
            ModernTheme.FillRound(g, ModernTheme.Accent, r, 4);
        }
        bool current = !edit && e.Index == SelectedIndex;
        var color = sel ? ModernTheme.AccentText : current ? ModernTheme.Text : ModernTheme.TextNormal;
        var font = current ? ModernTheme.Semibold(Font.Size) : Font;
        TextRenderer.DrawText(g, GetItemText(Items[e.Index]), font, new Rectangle(e.Bounds.X + 12, e.Bounds.Y, e.Bounds.Width - 20, e.Bounds.Height), color,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == WM_PAINT && IsHandleCreated)
        {
            try { using var g = Graphics.FromHwnd(Handle); PaintBox(g); } catch { }
        }
    }

    void PaintBox(Graphics g)
    {
        var back = ModernTheme.BackOf(Parent);
        g.Clear(back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 0.5f, Width - 2, Height - 2);
        var fill = !Enabled ? ModernTheme.Blend(ModernTheme.InputDark, back, .5f)
                 : _hover || _open ? ModernTheme.Blend(ModernTheme.InputDark, ModernTheme.Text, .045f) : ModernTheme.InputDark;
        ModernTheme.FillRound(g, fill, r, 5);
        var border = !Enabled ? ModernTheme.Separator
                   : _open || Focused ? ModernTheme.Accent
                   : _hover ? ModernTheme.Blend(ModernTheme.Separator, ModernTheme.Text, .18f) : ModernTheme.Separator;
        using (var path = ModernTheme.RoundRect(r, 5)) using (var pen = new Pen(border, 1f)) g.DrawPath(pen, path);

        var text = SelectedIndex >= 0 ? GetItemText(SelectedItem) : "";
        var fg = Enabled ? ModernTheme.TextNormal : ModernTheme.Muted;
        TextRenderer.DrawText(g, text, Font, new Rectangle(11, 0, Width - 44, Height), fg,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        // seta (vira para cima com a lista aberta)
        float cx = Width - 18, cy = Height / 2f, s = 4f;
        var arrow = !Enabled ? ModernTheme.Muted : _open || _hover ? ModernTheme.Text : ModernTheme.Interactive;
        using var ap = new Pen(arrow, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        if (_open) g.DrawLines(ap, new[] { new PointF(cx - s, cy + s / 2), new PointF(cx, cy - s / 2), new PointF(cx + s, cy + s / 2) });
        else g.DrawLines(ap, new[] { new PointF(cx - s, cy - s / 2), new PointF(cx, cy + s / 2), new PointF(cx + s, cy - s / 2) });
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnSelectedIndexChanged(EventArgs e) { Invalidate(); base.OnSelectedIndexChanged(e); }
    protected override void OnDropDownClosed(EventArgs e) { _open = false; Invalidate(); base.OnDropDownClosed(e); }
    protected override void OnDropDown(EventArgs e)
    {
        _open = true; Invalidate();
        // lista com barra de rolagem escura
        try
        {
            var info = new COMBOBOXINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<COMBOBOXINFO>() };
            if (GetComboBoxInfo(Handle, ref info) && info.hwndList != IntPtr.Zero) DarkWindow.DarkScrollHandle(info.hwndList);
        }
        catch { }
        base.OnDropDown(e);
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct COMBOBOXINFO { public int cbSize; public RECT rcItem, rcButton; public int stateButton; public IntPtr hwndCombo, hwndItem, hwndList; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetComboBoxInfo(IntPtr hwnd, ref COMBOBOXINFO pcbi);
}
