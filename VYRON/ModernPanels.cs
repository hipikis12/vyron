using System.Drawing.Drawing2D;

namespace Vyron;

// ════════════════════════════════════════════════════════════════════
//  Server rail (72px): Home, separador, servidores em círculos com
//  pílula de seleção e morph círculo → quadrado arredondado, + e convite.
// ════════════════════════════════════════════════════════════════════
internal sealed class ServerRail : ScrollCanvas, ITooltipText
{
    enum Kind { Home, Inbox, Server, Add, Join, Premium, Arsenal, Games }   // v7.06: Arsenal Abissal (loja de itens)   // v6.3: Inbox = mensagens do VYRON
    sealed record Slot(Kind Kind, ServerItem? Server, Rectangle Rect, string Key, string Tooltip);

    readonly List<Slot> _slots = new();
    readonly Dictionary<string, (float Radius, float Pill)> _anim = new();
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    readonly ToolTip _tip = ModernTheme.Tooltip();
    List<ServerItem> _servers = new();
    string? _hoverKey;
    int? _selectedServer;
    bool _homeSelected;

    public event Action<ServerItem>? ServerSelected;
    public event Action<ServerItem, Point>? ServerContextRequested;
    public event Action? HomeClicked, AddClicked, JoinClicked, PremiumClicked, InboxClicked, ArsenalClicked, GamesClicked;
    int _inboxBadge; bool _inboxSelected;
    /// <summary>v6.3: mensagens do VYRON não lidas (contador vermelho no item 📣).</summary>
    public int InboxBadge { get => _inboxBadge; set { if (_inboxBadge == value) return; _inboxBadge = value; Invalidate(); } }
    /// <summary>v6.3: item do VYRON aceso enquanto a caixa está aberta.</summary>
    public bool InboxSelected { get => _inboxSelected; set { _inboxSelected = value; Kick(); } }
    bool _showPremium, _premiumActive;
    /// <summary>v6.0: botão 💎 dos planos (aparece quando os planos estão ligados no painel).</summary>
    public void SetPremium(bool show, bool active) { if (_showPremium == show && _premiumActive == active) return; _showPremium = show; _premiumActive = active; BuildSlots(); Invalidate(); }

    public string CurrentTooltip { get; private set; } = "";
    public int? SelectedServerId => _selectedServer;
    int _homeBadge;
    /// <summary>v3.1: DMs não lidas + pedidos de amizade (pílula vermelha no botão de mensagens).</summary>
    public int HomeBadge { get => _homeBadge; set { if (_homeBadge == value) return; _homeBadge = value; Invalidate(); } }
    public bool HomeSelected => _homeSelected;
    readonly Dictionary<int, (bool Unread, int Mentions)> _serverUnread = new();
    /// <summary>v3.2: servidor com canais não lidos (pílula pequena) e menções (contador vermelho).</summary>
    public void SetServerUnread(IReadOnlyDictionary<int, (bool Unread, int Mentions)> map)
    {
        _serverUnread.Clear();
        foreach (var kv in map) _serverUnread[kv.Key] = kv.Value;
        Kick();
    }

    public ServerRail()
    {
        Dock = DockStyle.Left; Width = ModernTheme.Cosmic ? 76 : 72; BackColor = ModernTheme.Rail;   // v7.05: 76 no Mergulho Cósmico
        _timer.Tick += (_, _) => Animate();
        Resize += (_, _) => BuildSlots();
        BuildSlots();
        AvatarCache.Loaded += Invalidate;   // v3.4: ícones dos servidores
        AvatarCache.Tick += OnAvatarTick;   // v4.1: ícone animado toca no servidor aberto e com o mouse em cima
    }

    public void SetServers(IEnumerable<ServerItem> servers)
    {
        _servers = servers.ToList();
        if (_selectedServer != null && _servers.All(s => s.Id != _selectedServer)) _selectedServer = null;
        BuildSlots(); Invalidate();
    }

    public void Select(int? serverId) { _selectedServer = serverId; _homeSelected = serverId == null && _homeSelected; Kick(); }
    public void SelectHome() { _selectedServer = null; _homeSelected = true; Kick(); }

    void BuildSlots()
    {
        _slots.Clear();
        int S = Sz, step = S + (ModernTheme.Cosmic ? 12 : 8);   // v7.05: 50 px com 12 de espaço (Mergulho Cósmico)
        int x = (Width - S) / 2, y = 12;
        _slots.Add(new Slot(Kind.Home, null, new Rectangle(x, y, S, S), "home", "Mensagens diretas"));
        y += S + (ModernTheme.Cosmic ? 26 : 18); // separador
        foreach (var s in _servers)
        {
            _slots.Add(new Slot(Kind.Server, s, new Rectangle(x, y, S, S), "s" + s.Id, s.Name));
            y += step;
        }
        _slots.Add(new Slot(Kind.Add, null, new Rectangle(x, y, S, S), "add", "Adicionar um servidor")); y += step;
        _slots.Add(new Slot(Kind.Join, null, new Rectangle(x, y, S, S), "join", "Entrar com convite")); y += step;
        _slots.Add(new Slot(Kind.Arsenal, null, new Rectangle(x, y, S, S), "arsenal", "Arsenal Abissal — itens e pérolas")); y += step;   // v7.06
        _slots.Add(new Slot(Kind.Games, null, new Rectangle(x, y, S, S), "games", "Jogos — jogue sozinho ou com a sala de voz")); y += step;   // v7.45: à vista, como na web
        if (_showPremium) { _slots.Add(new Slot(Kind.Premium, null, new Rectangle(x, y, S, S), "premium", _premiumActive ? "Seu Premium" : "Planos — Premium")); y += step; }   // v6.0
        // v6.3.1: novidades e promoções do VYRON no fim da barra (encostado embaixo quando sobra espaço)
        y = Math.Max(y + 4, Height - 12 - S);
        _slots.Add(new Slot(Kind.Inbox, null, new Rectangle(x, y, S, S), "inbox", "VYRON — novidades e promoções")); y += step;
        ContentHeight = y + 4;
        ClampScroll();
    }

    static int Sz => ModernTheme.Cosmic ? 50 : 48;
    bool IsSelected(Slot s) => s.Kind == Kind.Server ? s.Server!.Id == _selectedServer : s.Kind == Kind.Inbox ? _inboxSelected : s.Kind == Kind.Home && _homeSelected;

    (float Radius, float Pill) Target(Slot s)
    {
        bool sel = IsSelected(s), hov = s.Key == _hoverKey;
        bool unread = (s.Kind == Kind.Server && _serverUnread.TryGetValue(s.Server!.Id, out var su) && su.Unread) || (s.Kind == Kind.Inbox && _inboxBadge > 0);
        if (ModernTheme.Cosmic)   // v7.05: sempre redondo (o Início é um quadrado arredondado); o aberto ganha um anel em vez da pílula
            return (s.Kind == Kind.Home ? 16f : Sz / 2f, sel ? 0f : unread ? 8f : 0f);
        float radius = sel || hov ? 16f : 24f;
        float pill = s.Kind is Kind.Add or Kind.Join or Kind.Premium or Kind.Arsenal or Kind.Games ? 0 : sel ? 40f : hov ? 20f : unread ? 8f : 0f;
        return (radius, pill);
    }

    void Kick() { if (!_timer.Enabled) _timer.Start(); Invalidate(); }

    void Animate()
    {
        bool moving = false;
        foreach (var s in _slots)
        {
            var t = Target(s);
            var c = _anim.TryGetValue(s.Key, out var v) ? v : (Sz / 2f, 0f);
            bool snap = Motion.Reduced;   // v7.92: reduzir animações — o ícone muda de forma na hora
            float r = Step(c.Item1, t.Radius, snap ? 1e6f : 1.6f), p = Step(c.Item2, t.Pill, snap ? 1e6f : 4f);
            if (r != t.Radius || p != t.Pill) moving = true;
            _anim[s.Key] = (r, p);
        }
        if (!moving) _timer.Stop();
        Invalidate();
    }

    static float Step(float cur, float target, float speed) =>
        Math.Abs(target - cur) <= speed ? target : cur + Math.Sign(target - cur) * speed;

    Slot? HitTest(Point p)
    {
        var q = new Point(p.X, p.Y + ScrollY);
        return _slots.FirstOrDefault(s => s.Rect.Contains(q));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var hit = HitTest(e.Location);
        if (hit?.Key != _hoverKey)
        {
            _hoverKey = hit?.Key;
            Cursor = hit != null ? Cursors.Hand : Cursors.Default;
            if (hit != null)
            {
                CurrentTooltip = hit.Tooltip;
                _tip.Show(hit.Tooltip, this, Width + 4, hit.Rect.Y - ScrollY + 10);
            }
            else _tip.Hide(this);
            Kick();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e) { _hoverKey = null; _tip.Hide(this); Kick(); base.OnMouseLeave(e); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        var hit = HitTest(e.Location);
        if (hit == null) return;
        if (e.Button == MouseButtons.Right)
        {
            if (hit.Kind == Kind.Server) ServerContextRequested?.Invoke(hit.Server!, PointToScreen(e.Location));
            return;
        }
        switch (hit.Kind)
        {
            case Kind.Home: SelectHome(); HomeClicked?.Invoke(); break;
            case Kind.Inbox: InboxClicked?.Invoke(); break;   // v6.3
            case Kind.Server: _homeSelected = false; _selectedServer = hit.Server!.Id; Kick(); ServerSelected?.Invoke(hit.Server); break;
            case Kind.Add: AddClicked?.Invoke(); break;
            case Kind.Join: JoinClicked?.Invoke(); break;
            case Kind.Premium: PremiumClicked?.Invoke(); break;
            case Kind.Arsenal: ArsenalClicked?.Invoke(); break;
            case Kind.Games: GamesClicked?.Invoke(); break;   // v7.45
        }
        base.OnMouseClick(e);
    }

    static readonly Dictionary<string, Color> IconBg = new();
    /// <summary>v6.3.1: média da borda do ícone (transparente demais → o fundo da barra).</summary>
    static Color IconBack(string? url, Image img)
    {
        var key = url ?? "";
        if (IconBg.TryGetValue(key, out var c)) return c;
        c = ModernTheme.Rail;
        try
        {
            using var bmp = new Bitmap(24, 24);
            using (var gg = Graphics.FromImage(bmp)) { gg.InterpolationMode = InterpolationMode.HighQualityBilinear; gg.DrawImage(img, 0, 0, 24, 24); }
            long r = 0, gr = 0, b = 0; int n = 0, t = 0;
            for (int y = 0; y < 24; y++)
                for (int x = 0; x < 24; x++)
                {
                    if (x > 2 && x < 21 && y > 2 && y < 21) continue;   // só a borda
                    t++;
                    var p = bmp.GetPixel(x, y);
                    if (p.A < 128) continue;
                    r += p.R; gr += p.G; b += p.B; n++;
                }
            if (n >= t * 0.4) c = Color.FromArgb((int)(r / n), (int)(gr / n), (int)(b / n));
        }
        catch { }
        IconBg[key] = c;
        return c;
    }

    /// <summary>v6.3: megafone desenhado (sem depender de fonte de emoji).</summary>
    static void DrawMegaphone(Graphics g, Rectangle r, Color c)
    {
        float x = r.X + r.Width * .24f, y = r.Y + r.Height * .5f, s = r.Width / 48f;
        using var b = new SolidBrush(c);
        using var body = new GraphicsPath();
        body.AddPolygon(new[] { new PointF(x, y - 5 * s), new PointF(x + 7 * s, y - 5 * s), new PointF(x + 20 * s, y - 12 * s), new PointF(x + 20 * s, y + 12 * s), new PointF(x + 7 * s, y + 5 * s), new PointF(x, y + 5 * s) });
        g.FillPath(b, body);
        g.FillRectangle(b, x + 3 * s, y + 5 * s, 4 * s, 7 * s);                       // cabo
        using var pen = new Pen(c, 2f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawArc(pen, x + 18 * s, y - 7 * s, 10 * s, 14 * s, -50, 100);               // som
    }

    /// <summary>v7.06: tridente do Arsenal Abissal desenhado.</summary>
    static void DrawTrident(Graphics g, Rectangle r, Color c)
    {
        float s = r.Width / 50f, cx = r.X + r.Width / 2f, top = r.Y + 12 * s, bot = r.Y + 39 * s, mid = r.Y + 22 * s;
        using var pen = new Pen(c, 2.6f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLine(pen, cx, top - 1 * s, cx, bot);                              // cabo
        using var arc = new GraphicsPath();
        arc.AddBezier(cx - 9 * s, top + 2 * s, cx - 9 * s, mid + 2 * s, cx - 4 * s, mid + 4 * s, cx, mid + 4 * s);
        arc.AddBezier(cx, mid + 4 * s, cx + 4 * s, mid + 4 * s, cx + 9 * s, mid + 2 * s, cx + 9 * s, top + 2 * s);
        g.DrawPath(pen, arc);                                                   // garfo
        using var b = new SolidBrush(c);
        foreach (var px in new[] { cx - 9 * s, cx, cx + 9 * s })               // pontas
            g.FillPolygon(b, new[] { new PointF(px, top - 4 * s), new PointF(px - 3 * s, top + 2 * s), new PointF(px + 3 * s, top + 2 * s) });
    }

    /// <summary>v6.0: diamante do Premium desenhado (sem depender de fonte de emoji).</summary>
    static void DrawGem(Graphics g, Rectangle r, bool hover, bool active)
    {
        float cx = r.X + r.Width / 2f, top = r.Y + r.Height * .30f, mid = r.Y + r.Height * .42f, bot = r.Y + r.Height * .74f, w = r.Width * .26f, tw = r.Width * .15f;
        var pts = new[] { new PointF(cx - tw, top), new PointF(cx + tw, top), new PointF(cx + w, mid), new PointF(cx, bot), new PointF(cx - w, mid) };
        using var path = new GraphicsPath(); path.AddPolygon(pts);
        using var brush = new LinearGradientBrush(new RectangleF(cx - w, top, w * 2, bot - top), hover ? Color.White : Color.FromArgb(190, 160, 255), hover ? Color.FromArgb(220, 210, 255) : Color.FromArgb(90, 170, 255), 60f);
        g.FillPath(brush, path);
        using var pen = new Pen(Color.FromArgb(hover ? 120 : 90, 255, 255, 255), 1f);
        g.DrawLine(pen, cx - w, mid, cx + w, mid);
        g.DrawLine(pen, cx - tw, top, cx - tw * .4f, mid); g.DrawLine(pen, cx + tw, top, cx + tw * .4f, mid);
        g.DrawLine(pen, cx - tw * .4f, mid, cx, bot); g.DrawLine(pen, cx + tw * .4f, mid, cx, bot);
        if (active)
        {
            using var ring = new Pen(Color.FromArgb(179, 140, 255), 2f);
            using var rp = ModernTheme.RoundRect(new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2), 16);
            g.DrawPath(ring, rp);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(ModernTheme.Rail);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(0, -ScrollY);

        // separador sob o Home
        ModernTheme.FillRound(g, ModernTheme.Separator, new RectangleF((Width - 32) / 2f, 12 + Sz + (ModernTheme.Cosmic ? 12 : 8), 32, 2), 1);
        bool cosmic = ModernTheme.Cosmic;

        foreach (var s in _slots)
        {
            var (radius, pill) = _anim.TryGetValue(s.Key, out var v) ? v : Target(s);
            bool sel = IsSelected(s), hov = s.Key == _hoverKey;
            var r = s.Rect;

            if (pill > 0.5f)
                ModernTheme.FillRound(g, ModernTheme.Accent, new RectangleF(-4, r.Y + (r.Height - pill) / 2f, 8, pill), 4);   // v3.9: indicador na cor do tema

            Color bg, fg;
            switch (s.Kind)
            {
                case Kind.Add:
                case Kind.Join:
                    bg = hov ? ModernTheme.Green : ModernTheme.Bg; fg = hov ? Color.White : ModernTheme.Green; break;
                case Kind.Premium:   // v6.0
                    bg = hov ? Color.FromArgb(123, 77, 255) : Color.FromArgb(38, 30, 62); fg = Color.White; break;
                case Kind.Arsenal:   // v7.06
                case Kind.Games:     // v7.45
                    bg = hov ? ModernTheme.Accent : ModernTheme.Bg; fg = hov ? ModernTheme.AccentText : ModernTheme.Accent; break;
                case Kind.Inbox:     // v6.3
                    bg = sel || hov ? ModernTheme.Accent : ModernTheme.Bg; fg = sel || hov ? Color.White : ModernTheme.TextNormal; break;
                default:
                    bg = sel || hov ? ModernTheme.Accent : ModernTheme.Bg; fg = sel || hov ? ModernTheme.AccentText : ModernTheme.TextNormal;
                    // v6.3.1: servidor com ícone — o fundo é a cor da borda do próprio ícone (nada de vermelho atrás da imagem)
                    if (s.Kind == Kind.Server && AvatarCache.Get(s.Server!.IconUrl) is Image ic) bg = IconBack(s.Server.IconUrl, ic);
                    break;
            }
            if (cosmic)   // v7.05: desenho da marca
            {
                switch (s.Kind)
                {
                    case Kind.Home: bg = hov && !sel ? ModernTheme.AccentHover : ModernTheme.Accent; fg = ModernTheme.AccentText; break;
                    case Kind.Add: case Kind.Join: bg = hov ? ModernTheme.Ring : ModernTheme.Rail; fg = ModernTheme.Accent; break;
                    case Kind.Arsenal: case Kind.Games: bg = hov ? ModernTheme.Accent : ModernTheme.Input; fg = hov ? ModernTheme.AccentText : ModernTheme.Accent; break;
                    case Kind.Inbox: bg = sel ? ModernTheme.Accent : hov ? ModernTheme.Selected : ModernTheme.Input; fg = sel ? ModernTheme.AccentText : ModernTheme.Text; break;
                    case Kind.Server:
                        bg = sel || hov ? ModernTheme.Selected : ModernTheme.Input; fg = ModernTheme.Text;
                        if (AvatarCache.Get(s.Server!.IconUrl) is Image ic2) bg = IconBack(s.Server.IconUrl, ic2);
                        break;
                }
            }
            ModernTheme.FillRound(g, bg, r, radius);
            if (cosmic && s.Kind is Kind.Add or Kind.Join)
            {   // círculo tracejado
                using var dash = new Pen(hov ? ModernTheme.Accent : ModernTheme.Separator, 2f) { DashStyle = DashStyle.Dash };
                g.DrawEllipse(dash, r.X + 1, r.Y + 1, r.Width - 3, r.Height - 3);
            }
            if (cosmic && sel && s.Kind is Kind.Server or Kind.Inbox)
            {   // anel do aberto: espaço da barra + anel no destaque
                using var ring = new Pen(ModernTheme.Accent, 2.2f);
                g.DrawEllipse(ring, r.X - 4, r.Y - 4, r.Width + 7, r.Height + 7);
            }

            switch (s.Kind)
            {
                case Kind.Home:
                {   // v3.9: o V da VYRON no lugar do ícone de mensagens
                    var vr = new RectangleF(r.X + r.Width * .2f, r.Y + r.Height * .22f, r.Width * .6f, r.Height * .56f);
                    if (sel || hov || cosmic) VyronLogo.DrawMark(g, vr, flat: ModernTheme.AccentText);
                    else VyronLogo.DrawMark(g, vr);
                }
                    if (_homeBadge > 0)
                    {
                        var text = _homeBadge > 99 ? "99+" : _homeBadge.ToString();
                        int bw = Math.Max(20, TextRenderer.MeasureText(text, ModernTheme.Bold(8f)).Width + 8);
                        var br = new Rectangle(r.Right - bw + 4, r.Bottom - 16, bw, 20);
                        ModernTheme.FillRound(g, ModernTheme.Rail, br, 10);
                        var inner = Rectangle.Inflate(br, -3, -3);
                        ModernTheme.FillRound(g, ModernTheme.Red, inner, 7);
                        ModernTheme.DrawCenter(g, text, ModernTheme.Bold(7.5f), inner, Color.White);
                    }
                    break;
                case Kind.Add: ModernTheme.DrawCenter(g, ModernTheme.Glyph.Add, ModernTheme.Icon(15f), r, fg); break;
                case Kind.Join: ModernTheme.DrawCenter(g, ModernTheme.Glyph.Compass, ModernTheme.Icon(17f), r, fg); break;
                case Kind.Premium: DrawGem(g, r, hov, _premiumActive); break;
                case Kind.Arsenal: DrawTrident(g, r, fg); break;
                case Kind.Games: ModernTheme.DrawCenter(g, ModernTheme.Glyph.Game, ModernTheme.Icon(17f), r, fg); break;   // v7.45
                case Kind.Inbox:   // v6.3: megafone desenhado + contador de não lidas
                    DrawMegaphone(g, r, fg);
                    if (_inboxBadge > 0)
                    {
                        var text = _inboxBadge > 99 ? "99+" : _inboxBadge.ToString();
                        int bw = Math.Max(20, TextRenderer.MeasureText(text, ModernTheme.Bold(8f)).Width + 8);
                        var br = new Rectangle(r.Right - bw + 4, r.Bottom - 16, bw, 20);
                        ModernTheme.FillRound(g, ModernTheme.Rail, br, 10);
                        var inner = Rectangle.Inflate(br, -3, -3);
                        ModernTheme.FillRound(g, ModernTheme.Red, inner, 7);
                        ModernTheme.DrawCenter(g, text, ModernTheme.Bold(7.5f), inner, Color.White);
                    }
                    break;
                default:
                    // v3.4: ícone enviado pelo servidor (recortado no mesmo formato arredondado/círculo)
                    var icon = AvatarCache.Get(s.Server!.IconUrl);
                    if (icon != null)
                    {
                        using var clip = ModernTheme.RoundRect(r, radius);
                        var state = g.Save();
                        g.SetClip(clip);
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        AvatarCache.DrawCover(g, icon, r, animate: !Motion.Reduced && (hov || sel));   // v7.92: reduzir animações para tudo (nem com o mouse em cima)
                        g.Restore(state);
                    }
                    else
                    {
                        var initials = ModernTheme.Initials(s.Server.Name);
                        var font = initials.Length >= 3 ? ModernTheme.Semibold(10f) : ModernTheme.Semibold(12f);
                        ModernTheme.DrawCenter(g, initials, font, r, fg);
                    }
                    if (_serverUnread.TryGetValue(s.Server.Id, out var su) && su.Mentions > 0)
                    {
                        var text = su.Mentions > 99 ? "99+" : su.Mentions.ToString();
                        int bw = Math.Max(20, TextRenderer.MeasureText(text, ModernTheme.Bold(8f)).Width + 8);
                        var br = new Rectangle(r.Right - bw + 4, r.Bottom - 16, bw, 20);
                        ModernTheme.FillRound(g, ModernTheme.Rail, br, 10);
                        var inner = Rectangle.Inflate(br, -3, -3);
                        ModernTheme.FillRound(g, ModernTheme.Red, inner, 7);
                        ModernTheme.DrawCenter(g, text, ModernTheme.Bold(7.5f), inner, Color.White);
                    }
                    break;
            }
        }
        g.ResetTransform();
        DrawScrollThumb(g, ModernTheme.Panel);
    }

    void OnAvatarTick()
    {
        foreach (var s in _slots)
            if (s.Kind == Kind.Server && !Motion.Reduced && (IsSelected(s) || s.Key == _hoverKey) && AvatarCache.IsAnimated(s.Server!.IconUrl)) { Invalidate(new Rectangle(s.Rect.X, s.Rect.Y - ScrollY, s.Rect.Width, s.Rect.Height)); }
    }

    protected override void Dispose(bool disposing) { if (disposing) { AvatarCache.Loaded -= Invalidate; AvatarCache.Tick -= OnAvatarTick; _timer.Dispose(); _tip.Dispose(); } base.Dispose(disposing); }
}

// ════════════════════════════════════════════════════════════════════
//  Barra de canais: cabeçalho do servidor, categorias e canais.
// ════════════════════════════════════════════════════════════════════
internal sealed class ServerHeader : Control
{
    bool _hover;
    string _title = "";
    public string Title { get => _title; set { _title = value; Invalidate(); } }
    public bool Interactive { get; set; } = true;

    public ServerHeader()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Dock = DockStyle.Top; Height = ModernTheme.Cosmic ? 56 : 48;   // v7.05
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = Interactive; Cursor = Interactive ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(_hover ? ModernTheme.Hover : ModernTheme.Panel);
        ModernTheme.DrawText(g, _title, ModernTheme.Cosmic ? ModernTheme.Display(10f) : ModernTheme.Semibold(11.5f), new Rectangle(16, 0, Width - 48, Height - 1), ModernTheme.Text);   // v7.05: Unbounded
        if (Interactive)
            ModernTheme.DrawCenter(g, ModernTheme.Glyph.ChevronDown, ModernTheme.Icon(9f), new Rectangle(Width - 34, 0, 20, Height - 1), ModernTheme.Text);
        using var line = new Pen(ModernTheme.Cosmic ? ModernTheme.Separator : ModernTheme.Divider);
        g.DrawLine(line, 0, Height - 1, Width, Height - 1);
    }
}

internal sealed class VoiceUser
{
    public required string Name { get; init; }
    public int Seed { get; init; }
    public int UserId => Seed;
    public string? AvatarUrl { get; init; }
    public bool Muted { get; set; }
    public bool Deafened { get; set; }
    public bool Speaking { get; set; }
    public bool Video { get; set; }
    public bool Streaming { get; set; }
    /// <summary>v6.39: PC no limite (selo amarelo).</summary>
    public bool Hot { get; set; }
    /// <summary>v6.41: entrou pelo celular (📱 ao lado do nome).</summary>
    public bool Mobile { get; set; }
    /// <summary>v3.1: silenciado / ensurdecido por um moderador (ícones em vermelho).</summary>
    public bool ServerMuted { get; set; }
    public bool ServerDeafened { get; set; }
    /// <summary>v7.37: quando entrou na sala (a lista fica nesta ordem) e se a conexão caiu (aparece apagado até voltar).</summary>
    public DateTime JoinedAt { get; set; } = DateTime.MaxValue;
    public bool Dropping { get; set; }
    /// <summary>v7.87: desde quando a sala tem gente (cronômetro ao lado do nome da sala).</summary>
    public DateTime RoomSince { get; set; } = DateTime.MaxValue;
}

internal sealed class ChannelList : ScrollCanvas
{
    enum RowKind { Category, Channel, VoiceUser, Feedback }
    sealed record Row(RowKind Kind, Rectangle Rect, CategoryItem? Cat, ChannelItem? Channel, VoiceUser? User);

    readonly List<Row> _rows = new();
    readonly HashSet<int> _collapsed = new();
    List<ChannelItem> _channels = new();
    List<CategoryItem> _categories = new();
    int? _hoverIndex;
    bool _hoverPlus, _hoverInvite;

    // v3.4: arrastar para reordenar (quem tem Gerenciar canais)
    int? _pressIndex;
    int? _pressChannelId, _pressCategoryId;   // o item arrastado (por id: a lista pode ser refeita durante o arraste)
    Point _pressPoint;
    bool _dragging, _suppressClick;
    int _dropY = -1, _dropIndent;
    Action? _drop;
    // v6.11: arrastar quem está numa sala de voz para outra sala
    VoiceUser? _pressUser; ChannelItem? _pressUserFrom; int? _dropRoomId;
    // v7.87: animação do arraste — um "cartão" da pessoa acompanha o mouse; ao soltar voa até a sala (ou volta se não soltou numa sala)
    Point _dragPos, _grabOffset;
    VoiceUser? _flyUser; RectangleF _flyFrom, _flyTo; long _flyStart; bool _flyBack;
    System.Windows.Forms.Timer? _flyTimer;
    long _dragEndedAt;
    const int FlyMs = 220;

    RectangleF GhostRect() => new(_dragPos.X - _grabOffset.X, _dragPos.Y - _grabOffset.Y, Math.Max(80, Width - 44), 30);

    void StartFly(RectangleF from, RectangleF to, bool back)
    {
        if (Motion.Reduced) { _flyUser = null; Invalidate(); return; }   // v7.92: reduzir animações — a pessoa arrastada não voa
        _flyUser = _pressUser; _flyFrom = from; _flyTo = to; _flyBack = back; _flyStart = Environment.TickCount64;
        _flyTimer ??= new System.Windows.Forms.Timer { Interval = 15 };
        _flyTimer.Tick -= FlyTick; _flyTimer.Tick += FlyTick; _flyTimer.Start();
    }

    void FlyTick(object? s, EventArgs e)
    {
        if (Environment.TickCount64 - _flyStart >= FlyMs) { _flyTimer?.Stop(); _flyUser = null; }
        Invalidate();
    }

    void DrawGhost(Graphics g, VoiceUser u, RectangleF r, int alpha)
    {
        // sombra, fundo arredondado com borda da cor do tema, avatar e nome
        var shadow = new RectangleF(r.X + 1, r.Y + 3, r.Width, r.Height);
        ModernTheme.FillRound(g, Color.FromArgb(alpha * 70 / 255, 0, 0, 0), shadow, 7f);
        ModernTheme.FillRound(g, Color.FromArgb(alpha, ModernTheme.Selected), r, 7f);
        using (var pen = new Pen(Color.FromArgb(alpha, ModernTheme.Accent), 1.5f)) g.DrawRectangle(pen, Rectangle.Round(r));
        var av = new Rectangle((int)r.X + 4, (int)r.Y + 3, 24, 24);
        Avatar.Draw(g, av, u.Name, u.Seed, u.AvatarUrl);
        ModernTheme.DrawText(g, u.Name, ModernTheme.F(10f), new Rectangle((int)r.X + 34, (int)r.Y, Math.Max(10, (int)r.Width - 40), (int)r.Height), ModernTheme.Text);
    }

    public Dictionary<int, List<VoiceUser>> VoiceUsers { get; } = new();
    /// <summary>v5.2: sala Ausente do servidor (desenhada com uma lua).</summary>
    public int? AfkChannelId { get; set; }
    public int? SelectedChannelId { get; private set; }
    public bool CanManage { get; set; }
    public string EmptyText { get; set; } = "Selecione um servidor";

    public event Action<ChannelItem>? ChannelSelected;
    public event Action<ChannelItem, Point>? ChannelContextRequested;
    /// <summary>v3.4: "+" de uma categoria (null = sem categoria).</summary>
    public event Action<CategoryItem?>? CreateRequested;
    public event Action<CategoryItem, Point>? CategoryContextRequested;
    /// <summary>v3.4: nova ordem depois de arrastar (posição das categorias e categoria/posição de cada canal).</summary>
    public event Action<List<LayoutEntry>, List<LayoutEntry>>? LayoutChanged;
    /// <summary>v2.9: ícone "Criar convite" que aparece ao passar o mouse no canal.</summary>
    public event Action<ChannelItem>? InviteRequested;
    /// <summary>v3.1: clique direito em alguém conectado na sala de voz.</summary>
    public event Action<VoiceUser, ChannelItem, Point>? VoiceUserContextRequested;
    /// <summary>v3.8: clique (esquerdo) em quem está na sala de voz abre o cartão de perfil.</summary>
    public event Action<VoiceUser, ChannelItem, Point>? VoiceUserClicked;
    /// <summary>v6.11: soltou alguém (ou você mesmo) em outra sala de voz: (pessoa, de onde, para onde).</summary>
    public event Action<VoiceUser, ChannelItem, ChannelItem>? VoiceUserDropped;
    /// <summary>v6.11: posso arrastar esta pessoa? (você mesmo, ou quem você pode moderar)</summary>
    public Func<int, bool>? CanDragUser { get; set; }
    public IReadOnlyList<ChannelItem> Items => _channels;
    public IReadOnlyList<CategoryItem> Categories => _categories;
    /// <summary>v3.2: canais com mensagens novas e quantas mencionam você.</summary>
    public HashSet<int> UnreadChannels { get; } = new();
    public Dictionary<int, int> Mentions { get; } = new();

    // ── v6.18: "💬 fale-com-o-vyron" no topo (conversa particular com a equipe do VYRON) ──
    /// <summary>Nome do canal (null = escondido).</summary>
    public string? FeedbackName { get => _feedbackName; set { if (_feedbackName == value) return; _feedbackName = value; Build(); Invalidate(); } }
    string? _feedbackName;
    /// <summary>Respostas da equipe ainda não vistas (bolinha vermelha).</summary>
    public int FeedbackUnread { get => _feedbackUnread; set { if (_feedbackUnread == value) return; _feedbackUnread = value; Invalidate(); } }
    int _feedbackUnread;
    public event Action? FeedbackRequested;
    static readonly Font EmojiFont = new("Segoe UI Emoji", 11f);

    /// <summary>v7.05: títulos de categoria com letras espaçadas (como "CANAIS DE TEXTO" no desenho da marca).</summary>
    static string Spaced(string t) => ModernTheme.Cosmic ? string.Join("\u200A", t.ToCharArray()) : t;
    // v7.87: cronômetro das salas de voz (começa com o primeiro que entra, some quando a sala esvazia) — redesenha 1×/s
    readonly System.Windows.Forms.Timer _clock = new() { Interval = 1000 };
    public ChannelList()
    {
        Dock = DockStyle.Fill; BackColor = ModernTheme.Panel; Resize += (_, _) => Build(); Activities.Changed += Invalidate;
        _clock.Tick += (_, _) => { if (!VoiceUsers.Values.Any(l => l.Count > 0)) { _clock.Stop(); return; } if (Visible) Invalidate(); };   // v7.89: para quando as salas esvaziam
    }
    protected override void Dispose(bool disposing) { if (disposing) { Activities.Changed -= Invalidate; _clock.Dispose(); } base.Dispose(disposing); }

    /// <summary>v7.87: início da sala (o que o servidor manda; servidor antigo → a entrada mais antiga de quem está lá).</summary>
    DateTime? RoomStart(int channelId)
    {
        if (!VoiceUsers.TryGetValue(channelId, out var list) || list.Count == 0) return null;
        DateTime best = DateTime.MaxValue;
        foreach (var u in list)
        {
            var t = u.RoomSince != DateTime.MaxValue ? u.RoomSince : u.JoinedAt;
            if (t.Year > 2000 && t < best) best = t;
        }
        return best == DateTime.MaxValue ? null : best;
    }
    static string Clock(DateTime startUtc)
    {
        var s = DateTime.UtcNow - startUtc; if (s < TimeSpan.Zero) s = TimeSpan.Zero;
        return s.TotalHours >= 1 ? $"{(int)s.TotalHours}:{s.Minutes:00}:{s.Seconds:00}" : $"{s.Minutes:00}:{s.Seconds:00}";
    }

    public void SetChannels(IEnumerable<ChannelItem> channels) => SetLayout(_categories, channels);

    public void SetLayout(IEnumerable<CategoryItem> categories, IEnumerable<ChannelItem> channels)
    {
        _categories = categories.OrderBy(c => c.Position).ThenBy(c => c.Id).ToList();
        _channels = channels.ToList();
        if (SelectedChannelId != null && _channels.All(c => c.Id != SelectedChannelId)) SelectedChannelId = null;
        Build(); Invalidate();
    }

    public void Select(int? channelId) { SelectedChannelId = channelId; Invalidate(); }
    public void RefreshVoice() { Build(); Invalidate(); }

    static bool IsVoice(ChannelItem c) => c.Type.Equals("Voice", StringComparison.OrdinalIgnoreCase);

    /// <summary>Canais de uma categoria (null = sem categoria) na ordem salva.</summary>
    List<ChannelItem> In(int? categoryId)
    {
        var known = _categories.Select(c => c.Id).ToHashSet();
        return _channels.Where(c => categoryId == null ? c.CategoryId == null || !known.Contains(c.CategoryId.Value) : c.CategoryId == categoryId)
            .OrderBy(c => c.Id == AfkChannelId ? 1 : 0)   // v6.11: a sala Ausente sempre por último
            .ThenBy(c => c.Position).ThenBy(c => IsVoice(c) ? 1 : 0).ThenBy(c => c.Id).ToList();
    }

    void Build()
    {
        if (!_clock.Enabled && VoiceUsers.Values.Any(l => l.Count > 0)) _clock.Start();   // v7.89: cronômetro das salas só com gente
        _rows.Clear();
        int y = 8, w = Width - 16;
        if (!string.IsNullOrEmpty(_feedbackName)) { _rows.Add(new Row(RowKind.Feedback, new Rectangle(8, y, w, 34), null, null, null)); y += 40; }   // v6.18
        void channels(IEnumerable<ChannelItem> list, CategoryItem? cat)
        {
            foreach (var c in list)
            {
                _rows.Add(new Row(RowKind.Channel, new Rectangle(8, y, w, 34), cat, c, null));
                y += 36;
                if (IsVoice(c) && VoiceUsers.TryGetValue(c.Id, out var users))
                    foreach (var u in users)
                    {
                        _rows.Add(new Row(RowKind.VoiceUser, new Rectangle(36, y, w - 28, 30), cat, c, u));
                        y += 32;
                    }
            }
        }
        channels(In(null), null);
        foreach (var cat in _categories)
        {
            _rows.Add(new Row(RowKind.Category, new Rectangle(0, y, Width, 40), cat, null, null));
            y += 40;
            var list = In(cat.Id);
            if (_collapsed.Contains(cat.Id))
            {
                // recolhida: continua mostrando o canal aberto e salas com gente, como no Discord
                channels(list.Where(c => c.Id == SelectedChannelId || (IsVoice(c) && VoiceUsers.ContainsKey(c.Id))), cat);
                continue;
            }
            channels(list, cat);
        }
        ContentHeight = y + 8;
        ClampScroll();
    }

    int? HitIndex(Point p)
    {
        var q = new Point(p.X, p.Y + ScrollY);
        for (int i = 0; i < _rows.Count; i++) if (_rows[i].Rect.Contains(q)) return i;
        return null;
    }

    // ── mouse ──────────────────────────────────────────────────
    protected override void OnMouseDown(MouseEventArgs e)
    {
        _suppressClick = false;
        _pressUser = null; _pressUserFrom = null;
        if (e.Button == MouseButtons.Left && HitIndex(e.Location) is int ui && _rows[ui].Kind == RowKind.VoiceUser && _rows[ui].User is VoiceUser vu && CanDragUser?.Invoke(vu.UserId) == true)
        {
            _pressIndex = ui; _pressPoint = e.Location; _pressUser = vu; _pressUserFrom = _rows[ui].Channel; _pressChannelId = _pressCategoryId = null;
            var rr = _rows[ui].Rect; _grabOffset = new Point(e.X - rr.X, e.Y + ScrollY - rr.Y); _dragPos = e.Location;
        }
        else if (e.Button == MouseButtons.Left && CanManage)
        {
            var i = HitIndex(e.Location);
            if (i != null && _rows[i.Value].Kind is not (RowKind.VoiceUser or RowKind.Feedback) && !(_rows[i.Value].Kind == RowKind.Category && e.X >= Width - 32))
            { _pressIndex = i; _pressPoint = e.Location; _pressChannelId = _rows[i.Value].Channel?.Id; _pressCategoryId = _rows[i.Value].Kind == RowKind.Category ? _rows[i.Value].Cat!.Id : null; }
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_pressIndex != null && e.Button == MouseButtons.Left)
        {
            if (!_dragging && (Math.Abs(e.X - _pressPoint.X) > 5 || Math.Abs(e.Y - _pressPoint.Y) > 5)) { _dragging = true; Cursor = Cursors.SizeAll; }
            if (_dragging)
            {
                _dragPos = e.Location;
                if (e.Y < 24) ScrollBy(-12); else if (e.Y > Height - 24) ScrollBy(12);
                ComputeDrop(e.Y + ScrollY);
                Invalidate();
                return;
            }
        }
        var i = HitIndex(e.Location);
        bool plus = i != null && _rows[i.Value].Kind == RowKind.Category && CanManage && e.X >= Width - 32;
        bool invite = i != null && _rows[i.Value].Kind == RowKind.Channel && InviteHit(_rows[i.Value].Rect, e.X);
        if (i != _hoverIndex || plus != _hoverPlus || invite != _hoverInvite) { _hoverIndex = i; _hoverPlus = plus; _hoverInvite = invite; Cursor = i != null ? Cursors.Hand : Cursors.Default; Invalidate(); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_dragging)
        {
            _suppressClick = true; _dragEndedAt = Environment.TickCount64;
            var drop = _drop;
            if (_pressUser != null)
            {
                // o cartão voa até a sala onde soltou; se soltou fora de uma sala, volta para o lugar de origem
                var from = GhostRect();
                var room = _rows.FirstOrDefault(r => r.Kind == RowKind.Channel && r.Channel?.Id == _dropRoomId);
                var origin = _rows.FirstOrDefault(r => r.Kind == RowKind.VoiceUser && r.User == _pressUser);
                var target = room ?? origin;
                if (target != null)
                {
                    var tr = target.Rect;
                    StartFly(from, new RectangleF(tr.X + (room != null ? 24 : 0), tr.Y - ScrollY, Math.Max(80, Width - 44), 30), room == null);
                }
            }
            EndDrag();
            drop?.Invoke();
        }
        else _pressIndex = null;
        base.OnMouseUp(e);
    }

    void EndDrag() { _dragging = false; _pressIndex = null; _pressChannelId = _pressCategoryId = null; _pressUser = null; _pressUserFrom = null; _dropRoomId = null; _drop = null; _dropY = -1; Cursor = Cursors.Default; Invalidate(); }

    protected override void OnMouseLeave(EventArgs e) { _hoverIndex = null; _hoverPlus = _hoverInvite = false; Invalidate(); base.OnMouseLeave(e); }

    static Rectangle InviteRect(Rectangle r) => new(r.Right - 28, r.Y + 5, 24, 24);
    static bool InviteHit(Rectangle r, int x) => x >= r.Right - 30 && x <= r.Right;

    protected override void OnMouseClick(MouseEventArgs e)
    {
        // v7.87: no Windows Forms o Click chega ANTES do MouseUp (MouseDown → Click → MouseClick → MouseUp). Por isso a marca feita só
        // no MouseUp chegava tarde: soltar uma pessoa sobre uma sala também "clicava" nela e levava quem arrastou junto.
        // Agora, se ainda está arrastando quando o clique chega, ele é descartado aqui.
        if (_dragging || _suppressClick || Environment.TickCount64 - _dragEndedAt < 300) { _suppressClick = false; return; }
        var i = HitIndex(e.Location);
        if (i == null) return;
        var row = _rows[i.Value];
        if (row.Kind == RowKind.Feedback) { if (e.Button == MouseButtons.Left) FeedbackRequested?.Invoke(); return; }   // v6.18
        if (row.Kind == RowKind.Category)
        {
            var cat = row.Cat!;
            if (e.Button == MouseButtons.Right) { CategoryContextRequested?.Invoke(cat, PointToScreen(e.Location)); return; }
            if (e.Button != MouseButtons.Left) return;
            if (CanManage && e.X >= Width - 32) { CreateRequested?.Invoke(cat); return; }
            if (!_collapsed.Remove(cat.Id)) _collapsed.Add(cat.Id);
            Build(); Invalidate(); return;
        }
        if (row.Channel == null) return;
        if (e.Button == MouseButtons.Right && row.Kind == RowKind.VoiceUser && row.User != null) { VoiceUserContextRequested?.Invoke(row.User, row.Channel, PointToScreen(e.Location)); return; }
        if (e.Button == MouseButtons.Right) { ChannelContextRequested?.Invoke(row.Channel, PointToScreen(e.Location)); return; }
        if (e.Button == MouseButtons.Left && row.Kind == RowKind.VoiceUser && row.User != null && VoiceUserClicked != null) { VoiceUserClicked(row.User, row.Channel, PointToScreen(e.Location)); return; }
        if (row.Kind == RowKind.Channel && InviteHit(row.Rect, e.X)) { InviteRequested?.Invoke(row.Channel); return; }
        if (!IsVoice(row.Channel)) SelectedChannelId = row.Channel.Id;
        Invalidate();
        ChannelSelected?.Invoke(row.Channel);
        base.OnMouseClick(e);
    }

    // ── arrastar: onde soltar ──────────────────────────────────
    void ComputeDrop(int y)
    {
        _drop = null; _dropY = -1; _dropRoomId = null;
        if (_pressUser != null) { ComputeUserDrop(y); return; }
        if (_pressCategoryId is int catId && _categories.FirstOrDefault(c => c.Id == catId) is CategoryItem cat) ComputeCategoryDrop(cat, y);
        else if (_pressChannelId is int chId && _channels.FirstOrDefault(c => c.Id == chId) is ChannelItem ch) ComputeChannelDrop(ch, y);
    }

    /// <summary>v6.11: a sala de voz sob o cursor (a linha dela ou de quem está nela) — destaca e, ao soltar, avisa.</summary>
    void ComputeUserDrop(int y)
    {
        var row = _rows.FirstOrDefault(r => y >= r.Rect.Top && y < r.Rect.Bottom + 2 && r.Channel != null && r.Kind != RowKind.Category);
        var room = row?.Channel;
        if (room == null || !IsVoice(room) || room.Id == _pressUserFrom?.Id) return;
        var user = _pressUser!; var from = _pressUserFrom!;
        _dropRoomId = room.Id;
        _drop = () => VoiceUserDropped?.Invoke(user, from, room);
    }

    void ComputeChannelDrop(ChannelItem dragged, int y)
    {
        // linha mais próxima do cursor (canal ou cabeçalho de categoria)
        Row? target = null;
        foreach (var r in _rows) { if (r.Kind is RowKind.VoiceUser or RowKind.Feedback) continue; if (y >= r.Rect.Top - 2) target = r; }
        if (target == null) target = _rows.FirstOrDefault(r => r.Kind is not (RowKind.VoiceUser or RowKind.Feedback));
        if (target == null) return;
        int? cat; int index; int lineY;
        if (target.Kind == RowKind.Category)
        {
            cat = target.Cat!.Id; index = 0; lineY = target.Rect.Bottom;
        }
        else
        {
            var c = target.Channel!;
            cat = target.Cat?.Id;
            var list = In(cat);
            bool after = y > target.Rect.Top + target.Rect.Height / 2;
            index = list.FindIndex(x => x.Id == c.Id) + (after ? 1 : 0);
            // depois de uma sala com gente embaixo, a linha vai depois das pessoas
            var lastRow = _rows.LastOrDefault(r => r.Channel?.Id == c.Id);
            lineY = after ? (lastRow?.Rect.Bottom ?? target.Rect.Bottom) + 1 : target.Rect.Top - 1;
        }
        _dropY = lineY; _dropIndent = 8;
        _drop = () => MoveChannel(dragged, cat, index);
    }

    void ComputeCategoryDrop(CategoryItem dragged, int y)
    {
        var headers = _rows.Where(r => r.Kind == RowKind.Category).ToList();
        if (headers.Count == 0) return;
        int index = headers.Count;
        for (int k = 0; k < headers.Count; k++)
        {
            int blockEnd = k + 1 < headers.Count ? headers[k + 1].Rect.Top : ContentHeight;
            int mid = (headers[k].Rect.Top + blockEnd) / 2;
            if (y < mid) { index = k; break; }
        }
        _dropY = index < headers.Count ? headers[index].Rect.Top + 6 : ContentHeight - 6;
        _dropIndent = 0;
        _drop = () => MoveCategory(dragged, index);
    }

    void MoveChannel(ChannelItem dragged, int? toCategory, int index)
    {
        int? from = _categories.Any(c => c.Id == dragged.CategoryId) ? dragged.CategoryId : null;
        var target = In(toCategory);
        int old = target.FindIndex(c => c.Id == dragged.Id);
        if (old >= 0) { target.RemoveAt(old); if (old < index) index--; }
        index = Math.Clamp(index, 0, target.Count);
        target.Insert(index, dragged);
        var changes = new Dictionary<int, ChannelItem>();
        for (int i = 0; i < target.Count; i++) changes[target[i].Id] = target[i] with { CategoryId = toCategory, Position = i };
        if (from != toCategory)
        {
            var source = In(from).Where(c => c.Id != dragged.Id).ToList();
            for (int i = 0; i < source.Count; i++) changes[source[i].Id] = source[i] with { Position = i };
        }
        _channels = _channels.Select(c => changes.TryGetValue(c.Id, out var n) ? n : c).ToList();
        Build(); Invalidate();
        RaiseLayout();
    }

    void MoveCategory(CategoryItem dragged, int index)
    {
        var list = _categories.ToList();
        int old = list.FindIndex(c => c.Id == dragged.Id);
        if (old < 0) return;
        list.RemoveAt(old); if (old < index) index--;
        index = Math.Clamp(index, 0, list.Count);
        list.Insert(index, dragged);
        _categories = list.Select((c, i) => c with { Position = i }).ToList();
        Build(); Invalidate();
        RaiseLayout();
    }

    void RaiseLayout() => LayoutChanged?.Invoke(
        _categories.Select(c => new LayoutEntry(c.Id, null, c.Position)).ToList(),
        _channels.Select(c => new LayoutEntry(c.Id, c.CategoryId, c.Position)).ToList());

    // ── desenho ────────────────────────────────────────────────
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(ModernTheme.Panel);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (_rows.Count == 0)
        {
            ModernTheme.DrawText(g, EmptyText, ModernTheme.F(10f), new Rectangle(16, 16, Width - 32, 40), ModernTheme.Muted,
                TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.Top);
            return;
        }
        g.TranslateTransform(0, -ScrollY);
        bool cosmic = ModernTheme.Cosmic;
        for (int i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            var r = row.Rect;
            bool hov = _hoverIndex == i && !_dragging;
            bool beingDragged = _dragging && ((row.Kind == RowKind.Category && row.Cat?.Id == _pressCategoryId) || (row.Kind == RowKind.Channel && row.Channel?.Id == _pressChannelId)
                                || (row.Kind == RowKind.VoiceUser && _pressUser != null && row.User == _pressUser));
            bool dropRoom = _dragging && row.Kind == RowKind.Channel && row.Channel?.Id == _dropRoomId;   // v6.11: sala onde a pessoa vai cair
            switch (row.Kind)
            {
                case RowKind.Feedback:   // v6.18: 💬 fale-com-o-vyron
                {
                    if (hov) ModernTheme.FillRound(g, ModernTheme.Hover, r, 4);
                    using (var pen = new Pen(ModernTheme.Separator, 1f) { DashStyle = DashStyle.Dash }) g.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
                    ModernTheme.DrawCenter(g, "💬", EmojiFont, new Rectangle(r.X + 6, r.Y, 24, r.Height), ModernTheme.Text);
                    int bw = 0;
                    if (_feedbackUnread > 0)
                    {
                        var text = _feedbackUnread > 99 ? "99+" : _feedbackUnread.ToString();
                        bw = Math.Max(16, TextRenderer.MeasureText(text, ModernTheme.Bold(8f)).Width + 6);
                        var br = new Rectangle(r.Right - bw - 8, r.Y + (r.Height - 16) / 2, bw, 16);
                        ModernTheme.FillRound(g, ModernTheme.Red, br, 8);
                        ModernTheme.DrawCenter(g, text, ModernTheme.Bold(8f), br, Color.White);
                        bw += 8;
                    }
                    ModernTheme.DrawText(g, _feedbackName ?? "", _feedbackUnread > 0 ? ModernTheme.Semibold(11f) : ModernTheme.F(11f), new Rectangle(r.X + 34, r.Y, r.Width - 40 - bw, r.Height),
                        _feedbackUnread > 0 || hov ? ModernTheme.Text : ModernTheme.Muted);
                    break;
                }
                case RowKind.Category:
                {
                    var cat = row.Cat!;
                    var color = beingDragged ? ModernTheme.Text : hov && !_hoverPlus ? ModernTheme.TextNormal : ModernTheme.Muted;
                    bool collapsed = _collapsed.Contains(cat.Id);
                    ModernTheme.DrawCenter(g, collapsed ? ModernTheme.Glyph.ChevronRight : ModernTheme.Glyph.ChevronDown, ModernTheme.Icon(7f), new Rectangle(4, r.Y + 18, 14, 18), color);
                    ModernTheme.DrawText(g, Spaced(cat.Name.ToUpperInvariant()), ModernTheme.Bold(ModernTheme.Cosmic ? 7.75f : 8.25f), new Rectangle(18, r.Y + 16, Width - 56, 22), color);
                    if (CanManage)
                        ModernTheme.DrawCenter(g, ModernTheme.Glyph.Add, ModernTheme.Icon(10f), new Rectangle(Width - 30, r.Y + 16, 20, 22), hov && _hoverPlus ? ModernTheme.TextNormal : ModernTheme.Muted);
                    break;
                }
                case RowKind.Channel:
                {
                    var c = row.Channel!;
                    bool voice = IsVoice(c), sel = c.Id == SelectedChannelId && !voice;
                    if (beingDragged) ModernTheme.FillRound(g, ModernTheme.Selected, r, 4);
                    else if (dropRoom) { ModernTheme.FillRound(g, ModernTheme.Selected, r, 4); using var pen = new Pen(ModernTheme.Accent, 1.5f); g.DrawRectangle(pen, r.X + 1, r.Y + 1, r.Width - 3, r.Height - 3); }
                    else if (cosmic && (sel || hov)) ModernTheme.FillRound(g, sel ? ModernTheme.Input : ModernTheme.Hover, r, 8);   // v7.05: cantos de 8, sem barra
                    else if (sel || hov) ModernTheme.FillRound(g, sel ? ModernTheme.SelectedChannel : ModernTheme.Hover, r, 4);
                    if (sel && !beingDragged && !cosmic) ModernTheme.FillRound(g, ModernTheme.Accent, new RectangleF(r.X, r.Y + 4, 3, r.Height - 8), 1.5f);   // v3.9: barra do tema
                    var iconColor = sel ? (cosmic ? ModernTheme.Text : ModernTheme.Accent) : ModernTheme.Muted;   // v3.9: "#" na cor do tema
                    var iconRect = new Rectangle(r.X + 6, r.Y, 24, r.Height);
                    if (voice) ModernTheme.DrawCenter(g, c.Id == AfkChannelId ? "\uE708" : ModernTheme.Glyph.Volume, ModernTheme.Icon(13f), iconRect, iconColor);   // v5.2: lua = sala Ausente
                    else if (c.Type.Equals("Tv", StringComparison.OrdinalIgnoreCase)) ModernTheme.DrawCenter(g, ModernTheme.Glyph.Tv, ModernTheme.Icon(12f), iconRect, iconColor);   // v6.23
                    else ModernTheme.DrawCenter(g, "#", ModernTheme.F(15f), iconRect, iconColor);
                    if (c.IsPrivate)
                    {
                        var lockRect = new Rectangle(r.X + 20, r.Y + 5, 12, 12);
                        using (var bb = new SolidBrush(sel ? ModernTheme.SelectedChannel : hov ? ModernTheme.Hover : ModernTheme.Panel)) g.FillEllipse(bb, lockRect);
                        ModernTheme.DrawCenter(g, ModernTheme.Glyph.Lock, ModernTheme.Icon(7f), lockRect, iconColor);
                    }
                    bool unread = !sel && !voice && UnreadChannels.Contains(c.Id);
                    int mentions = !sel && Mentions.TryGetValue(c.Id, out var mc) ? mc : 0;
                    var nameColor = sel || unread || beingDragged ? ModernTheme.Text : hov ? ModernTheme.TextNormal : ModernTheme.Muted;
                    bool showInvite = (hov || sel) && !_dragging;
                    if (unread) ModernTheme.FillRound(g, Color.White, new RectangleF(-4, r.Y + r.Height / 2f - 4, 8, 8), 4);
                    int badgeW = 0;
                    if (mentions > 0 && !showInvite)
                    {
                        var text = mentions > 99 ? "99+" : mentions.ToString();
                        badgeW = Math.Max(16, TextRenderer.MeasureText(text, ModernTheme.Bold(8f)).Width + 6);
                        var br = new Rectangle(r.Right - badgeW - 8, r.Y + (r.Height - (cosmic ? 20 : 16)) / 2, badgeW, cosmic ? 20 : 16);
                        ModernTheme.FillRound(g, cosmic ? ModernTheme.Accent : ModernTheme.Red, br, br.Height / 2f);   // v7.05: contador no destaque
                        ModernTheme.DrawCenter(g, text, ModernTheme.Bold(8f), br, cosmic ? ModernTheme.AccentText : Color.White);
                        badgeW += 8;
                    }
                    if (voice && RoomStart(c.Id) is DateTime since)   // v7.87: cronômetro da sala
                    {
                        var clockText = Clock(since);
                        var clockFont = ModernTheme.F(8.5f);
                        int clockW = TextRenderer.MeasureText(clockText, clockFont).Width + 8;
                        var clockRect = new Rectangle(r.Right - clockW - 8 - badgeW - (showInvite ? 28 : 0), r.Y + (r.Height - 18) / 2, clockW, 18);
                        ModernTheme.FillRound(g, Color.FromArgb(40, 35, 165, 90), clockRect, 6);
                        ModernTheme.DrawCenter(g, clockText, clockFont, clockRect, Color.FromArgb(91, 227, 154));
                        badgeW += clockW + 6;
                    }
                    ModernTheme.DrawText(g, c.Name, sel || unread ? ModernTheme.Semibold(11f) : ModernTheme.F(11f), new Rectangle(r.X + 34, r.Y, r.Width - (showInvite ? 68 : 40) - badgeW, r.Height), nameColor);
                    if (showInvite)
                        ModernTheme.DrawCenter(g, ModernTheme.Glyph.AddFriend, ModernTheme.Icon(11f), InviteRect(r), hov && _hoverInvite ? ModernTheme.Text : ModernTheme.Interactive);
                    break;
                }
                case RowKind.VoiceUser:
                {
                    var u = row.User!;
                    if (beingDragged) ModernTheme.FillRound(g, ModernTheme.Selected, r, 4);
                    else if (hov) ModernTheme.FillRound(g, ModernTheme.Hover, r, 4);
                    var av = new Rectangle(r.X + 4, r.Y + 3, 24, 24);
                    if (u.Speaking && cosmic)   // v7.05: anel de sonar (destaque + halo)
                    {
                        using (var halo = new SolidBrush(ModernTheme.Ring)) g.FillEllipse(halo, av.X - 6, av.Y - 6, av.Width + 12, av.Height + 12);
                        using (var gap = new SolidBrush(hov || beingDragged ? ModernTheme.Hover : ModernTheme.Panel)) g.FillEllipse(gap, av.X - 3, av.Y - 3, av.Width + 6, av.Height + 6);
                    }
                    Avatar.Draw(g, av, u.Name, u.Seed, u.AvatarUrl);
                    if (u.Speaking) { using var ring = new Pen(cosmic ? ModernTheme.Accent : ModernTheme.Green, 2f); g.DrawEllipse(ring, av.X - 2, av.Y - 2, av.Width + 3, av.Height + 3); }
                    bool showMute = u.Muted || u.ServerMuted, showDeaf = u.Deafened || u.ServerDeafened;
                    int badges = (u.Streaming ? 44 : 0) + (u.Video ? 20 : 0) + (showMute ? 20 : 0) + (showDeaf ? 20 : 0) + (u.Hot ? 20 : 0);
                    var game = Activities.Of(u.UserId);   // v5.1: ícone do jogo ao lado do nome
                    int nameMax = r.Width - 40 - badges - (game != null ? 20 : 0) - (u.Mobile ? 18 : 0);
                    ModernTheme.DrawText(g, u.Name, ModernTheme.F(10f), new Rectangle(r.X + 34, r.Y, nameMax, r.Height), u.Speaking || hov ? ModernTheme.TextNormal : ModernTheme.Muted);
                    if (game != null || u.Mobile)
                    {
                        int nw = Math.Min(nameMax, TextRenderer.MeasureText(u.Name, ModernTheme.F(10f), new Size(nameMax, r.Height), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis).Width);
                        int ix = r.X + 34 + nw + 4;
                        if (u.Mobile) { ModernTheme.DrawCenter(g, ModernTheme.Glyph.Phone, ModernTheme.Icon(10f), new Rectangle(ix, r.Y, 16, r.Height), ModernTheme.Muted); ix += 18; }   // v6.41: no celular
                        if (game != null) Activities.DrawIcon(g, game, new Rectangle(ix, r.Y + (r.Height - 16) / 2, 16, 16));
                    }
                    int gx = r.Right - 22;
                    if (u.Streaming)
                    {
                        var live = new Rectangle(r.Right - 42, r.Y + 8, 38, 15);
                        ModernTheme.FillRound(g, ModernTheme.Red, live, 4);
                        ModernTheme.DrawCenter(g, "AO VIVO", ModernTheme.Bold(6.5f), live, Color.White);
                        gx -= 44;
                    }
                    if (u.Hot) { ModernTheme.DrawCenter(g, "⚠", ModernTheme.F(10f), new Rectangle(gx, r.Y, 18, r.Height), ModernTheme.Yellow); gx -= 20; }   // v6.39: PC no limite
                    if (u.Video) { ModernTheme.DrawCenter(g, ModernTheme.Glyph.Video, ModernTheme.Icon(10f), new Rectangle(gx, r.Y, 18, r.Height), ModernTheme.Interactive); gx -= 20; }
                    // servidor (moderador) = vermelho; o próprio usuário = cinza, como no Discord
                    if (showDeaf) { ModernTheme.DrawCenter(g, ModernTheme.Glyph.Headphone, ModernTheme.Icon(10f), new Rectangle(gx, r.Y, 18, r.Height), u.ServerDeafened ? ModernTheme.Red : ModernTheme.Interactive); gx -= 20; }
                    if (showMute) ModernTheme.DrawCenter(g, ModernTheme.Glyph.MicOff, ModernTheme.Icon(10f), new Rectangle(gx, r.Y, 18, r.Height), u.ServerMuted ? ModernTheme.Red : ModernTheme.Interactive);
                    if (u.Dropping) { using var veil = new SolidBrush(Color.FromArgb(160, hov ? ModernTheme.Hover : ModernTheme.Panel)); g.FillRectangle(veil, r); }   // v7.37: caiu, esperando voltar
                    if (beingDragged) { using var veil = new SolidBrush(Color.FromArgb(150, ModernTheme.Panel)); g.FillRectangle(veil, r); }   // v7.87: o lugar de origem fica apagado enquanto o cartão está no ar
                    break;
                }
            }
        }
        // linha azul onde o item vai cair
        if (_dragging && _dropY >= 0)
        {
            ModernTheme.FillRound(g, ModernTheme.Accent, new RectangleF(_dropIndent, _dropY - 1, Width - _dropIndent - 8, 3), 1.5f);
            using var dot = new SolidBrush(ModernTheme.Accent);
            g.FillEllipse(dot, _dropIndent - 3, _dropY - 4, 8, 8);
        }
        g.ResetTransform();
        if (_dragging && _pressUser != null) DrawGhost(g, _pressUser, GhostRect(), 235);
        else if (_flyUser != null)
        {
            double t = Math.Clamp((Environment.TickCount64 - _flyStart) / (double)FlyMs, 0, 1);
            double k = 1 - Math.Pow(1 - t, 3);   // desacelera ao chegar
            float x = (float)(_flyFrom.X + (_flyTo.X - _flyFrom.X) * k), y = (float)(_flyFrom.Y + (_flyTo.Y - _flyFrom.Y) * k);
            float w = _flyFrom.Width, h = _flyFrom.Height;
            if (!_flyBack) { float s = (float)(1 - 0.3 * k); x += w * (1 - s) / 2; y += h * (1 - s) / 2; w *= s; h *= s; }   // entra na sala encolhendo e sumindo
            int alpha = _flyBack ? 235 : (int)(235 * (1 - k * 0.95));
            DrawGhost(g, _flyUser, new RectangleF(x, y, w, h), Math.Clamp(alpha, 0, 255));
        }
        DrawScrollThumb(g);
    }
}

/// <summary>Bloco verde "Voz conectada" acima do painel do usuário.</summary>
internal sealed class VoiceStatusPanel : Panel
{
    readonly Label _status = new() { Text = "Voz conectada", AutoSize = false, ForeColor = ModernTheme.Green, BackColor = Color.Transparent };
    readonly LinkLabel _where = new() { AutoSize = false, BackColor = Color.Transparent, LinkBehavior = LinkBehavior.HoverUnderline, AutoEllipsis = true };
    readonly Label _signal = new() { Text = ModernTheme.Glyph.Signal, AutoSize = false, ForeColor = ModernTheme.Green, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleCenter };
    readonly IconButton _hangup = new(ModernTheme.Glyph.HangUp, "Desconectar") { GlyphSize = 14f, HoverColor = ModernTheme.Text, HoverBack = ModernTheme.Selected };
    readonly IconButton _phone = new(ModernTheme.Glyph.Phone, "Usar o celular como câmera") { GlyphSize = 13f, HoverColor = ModernTheme.Text, HoverBack = ModernTheme.Selected };   // v6.31
    readonly IconButton _screenCam = new(ModernTheme.Glyph.Screen, "Transmitir tela + câmera no canto (câmera do PC ou do celular)") { GlyphSize = 13f, HoverColor = ModernTheme.Text, HoverBack = ModernTheme.Selected };   // v6.34

    readonly IconButton _games = new(ModernTheme.Glyph.Game, "Jogar com a sala") { GlyphSize = 13f, HoverColor = ModernTheme.Text, HoverBack = ModernTheme.Selected, Visible = false };   // v7.45
    readonly IconButton _addPerson = new(ModernTheme.Glyph.AddFriend, "Adicionar pessoa à chamada") { GlyphSize = 13f, HoverColor = ModernTheme.Text, HoverBack = ModernTheme.Selected, Visible = false };   // v7.39
    public event Action? ReturnClicked, DisconnectClicked, PhoneCamClicked, ScreenCamClicked, AddPersonClicked, GamesClicked;
    /// <summary>v6.44: botão direito na tela + câmera → "Laboratório: tela nativa (teste)".</summary>
    public event Action? NativeLabClicked;
    public event Action? NativeVoiceLabClicked;   // v7.92: motor nativo de voz (Rust), teste
    public event Action<bool>? NativeVoiceRoomsToggled;   // v7.92: ligou/desligou a voz nativa nas salas (vale ao entrar de novo)

    public VoiceStatusPanel()
    {
        Dock = DockStyle.Bottom; Height = 56; BackColor = ModernTheme.Cosmic ? ModernTheme.Rail : ModernTheme.UserBar; Visible = false;   // v7.05
        _status.Font = ModernTheme.Semibold(10f); _signal.Font = ModernTheme.Icon(12f);
        _where.Font = ModernTheme.F(9f); _where.LinkColor = _where.ActiveLinkColor = _where.VisitedLinkColor = ModernTheme.Muted;
        Controls.AddRange(new Control[] { _signal, _status, _where, _games, _addPerson, _screenCam, _phone, _hangup });
        _games.Click += (_, _) => GamesClicked?.Invoke();
        _addPerson.Click += (_, _) => AddPersonClicked?.Invoke();
        _phone.Click += (_, _) => PhoneCamClicked?.Invoke();
        _screenCam.Click += (_, e) => { if (e is MouseEventArgs { Button: not MouseButtons.Left }) return; ScreenCamClicked?.Invoke(); };   // v6.46: o botão direito abria o Estúdio junto com o menu
        _screenCam.MouseUp += (_, e) =>
        {
            if (e.Button != MouseButtons.Right || NativeLabClicked == null) return;
            var m = ModernTheme.Menu(); m.MinimumSize = new Size(250, 0);
            ModernTheme.Item(m, "Laboratório: tela nativa (teste)", (_, _) => NativeLabClicked?.Invoke());
            if (NativeVoiceLabClicked != null)   // v7.92
            {
                ModernTheme.Item(m, "Laboratório: voz nativa (teste)", (_, _) => NativeVoiceLabClicked?.Invoke());
                bool on = AppSettings.Current.NativeVoiceRooms;
                ModernTheme.Item(m, (on ? "✓ " : "") + "Voz nativa nas salas", (_, _) =>
                {
                    var s = AppSettings.Current.Clone(); s.NativeVoiceRooms = !on; AppSettings.Save(s);
                    NativeVoiceRoomsToggled?.Invoke(!on);
                });
            }
            m.Show(_screenCam, e.Location);
        };
        _where.LinkClicked += (_, _) => ReturnClicked?.Invoke();
        _hangup.Click += (_, _) => DisconnectClicked?.Invoke();
        Resize += (_, _) => DoLayout(); DoLayout();
    }

    void DoLayout()
    {
        _signal.SetBounds(8, 9, 20, 20);
        int extra = (_addPerson.Visible ? 36 : 0) + (_games.Visible ? 36 : 0);   // v7.39 / v7.45
        _status.SetBounds(30, 9, Width - 152 - extra, 20);
        _where.SetBounds(10, 29, Width - 132 - extra, 18);
        _addPerson.Location = new Point(Width - 150, 12);
        _games.Location = new Point(Width - 150 - (_addPerson.Visible ? 36 : 0), 12);
        _screenCam.Location = new Point(Width - 114, 12);
        _phone.Location = new Point(Width - 78, 12);
        _hangup.Location = new Point(Width - 42, 12);
    }

    public void Show(string channel, string server) { _where.Text = $"{channel} / {server}"; Visible = true; }
    /// <summary>v7.39: ➕ só nas chamadas (a dois ou em grupo).</summary>
    public void SetAddPerson(bool on) { if (_addPerson.Visible == on) return; _addPerson.Visible = on; DoLayout(); }
    /// <summary>v7.45: 🕹️ "Jogar com a sala" (só quando há jogos ligados).</summary>
    public void SetGames(bool on) { if (_games.Visible == on) return; _games.Visible = on; DoLayout(); }

    System.Windows.Forms.Timer? _noteTimer;
    /// <summary>v5.2: aviso rápido no lugar de "Voz conectada" (ex.: "Fulano moveu você para Ausente").</summary>
    public void Note(string text, int ms = 7000)
    {
        _status.Text = text; _status.ForeColor = ModernTheme.Yellow; _status.AutoEllipsis = true;
        _noteTimer?.Dispose();
        _noteTimer = new System.Windows.Forms.Timer { Interval = ms };
        _noteTimer.Tick += (_, _) => { _noteTimer?.Dispose(); _noteTimer = null; _status.Text = "Voz conectada"; _status.ForeColor = ModernTheme.Green; };
        _noteTimer.Start();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var p = new Pen(ModernTheme.Separator);
        e.Graphics.DrawLine(p, 8, Height - 1, Width - 8, Height - 1);
    }
}

/// <summary>Painel do usuário no rodapé da barra de canais: avatar com status, nome, mic, fone e engrenagem.</summary>
internal sealed class UserPanel : Panel
{
    readonly IconButton _settings = new(ModernTheme.Glyph.Settings, "Configurações de usuário") { GlyphSize = 13f };
    readonly IconButton _deafen = new(ModernTheme.Glyph.Headphone, "Desativar áudio") { GlyphSize = 13f };
    readonly IconButton _mic = new(ModernTheme.Glyph.Mic, "Silenciar") { GlyphSize = 13f };
    readonly IconButton _studio = new(ModernTheme.Glyph.Video, "Estúdio — gravar a tela com a câmera") { GlyphSize = 13f };   // v6.26
    readonly ToolTip _tip = ModernTheme.Tooltip();
    string _name = ClientSession.Username, _status = "Online", _avatar = "";
    bool _hover;

    public event Action? MicClicked, DeafenClicked, SettingsClicked, StudioClicked;
    public event Action<Point>? ProfileClicked;

    // Mantido para compatibilidade com a v2.7.
    public IconButton Social => _settings;

    public UserPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Dock = DockStyle.Bottom; Height = ModernTheme.Cosmic ? 60 : 52; BackColor = Back;   // v7.05: 60 px na cor da barra de servidores
        foreach (var b in new[] { _mic, _deafen, _settings, _studio }) b.HoverBack = ModernTheme.Selected;
        Controls.AddRange(new Control[] { _mic, _deafen, _settings, _studio });
        _studio.Click += (_, _) => StudioClicked?.Invoke();
        _mic.Click += (_, _) => MicClicked?.Invoke();
        _deafen.Click += (_, _) => DeafenClicked?.Invoke();
        _settings.Click += (_, _) => SettingsClicked?.Invoke();
        Resize += (_, _) => DoLayout(); DoLayout();
        AvatarCache.Loaded += Invalidate;
        AvatarCache.Tick += OnAvatarTick;
    }

    static Color Back => ModernTheme.Cosmic ? ModernTheme.Rail : ModernTheme.UserBar;
    void OnAvatarTick() { if (_hover && !Motion.Reduced && AvatarCache.IsAnimated(_avatar)) Invalidate(new Rectangle(ProfileRect.X, ProfileRect.Y, 44, 44)); }   // v4.1

    void DoLayout()
    {
        int y = (Height - 32) / 2;
        _settings.Location = new Point(Width - 40, y);
        _deafen.Location = new Point(Width - 72, y);
        _mic.Location = new Point(Width - 104, y);
        _studio.Location = new Point(Width - 136, y);
    }

    public void SetUser(string displayName, string status, string? avatarUrl)
    {
        _name = string.IsNullOrWhiteSpace(displayName) ? ClientSession.Username : displayName;
        _status = status; _avatar = avatarUrl ?? ""; Invalidate();
    }

    public void SetAudio(bool micMuted, bool deafened)
    {
        _mic.Strike = micMuted || deafened; _mic.Glyph = micMuted || deafened ? ModernTheme.Glyph.MicOff : ModernTheme.Glyph.Mic;
        _deafen.Strike = deafened;
        _mic.SetTooltip(micMuted ? "Reativar microfone" : "Silenciar");
        _deafen.SetTooltip(deafened ? "Reativar áudio" : "Desativar áudio");
    }

    Rectangle ProfileRect => new(4, (Height - 44) / 2, Math.Max(40, Width - 144), 44);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        bool h = ProfileRect.Contains(e.Location);
        if (h != _hover) { _hover = h; Cursor = h ? Cursors.Hand : Cursors.Default; Invalidate(); }
        base.OnMouseMove(e);
    }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        if (ProfileRect.Contains(e.Location)) ProfileClicked?.Invoke(PointToScreen(new Point(ProfileRect.X, ProfileRect.Y)));
        base.OnMouseClick(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var pr = ProfileRect;
        if (_hover) ModernTheme.FillRound(g, ModernTheme.Selected, pr, ModernTheme.Cosmic ? 8 : 4);
        int a = ModernTheme.Cosmic ? 36 : 32;
        Avatar.Draw(g, new Rectangle(pr.X + 4, pr.Y + (pr.Height - a) / 2, a, a), _name, ClientSession.UserId, _avatar, _status, _hover ? ModernTheme.Selected : Back, animate: _hover && !Motion.Reduced);
        int tx = pr.X + a + 12;
        ModernTheme.DrawText(g, _name, ModernTheme.Semibold(10f), new Rectangle(tx, pr.Y + 4, pr.Right - tx, 18), ModernTheme.Text);
        ModernTheme.DrawText(g, _hover ? ClientSession.Username : ModernTheme.Cosmic ? CosmicStatus(_status) : ModernTheme.StatusLabel(_status), ModernTheme.F(8.5f), new Rectangle(tx, pr.Y + 22, pr.Right - tx, 16), ModernTheme.Muted);
    }

    /// <summary>v7.05: o status com as palavras da marca.</summary>
    internal static string CosmicStatus(string? st) => (st ?? "").ToLowerInvariant() switch
    {
        "online" => "em órbita", "away" => "ausente", "busy" => "não perturbe", _ => "invisível"
    };

    protected override void Dispose(bool disposing) { if (disposing) { AvatarCache.Loaded -= Invalidate; AvatarCache.Tick -= OnAvatarTick; _tip.Dispose(); } base.Dispose(disposing); }
}

/// <summary>Coluna de canais completa: cabeçalho do servidor + lista + voz conectada + painel do usuário.</summary>
internal sealed class ChannelSidebar : Panel
{
    public ServerHeader Header { get; } = new();
    public ChannelList Channels { get; } = new();
    public VoiceStatusPanel Voice { get; } = new();
    public UserPanel User { get; } = new();

    public ChannelSidebar()
    {
        Dock = DockStyle.Left; Width = ModernTheme.Cosmic ? 248 : 240; BackColor = ModernTheme.Panel;   // v7.05
        Controls.Add(Channels); Controls.Add(Voice); Controls.Add(User); Controls.Add(Header);
    }
}

// ════════════════════════════════════════════════════════════════════
//  Cabeçalho do canal (48px) com botão de mostrar/ocultar membros.
// ════════════════════════════════════════════════════════════════════
internal sealed class ChannelHeader : Panel
{
    string _name = "", _topic = "", _prefix = "#";
    bool _voice, _hasChannel;
    public IconButton MembersToggle { get; } = new(ModernTheme.Glyph.People, "Mostrar lista de membros") { GlyphSize = 14f, Active = true };
    /// <summary>v3.1: "Iniciar chamada de voz" nas DMs.</summary>
    public IconButton CallButton { get; } = new("\uE717", "Iniciar chamada de voz") { GlyphSize = 14f, Visible = false };
    /// <summary>v3.3: mensagens fixadas e campo de busca (como no canto direito do Discord).</summary>
    public IconButton PinsButton { get; } = new("\uE718", "Mensagens fixadas") { GlyphSize = 14f, Visible = false };
    public InputBox Search { get; } = new(ModernTheme.Cosmic ? "Buscar no abismo" : "Buscar") { Visible = false };   // v7.05
    /// <summary>v6.24: canal de TV — alterna entre a TV e o chat do canal.</summary>
    public IconButton TvToggle { get; } = new(ModernTheme.Glyph.Tv, "Ver a TV") { GlyphSize = 14f, Visible = false };
    readonly Label _searchIcon = new() { Text = ModernTheme.Glyph.Search, Font = ModernTheme.Icon(9f), ForeColor = ModernTheme.Muted, AutoSize = false, Size = new Size(18, 18), TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand };
    public event Action<string>? SearchSubmitted;
    public event Action? SearchCleared;
    int _rightEdge;

    public ChannelHeader()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Dock = DockStyle.Top; Height = ModernTheme.Cosmic ? 56 : 48; BackColor = ModernTheme.Bg;   // v7.05
        MembersToggle.HoverBack = ModernTheme.Bg; MembersToggle.GlyphColor = ModernTheme.Interactive;
        CallButton.HoverBack = ModernTheme.Bg;
        PinsButton.HoverBack = ModernTheme.Bg; PinsButton.GlyphColor = ModernTheme.Interactive;
        TvToggle.HoverBack = ModernTheme.Bg; TvToggle.GlyphColor = ModernTheme.AccentLight;
        Search.Fill = ModernTheme.Cosmic ? ModernTheme.Panel : ModernTheme.Rail; Search.Height = SearchH; Search.LeftInset = ModernTheme.Cosmic ? 12 : 8;
        if (ModernTheme.Cosmic) Search.Radius = 10;   // v7.05: "Buscar no abismo"
        Search.Box.Font = ModernTheme.F(9.5f);
        _searchIcon.BackColor = Search.Fill;
        Search.SetTrailing(_searchIcon);
        _searchIcon.Click += (_, _) => { if (Search.Text.Length > 0) { Search.Text = ""; SearchCleared?.Invoke(); } else Search.Box.Focus(); };
        Search.Box.TextChanged += (_, _) => _searchIcon.Text = Search.Text.Length > 0 ? ModernTheme.Glyph.Close : ModernTheme.Glyph.Search;
        Search.Box.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; var q = Search.Text.Trim(); if (q.Length > 0) SearchSubmitted?.Invoke(q); }
            else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; Search.Text = ""; SearchCleared?.Invoke(); }
        };
        Search.Box.GotFocus += (_, _) => { if (Search.Width < 240) { Search.Width = 240; LayoutButtons(); } };
        Search.Box.LostFocus += (_, _) => { if (Search.Text.Length == 0 && Search.Width != SearchW) { Search.Width = SearchW; LayoutButtons(); } };
        Search.Width = SearchW;
        Controls.Add(MembersToggle); Controls.Add(CallButton); Controls.Add(PinsButton); Controls.Add(Search); Controls.Add(TvToggle);
        Resize += (_, _) => LayoutButtons();
    }

    static int SearchW => ModernTheme.Cosmic ? 200 : 160;
    static int SearchH => ModernTheme.Cosmic ? 34 : 28;
    /// <summary>Encaixa da direita para a esquerda: busca, membros, fixadas, chamada.</summary>
    void LayoutButtons()
    {
        int x = Width - (ModernTheme.Cosmic ? 20 : 12);
        if (Search.Visible) { Search.SetBounds(x - Search.Width, (Height - SearchH) / 2, Search.Width, SearchH); x -= Search.Width + 8; }
        foreach (var b in new[] { MembersToggle, PinsButton, CallButton, TvToggle })
        {
            if (!b.Visible) continue;
            b.Location = new Point(x - b.Width, (Height - b.Height) / 2); x -= b.Width + 8;
        }
        _rightEdge = x;
        Invalidate();
    }

    /// <summary>v3.3: mostra busca e fixadas (canais de texto e DMs) ou esconde (salas de voz).</summary>
    public void SetTools(bool search, bool pins)
    {
        Search.Visible = search; PinsButton.Visible = pins;
        if (!search) Search.Text = "";
        LayoutButtons();
    }

    /// <summary>v6.24: mostra o botão TV/chat (canal de TV). showingTv = a TV está na tela (o botão leva ao chat).</summary>
    public void SetTvToggle(bool visible, bool showingTv)
    {
        TvToggle.Visible = visible;
        TvToggle.Glyph = showingTv ? ModernTheme.Glyph.Message : ModernTheme.Glyph.Tv;
        TvToggle.SetTooltip(showingTv ? "Ver o chat do canal" : "Ver a TV");
        LayoutButtons();
    }

    public void SetPinsActive(bool active) { PinsButton.GlyphColor = active ? ModernTheme.Text : ModernTheme.Interactive; PinsButton.Invalidate(); }

    public void SetSearchPlaceholder(string text) => Search.Box.PlaceholderText = text;

    public void SetChannel(string name, bool voice, string topic = "", string prefix = "#")
    {
        _name = name; _voice = voice; _topic = topic; _prefix = prefix; _hasChannel = true; Invalidate();
    }

    public void Clear(string text) { _name = text; _topic = ""; _hasChannel = false; Invalidate(); }

    /// <summary>v3.1: em DMs mostra o botão de chamada e esconde o botão de membros.</summary>
    public void SetMode(bool dm, bool showMembersToggle = true)
    {
        CallButton.Visible = dm;
        MembersToggle.Visible = !dm && showMembersToggle;
        LayoutButtons();
    }

    public void SetMembersVisible(bool visible)
    {
        MembersToggle.Active = false;
        MembersToggle.GlyphColor = visible ? ModernTheme.Text : ModernTheme.Interactive;
        MembersToggle.SetTooltip(visible ? "Ocultar lista de membros" : "Mostrar lista de membros");
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(ModernTheme.Bg);
        bool cosmic = ModernTheme.Cosmic;
        int x = cosmic ? 20 : 16;
        if (_hasChannel)
        {
            if (_voice) ModernTheme.DrawCenter(g, ModernTheme.Glyph.Volume, ModernTheme.Icon(14f), new Rectangle(x, 0, 24, Height - 1), ModernTheme.Muted);
            else if (_prefix == "tv") ModernTheme.DrawCenter(g, ModernTheme.Glyph.Tv, ModernTheme.Icon(14f), new Rectangle(x, 0, 24, Height - 1), ModernTheme.Muted);   // v6.24
            else ModernTheme.DrawCenter(g, _prefix, ModernTheme.F(17f), new Rectangle(x, 0, 24, Height - 1), ModernTheme.Muted);
            x += 30;
        }
        var nameFont = cosmic ? ModernTheme.Bold(12f) : ModernTheme.Semibold(11.5f);
        var w = TextRenderer.MeasureText(_name, nameFont).Width;
        int right = _rightEdge > 0 ? _rightEdge : Width - 60;
        ModernTheme.DrawText(g, _name, nameFont, new Rectangle(x, 0, Math.Max(0, Math.Min(w + 4, right - x - 8)), Height - 1), _hasChannel ? ModernTheme.Text : ModernTheme.Muted);
        x += w + 10;
        if (_topic.Length > 0 && x < right - 60)
        {
            if (cosmic) ModernTheme.DrawText(g, "· " + _topic, ModernTheme.F(10.5f), new Rectangle(x, 0, right - x - 8, Height - 1), ModernTheme.Muted);   // v7.05
            else
            {
                using (var sep = new Pen(ModernTheme.Separator)) g.DrawLine(sep, x, 16, x, Height - 17);
                ModernTheme.DrawText(g, _topic, ModernTheme.F(10f), new Rectangle(x + 10, 0, right - x - 18, Height - 1), ModernTheme.Muted);
            }
        }
        using var line = new Pen(cosmic ? ModernTheme.Separator : ModernTheme.Divider);
        g.DrawLine(line, 0, Height - 1, Width, Height - 1);
    }
}

// ════════════════════════════════════════════════════════════════════
//  Lista de membros agrupada por cargo/status, com avatar e presença.
// ════════════════════════════════════════════════════════════════════
internal sealed class MemberSidebar : ScrollCanvas
{
    sealed record Row(Rectangle Rect, string? Header, MemberItem? Member);
    readonly List<Row> _rows = new();
    List<MemberItem> _members = new();
    int? _hover;
    string _empty = "Selecione um servidor para ver os membros.";

    public event Action<MemberItem, Point>? MemberContextRequested;
    /// <summary>v3.8: clique esquerdo abre o cartão de perfil; o direito, o menu.</summary>
    public event Action<MemberItem, Point>? MemberClicked;
    /// <summary>v3.4: cor do nome vinda dos cargos personalizados.</summary>
    public Func<MemberItem, Color>? NameColor { get; set; }
    /// <summary>v3.4: cargo com "Exibir separado" (título e posição) ou null.</summary>
    public Func<MemberItem, (string Title, int Rank)?>? HoistGroup { get; set; }

    public MemberSidebar()
    {
        Dock = DockStyle.Right; Width = ModernTheme.Cosmic ? 220 : 240; BackColor = ModernTheme.Panel;   // v7.05
        Resize += (_, _) => Build();
        AvatarCache.Loaded += Invalidate;
        Activities.Changed += Invalidate;   // v5.1
        AvatarCache.Tick += OnAvatarTick;
        ItemArt.Loaded += Invalidate;   // v7.13: molduras do Arsenal
    }

    /// <summary>v7.13: a pessoa trocou de item (moldura, nome…) — a lista muda na hora.</summary>
    public void SetDeco(int userId, ItemDeco? deco)
    {
        var i = _members.FindIndex(m => m.UserId == userId);
        if (i < 0) return;
        _members[i] = _members[i] with { Deco = deco };
        Build(); Invalidate();
    }

    /// <summary>v4.1: avatar animado toca na linha com o mouse em cima.</summary>
    void OnAvatarTick()
    {
        if (!Motion.Reduced && _hover is int i && i < _rows.Count && _rows[i].Member is MemberItem m && AvatarCache.IsAnimated(m.AvatarUrl))
            Invalidate(new Rectangle(_rows[i].Rect.X, _rows[i].Rect.Y - ScrollY, 48, _rows[i].Rect.Height));
    }

    public IReadOnlyList<MemberItem> Members => _members;

    public void SetMembers(IEnumerable<MemberItem> members, string? empty = null)
    {
        _members = members.ToList();
        if (empty != null) _empty = empty;
        Build(); Invalidate();
    }

    public void SetStatus(int userId, string status)
    {
        var i = _members.FindIndex(m => m.UserId == userId);
        if (i < 0) return;
        _members[i] = _members[i] with { Status = status };
        Build(); Invalidate();
    }

    static bool IsOffline(MemberItem m) => m.Status.Equals("Offline", StringComparison.OrdinalIgnoreCase);

    void Build()
    {
        _rows.Clear();
        int y = 8, w = Width - 16;
        void group(string title, IEnumerable<MemberItem> items)
        {
            var list = items.OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (list.Count == 0) return;
            _rows.Add(new Row(new Rectangle(0, y, Width, 40), $"{title} — {list.Count}", null)); y += 40;
            foreach (var m in list) { _rows.Add(new Row(new Rectangle(8, y, w, 42), null, m)); y += 44; }
        }
        // v3.4: cargos personalizados "exibidos separadamente" vêm primeiro, do mais alto para o mais baixo
        var online = _members.Where(m => !IsOffline(m)).ToList();
        var hoisted = online.Select(m => (Member: m, Group: HoistGroup?.Invoke(m))).Where(x => x.Group != null).ToList();
        foreach (var g in hoisted.GroupBy(x => x.Group!.Value.Title).OrderByDescending(g => g.First().Group!.Value.Rank))
            group(g.Key.ToUpperInvariant(), g.Select(x => x.Member));
        var placed = hoisted.Select(x => x.Member.UserId).ToHashSet();
        if (ModernTheme.Cosmic)   // v7.05: "EM ÓRBITA" e "NO FUNDO" (a cor do nome continua mostrando o cargo)
        {
            group("EM ÓRBITA", online.Where(m => !placed.Contains(m.UserId)));
            group("NO FUNDO", _members.Where(IsOffline));
        }
        else
        {
            foreach (var role in new[] { "Owner", "Admin", "Moderator", "Member" })
                group(ModernTheme.RoleGroup(role), online.Where(m => !placed.Contains(m.UserId) && m.Role.Equals(role, StringComparison.OrdinalIgnoreCase)));
            group("OFFLINE", _members.Where(IsOffline));
        }
        ContentHeight = y + 8;
        ClampScroll();
    }

    int? HitIndex(Point p)
    {
        var q = new Point(p.X, p.Y + ScrollY);
        for (int i = 0; i < _rows.Count; i++) if (_rows[i].Member != null && _rows[i].Rect.Contains(q)) return i;
        return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var i = HitIndex(e.Location);
        if (i != _hover) { _hover = i; Cursor = i != null ? Cursors.Hand : Cursors.Default; Invalidate(); }
        base.OnMouseMove(e);
    }
    protected override void OnMouseLeave(EventArgs e) { _hover = null; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        var i = HitIndex(e.Location);
        if (i != null)
        {
            var m = _rows[i.Value].Member!;
            var r = _rows[i.Value].Rect;
            if (e.Button == MouseButtons.Left && MemberClicked != null) MemberClicked(m, PointToScreen(new Point(r.Left, r.Top - ScrollY + r.Height / 2)));
            else MemberContextRequested?.Invoke(m, PointToScreen(e.Location));
        }
        base.OnMouseClick(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(ModernTheme.Panel);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (_rows.Count == 0)
        {
            ModernTheme.DrawText(g, _empty, ModernTheme.F(10f), new Rectangle(16, 16, Width - 32, 60), ModernTheme.Muted, TextFormatFlags.WordBreak | TextFormatFlags.Top | TextFormatFlags.Left);
            return;
        }
        g.TranslateTransform(0, -ScrollY);
        for (int i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i]; var r = row.Rect;
            if (row.Header != null)
            {
                ModernTheme.DrawText(g, ModernTheme.Cosmic ? string.Join("\u200A", row.Header.ToCharArray()) : row.Header, ModernTheme.Bold(ModernTheme.Cosmic ? 7.75f : 8.25f), new Rectangle(16, r.Y + 18, Width - 32, 20), ModernTheme.Muted);
                continue;
            }
            var m = row.Member!;
            bool hov = _hover == i, off = IsOffline(m);
            var back = hov ? ModernTheme.Hover : ModernTheme.Panel;
            if (hov) ModernTheme.FillRound(g, back, r, ModernTheme.Cosmic ? 8 : 4);
            var av = new Rectangle(r.X + 8, r.Y + 5, 32, 32);
            Avatar.Draw(g, av, m.Name, m.UserId, m.AvatarUrl, off ? null : m.Status, back, animate: hov && !Motion.Reduced);
            ItemArt.DrawFrame(g, m.Deco?.Frame, av);   // v7.13: moldura do Arsenal
            var nameColor = ItemArt.NameColor(m.Deco?.Name) ?? NameColor?.Invoke(m) ?? ModernTheme.RoleColor(m.Role);
            if (off && !hov)
            {
                using var veil = new SolidBrush(Color.FromArgb(150, ModernTheme.Panel));
                g.FillEllipse(veil, av);
                nameColor = ModernTheme.Blend(nameColor, ModernTheme.Panel, .55f);
            }
            var game = off ? null : Activities.Of(m.UserId);   // v5.1: jogando agora
            var st = (m.Status ?? "").ToLowerInvariant();
            if (game == null && ModernTheme.Cosmic && !off && st is "away" or "busy")   // v7.05: "ausente" / "não perturbe" embaixo do nome
            {
                ModernTheme.DrawText(g, m.Name, ModernTheme.Semibold(10.5f), new Rectangle(r.X + 50, r.Y + 2, r.Width - 56, 20), nameColor);
                ModernTheme.DrawText(g, UserPanel.CosmicStatus(m.Status), ModernTheme.F(8.5f), new Rectangle(r.X + 50, r.Y + 21, r.Width - 56, 18), ModernTheme.Muted);
                continue;
            }
            if (game == null) { ModernTheme.DrawText(g, m.Name, ModernTheme.Semibold(10.5f), new Rectangle(r.X + 50, r.Y, r.Width - 56, r.Height), nameColor); continue; }
            int maxW = r.Width - 56 - 20;
            ModernTheme.DrawText(g, m.Name, ModernTheme.Semibold(10.5f), new Rectangle(r.X + 50, r.Y + 2, maxW, 20), nameColor);
            int nw = Math.Min(maxW, TextRenderer.MeasureText(m.Name, ModernTheme.Semibold(10.5f), new Size(maxW, 20), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis).Width);
            Activities.DrawIcon(g, game, new Rectangle(r.X + 50 + nw + 4, r.Y + 4, 16, 16));
            ModernTheme.DrawText(g, (ModernTheme.Cosmic ? "jogando " : "Jogando ") + game.Name, ModernTheme.F(8.5f), new Rectangle(r.X + 50, r.Y + 21, r.Width - 56, 18), ModernTheme.Cosmic ? ModernTheme.Accent : ModernTheme.Muted);
        }
        g.ResetTransform();
        DrawScrollThumb(g);
    }

    protected override void Dispose(bool disposing) { if (disposing) { AvatarCache.Loaded -= Invalidate; AvatarCache.Tick -= OnAvatarTick; Activities.Changed -= Invalidate; ItemArt.Loaded -= Invalidate; } base.Dispose(disposing); }
}

// ════════════════════════════════════════════════════════════════════
//  Barra de progresso de upload/download acima do composer.
// ════════════════════════════════════════════════════════════════════
internal sealed class TransferBar : Control
{
    string _text = "";
    int _value;

    public TransferBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Dock = DockStyle.Bottom; Height = 62; Visible = false; BackColor = ModernTheme.Bg;
    }

    public void SetProgress(string text, int value) { _text = text; _value = Math.Clamp(value, 0, 100); Visible = true; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(ModernTheme.Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var card = new Rectangle(16, 6, Width - 32, Height - 10);
        ModernTheme.FillRound(g, ModernTheme.Panel, card, 8);
        ModernTheme.DrawCenter(g, ModernTheme.Glyph.Upload, ModernTheme.Icon(16f), new Rectangle(card.X + 10, card.Y, 32, card.Height), ModernTheme.Interactive);
        ModernTheme.DrawText(g, _text, ModernTheme.F(10f), new Rectangle(card.X + 50, card.Y + 6, card.Width - 110, 20), ModernTheme.TextNormal);
        ModernTheme.DrawText(g, $"{_value}%", ModernTheme.Semibold(10f), new Rectangle(card.Right - 56, card.Y + 6, 46, 20), ModernTheme.Muted, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        var track = new RectangleF(card.X + 50, card.Y + 32, card.Width - 64, 6);
        ModernTheme.FillRound(g, ModernTheme.Rail, track, 3);
        if (_value > 0) ModernTheme.FillRound(g, ModernTheme.Accent, track with { Width = Math.Max(6, track.Width * _value / 100f) }, 3);
    }
}

// ════════════════════════════════════════════════════════════════════
//  Composer: campo arredondado #383A40 com "+" interno e altura automática.
// ════════════════════════════════════════════════════════════════════
internal sealed class Composer : Panel
{
    readonly Panel _box = new();
    readonly IconButton _attach = new(ModernTheme.Glyph.Add, "Enviar arquivo", 28) { GlyphSize = 11f };
    readonly IconButton _emoji = new("\uE76E", "Emojis", 28) { GlyphSize = 13f };   // v5.7: emojis (inclui os do servidor)
    readonly IconButton _sticker = new("\uE8EC", "Figurinhas", 28) { GlyphSize = 13f };   // v7.68: figurinhas
    readonly IconButton _mic = new(ModernTheme.Glyph.Mic, "Mensagem de áudio (dá para escolher \"temporário\" antes de enviar)", 28) { GlyphSize = 12f, Visible = false };   // v6.21
    /// <summary>v7.05: botão "Enviar" no destaque (desenho Mergulho Cósmico).</summary>
    readonly IconButton _send = new("\uE724", "Enviar (Enter)", 34) { GlyphSize = 12f, Visible = ModernTheme.Cosmic };
    /// <summary>v6.21: clicou no 🎙 (gravar mensagem de áudio).</summary>
    public event Action? VoiceRequested;
    /// <summary>v6.21: mostra o botão de áudio (só onde o envio de áudio está ligado).</summary>
    public bool VoiceButton { get => _mic.Visible; set { _mic.Visible = value; LayoutBox(); } }
    public TextBox Input { get; } = new() { BorderStyle = BorderStyle.None, Multiline = true, AcceptsReturn = true, WordWrap = true };
    /// <summary>v5.7: clicou no botão de emojis (o controle serve de âncora para o menu).</summary>
    public event Action<Control>? EmojiRequested;
    /// <summary>v7.68: botão de figurinhas.</summary>
    public event Action<Control>? StickerRequested;

    public event Action<string>? SendRequested;
    public event Action? AttachRequested;
    /// <summary>v3.3: Ctrl+V com imagem/arquivos na área de transferência (devolve true se tratou).</summary>
    public Func<bool>? PasteHandler { get; set; }
    /// <summary>v3.3: arquivos arrastados para o campo de mensagem.</summary>
    public event Action<List<string>>? FilesDropped;
    // v3.2: "Respondendo a ..." e seta para cima para editar a última mensagem
    public event Action? ReplyCancelled, EditLastRequested;
    readonly ReplyBar _reply = new();
    public bool Replying => _reply.Visible;

    public Composer()
    {
        bool cosmic = ModernTheme.Cosmic;
        Dock = DockStyle.Bottom; BackColor = ModernTheme.Bg; Padding = cosmic ? new Padding(24, 0, 24, 22) : new Padding(16, 0, 16, 22);
        _box.Dock = DockStyle.Fill; _box.BackColor = ModernTheme.Bg;
        _box.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            ModernTheme.FillRound(e.Graphics, ModernTheme.Input, new RectangleF(0, 0, _box.Width - 1, _box.Height - 1), cosmic ? 14 : 8);
            if (cosmic)   // v7.05: cantos de 14 com contorno fino
            {
                using var path = ModernTheme.RoundRect(new RectangleF(.5f, .5f, _box.Width - 2, _box.Height - 2), 14);
                using var pen = new Pen(ModernTheme.Separator, 1f);
                e.Graphics.DrawPath(pen, path);
            }
        };
        _box.Resize += (_, _) => { _box.Invalidate(); LayoutBox(); };
        Input.BackColor = ModernTheme.Input; Input.ForeColor = ModernTheme.TextNormal; Input.Font = ModernTheme.F(11f);
        _attach.Back = ModernTheme.Input; _attach.HoverBack = ModernTheme.Selected; _attach.GlyphColor = ModernTheme.Interactive;
        _emoji.Back = ModernTheme.Input; _emoji.HoverBack = ModernTheme.Selected; _emoji.GlyphColor = ModernTheme.Interactive;
        _sticker.Back = ModernTheme.Input; _sticker.HoverBack = ModernTheme.Selected; _sticker.GlyphColor = ModernTheme.Interactive;
        _mic.Back = ModernTheme.Input; _mic.HoverBack = ModernTheme.Selected; _mic.GlyphColor = ModernTheme.Interactive;
        if (cosmic)
        {
            _attach.Fill = ModernTheme.Muted; _attach.GlyphColor = ModernTheme.Input; _attach.HoverColor = ModernTheme.Input; _attach.HoverBack = ModernTheme.Text; _attach.Radius = 14; _attach.GlyphSize = 10f;
            _send.Back = ModernTheme.Input; _send.Fill = ModernTheme.Accent; _send.HoverBack = ModernTheme.AccentHover; _send.GlyphColor = ModernTheme.AccentText; _send.HoverColor = ModernTheme.AccentText; _send.Radius = 10;
            _send.Click += (_, _) => { if (Input.ReadOnly) return; var t = Input.Text.Trim(); if (t.Length > 0) SendRequested?.Invoke(t); Input.Focus(); };
        }
        _box.Controls.Add(Input); _box.Controls.Add(_attach); _box.Controls.Add(_emoji); _box.Controls.Add(_sticker); _box.Controls.Add(_mic); _box.Controls.Add(_send);
        _mic.Click += (_, _) => { if (!Input.ReadOnly) VoiceRequested?.Invoke(); };
        _emoji.Click += (_, _) => { if (!Input.ReadOnly) EmojiRequested?.Invoke(_emoji); };
        _sticker.Click += (_, _) => { if (!Input.ReadOnly) StickerRequested?.Invoke(_sticker); };
        Controls.Add(_box); Controls.Add(_reply);
        _reply.Closed += () => { HideReply(); ReplyCancelled?.Invoke(); };
        Input.KeyDown += (_, e) =>
        {
            if (Mentions?.Open == true && e.KeyCode is Keys.Enter or Keys.Tab or Keys.Up or Keys.Down or Keys.Escape) return;   // v6.60: a lista de "@" cuida
            if (e.KeyCode == Keys.Enter && !e.Shift)
            {
                e.SuppressKeyPress = true;
                var t = Input.Text.Trim();
                if (t.Length > 0) SendRequested?.Invoke(t);
            }
            else if (e.KeyCode == Keys.Up && Input.TextLength == 0) { e.SuppressKeyPress = true; EditLastRequested?.Invoke(); }
            else if (((e.Control && e.KeyCode == Keys.V) || (e.Shift && e.KeyCode == Keys.Insert)) && PasteHandler?.Invoke() == true) { e.Handled = true; e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Escape && _reply.Visible) { e.SuppressKeyPress = true; HideReply(); ReplyCancelled?.Invoke(); }
        };
        Input.TextChanged += (_, _) => Grow();
        _attach.Click += (_, _) => AttachRequested?.Invoke();
        Height = MinBox + Padding.Vertical;
        foreach (var c in new Control[] { this, _box, Input }) HookDrop(c);
    }

    void HookDrop(Control c)
    {
        c.AllowDrop = true;
        c.DragEnter += (_, e) => { if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true && !Input.ReadOnly) e.Effect = DragDropEffects.Copy; };
        c.DragDrop += (_, e) => { if (e.Data?.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0) FilesDropped?.Invoke(files.ToList()); };
    }

    /// <summary>v6.60: lista de "@" (quem tem acesso ao canal). Ligada uma vez pela janela principal.</summary>
    public MentionPopup? Mentions { get; private set; }
    public void EnableMentions(Func<int> channel, Func<int, Task<List<MentionUser>>> loader) => Mentions ??= new MentionPopup(Input, channel, loader);

    public void SetPlaceholder(string text, bool enabled, bool attach = true)
    {
        if (ModernTheme.Cosmic && text.StartsWith("Conversar em ", StringComparison.Ordinal)) text = "Mandar um sinal para " + text[13..];   // v7.05
        _send.Enabled = enabled;
        Input.PlaceholderText = text; Input.ReadOnly = !enabled; Input.TabStop = enabled; _attach.Enabled = enabled && attach; _attach.Visible = attach; Input.BackColor = ModernTheme.Input;
        _mic.Enabled = enabled && attach;   // v6.21: onde não dá para mandar arquivo, também não dá para mandar áudio
    }

    public void Clear() { Input.Clear(); Grow(); }

    /// <summary>v5.7: insere o texto onde está o cursor (com espaço antes, se preciso).</summary>
    public void InsertAtCaret(string text)
    {
        if (Input.ReadOnly) return;
        int at = Input.SelectionStart;
        if (at > 0 && at <= Input.TextLength && !char.IsWhiteSpace(Input.Text[at - 1])) text = " " + text;
        Input.SelectedText = text;
        Input.Focus();
    }

    public void ShowReply(string name) { _reply.SetName(name); _reply.Visible = true; Grow(); Input.Focus(); }
    public void HideReply() { if (!_reply.Visible) return; _reply.Visible = false; Grow(); }

    int LineHeight => TextRenderer.MeasureText("Ag", Input.Font).Height;

    void Grow()
    {
        int w = Math.Max(50, Input.Width);
        int h = TextRenderer.MeasureText(Input.Text.Length == 0 ? "A" : Input.Text + "A", Input.Font, new Size(w, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height;
        int target = Math.Clamp(h + 22, MinBox, LineHeight * 8 + 22) + Padding.Vertical + (_reply.Visible ? _reply.Height : 0);
        Input.ScrollBars = h > LineHeight * 8 ? ScrollBars.Vertical : ScrollBars.None;
        if (Height != target) Height = target;
    }

    static int MinBox => ModernTheme.Cosmic ? 52 : 44;
    void LayoutBox()
    {
        if (ModernTheme.Cosmic)   // v7.05: [+] texto [😊][🎙][enviar]
        {
            int cy = Math.Min(12, (_box.Height - 28) / 2);
            _attach.Location = new Point(12, cy);
            _send.Location = new Point(_box.Width - 34 - 9, Math.Min(9, (_box.Height - 34) / 2));
            _emoji.Location = new Point(_send.Left - 34, cy);
            _sticker.Location = new Point(_emoji.Left - 32, cy);
            _mic.Location = new Point(_sticker.Left - 32, cy);
            int th = Math.Max(LineHeight, _box.Height - 28);
            Input.SetBounds(52, 14, _box.Width - 52 - (_box.Width - (_mic.Visible ? _mic.Left : _sticker.Left)) - 6, th);
            return;
        }
        _attach.Location = new Point(10, Math.Min(8, (_box.Height - 28) / 2));
        _emoji.Location = new Point(_box.Width - 38, Math.Min(8, (_box.Height - 28) / 2));
        _sticker.Location = new Point(_box.Width - 70, Math.Min(8, (_box.Height - 28) / 2));
        _mic.Location = new Point(_box.Width - 102, Math.Min(8, (_box.Height - 28) / 2));
        int textH = Math.Max(LineHeight, _box.Height - 22);
        Input.SetBounds(50, 11, _box.Width - 66 - 34 - 32 - (_mic.Visible ? 32 : 0), textH);
    }
}

/// <summary>v3.2: faixa "Respondendo a Fulano" acima do campo de mensagem.</summary>
internal sealed class ReplyBar : Control
{
    string _name = "";
    readonly IconButton _close = new(ModernTheme.Glyph.Close, "Cancelar resposta", 22) { GlyphSize = 8f };
    public event Action? Closed;

    public ReplyBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Dock = DockStyle.Top; Height = 34; Visible = false; BackColor = ModernTheme.Panel;
        _close.Back = ModernTheme.Panel; _close.HoverBack = ModernTheme.Selected;
        Controls.Add(_close);
        _close.Click += (_, _) => Closed?.Invoke();
        Resize += (_, _) => _close.Location = new Point(Width - 32, (Height - _close.Height) / 2);
    }

    public void SetName(string name) { _name = name; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(ModernTheme.Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = new GraphicsPath())
        {
            float r = 8, w = Width - 1, h = Height + 8;
            path.AddArc(0, 0, r * 2, r * 2, 180, 90); path.AddArc(w - r * 2, 0, r * 2, r * 2, 270, 90);
            path.AddLine(w, h, 0, h); path.CloseFigure();
            using var b = new SolidBrush(ModernTheme.Panel);
            g.FillPath(b, path);
        }
        var lead = "Respondendo a ";
        var f = ModernTheme.F(9.5f);
        int lw = TextRenderer.MeasureText(lead, f, Size.Empty, TextFormatFlags.NoPadding).Width;
        ModernTheme.DrawText(g, lead, f, new Rectangle(16, 0, lw + 2, Height), ModernTheme.Interactive, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        ModernTheme.DrawText(g, _name, ModernTheme.Semibold(9.5f), new Rectangle(16 + lw, 0, Width - lw - 60, Height), ModernTheme.TextNormal, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
    }
}
