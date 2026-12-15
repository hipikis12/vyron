using System.Drawing.Drawing2D;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Vyron;

/// <summary>Links de convite: formato trtc://convite/{código} e ponte entre janelas (DM → janela principal).</summary>
internal static class InviteBus
{
    public const string Prefix = "trtc://convite/";
    public static event Action<string>? JoinRequested;

    public static string Link(string code) => Prefix + code;
    public static void Request(string code) => JoinRequested?.Invoke(code);

    /// <summary>Aceita "trtc://convite/abc123", "convite/abc123", o link da web "…/app/#/entrar/abc123" (v7.38) ou só "abc123".</summary>
    public static string? ParseCode(string? text)
    {
        var t = (text ?? "").Trim();
        var m = Regex.Match(t, @"(?:convite|#/entrar)/([A-Za-z0-9]{4,32})");
        if (m.Success) return m.Groups[1].Value.ToLowerInvariant();
        return Regex.IsMatch(t, @"^[A-Za-z0-9]{4,32}$") ? t.ToLowerInvariant() : null;
    }
}

/// <summary>Última mensagem lida por canal/DM, guardada localmente — usada para a linha "NOVO".</summary>
internal static class ReadState
{
    static Dictionary<string, long>? _map;
    static string? _file;

    static string FilePath()
    {
        if (_file != null) return _file;
        var server = Regex.Replace(ClientSession.ServerUrl.ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_');
        var dir = Path.Combine(AppPaths.LocalAppData, "VYRON");
        Directory.CreateDirectory(dir);
        return _file = Path.Combine(dir, $"lidas-{server}-{ClientSession.UserId}.json");
    }

    static Dictionary<string, long> Map()
    {
        if (_map != null) return _map;
        try { _map = File.Exists(FilePath()) ? JsonSerializer.Deserialize<Dictionary<string, long>>(File.ReadAllText(FilePath())) : null; } catch { _map = null; }
        return _map ??= new();
    }

    public static long Get(string key) => Map().TryGetValue(key, out var v) ? v : 0;

    public static void Set(string key, long messageId)
    {
        if (messageId <= Get(key)) return;
        Map()[key] = messageId;
        try { File.WriteAllText(FilePath(), JsonSerializer.Serialize(_map)); } catch { }
    }
}

/// <summary>Lista de amigos com botão "Convidar" por linha (modal de convite).</summary>
internal sealed class FriendInviteList : ScrollCanvas
{
    List<SocialUserItem> _items = new();
    readonly HashSet<int> _sent = new(), _sending = new();
    int _hover = -1;
    bool _hoverButton;
    public string EmptyText { get; set; } = "Carregando amigos...";
    public event Action<SocialUserItem>? InviteClicked;

    public FriendInviteList() { BackColor = ModernTheme.Bg; }

    public void SetItems(IEnumerable<SocialUserItem> items) { _items = items.ToList(); ContentHeight = _items.Count * 44; ClampScroll(); Invalidate(); }
    public void SetSending(int id, bool on) { if (on) _sending.Add(id); else _sending.Remove(id); Invalidate(); }
    public void SetSent(int id) { _sending.Remove(id); _sent.Add(id); Invalidate(); }

    Rectangle Row(int i) => new(0, i * 44 - ScrollY, Width - 8, 44);
    Rectangle ButtonRect(Rectangle r) => new(r.Right - 96, r.Y + 6, 88, 32);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int i = (e.Y + ScrollY) / 44;
        if (i >= _items.Count) i = -1;
        bool btn = i >= 0 && ButtonRect(Row(i)).Contains(e.Location);
        if (i != _hover || btn != _hoverButton) { _hover = i; _hoverButton = btn; Cursor = btn ? Cursors.Hand : Cursors.Default; Invalidate(); }
        base.OnMouseMove(e);
    }
    protected override void OnMouseLeave(EventArgs e) { _hover = -1; _hoverButton = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        if (_hover >= 0 && _hoverButton)
        {
            var f = _items[_hover];
            if (!_sent.Contains(f.Id) && !_sending.Contains(f.Id)) InviteClicked?.Invoke(f);
        }
        base.OnMouseClick(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(ModernTheme.Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (_items.Count == 0)
        {
            ModernTheme.DrawText(g, EmptyText, ModernTheme.F(10f), new Rectangle(8, 8, Width - 16, Height - 16), ModernTheme.Muted,
                TextFormatFlags.WordBreak | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        for (int i = 0; i < _items.Count; i++)
        {
            var r = Row(i);
            if (r.Bottom < 0 || r.Top > Height) continue;
            var f = _items[i];
            bool hov = i == _hover;
            var back = hov ? ModernTheme.Hover : ModernTheme.Bg;
            if (hov) ModernTheme.FillRound(g, back, r, 4);
            Avatar.Draw(g, new Rectangle(r.X + 6, r.Y + 6, 32, 32), f.DisplayName, f.Id, null, f.Status, back);
            ModernTheme.DrawText(g, f.DisplayName, ModernTheme.Semibold(10.5f), new Rectangle(r.X + 48, r.Y + 3, r.Width - 160, 20), ModernTheme.Text);
            ModernTheme.DrawText(g, "@" + f.Username, ModernTheme.F(8.5f), new Rectangle(r.X + 48, r.Y + 22, r.Width - 160, 16), ModernTheme.Muted);
            var br = ButtonRect(r);
            if (_sent.Contains(f.Id))
                ModernTheme.DrawCenter(g, "Enviado", ModernTheme.Semibold(9.5f), br, ModernTheme.Muted);
            else if (_sending.Contains(f.Id))
                ModernTheme.DrawCenter(g, "Enviando...", ModernTheme.Semibold(9.5f), br, ModernTheme.Muted);
            else
            {
                bool hb = hov && _hoverButton;
                if (hb) ModernTheme.FillRound(g, ModernTheme.GreenButton, br, 3);
                using var path = ModernTheme.RoundRect(new RectangleF(br.X + .5f, br.Y + .5f, br.Width - 1, br.Height - 1), 3);
                using var pen = new Pen(ModernTheme.GreenButton, 1.2f);
                g.DrawPath(pen, path);
                ModernTheme.DrawCenter(g, "Convidar", ModernTheme.Semibold(9.5f), br, Color.White);
            }
        }
        DrawScrollThumb(g);
    }
}

/// <summary>
/// v2.9 — "Convidar amigos" no estilo Discord: lista de amigos com botão Convidar (envia o link por DM),
/// link de convite para copiar e "Editar link de convite" (validade e número de usos).
/// Com <paramref name="channel"/> o convite leva direto àquele canal de texto ou sala de voz.
/// </summary>
internal sealed class InviteDialog : ModernModal
{
    static readonly (string Label, int Hours)[] Expiries = { ("1 hora", 1), ("6 horas", 6), ("12 horas", 12), ("1 dia", 24), ("7 dias", 168), ("30 dias", 720), ("Nunca", 0) };
    static readonly (string Label, int Uses)[] UseOptions = { ("Sem limite", 0), ("1 uso", 1), ("5 usos", 5), ("10 usos", 10), ("25 usos", 25), ("50 usos", 50), ("100 usos", 100) };

    readonly ApiClient _api = new();
    readonly ServerItem _server;
    readonly ChannelItem? _channel;
    readonly InputBox _search = new("Buscar amigos");
    readonly FriendInviteList _list = new();
    readonly InputBox _link = new();
    readonly ModernButton _copy = new("Copiar", ButtonKind.Primary) { Height = 30, Width = 80, Radius = 3 };
    readonly Label _note = new() { AutoSize = true, ForeColor = ModernTheme.Muted, BackColor = Color.Transparent };
    readonly LinkLabel _edit = new() { AutoSize = true, Text = "Editar link de convite.", BackColor = Color.Transparent, LinkBehavior = LinkBehavior.HoverUnderline };
    readonly Panel _settings = new() { Visible = false, BackColor = ModernTheme.Bg };
    readonly ComboBox _expires = new ModernCombo();
    readonly ComboBox _uses = new ModernCombo();
    readonly ModernButton _generate = new("Gerar novo link", ButtonKind.Primary) { Height = 36 };
    List<SocialUserItem> _friends = new();
    string? _code;
    int _hours = 168, _maxUses;

    const int ListTop = 52, ListHeight = 220, LinkTop = ListTop + ListHeight + 22, NoteTop = LinkTop + 72, SettingsTop = NoteTop + 30;

    static string TitleFor(ServerItem s, ChannelItem? c) =>
        c == null ? $"Convidar amigos para {s.Name}"
        : c.Type.Equals("Voice", StringComparison.OrdinalIgnoreCase) ? $"Convidar amigos para a sala {c.Name}" : $"Convidar amigos para #{c.Name}";

    static string? SubtitleFor(ServerItem s, ChannelItem? c) =>
        c == null ? null
        : c.Type.Equals("Voice", StringComparison.OrdinalIgnoreCase) ? $"Quem aceitar entra em {s.Name} e direto na sala de voz." : $"Quem aceitar entra em {s.Name} e abre direto no #{c.Name}.";

    public InviteDialog(ServerItem server, ChannelItem? channel) : base(TitleFor(server, channel), SubtitleFor(server, channel), 480)
    {
        _server = server; _channel = channel;
        int w = Width - 32;
        _search.SetBounds(16, 0, w, 40);
        _list.SetBounds(16, ListTop, w, ListHeight);
        var sep = new Panel { BackColor = ModernTheme.Separator, Bounds = new Rectangle(16, ListTop + ListHeight + 8, w, 1) };
        var cap = ModernTheme.Caption("Ou envie um link de convite para um amigo"); cap.Location = new Point(16, LinkTop);
        _link.SetBounds(16, LinkTop + 24, w, 40);
        _link.Box.ReadOnly = true; _link.Text = "Gerando link...";
        _link.SetTrailing(_copy);
        _note.Font = ModernTheme.F(9f); _note.Location = new Point(16, NoteTop);
        _edit.Font = ModernTheme.F(9f); _edit.LinkColor = _edit.ActiveLinkColor = _edit.VisitedLinkColor = ModernTheme.Link;

        // painel "Editar link de convite"
        _settings.SetBounds(16, SettingsTop, w, 110);
        var capExp = ModernTheme.Caption("Expirar após"); capExp.Location = new Point(0, 0);
        var capUse = ModernTheme.Caption("Número máximo de usos"); capUse.Location = new Point(w / 2 + 6, 0);
        foreach (var cb in new[] { _expires, _uses }) { cb.BackColor = ModernTheme.InputDark; cb.ForeColor = ModernTheme.TextNormal; cb.Font = ModernTheme.F(10.5f); }
        _expires.Items.AddRange(Expiries.Select(x => (object)x.Label).ToArray()); _expires.SelectedIndex = 4;
        _uses.Items.AddRange(UseOptions.Select(x => (object)x.Label).ToArray()); _uses.SelectedIndex = 0;
        _expires.SetBounds(0, 24, w / 2 - 6, 30); _uses.SetBounds(w / 2 + 6, 24, w / 2 - 6, 30);
        _generate.Location = new Point(w - 150, 66); _generate.Width = 150;
        _settings.Controls.AddRange(new Control[] { capExp, capUse, _expires, _uses, _generate });

        Body.Controls.AddRange(new Control[] { _search, _list, sep, cap, _link, _note, _edit, _settings });
        HideFooter();
        SetBodyHeight(NoteTop + 24);

        _search.Box.TextChanged += (_, _) => Filter();
        _copy.Click += (_, _) => CopyLink();
        _edit.LinkClicked += (_, _) => ToggleSettings();
        _generate.ClickBusy(async () => { _hours = Expiries[_expires.SelectedIndex].Hours; _maxUses = UseOptions[_uses.SelectedIndex].Uses; await CreateInvite(); ToggleSettings(); }, "Gerando...");
        _list.InviteClicked += async f => await SendTo(f);
        Shown += async (_, _) => { await CreateInvite(); await LoadFriends(); _search.Box.Focus(); };
    }

    void ToggleSettings()
    {
        _settings.Visible = !_settings.Visible;
        SetBodyHeight(_settings.Visible ? SettingsTop + 116 : NoteTop + 24);
    }

    void UpdateNote()
    {
        var exp = Expiries.First(x => x.Hours == _hours).Label;
        var uses = _maxUses > 0 ? $" ou após {_maxUses} uso{(_maxUses == 1 ? "" : "s")}" : "";
        _note.Text = _hours == 0 ? $"Seu link de convite não expira{(_maxUses > 0 ? $" (limite de {_maxUses} uso{(_maxUses == 1 ? "" : "s")})" : "")}." : $"Seu link de convite expira em {exp}{uses}.";
        _note.ForeColor = ModernTheme.Muted;
        _edit.Location = new Point(_note.Right + 2, NoteTop);
    }

    async Task CreateInvite()
    {
        try
        {
            _link.Text = "Gerando link..."; _copy.Enabled = false;
            var x = await _api.CreateInvite(_server.Id, _hours, _maxUses, _channel?.Id);
            _code = x.Code;
            _link.Text = InviteBus.Link(x.Code);
            _copy.Enabled = true; _copy.Text = "Copiar"; _copy.Kind = ButtonKind.Primary;
            UpdateNote();
        }
        catch (Exception ex)
        {
            _code = null; _link.Text = "";
            _note.Text = "Não foi possível criar o convite: " + ex.Message; _note.ForeColor = ModernTheme.Red;
            _edit.Location = new Point(-1000, -1000);
        }
    }

    void CopyLink()
    {
        if (_code == null) return;
        try { Clipboard.SetText(InviteBus.Link(_code)); _copy.Text = "Copiado"; _copy.Kind = ButtonKind.Success; } catch { }
    }

    async Task LoadFriends()
    {
        try
        {
            _friends = (await _api.Friends()).OrderByDescending(f => !f.Status.Equals("Offline", StringComparison.OrdinalIgnoreCase)).ThenBy(f => f.DisplayName).ToList();
            _list.EmptyText = "Você ainda não tem amigos para convidar.\nCopie o link abaixo e envie para alguém.";
            Filter();
        }
        catch { _list.EmptyText = "Não foi possível carregar seus amigos. Use o link abaixo."; _list.SetItems(Array.Empty<SocialUserItem>()); }
    }

    void Filter()
    {
        var q = _search.Text.Trim();
        var items = q.Length == 0 ? _friends : _friends.Where(f => f.DisplayName.Contains(q, StringComparison.CurrentCultureIgnoreCase) || f.Username.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
        if (q.Length > 0 && items.Count == 0) _list.EmptyText = "Nenhum amigo encontrado.";
        _list.SetItems(items);
    }

    async Task SendTo(SocialUserItem f)
    {
        if (_code == null) return;
        _list.SetSending(f.Id, true);
        try
        {
            var dm = await _api.OpenDm(f.Id);
            await _api.SendDm(dm.Id, InviteBus.Link(_code));
            _list.SetSent(f.Id);
        }
        catch (Exception ex)
        {
            _list.SetSending(f.Id, false);
            _note.Text = $"Não foi possível enviar para @{f.Username}: {ex.Message}"; _note.ForeColor = ModernTheme.Red;
            _edit.Location = new Point(_note.Right + 2, NoteTop);
        }
    }
}
