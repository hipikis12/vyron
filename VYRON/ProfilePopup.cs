using System.Drawing.Drawing2D;

namespace Vyron;

/// <summary>
/// v3.8 — Cartão de perfil no estilo do Discord (clique no nome de alguém).
/// Faixa colorida, avatar, nome, @usuário, "Sobre mim", cargos no servidor, membro desde e servidores em comum,
/// com "Enviar mensagem" (mesmo sem ser amigo), "Adicionar amigo" / "Aceitar" e um campo para mandar
/// uma mensagem direta sem sair de onde está.
/// </summary>
internal sealed class ProfilePopup : Form
{
    /// <summary>O que já se sabe da pessoa antes de o servidor responder (para abrir na hora).</summary>
    public sealed record Seed(int UserId, string Name, string Username = "", string? AvatarUrl = null, string Status = "Offline",
        Color? NameColor = null, IReadOnlyList<(string Name, Color Color)>? Roles = null);

    const int W = 340, Pad = 16, BannerH = 64, AvatarD = 84;
    static Color Back => ModernTheme.Panel;      // v3.9: cores do tema VYRON
    static Color Card => ModernTheme.Rail;

    static ProfilePopup? _open;

    readonly ApiClient _api;
    readonly Seed _seed;
    UserCardItem? _card;
    string? _error;
    readonly ModernButton _message = new("Enviar mensagem", ButtonKind.Primary) { Height = 34, Radius = 3 };
    readonly ModernButton _friend = new("Adicionar amigo", ButtonKind.Success) { Height = 34, Radius = 3 };
    readonly InputBox _quick = new("") { Height = 40 };
    readonly List<(Rectangle Rect, string Text, Color Color)> _chips = new();
    int _infoTop, _infoBottom;
    bool _busy;

    /// <summary>Abrir a conversa direta com a pessoa (userId, nome).</summary>
    public event Func<int, string, Task>? MessageRequested;
    /// <summary>Mensagem digitada no próprio cartão (userId, nome, texto).</summary>
    public event Func<int, string, string, Task>? QuickMessageRequested;
    /// <summary>Lista de amigos mudou (solicitação enviada/aceita).</summary>
    public event Action? FriendsChanged;
    /// <summary>O cartão é o seu: "Editar perfil".</summary>
    public event Action? EditProfileRequested;
    /// <summary>v6.3: denunciar o perfil (userId, nome).</summary>
    public event Action<int, string>? ReportRequested;
    public event Action<int, string>? ConcernRequested;   // v6.3 passo 4
    /// <summary>v7.15: o cartão é o seu: "🎮 Steam" (conectar / escolher o que aparece).</summary>
    public event Action? SteamRequested;
    readonly LinkLabel _steamLink = new() { Text = "🎮 Steam", AutoSize = true, LinkBehavior = LinkBehavior.HoverUnderline };
    readonly LinkLabel _concern = new() { Text = "💛 Estou preocupado", AutoSize = true, LinkBehavior = LinkBehavior.HoverUnderline };
    readonly LinkLabel _report = new() { Text = "⚑ Denunciar", AutoSize = true, LinkBehavior = LinkBehavior.HoverUnderline };

    ProfilePopup(ApiClient api, Seed seed)
    {
        _api = api; _seed = seed;
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
        KeyPreview = true; BackColor = Back; ForeColor = ModernTheme.TextNormal; Font = ModernTheme.F(10f);
        DoubleBuffered = true; Width = W; Height = 300;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        DarkWindow.RoundCorners(this);

        _quick.Fill = ModernTheme.Input;
        _quick.Box.PlaceholderText = $"Mensagem para @{(seed.Username.Length > 0 ? seed.Username : seed.Name)}";
        _quick.Box.KeyDown += async (_, e) =>
        {
            if (e.KeyCode != Keys.Enter || e.Shift) return;
            e.SuppressKeyPress = true; e.Handled = true;
            await SendQuick();
        };
        _message.Click += async (_, _) => await OpenConversation();
        _friend.Click += async (_, _) => await FriendAction();
        Controls.AddRange(new Control[] { _message, _friend, _quick });
        _report.Font = ModernTheme.F(8.75f); _report.BackColor = Back;
        _report.LinkColor = _report.ActiveLinkColor = _report.VisitedLinkColor = ModernTheme.Muted;
        _report.LinkClicked += (_, _) => { int id = _seed.UserId; var n = Name; Close(); ReportRequested?.Invoke(id, n); };
        Controls.Add(_report);
        _concern.Font = ModernTheme.F(8.75f); _concern.BackColor = Back;
        _concern.LinkColor = _concern.ActiveLinkColor = _concern.VisitedLinkColor = ModernTheme.Muted;
        _concern.LinkClicked += (_, _) => { int id = _seed.UserId; var n = Name; Close(); ConcernRequested?.Invoke(id, n); };
        Controls.Add(_concern);
        _steamLink.Font = ModernTheme.F(8.75f); _steamLink.BackColor = Back;
        _steamLink.LinkColor = _steamLink.ActiveLinkColor = _steamLink.VisitedLinkColor = ModernTheme.Muted;
        _steamLink.LinkClicked += (_, _) => { Close(); SteamRequested?.Invoke(); };
        Controls.Add(_steamLink);

        // v6.60: fechar DEPOIS da troca de janela ativa terminar. Fechar dentro do próprio Deactivate fazia o Windows ativar
        // a janela de outro programa (o VYRON "minimizava" e aparecia o que estava atrás) ao clicar, por exemplo, na
        // barra de servidores com o cartão aberto. E o VYRON volta a ser a janela ativa se o clique foi nele.
        Deactivate += (_, _) => { if (_busy) return; try { BeginInvoke(new Action(() => { if (!IsDisposed && !_busy) Close(); })); } catch { } };
        FormClosed += (_, _) =>
        {
            var o = Owner;
            if (o == null || o.IsDisposed || !o.Visible || o.WindowState == FormWindowState.Minimized) return;
            if (o.Bounds.Contains(Cursor.Position) && Form.ActiveForm == null) { try { o.Activate(); } catch { } }
        };
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        AvatarCache.Loaded += OnAvatarLoaded;
        AvatarCache.Tick += OnAvatarTick;   // v4.1: avatar animado sempre toca no cartão
        ItemArt.Loaded += OnAvatarLoaded;   // v7.13: desenho dos itens (moldura, mascote, banner) ficou pronto
        FormClosed += (_, _) => { AvatarCache.Loaded -= OnAvatarLoaded; AvatarCache.Tick -= OnAvatarTick; ItemArt.Loaded -= OnAvatarLoaded; if (ReferenceEquals(_open, this)) _open = null; };
        Layout2();
    }

    void OnAvatarLoaded() { if (!IsDisposed) Invalidate(); }
    void OnAvatarTick() { if (!IsDisposed && Visible && !Motion.Reduced && AvatarCache.IsAnimated(AvatarUrl)) Invalidate(new Rectangle(Pad - 8, BannerH - AvatarD / 2 - 8, AvatarD + 16, AvatarD + 16)); }

    /// <summary>Mostra o cartão perto do ponto (tela). leftOf = abre à esquerda do ponto (lista de membros).</summary>
    public static ProfilePopup Open(Form owner, ApiClient api, Seed seed, Point screen, bool leftOf = false)
    {
        try { _open?.Close(); } catch { }
        var p = new ProfilePopup(api, seed);
        _open = p;
        p.Place(screen, leftOf);
        p.Show(owner);
        p.Activate();
        _ = p.LoadAsync(screen, leftOf);
        return p;
    }

    void Place(Point screen, bool leftOf)
    {
        var area = Screen.FromPoint(screen).WorkingArea;
        int x = leftOf ? screen.X - Width - 12 : screen.X + 12;
        int y = screen.Y - 40;
        x = Math.Max(area.Left + 8, Math.Min(x, area.Right - Width - 8));
        y = Math.Max(area.Top + 8, Math.Min(y, area.Bottom - Height - 8));
        Location = new Point(x, y);
    }

    async Task LoadAsync(Point screen, bool leftOf)
    {
        try { _card = await _api.UserCard(_seed.UserId); }
        catch (Exception ex) { _error = ex.Message; }
        if (IsDisposed) return;
        Layout2();
        Place(screen, leftOf);
        Invalidate();
    }

    // ── dados combinados (seed + resposta do servidor) ──
    new string Name => _card?.Name ?? _seed.Name;
    string Username => _card?.Username ?? _seed.Username;
    string? AvatarUrl => _card != null ? (string.IsNullOrWhiteSpace(_card.AvatarUrl) ? null : _card.AvatarUrl) : _seed.AvatarUrl;
    string Status => _card?.Status ?? _seed.Status;
    string Relationship => _card?.Relationship ?? (_seed.UserId == ClientSession.UserId ? "Self" : "");
    bool IsSelf => _seed.UserId == ClientSession.UserId;
    // v7.13: itens do Arsenal
    UserCardItems? Items => _card?.Items;
    List<string> Badges => (Items?.Badges ?? new()).Where(b => ItemArt.Badge(b) != null).OrderBy(b => b == Items?.Deco?.Badge ? 0 : 1).Take(6).ToList();
    List<string> Showcase => (Items?.Showcase ?? new()).Where(s => s.StartsWith("pet.") || s.StartsWith("frame.") || s.StartsWith("banner.")).Take(3).ToList();
    const int BadgeRowH = 26, ShowH = 76, SteamLineH = 20;

    // v7.15: cartão Steam (texto) — só o que a pessoa escolheu mostrar
    static readonly System.Globalization.CultureInfo Br = new("pt-BR");
    List<(string Text, Color Color)> SteamLines()
    {
        var s = _card?.Steam; var list = new List<(string, Color)>();
        if (s == null) return list;
        var stats = new List<string>();
        if (s.TotalHours is int t) stats.Add(t.ToString("N0", Br) + " h no total");
        if (s.TwoWeeksHours is int w) stats.Add(w.ToString("N0", Br) + " h em 2 semanas");
        if (s.GameCount > 0) stats.Add(s.GameCount.ToString("N0", Br) + " jogos");
        if (stats.Count > 0) list.Add((string.Join(" · ", stats), ModernTheme.TextNormal));
        if (s.NowPlaying != null) list.Add(("● Jogando agora: " + s.NowPlaying.Name, ModernTheme.Green));
        foreach (var g in (s.Games ?? new()).Where(g => s.NowPlaying == null || g.AppId != s.NowPlaying.AppId).Take(3))
        {
            var parts = new List<string>();
            if (g.Hours is int h) parts.Add(h.ToString("N0", Br) + " h");
            if (g.Total > 0) parts.Add(g.Got == g.Total ? "100% ★" : (g.Got * 100 / g.Total) + "% das conquistas");
            list.Add((g.Name + (parts.Count > 0 ? " — " + string.Join(" · ", parts) : ""), ModernTheme.TextNormal));
        }
        foreach (var a in (_card?.SteamAwards ?? new()).Take(2))   // v7.16: pódios do ranking
            list.Add(((a.Place == 1 ? "🥇" : a.Place == 2 ? "🥈" : "🥉") + $" {a.Place}º no ranking de {a.Month} · {a.Server}", Color.FromArgb(255, 217, 138)));
        if (s.Rare != null) list.Add(("💎 Conquista rara: " + s.Rare.Name + " — " + s.Rare.Percent.ToString("0.#", Br) + "%", Color.FromArgb(196, 181, 253)));
        if (!s.IsPublic) list.Add(("Perfil da Steam privado: só o nível aparece.", ModernTheme.Muted));
        return list;
    }

    // ── layout dos controles e da área de informações ──
    void Layout2()
    {
        using var g = CreateGraphics();
        int inner = W - Pad * 2;
        int y = BannerH + AvatarD / 2 + 12;               // nome
        y += 30;                                           // @usuário
        y += 24 + 10;
        if (Badges.Count > 0) y += BadgeRowH;              // v7.13: selos
        _infoTop = y;
        int iy = y + 12;
        int textW = inner - 24;
        var bio = _card?.Bio ?? "";
        if (bio.Length > 0)
        {
            iy += 20;
            iy += TextRenderer.MeasureText(g, bio, ModernTheme.F(9.75f), new Size(textW, 400), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + 10;
        }
        // cargos (chips)
        _chips.Clear();
        var roles = _seed.Roles ?? Array.Empty<(string, Color)>();
        if (roles.Count > 0)
        {
            iy += 20;
            int cx = Pad + 12, rowH = 24;
            foreach (var (name, color) in roles)
            {
                int w = TextRenderer.MeasureText(g, name, ModernTheme.F(8.75f), new Size(400, 20), TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width + 30;
                w = Math.Min(w, textW);
                if (cx + w > Pad + inner - 12) { cx = Pad + 12; iy += rowH + 4; }
                _chips.Add((new Rectangle(cx, iy, w, rowH), name, color));
                cx += w + 4;
            }
            iy += rowH + 10;
        }
        if (Showcase.Count > 0) iy += 20 + ShowH;          // v7.13: vitrine
        if (_card?.Steam != null) iy += 20 + SteamLines().Count * SteamLineH + 8;   // v7.15: Steam
        iy += 20 + 20 + 8;                                 // membro desde
        int mutual = _card?.MutualServers?.Count ?? 0;
        if (!IsSelf && mutual > 0) iy += 20 + 20 + 8;      // servidores em comum
        if (_error != null) iy += 40;
        _infoBottom = iy + 4;
        y = _infoBottom + 12;

        // botões
        bool showFriend = !IsSelf && Relationship != "Blocked";
        _message.Visible = true;
        if (IsSelf) { _message.Text = "Editar perfil"; _message.Kind = ButtonKind.Secondary; }
        else { _message.Text = "Enviar mensagem"; _message.Kind = ButtonKind.Primary; }
        _friend.Visible = showFriend;
        UpdateFriendButton();
        int bw = showFriend ? (inner - 8) / 2 : inner;
        _message.SetBounds(Pad, y, bw, 34);
        if (showFriend) _friend.SetBounds(Pad + bw + 8, y, inner - bw - 8, 34);
        y += 34 + 10;

        _quick.Visible = !IsSelf && Relationship != "Blocked";
        if (_quick.Visible) { _quick.SetBounds(Pad, y, inner, 40); y += 40 + 12; }
        else y += 4;
        _steamLink.Visible = IsSelf && ServerLimits.SteamEnabled;   // v7.15
        if (_steamLink.Visible) { _steamLink.Location = new Point(Pad, y - 6); y += 20; }
        _report.Visible = !IsSelf;   // v6.3
        _concern.Visible = !IsSelf;   // v6.3 passo 4
        if (_report.Visible) { _concern.Location = new Point(Pad, y - 6); _report.Location = new Point(Pad + _concern.PreferredWidth + 14, y - 6); y += 20; }
        Height = y;
    }

    void UpdateFriendButton()
    {
        switch (Relationship)
        {
            case "Friend": _friend.Text = "Amigos ✓"; _friend.Kind = ButtonKind.Secondary; _friend.Enabled = false; break;
            case "Outgoing": _friend.Text = "Solicitação enviada"; _friend.Kind = ButtonKind.Secondary; _friend.Enabled = false; break;
            case "Incoming": _friend.Text = "Aceitar amizade"; _friend.Kind = ButtonKind.Success; _friend.Enabled = true; break;
            case "None": _friend.Text = "Adicionar amigo"; _friend.Kind = ButtonKind.Success; _friend.Enabled = true; break;
            default: _friend.Text = "Carregando..."; _friend.Kind = ButtonKind.Secondary; _friend.Enabled = false; break;
        }
    }

    // ── ações ──
    async Task OpenConversation()
    {
        if (IsSelf) { Close(); EditProfileRequested?.Invoke(); return; }
        var h = MessageRequested; var id = _seed.UserId; var name = Name;
        Close();
        if (h != null) await h(id, name);
    }

    async Task SendQuick()
    {
        var text = _quick.Text.Trim();
        if (text.Length == 0) return;
        var h = QuickMessageRequested; var id = _seed.UserId; var name = Name;
        Close();
        if (h != null) await h(id, name, text);
    }

    async Task FriendAction()
    {
        if (_busy) return;
        _busy = true; _friend.BusyText = "Enviando..."; _friend.Busy = true;
        try
        {
            if (Relationship == "Incoming" && _card?.RequestId is long rid)
            {
                await _api.FriendAction(rid, "accept");
                _card = _card with { Relationship = "Friend", RequestId = null };
            }
            else
            {
                await _api.RequestFriend(_seed.UserId);
                if (_card != null) _card = _card with { Relationship = "Outgoing" };
            }
            FriendsChanged?.Invoke();
        }
        catch (Exception ex) { _busy = false; if (!_friend.IsDisposed) _friend.Busy = false; ModernDialog.ShowError(Owner, "Amizade", ex.Message); if (!IsDisposed) Close(); return; }
        _busy = false; if (!_friend.IsDisposed) _friend.Busy = false;
        if (IsDisposed) return;
        UpdateFriendButton();
        Invalidate();
    }

    // ── desenho ──
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Back);
        int inner = W - Pad * 2;

        // faixa colorida (cor do cargo ou do avatar)
        var bannerColor = _seed.NameColor is Color nc && nc != ModernTheme.TextNormal ? nc : ModernTheme.AvatarColor(_seed.UserId);
        using (var b = new SolidBrush(bannerColor)) g.FillRectangle(b, 0, 0, W, BannerH);
        var deco = Items?.Deco;
        if (ItemArt.Get(Items?.Banner, "banner") is Image ban)   // v7.13: banner do Arsenal (cobre a faixa, cortando em cima e embaixo)
        {
            float sc = Math.Max(W / (float)ban.Width, BannerH / (float)ban.Height);
            float bw = ban.Width * sc, bh = ban.Height * sc;
            var st = g.Save(); g.SetClip(new Rectangle(0, 0, W, BannerH));
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(ban, (W - bw) / 2f, (BannerH - bh) / 2f, bw, bh);
            g.Restore(st);
        }

        // avatar com anel da cor do fundo e status
        var ring = new Rectangle(Pad - 6, BannerH - AvatarD / 2 - 6, AvatarD + 12, AvatarD + 12);
        using (var rb = new SolidBrush(Back)) g.FillEllipse(rb, ring);
        var avRect = new Rectangle(Pad, BannerH - AvatarD / 2, AvatarD, AvatarD);
        Avatar.Draw(g, avRect, Name, _seed.UserId, AvatarUrl, Status, Back, animate: !Motion.Reduced);   // v7.91
        ItemArt.DrawFrame(g, deco?.Frame, avRect);   // v7.13: moldura
        if (ItemArt.Get(deco?.Pet, "pet") is Image pet)   // v7.13: mascote ao lado
            g.DrawImage(pet, new Rectangle(W - Pad - 64, BannerH + 4, 64, 64));

        // nome e @usuário
        int y = BannerH + AvatarD / 2 + 12;
        ModernTheme.DrawText(g, Name, ModernTheme.Bold(15f), new Rectangle(Pad, y, inner - (deco?.Pet != null ? 70 : 0), 30), ItemArt.NameColor(deco?.Name) ?? ModernTheme.Text);
        y += 30;
        var handle = Username.Length > 0 ? Username : "";
        var tag = IsSelf ? "  •  você" : Relationship == "Friend" ? "  •  amigo" : "";
        ModernTheme.DrawText(g, handle + tag, ModernTheme.F(10f), new Rectangle(Pad, y, inner, 22), ModernTheme.Interactive);
        if (Badges.Count > 0)   // v7.13: selos (o equipado primeiro)
        {
            int bx = Pad, by = y + 26;
            foreach (var id in Badges)
            {
                var (label, back, fore) = ItemArt.Badge(id)!.Value;
                int bw = TextRenderer.MeasureText(label, ModernTheme.Bold(8f)).Width + 12;
                if (bx + bw > W - Pad) break;
                ModernTheme.FillRound(g, back, new RectangleF(bx, by, bw, 20), 10);
                ModernTheme.DrawCenter(g, label, ModernTheme.Bold(8f), new Rectangle(bx, by, bw, 20), fore);
                bx += bw + 6;
            }
        }

        // quadro de informações
        var box = new Rectangle(Pad, _infoTop, inner, _infoBottom - _infoTop);
        ModernTheme.FillRound(g, Card, box, 8);
        int x = Pad + 12, tw = inner - 24, iy = _infoTop + 12;
        var cap = ModernTheme.Bold(8.25f);
        var bio = _card?.Bio ?? "";
        if (bio.Length > 0)
        {
            ModernTheme.DrawText(g, "SOBRE MIM", cap, new Rectangle(x, iy, tw, 18), ModernTheme.Text); iy += 20;
            var flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.Left | TextFormatFlags.Top;
            int h = TextRenderer.MeasureText(g, bio, ModernTheme.F(9.75f), new Size(tw, 400), flags).Height;
            TextRenderer.DrawText(g, bio, ModernTheme.F(9.75f), new Rectangle(x, iy, tw, h), ModernTheme.TextNormal, flags);
            iy += h + 10;
        }
        if (_chips.Count > 0)
        {
            ModernTheme.DrawText(g, "CARGOS", cap, new Rectangle(x, iy, tw, 18), ModernTheme.Text);
            foreach (var (r, text, color) in _chips)
            {
                ModernTheme.FillRound(g, ModernTheme.Hover, r, 4);
                using (var dot = new SolidBrush(color)) g.FillEllipse(dot, r.X + 8, r.Y + (r.Height - 10) / 2, 10, 10);
                ModernTheme.DrawText(g, text, ModernTheme.F(8.75f), new Rectangle(r.X + 22, r.Y, r.Width - 26, r.Height), ModernTheme.TextNormal);
            }
            iy = _chips.Max(c => c.Rect.Bottom) + 10;
        }
        if (Showcase.Count > 0)   // v7.13: vitrine do perfil
        {
            ModernTheme.DrawText(g, "VITRINE", cap, new Rectangle(x, iy, tw, 18), ModernTheme.Text); iy += 20;
            int sx = x;
            foreach (var id in Showcase)
            {
                var cell = new Rectangle(sx, iy, 88, ShowH - 12);
                ModernTheme.FillRound(g, ModernTheme.Hover, cell, 10);
                var kind = id.StartsWith("pet.") ? "pet" : id.StartsWith("frame.") ? "frame" : "banner";
                if (ItemArt.Get(id, kind) is Image art)
                {
                    var box2 = kind == "banner" ? new Rectangle(cell.X + 6, cell.Y + (cell.Height - 28) / 2, cell.Width - 12, 28) : new Rectangle(cell.X + (cell.Width - 52) / 2, cell.Y + (cell.Height - 52) / 2, 52, 52);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(art, box2);
                }
                sx += 88 + 6;
            }
            iy += ShowH;
        }
        if (_card?.Steam is SteamCard stc)   // v7.15: Steam
        {
            ModernTheme.DrawText(g, "STEAM", cap, new Rectangle(x, iy, tw, 18), ModernTheme.Text);
            var lvl = "Nível " + stc.Level.ToString("N0", Br);
            int lw = TextRenderer.MeasureText(lvl, ModernTheme.Bold(8f)).Width + 14;
            ModernTheme.FillRound(g, Color.FromArgb(27, 40, 56), new RectangleF(x + tw - lw, iy - 1, lw, 18), 9);
            ModernTheme.DrawCenter(g, lvl, ModernTheme.Bold(8f), new Rectangle(x + tw - lw, iy - 1, lw, 18), Color.FromArgb(102, 192, 244));
            iy += 20;
            foreach (var (text, color) in SteamLines())
            {
                ModernTheme.DrawText(g, text, ModernTheme.F(9.25f), new Rectangle(x, iy, tw, SteamLineH), color, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                iy += SteamLineH;
            }
            iy += 8;
        }
        ModernTheme.DrawText(g, "MEMBRO DO VYRON DESDE", cap, new Rectangle(x, iy, tw, 18), ModernTheme.Text); iy += 20;
        var since = _card != null ? _card.MemberSince.ToLocalTime().ToString("d 'de' MMM 'de' yyyy", new System.Globalization.CultureInfo("pt-BR")) : "...";
        ModernTheme.DrawText(g, since, ModernTheme.F(9.75f), new Rectangle(x, iy, tw, 20), ModernTheme.TextNormal); iy += 28;
        int mutual = _card?.MutualServers?.Count ?? 0;
        if (!IsSelf && mutual > 0)
        {
            ModernTheme.DrawText(g, "SERVIDORES EM COMUM", cap, new Rectangle(x, iy, tw, 18), ModernTheme.Text); iy += 20;
            var names = string.Join(", ", _card!.MutualServers!.Select(s => s.Name));
            ModernTheme.DrawText(g, $"{mutual} — {names}", ModernTheme.F(9.75f), new Rectangle(x, iy, tw, 20), ModernTheme.TextNormal); iy += 28;
        }
        if (_error != null)
            ModernTheme.DrawText(g, _error, ModernTheme.F(9.25f), new Rectangle(x, iy, tw, 36), ModernTheme.Red,
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.Left | TextFormatFlags.Top);
    }
}
