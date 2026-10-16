using System.Drawing.Drawing2D;

namespace Vyron;

// ════════════════════════════════════════════════════════════════════
//  v3.1 — Home (botão de mensagens no topo da barra de servidores):
//  lista de DMs na coluna lateral e página "Amigos" no centro.
// ════════════════════════════════════════════════════════════════════

/// <summary>Coluna lateral do Home: item "Amigos", título "MENSAGENS DIRETAS +" e as conversas.</summary>
internal sealed class DmList : ScrollCanvas
{
    const int NavTop = 8, NavHeight = 42, CaptionTop = NavTop + NavHeight + 8, CaptionHeight = 34, RowsTop = CaptionTop + CaptionHeight, RowHeight = 44;
    List<DmItem> _items = new();
    int _hover = -3; // -1 = Amigos, -2 = "+", >=0 = DM
    public long? SelectedDmId { get; private set; }
    public bool FriendsSelected { get; private set; } = true;

    public event Action? FriendsClicked, NewDmClicked;
    public event Action<DmItem>? DmSelected;
    public event Action<DmItem, Point>? DmContextRequested;

    public DmList() { Dock = DockStyle.Fill; BackColor = ModernTheme.Panel; AvatarCache.Loaded += Invalidate; }

    public IReadOnlyList<DmItem> Items => _items;

    public void SetItems(IEnumerable<DmItem> items)
    {
        _items = items.ToList();
        ContentHeight = RowsTop + _items.Count * RowHeight + 8;
        ClampScroll(); Invalidate();
    }

    public void SelectFriends() { FriendsSelected = true; SelectedDmId = null; Invalidate(); }
    public void SelectDm(long id) { FriendsSelected = false; SelectedDmId = id; Invalidate(); }

    Rectangle NavRect => new(8, NavTop - ScrollY, Width - 16, NavHeight);
    Rectangle PlusRect => new(Width - 30, CaptionTop + 6 - ScrollY, 20, 22);
    Rectangle RowRect(int i) => new(8, RowsTop + i * RowHeight - ScrollY, Width - 16, RowHeight - 2);

    int Hit(Point p)
    {
        if (NavRect.Contains(p)) return -1;
        if (PlusRect.Contains(p)) return -2;
        for (int i = 0; i < _items.Count; i++) if (RowRect(i).Contains(p)) return i;
        return -3;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var h = Hit(e.Location);
        if (h != _hover) { _hover = h; Cursor = h != -3 ? Cursors.Hand : Cursors.Default; Invalidate(); }
        base.OnMouseMove(e);
    }
    protected override void OnMouseLeave(EventArgs e) { _hover = -3; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        var h = Hit(e.Location);
        if (h >= 0 && e.Button == MouseButtons.Right) { DmContextRequested?.Invoke(_items[h], PointToScreen(e.Location)); return; }
        if (e.Button != MouseButtons.Left) return;
        if (h == -1) { SelectFriends(); FriendsClicked?.Invoke(); }
        else if (h == -2) NewDmClicked?.Invoke();
        else if (h >= 0) { SelectDm(_items[h].Id); DmSelected?.Invoke(_items[h]); }
        base.OnMouseClick(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(ModernTheme.Panel);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var nav = NavRect;
        if (FriendsSelected || _hover == -1) ModernTheme.FillRound(g, FriendsSelected ? ModernTheme.Selected : ModernTheme.Hover, nav, 4);
        ModernTheme.DrawCenter(g, ModernTheme.Glyph.People, ModernTheme.Icon(15f), new Rectangle(nav.X + 8, nav.Y, 32, nav.Height), FriendsSelected ? ModernTheme.Text : ModernTheme.Interactive);
        ModernTheme.DrawText(g, "Amigos", ModernTheme.Semibold(11f), new Rectangle(nav.X + 48, nav.Y, nav.Width - 56, nav.Height), FriendsSelected || _hover == -1 ? ModernTheme.Text : ModernTheme.Interactive);

        ModernTheme.DrawText(g, "MENSAGENS DIRETAS", ModernTheme.Bold(8.25f), new Rectangle(18, CaptionTop + 6 - ScrollY, Width - 60, 22), _hover == -2 ? ModernTheme.TextNormal : ModernTheme.Muted);
        ModernTheme.DrawCenter(g, ModernTheme.Glyph.Add, ModernTheme.Icon(10f), PlusRect, _hover == -2 ? ModernTheme.Text : ModernTheme.Muted);

        if (_items.Count == 0)
            ModernTheme.DrawText(g, "Nenhuma conversa ainda. Clique em + ou em Mensagem na página Amigos.", ModernTheme.F(9.5f),
                new Rectangle(18, RowsTop + 4 - ScrollY, Width - 36, 60), ModernTheme.Muted, TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.Top);

        for (int i = 0; i < _items.Count; i++)
        {
            var r = RowRect(i);
            if (r.Bottom < 0 || r.Top > Height) continue;
            var d = _items[i];
            bool sel = !FriendsSelected && SelectedDmId == d.Id, hov = _hover == i, unread = d.Unread > 0 && !sel;
            var back = sel ? ModernTheme.Selected : hov ? ModernTheme.Hover : ModernTheme.Panel;
            if (sel || hov) ModernTheme.FillRound(g, back, r, 4);
            Avatar.Draw(g, new Rectangle(r.X + 8, r.Y + 5, 32, 32), d.Name, d.OtherUserId, d.AvatarUrl, d.Status, back);
            var color = sel || unread ? ModernTheme.Text : hov ? ModernTheme.TextNormal : ModernTheme.Muted;
            int badgeW = 0;
            if (unread)
            {
                var text = d.Unread > 99 ? "99+" : d.Unread.ToString();
                badgeW = Math.Max(18, TextRenderer.MeasureText(text, ModernTheme.Bold(8f)).Width + 6);
                var br = new Rectangle(r.Right - badgeW - 8, r.Y + (r.Height - 18) / 2, badgeW, 18);
                ModernTheme.FillRound(g, ModernTheme.Red, br, 9);
                ModernTheme.DrawCenter(g, text, ModernTheme.Bold(8f), br, Color.White);
            }
            ModernTheme.DrawText(g, d.Name, unread ? ModernTheme.Semibold(10.5f) : ModernTheme.F(10.5f), new Rectangle(r.X + 50, r.Y, r.Width - 58 - badgeW, r.Height), color);
        }
        DrawScrollThumb(g);
    }

    protected override void Dispose(bool disposing) { if (disposing) AvatarCache.Loaded -= Invalidate; base.Dispose(disposing); }
}

/// <summary>Linhas da página Amigos com botões redondos de ação por linha.</summary>
internal sealed class FriendRows : ScrollCanvas
{
    public enum Kind { Friend, Incoming, Outgoing, Blocked }
    public sealed record Row(Kind Kind, int UserId, string Name, string Username, string Status, string? AvatarUrl, long RequestId);
    public enum RowAction { Message, More, Accept, Reject, Cancel, Unblock }

    const int RowHeight = 62;
    List<Row> _rows = new();
    int _hover = -1;
    RowAction? _hoverAction;
    public string EmptyText { get; set; } = "";
    public event Action<Row, RowAction, Point>? ActionClicked;

    public FriendRows() { BackColor = ModernTheme.Bg; AvatarCache.Loaded += Invalidate; Activities.Changed += Invalidate; }

    public void SetRows(IEnumerable<Row> rows) { _rows = rows.ToList(); ContentHeight = _rows.Count * RowHeight; ClampScroll(); Invalidate(); }

    static RowAction[] Actions(Kind k) => k switch
    {
        Kind.Friend => new[] { RowAction.Message, RowAction.More },
        Kind.Incoming => new[] { RowAction.Accept, RowAction.Reject },
        Kind.Outgoing => new[] { RowAction.Cancel },
        _ => new[] { RowAction.Unblock }
    };

    Rectangle RowRect(int i) => new(0, i * RowHeight - ScrollY, Width - 10, RowHeight);
    Rectangle ButtonRect(Rectangle r, int index, int count) => new(r.Right - 12 - (count - index) * 46 + 10, r.Y + (r.Height - 36) / 2, 36, 36);

    (int Row, RowAction? Act) Hit(Point p)
    {
        for (int i = 0; i < _rows.Count; i++)
        {
            var r = RowRect(i);
            if (!r.Contains(p)) continue;
            var acts = Actions(_rows[i].Kind);
            for (int k = 0; k < acts.Length; k++) if (ButtonRect(r, k, acts.Length).Contains(p)) return (i, acts[k]);
            return (i, null);
        }
        return (-1, null);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var (row, act) = Hit(e.Location);
        if (row != _hover || act != _hoverAction) { _hover = row; _hoverAction = act; Cursor = row >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
        base.OnMouseMove(e);
    }
    protected override void OnMouseLeave(EventArgs e) { _hover = -1; _hoverAction = null; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        var (row, act) = Hit(e.Location);
        if (row < 0) return;
        var r = _rows[row];
        if (e.Button == MouseButtons.Right && r.Kind == Kind.Friend) { ActionClicked?.Invoke(r, RowAction.More, PointToScreen(e.Location)); return; }
        if (act != null) ActionClicked?.Invoke(r, act.Value, PointToScreen(e.Location));
        else if (r.Kind == Kind.Friend) ActionClicked?.Invoke(r, RowAction.Message, PointToScreen(e.Location));
        base.OnMouseClick(e);
    }

    static (string Glyph, string Tip, Color Hover) Look(RowAction a) => a switch
    {
        RowAction.Message => (ModernTheme.Glyph.Message, "Mensagem", ModernTheme.Text),
        RowAction.More => ("\uE712", "Mais", ModernTheme.Text),
        RowAction.Accept => ("\uE73E", "Aceitar", ModernTheme.Green),
        RowAction.Reject => (ModernTheme.Glyph.Close, "Recusar", ModernTheme.Red),
        RowAction.Cancel => (ModernTheme.Glyph.Close, "Cancelar", ModernTheme.Red),
        _ => (ModernTheme.Glyph.Close, "Desbloquear", ModernTheme.Red)
    };

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(ModernTheme.Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (_rows.Count == 0)
        {
            ModernTheme.DrawText(g, EmptyText, ModernTheme.F(10.5f), new Rectangle(0, 40, Width, 60), ModernTheme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.WordBreak);
            return;
        }
        using var line = new Pen(ModernTheme.Separator);
        for (int i = 0; i < _rows.Count; i++)
        {
            var r = RowRect(i);
            if (r.Bottom < 0 || r.Top > Height) continue;
            var row = _rows[i];
            bool hov = i == _hover;
            if (hov) ModernTheme.FillRound(g, ModernTheme.MessageHover, new RectangleF(r.X - 8, r.Y + 1, r.Width + 16, r.Height - 2), 8);
            else if (i > 0 && _hover != i - 1) g.DrawLine(line, r.X, r.Y, r.Right, r.Y);
            var back = hov ? ModernTheme.MessageHover : ModernTheme.Bg;
            Avatar.Draw(g, new Rectangle(r.X + 2, r.Y + 14, 32, 32), row.Name, row.UserId, row.AvatarUrl, row.Kind is Kind.Friend ? row.Status : null, back);
            var nameW = TextRenderer.MeasureText(row.Name, ModernTheme.Semibold(11f)).Width;
            ModernTheme.DrawText(g, row.Name, ModernTheme.Semibold(11f), new Rectangle(r.X + 46, r.Y + 11, Math.Min(nameW + 4, r.Width - 200), 22), ModernTheme.Text);
            if (hov) ModernTheme.DrawText(g, "@" + row.Username, ModernTheme.F(10f), new Rectangle(r.X + 50 + nameW, r.Y + 12, 200, 22), ModernTheme.Muted);
            var sub = row.Kind switch
            {
                Kind.Incoming => "Pedido de amizade recebido",
                Kind.Outgoing => "Pedido de amizade enviado",
                Kind.Blocked => "Bloqueado",
                _ => ModernTheme.StatusLabel(row.Status) == "Invisível" ? "Offline" : ModernTheme.StatusLabel(row.Status)
            };
            var game = row.Kind == Kind.Friend && sub != "Offline" ? Activities.Of(row.UserId) : null;   // v5.1: jogando agora
            if (game != null)
            {
                Activities.DrawIcon(g, game, new Rectangle(r.X + 46, r.Y + 33, 15, 15));
                ModernTheme.DrawText(g, "Jogando " + game.Name, ModernTheme.F(9f), new Rectangle(r.X + 65, r.Y + 32, r.Width - 219, 18), ModernTheme.Green);
            }
            else ModernTheme.DrawText(g, sub, ModernTheme.F(9f), new Rectangle(r.X + 46, r.Y + 32, r.Width - 200, 18), ModernTheme.Muted);

            var acts = Actions(row.Kind);
            for (int k = 0; k < acts.Length; k++)
            {
                var br = ButtonRect(r, k, acts.Length);
                var (glyph, _, hoverColor) = Look(acts[k]);
                bool hb = hov && _hoverAction == acts[k];
                using (var b = new SolidBrush(hov ? ModernTheme.Rail : ModernTheme.Panel)) g.FillEllipse(b, br);
                ModernTheme.DrawCenter(g, glyph, ModernTheme.Icon(12f), br, hb ? hoverColor : ModernTheme.Interactive);
            }
        }
        DrawScrollThumb(g);
    }

    protected override void Dispose(bool disposing) { if (disposing) { AvatarCache.Loaded -= Invalidate; Activities.Changed -= Invalidate; } base.Dispose(disposing); }
}

/// <summary>Barra de abas da página Amigos (Disponível, Todos, Pendente, Bloqueado, Adicionar amigo).</summary>
internal sealed class FriendsTabBar : Control
{
    public enum Tab { Online, All, Pending, Blocked, Add }
    static readonly (Tab Tab, string Label)[] Tabs = { (Tab.Online, "Disponível"), (Tab.All, "Todos"), (Tab.Pending, "Pendente"), (Tab.Blocked, "Bloqueado"), (Tab.Add, "Adicionar amigo") };
    readonly List<(Tab Tab, Rectangle Rect)> _rects = new();
    Tab _current = Tab.Online;
    Tab? _hover;
    int _pending;

    public event Action<Tab>? TabChanged;
    public Tab Current { get => _current; set { _current = value; Invalidate(); } }
    public int PendingCount { get => _pending; set { _pending = value; Invalidate(); } }

    public FriendsTabBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Dock = DockStyle.Top; Height = 48; BackColor = ModernTheme.Bg;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Tab? h = null;
        foreach (var (t, r) in _rects) if (r.Contains(e.Location)) h = t;
        if (h != _hover) { _hover = h; Cursor = h != null ? Cursors.Hand : Cursors.Default; Invalidate(); }
        base.OnMouseMove(e);
    }
    protected override void OnMouseLeave(EventArgs e) { _hover = null; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        foreach (var (t, r) in _rects) if (r.Contains(e.Location)) { _current = t; Invalidate(); TabChanged?.Invoke(t); break; }
        base.OnMouseClick(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(ModernTheme.Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        ModernTheme.DrawCenter(g, ModernTheme.Glyph.People, ModernTheme.Icon(15f), new Rectangle(16, 0, 28, Height - 1), ModernTheme.Muted);
        ModernTheme.DrawText(g, "Amigos", ModernTheme.Semibold(11.5f), new Rectangle(48, 0, 80, Height - 1), ModernTheme.Text);
        using (var sep = new Pen(ModernTheme.Separator)) g.DrawLine(sep, 128, 16, 128, Height - 17);
        _rects.Clear();
        int x = 144;
        foreach (var (tab, label) in Tabs)
        {
            var font = ModernTheme.Semibold(10.5f);
            int w = TextRenderer.MeasureText(label, font).Width + 16 + (tab == Tab.Pending && _pending > 0 ? 24 : 0);
            var r = new Rectangle(x, 12, w, 26);
            _rects.Add((tab, r));
            bool sel = tab == _current, hov = tab == _hover;
            if (tab == Tab.Add)
            {
                ModernTheme.FillRound(g, sel ? Color.Transparent : ModernTheme.GreenButton, r, 4);
                ModernTheme.DrawCenter(g, label, font, r, sel ? ModernTheme.Green : Color.White);
            }
            else
            {
                if (sel || hov) ModernTheme.FillRound(g, sel ? ModernTheme.Selected : ModernTheme.Hover, r, 4);
                var tr = tab == Tab.Pending && _pending > 0 ? new Rectangle(r.X, r.Y, r.Width - 24, r.Height) : r;
                ModernTheme.DrawCenter(g, label, font, tr, sel ? ModernTheme.Text : hov ? ModernTheme.TextNormal : ModernTheme.Interactive);
                if (tab == Tab.Pending && _pending > 0)
                {
                    var br = new Rectangle(r.Right - 26, r.Y + 5, 18, 16);
                    ModernTheme.FillRound(g, ModernTheme.Red, br, 8);
                    ModernTheme.DrawCenter(g, _pending > 9 ? "9+" : _pending.ToString(), ModernTheme.Bold(7.5f), br, Color.White);
                }
            }
            x += w + 12;
        }
        using var line = new Pen(ModernTheme.Divider);
        g.DrawLine(line, 0, Height - 1, Width, Height - 1);
    }
}

/// <summary>Página "Amigos" do Home: listas com ações e a aba "Adicionar amigo".</summary>
internal sealed class FriendsPage : Panel
{
    readonly ApiClient _api = new();
    readonly FriendsTabBar _tabs = new();
    readonly Panel _listHost = new() { Dock = DockStyle.Fill, Padding = new Padding(30, 16, 20, 0), BackColor = ModernTheme.Bg };
    readonly InputBox _search = new("Buscar") { Dock = DockStyle.Top, Height = 36 };
    readonly Label _caption = new() { Dock = DockStyle.Top, Height = 42, Font = ModernTheme.Bold(8.25f), ForeColor = ModernTheme.Muted, TextAlign = ContentAlignment.BottomLeft, Padding = new Padding(2, 0, 0, 10), BackColor = ModernTheme.Bg };
    readonly FriendRows _rows = new() { Dock = DockStyle.Fill };
    readonly Panel _addHost = new() { Dock = DockStyle.Fill, Padding = new Padding(30, 20, 30, 0), BackColor = ModernTheme.Bg, Visible = false };
    readonly InputBox _addInput = new("Você pode adicionar amigos com o nome de usuário deles.") { Height = 52 };
    readonly ModernButton _addSend = new("Enviar solicitação de amizade", ButtonKind.Primary) { Height = 34, Radius = 3 };
    readonly Label _addResult = new() { AutoSize = true, BackColor = ModernTheme.Bg };
    List<SocialUserItem> _friends = new();
    List<FriendRequestItem> _pending = new();
    List<SocialUserItem> _blocked = new();

    public event Action<int, string>? MessageRequested;
    public event Action<int, string>? CallRequested;
    public event Action<int>? PendingCountChanged;

    public FriendsPage()
    {
        Dock = DockStyle.Fill; BackColor = ModernTheme.Bg; Visible = false;
        _search.Fill = ModernTheme.Rail;
        _listHost.Controls.Add(_rows); _listHost.Controls.Add(_caption); _listHost.Controls.Add(_search);

        var addTitle = new Label { Text = "ADICIONAR AMIGO", AutoSize = true, Font = ModernTheme.Bold(11f), ForeColor = ModernTheme.Text, Location = new Point(30, 20), BackColor = ModernTheme.Bg };
        var addDesc = new Label { Text = "Você pode adicionar amigos com o nome de usuário deles.", AutoSize = true, Font = ModernTheme.F(10f), ForeColor = ModernTheme.Interactive, Location = new Point(30, 48), BackColor = ModernTheme.Bg };
        _addInput.Location = new Point(30, 82); _addInput.Box.PlaceholderText = "Digite um nome de usuário";
        _addInput.SetTrailing(_addSend);
        _addResult.Location = new Point(32, 142); _addResult.Font = ModernTheme.F(9.5f);
        _addHost.Controls.AddRange(new Control[] { addTitle, addDesc, _addInput, _addResult });
        _addHost.Resize += (_, _) => _addInput.Width = Math.Min(900, _addHost.Width - 60);
        _addSend.Width = TextRenderer.MeasureText(_addSend.Text, _addSend.Font).Width + 32;

        Controls.Add(_listHost); Controls.Add(_addHost); Controls.Add(_tabs);

        _tabs.TabChanged += _ => Render();
        _search.Box.TextChanged += (_, _) => Render();
        _rows.ActionClicked += async (row, act, p) => await OnAction(row, act, p);
        _addSend.ClickBusy(SendRequest, "Enviando...");
        _addInput.Box.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await SendRequest(); } };
        _addInput.Box.TextChanged += (_, _) => { _addResult.Text = ""; _addSend.Enabled = _addInput.Text.Trim().Length > 0; };
        _addSend.Enabled = false;
    }

    public IReadOnlyList<SocialUserItem> Friends => _friends;

    public async Task RefreshAsync()
    {
        try { _friends = await _api.Friends(); } catch { }
        try { _pending = await _api.PendingFriends(); } catch { }
        try { _blocked = await _api.Blocks(); } catch { }
        var incoming = _pending.Count(x => x.Incoming);
        _tabs.PendingCount = incoming;
        PendingCountChanged?.Invoke(incoming);
        Render();
    }

    public void SetStatus(int userId, string status)
    {
        var i = _friends.FindIndex(f => f.Id == userId);
        if (i < 0) return;
        _friends[i] = _friends[i] with { Status = status };
        Render();
    }

    static bool Online(SocialUserItem f) => !f.Status.Equals("Offline", StringComparison.OrdinalIgnoreCase);

    void Render()
    {
        bool add = _tabs.Current == FriendsTabBar.Tab.Add;
        _addHost.Visible = add; _listHost.Visible = !add;
        if (add) { _addInput.Box.Focus(); return; }
        var q = _search.Text.Trim();
        bool match(string a, string b) => q.Length == 0 || a.Contains(q, StringComparison.CurrentCultureIgnoreCase) || b.Contains(q, StringComparison.CurrentCultureIgnoreCase);
        List<FriendRows.Row> rows; string caption, empty;
        switch (_tabs.Current)
        {
            case FriendsTabBar.Tab.Online:
                rows = _friends.Where(Online).Where(f => match(f.DisplayName, f.Username)).OrderBy(f => f.DisplayName)
                    .Select(f => new FriendRows.Row(FriendRows.Kind.Friend, f.Id, f.DisplayName, f.Username, f.Status, f.AvatarUrl, 0)).ToList();
                caption = $"DISPONÍVEL — {rows.Count}"; empty = "Ninguém por perto para conversar agora.";
                break;
            case FriendsTabBar.Tab.All:
                rows = _friends.Where(f => match(f.DisplayName, f.Username)).OrderByDescending(Online).ThenBy(f => f.DisplayName)
                    .Select(f => new FriendRows.Row(FriendRows.Kind.Friend, f.Id, f.DisplayName, f.Username, f.Status, f.AvatarUrl, 0)).ToList();
                caption = $"TODOS OS AMIGOS — {rows.Count}"; empty = "Você ainda não tem amigos. Use \"Adicionar amigo\" para começar.";
                break;
            case FriendsTabBar.Tab.Pending:
                rows = _pending.Where(p => match(p.DisplayName, p.Username)).OrderByDescending(p => p.Incoming).ThenByDescending(p => p.CreatedAt)
                    .Select(p => new FriendRows.Row(p.Incoming ? FriendRows.Kind.Incoming : FriendRows.Kind.Outgoing, p.UserId,
                        string.IsNullOrWhiteSpace(p.DisplayName) ? p.Username : p.DisplayName, p.Username, "Offline", null, p.Id)).ToList();
                caption = $"PENDENTE — {rows.Count}"; empty = "Não há pedidos de amizade pendentes.";
                break;
            default:
                rows = _blocked.Where(b => match(b.DisplayName, b.Username))
                    .Select(b => new FriendRows.Row(FriendRows.Kind.Blocked, b.Id, b.DisplayName, b.Username, "Offline", null, 0)).ToList();
                caption = $"BLOQUEADOS — {rows.Count}"; empty = "Você não bloqueou ninguém.";
                break;
        }
        _caption.Text = caption; _rows.EmptyText = empty; _rows.SetRows(rows);
    }

    async Task OnAction(FriendRows.Row row, FriendRows.RowAction act, Point p)
    {
        try
        {
            switch (act)
            {
                case FriendRows.RowAction.Message: MessageRequested?.Invoke(row.UserId, row.Name); return;
                case FriendRows.RowAction.Accept: await _api.FriendAction(row.RequestId, "accept"); break;
                case FriendRows.RowAction.Reject: await _api.FriendAction(row.RequestId, "reject"); break;
                case FriendRows.RowAction.Cancel: await _api.RemoveFriend(row.UserId); break;
                case FriendRows.RowAction.Unblock: await _api.UnblockUser(row.UserId); break;
                case FriendRows.RowAction.More:
                {
                    var m = ModernTheme.Menu(); m.MinimumSize = new Size(200, 0);
                    ModernTheme.Item(m, "Enviar mensagem", (_, _) => MessageRequested?.Invoke(row.UserId, row.Name));
                    ModernTheme.Item(m, "Iniciar chamada de voz", (_, _) => CallRequested?.Invoke(row.UserId, row.Name));
                    ModernTheme.Item(m, "Copiar nome de usuário", (_, _) => { try { Clipboard.SetText(row.Username); } catch { } });
                    m.Items.Add(new ToolStripSeparator());
                    ModernTheme.Item(m, "Desfazer amizade", async (_, _) =>
                    {
                        if (!ModernDialog.Confirm(this, $"Remover {row.Name}", $"Tem certeza de que deseja remover @{row.Username} dos seus amigos?", "Remover amigo", danger: true)) return;
                        try { await _api.RemoveFriend(row.UserId); await RefreshAsync(); } catch (Exception ex) { ModernDialog.ShowError(this, "Amigos", ex.Message); }
                    }, danger: true);
                    ModernTheme.Item(m, "Bloquear", async (_, _) =>
                    {
                        if (!ModernDialog.Confirm(this, $"Bloquear {row.Name}", $"@{row.Username} não poderá mais te enviar mensagens diretas e a amizade será desfeita.", "Bloquear", danger: true)) return;
                        try { await _api.BlockUser(row.UserId); await RefreshAsync(); } catch (Exception ex) { ModernDialog.ShowError(this, "Amigos", ex.Message); }
                    }, danger: true);
                    m.Show(p);
                    return;
                }
            }
            await RefreshAsync();
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Amigos", ex.Message); }
    }

    async Task SendRequest()
    {
        var name = _addInput.Text.Trim().TrimStart('@');
        if (name.Length == 0) return;
        try
        {
            var found = (await _api.SearchUsers(name)).FirstOrDefault(u => u.Username.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (found == null) { Result("Hmm, não encontramos ninguém com esse nome de usuário. Confira se digitou certinho.", false); return; }
            await _api.RequestFriend(found.Id);
            Result($"Pronto! Seu pedido de amizade para @{found.Username} foi enviado.", true);
            _addInput.Text = "";
            await RefreshAsync();
        }
        catch (Exception ex) { Result(ex.Message, false); }
        finally { _addSend.Enabled = _addInput.Text.Trim().Length > 0; }
    }

    void Result(string text, bool ok) { _addResult.Text = text; _addResult.ForeColor = ok ? ModernTheme.Green : ModernTheme.Red; _addInput.Error = !ok; }

    public void ShowTab(FriendsTabBar.Tab tab) { _tabs.Current = tab; Render(); }
}
