using Microsoft.AspNetCore.SignalR.Client;
using System.Drawing.Drawing2D;

namespace Vyron;

/// <summary>
/// v2.8 — Amigos e DMs no tema escuro. (A integração completa à janela principal, com a página
/// "Amigos" e as DMs na coluna de canais, é o passo 6 do roteiro.)
/// </summary>
public sealed class SocialForm : Form
{
    readonly ApiClient _api = new();
    readonly PeopleList _friends = new();
    readonly PeopleList _dms = new();
    readonly MessageView _messages = new() { Dock = DockStyle.Fill };
    readonly Composer _composer = new();
    readonly ChannelHeader _header = new();
    readonly IconButton _callButton = new("\uE717", "Iniciar chamada de voz") { GlyphSize = 14f };
    readonly System.Windows.Forms.Timer _typingTimer = new() { Interval = 1200 };
    HubConnection? _hub;
    long _dmId;
    string _dmName = "";
    int _dmPeerId;
    MainForm? _call;

    public SocialForm()
    {
        Text = "Amigos e mensagens diretas • VYRON"; Width = 1120; Height = 720; MinimumSize = new Size(860, 520);
        StartPosition = FormStartPosition.CenterParent; BackColor = ModernTheme.Bg; ForeColor = ModernTheme.TextNormal; Font = ModernTheme.F(10f);
        DarkWindow.Apply(this);

        _friends.Describe = o => o is SocialUserItem u ? new PeopleList.Entry(u.DisplayName, ModernTheme.StatusLabel(u.Status), u.Id, u.Status, 0) : default;
        _dms.Describe = o => o is DmItem d ? new PeopleList.Entry(d.Username, string.IsNullOrWhiteSpace(d.LastMessage) ? "Nenhuma mensagem" : d.LastMessage, d.OtherUserId, null, d.Unread) : default;

        // coluna 1: amigos
        var left = new Panel { Dock = DockStyle.Left, Width = 250, BackColor = ModernTheme.Panel, Padding = new Padding(8, 0, 8, 8) };
        var leftHead = new ServerHeader { Title = "Amigos", Interactive = false };
        var add = new ModernButton("Adicionar amigo", ButtonKind.Success) { Dock = DockStyle.Top, Height = 34 };
        var pending = new ModernButton("Solicitações pendentes", ButtonKind.Secondary) { Dock = DockStyle.Bottom, Height = 34 };
        var profile = new ModernButton("Meu perfil", ButtonKind.Secondary) { Dock = DockStyle.Bottom, Height = 34 };
        var friendsCap = new Label { Text = "TODOS OS AMIGOS", Dock = DockStyle.Top, Height = 34, Font = ModernTheme.Bold(8.25f), ForeColor = ModernTheme.Muted, TextAlign = ContentAlignment.BottomLeft, Padding = new Padding(8, 0, 0, 6) };
        _friends.Dock = DockStyle.Fill;
        left.Controls.Add(_friends); left.Controls.Add(friendsCap); left.Controls.Add(Spacer(8)); left.Controls.Add(add); left.Controls.Add(Spacer(10));
        left.Controls.Add(Spacer(6, DockStyle.Bottom)); left.Controls.Add(pending); left.Controls.Add(Spacer(6, DockStyle.Bottom)); left.Controls.Add(profile);
        left.Controls.Add(leftHead);

        // coluna 2: DMs
        var middle = new Panel { Dock = DockStyle.Left, Width = 250, BackColor = ModernTheme.Panel, Padding = new Padding(8, 0, 8, 8) };
        var dmHead = new ServerHeader { Title = "Mensagens diretas", Interactive = false };
        var dmCap = new Label { Text = "CONVERSAS", Dock = DockStyle.Top, Height = 34, Font = ModernTheme.Bold(8.25f), ForeColor = ModernTheme.Muted, TextAlign = ContentAlignment.BottomLeft, Padding = new Padding(8, 0, 0, 6) };
        _dms.Dock = DockStyle.Fill;
        middle.Controls.Add(_dms); middle.Controls.Add(dmCap); middle.Controls.Add(dmHead);
        var divider = new Panel { Dock = DockStyle.Left, Width = 1, BackColor = ModernTheme.Divider };

        // coluna 3: conversa
        var right = new Panel { Dock = DockStyle.Fill, BackColor = ModernTheme.Bg };
        _header.Clear("Selecione uma conversa");
        _header.MembersToggle.Visible = false;
        _callButton.HoverBack = ModernTheme.Bg; _callButton.Visible = false;
        _header.Controls.Add(_callButton);
        _header.Resize += (_, _) => _callButton.Location = new Point(_header.Width - 48, 8);
        _composer.SetPlaceholder("Selecione uma conversa", false);
        right.Controls.Add(_messages); right.Controls.Add(_composer); right.Controls.Add(_header);

        Controls.Add(right); Controls.Add(middle); Controls.Add(divider); Controls.Add(left);

        add.Click += async (_, __) => await Search();
        pending.ClickBusy(Pending, "Carregando...");
        profile.Click += async (_, __) => await Profile();
        _callButton.ClickBusy(Call);
        _friends.DoubleClick += async (_, __) => await OpenFriendDm();
        _dms.Click += async (_, __) => await OpenSelectedDm();
        _composer.SendRequested += async t => await Send(t);
        StickerBridge.Attach(this, _api, _messages, _composer, async key => { if (_dmId != 0) await _api.SendDmSticker(_dmId, key); }, () => _dmId != 0);   // v7.68
        _messages.JoinInviteRequested += code => InviteBus.Request(code);
        _messages.ReactRequested += async (id, emoji) => { try { await _api.ReactDm(id, emoji); } catch (Exception ex) { ModernDialog.ShowError(this, "Reação", ex.Message); } };   // v7.65
        _messages.ReportRequested += m => { using var d = new ReportDialog(_api, "dm", m.Id, null, m.AuthorName); d.ShowModal(this); };   // v6.3
        _messages.ConcernRequested += m => _ = SupportUi.Concern(this, _api, m.UserId, m.AuthorName);   // v6.3 passo 4
        _messages.QuoteRequested += q => { _composer.Input.AppendText((_composer.Input.TextLength > 0 ? Environment.NewLine : "") + q.Replace("\n", Environment.NewLine)); _composer.Input.Focus(); };
        _messages.TypeToComposer += k => { if (_dmId == 0) return; _composer.Input.AppendText(k); _composer.Input.Focus(); _composer.Input.SelectionStart = _composer.Input.TextLength; };
        _composer.Input.TextChanged += async (_, __) => await Typing();
        _typingTimer.Tick += async (_, __) => { _typingTimer.Stop(); if (_hub != null && _dmId > 0) try { await _hub.InvokeAsync("TypingDirect", _dmId, false); } catch { } };

        Shown += async (_, __) => await Start();
        FormClosed += async (_, __) => { _typingTimer.Dispose(); if (_hub != null) await _hub.DisposeAsync(); };
    }

    static Panel Spacer(int h, DockStyle dock = DockStyle.Top) => new() { Dock = dock, Height = h, BackColor = Color.Transparent };

    async Task Start()
    {
        try
        {
            _hub = new HubConnectionBuilder().WithUrl(ClientSession.ServerUrl.TrimEnd('/') + "/hubs/chat", o => { o.AccessTokenProvider = () => Task.FromResult<string?>(ClientSession.Token); o.Headers["X-Vyron-Version"] = ApiClient.AppVersion; NetFix.UseFor(o); }).WithAutomaticReconnect().Build();
            _hub.On<DirectMessageItem>("DirectMessageCreated", m => BeginInvoke(() => Add(m)));
            _hub.On<long, long, List<ReactionItem>>("DirectReactionsChanged", (conv, id, list) => BeginInvoke(() => { if (conv == _dmId) _messages.SetReactions(id, list); }));   // v7.65: reações também nesta janela
            _hub.On<long, int, bool>("DirectTyping", (id, uid, on) => BeginInvoke(() => { if (id == _dmId) _messages.SetTyping(on ? $"<b>{MessageView.Html(_dmName)}</b> está digitando..." : ""); }));
            _hub.On<int, string>("PresenceChanged", (_, __) => BeginInvoke(new Action(async () => await LoadFriends())));
            _hub.On<object>("FriendRequestReceived", _ => BeginInvoke(new Action(async () => await LoadFriends())));
            _hub.On<object>("DirectNotification", _ => BeginInvoke(new Action(async () => await LoadDms())));
            _hub.Reconnected += async _ => { if (_dmId > 0 && _hub != null) await _hub.InvokeAsync("JoinDirect", _dmId); };
            await _hub.StartAsync();
            await LoadFriends(); await LoadDms();
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Social", ex.Message); }
    }

    async Task LoadFriends() { try { _friends.SetItems((await _api.Friends()).Cast<object>()); } catch { } }
    async Task LoadDms() { try { _dms.SetItems((await _api.Dms()).Cast<object>(), keepSelectionId: _dmId); } catch { } }

    async Task OpenFriendDm()
    {
        if (_friends.SelectedItem is not SocialUserItem u) return;
        try { var c = await _api.OpenDm(u.Id); await LoadDms(); await OpenDm(c.Id, u.DisplayName, u.Id); }
        catch (Exception ex) { ModernDialog.ShowError(this, "Mensagem direta", ex.Message); }
    }

    async Task OpenSelectedDm() { if (_dms.SelectedItem is DmItem d && d.Id != _dmId) await OpenDm(d.Id, d.Username, d.OtherUserId); }

    async Task OpenDm(long id, string name, int peerId)
    {
        if (_hub == null) return;
        if (_dmId > 0) try { await _hub.InvokeAsync("LeaveDirect", _dmId); } catch { }
        _dmId = id; _dmName = name; _dmPeerId = peerId;
        _header.SetChannel(name, false, prefix: "@"); _callButton.Visible = true;
        _composer.SetPlaceholder($"Conversar com @{name}", true);
        _messages.Reset(name, "dm", ReadState.Get("dm" + id), (peerId, name));
        try
        {
            await _hub.InvokeAsync("JoinDirect", id);
            var history = await _api.DmHistory(id);
            if (_dmId != id) return;
            _messages.SetHistory(history.Select(m => ToView(m)), false);
            if (history.Count > 0) ReadState.Set("dm" + id, history[^1].Id);
            await _api.ReadDm(id); await LoadDms();
            _composer.Input.Focus();
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Mensagem direta", ex.Message); }
    }

    ViewMessage ToView(DirectMessageItem m)
    {
        var mine = m.SenderUserId == ClientSession.UserId;
        var name = mine ? ClientSession.Username : _dmName;
        return new ViewMessage(m.Id, m.SenderUserId, name, name, "", "#F2F3F5", m.Type, m.Content, m.CreatedAt, m.Attachment,
            m.Reply, m.EditedAt != null, m.Reactions, Pinned: m.PinnedAt != null, ExpiresAt: m.ExpiresAt, Sticker: m.Sticker);   // v7.65: reações (e anexo, resposta, figurinha) nesta janela
    }

    void Add(DirectMessageItem m)
    {
        if (m.ConversationId != _dmId) return;
        _messages.SetTyping("");
        _messages.Append(ToView(m));
        if (ContainsFocus || Form.ActiveForm == this) ReadState.Set("dm" + m.ConversationId, m.Id);
    }

    async Task Send(string t)
    {
        if (_dmId == 0) return;
        _composer.Clear();
        try { await _api.SendDm(_dmId, t); }
        catch (Exception ex) { _composer.Input.Text = t; ModernDialog.ShowError(this, "Mensagem não enviada", ex.Message); }
    }

    async Task Typing()
    {
        if (_hub == null || _dmId == 0 || _composer.Input.TextLength == 0) return;
        try { await _hub.InvokeAsync("TypingDirect", _dmId, true); } catch { }
        _typingTimer.Stop(); _typingTimer.Start();
    }

    async Task Call()
    {
        if (_dmId == 0) { ModernDialog.ShowInfo(this, "Chamada", "Abra uma conversa primeiro."); return; }
        try
        {
            if (_call != null && !_call.IsDisposed) { _call.Activate(); return; }
            var s = await _api.DirectVoiceSession(_dmId);
            _call = new MainForm(s); _call.FormClosed += (_, __) => _call = null; _call.Show(this);
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Chamada privada", ex.Message); }
    }

    async Task Search()
    {
        var q = ModernPromptDialog.Show(this, "Adicionar amigo", "Digite um nome de usuário", "Buscar usuário", null, "Você pode adicionar amigos pelo nome de usuário.");
        if (q == null) return;
        try
        {
            var xs = await _api.SearchUsers(q);
            if (xs.Count == 0) { ModernDialog.ShowInfo(this, "Adicionar amigo", "Nenhum usuário encontrado com esse nome."); return; }
            var picked = SelectForm.Pick(this, "Enviar solicitação de amizade", xs.Cast<object>(),
                o => o is SocialUserItem u ? new PeopleList.Entry($"{u.DisplayName} (@{u.Username})", ModernTheme.StatusLabel(u.Status), u.Id, u.Status, 0) : default, "Enviar solicitação");
            if (picked is not SocialUserItem sel) return;
            await _api.RequestFriend(sel.Id);
            ModernDialog.ShowInfo(this, "Solicitação enviada", $"Sua solicitação de amizade para @{sel.Username} foi enviada.");
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Adicionar amigo", ex.Message); }
    }

    async Task Pending()
    {
        try
        {
            var xs = await _api.PendingFriends();
            if (xs.Count == 0) { ModernDialog.ShowInfo(this, "Solicitações pendentes", "Não há solicitações de amizade pendentes."); return; }
            var picked = SelectForm.Pick(this, "Solicitações pendentes", xs.Cast<object>(),
                o => o is FriendRequestItem f ? new PeopleList.Entry("@" + f.Username, "Solicitação de amizade recebida", f.UserId, null, 0) : default, "Responder");
            if (picked is not FriendRequestItem req) return;
            var options = new List<(string, string, string, string)>
            {
                ("accept", "\uE73E", "Aceitar", $"Adicionar @{req.Username} aos seus amigos"),
                ("reject", ModernTheme.Glyph.Close, "Recusar", "Ignorar esta solicitação")
            };
            var action = ModernChoiceDialog.Show(this, "Solicitação de amizade", "@" + req.Username, options, "accept");
            if (action == null) return;
            await _api.FriendAction(req.Id, action);
            await LoadFriends();
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Solicitações", ex.Message); }
    }

    async Task Profile()
    {
        try
        {
            var p = await _api.MyProfile();
            using var f = new ProfileForm(p);
            if (f.ShowModal(this) != DialogResult.OK) return;
            await _api.UpdateProfile(f.DisplayNameValue, f.BioValue, f.AvatarValue, f.StatusValue);
            if (f.PendingAvatar != null) await _api.UploadAvatar(f.PendingAvatar);
            else if (f.RemoveAvatar) await _api.RemoveAvatar();
            if (_hub != null) await _hub.InvokeAsync("SetPresence", f.StatusValue);
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Perfil", ex.Message); }
    }
}

/// <summary>Lista de pessoas desenhada à mão: avatar, nome, subtítulo e badge de não lidas.</summary>
internal sealed class PeopleList : ListBox
{
    public readonly record struct Entry(string Name, string Sub, int Seed, string? Status, int Badge);
    public Func<object, Entry> Describe { get; set; } = o => new Entry(o.ToString() ?? "", "", 0, null, 0);
    int _hover = -1;

    public PeopleList()
    {
        DrawMode = DrawMode.OwnerDrawFixed; ItemHeight = 44; BorderStyle = BorderStyle.None; IntegralHeight = false;
        BackColor = ModernTheme.Panel; ForeColor = ModernTheme.TextNormal; Font = ModernTheme.F(10f);
        DarkWindow.DarkScroll(this);
    }

    public void SetItems(IEnumerable<object> items, long keepSelectionId = 0)
    {
        BeginUpdate();
        Items.Clear();
        foreach (var i in items) Items.Add(i);
        if (keepSelectionId > 0)
            for (int i = 0; i < Items.Count; i++)
                if (Items[i] is DmItem d && d.Id == keepSelectionId) { SelectedIndex = i; break; }
        EndUpdate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int i = IndexFromPoint(e.Location);
        if (i != _hover) { _hover = i; Cursor = i >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        var g = e.Graphics;
        using (var bg = new SolidBrush(ModernTheme.Panel)) g.FillRectangle(bg, e.Bounds);
        if (e.Index < 0 || e.Index >= Items.Count) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var it = Describe(Items[e.Index]);
        bool sel = (e.State & DrawItemState.Selected) != 0, hov = e.Index == _hover;
        var r = new Rectangle(e.Bounds.X, e.Bounds.Y + 1, e.Bounds.Width - 2, e.Bounds.Height - 2);
        var back = sel ? ModernTheme.Selected : hov ? ModernTheme.Hover : ModernTheme.Panel;
        if (sel || hov) ModernTheme.FillRound(g, back, r, 4);
        Avatar.Draw(g, new Rectangle(r.X + 8, r.Y + 5, 32, 32), it.Name, it.Seed, null, it.Status, back);
        ModernTheme.DrawText(g, it.Name, ModernTheme.Semibold(10.5f), new Rectangle(r.X + 50, r.Y + 3, r.Width - 90, 20), sel || hov ? ModernTheme.Text : ModernTheme.Interactive);
        ModernTheme.DrawText(g, it.Sub, ModernTheme.F(8.5f), new Rectangle(r.X + 50, r.Y + 21, r.Width - 90, 18), ModernTheme.Muted);
        if (it.Badge > 0)
        {
            var text = it.Badge > 99 ? "99+" : it.Badge.ToString();
            var w = Math.Max(18, TextRenderer.MeasureText(text, ModernTheme.Bold(8f)).Width + 6);
            var br = new Rectangle(r.Right - w - 8, r.Y + (r.Height - 18) / 2, w, 18);
            ModernTheme.FillRound(g, ModernTheme.Red, br, 9);
            ModernTheme.DrawCenter(g, text, ModernTheme.Bold(8f), br, Color.White);
        }
    }
}

/// <summary>Modal para escolher um item de uma lista (resultado de busca, solicitações...).</summary>
internal sealed class SelectForm : ModernModal
{
    readonly PeopleList _list = new();

    SelectForm(string title, IEnumerable<object> items, Func<object, PeopleList.Entry> describe, string confirm) : base(title, null, 460)
    {
        _list.Describe = describe; _list.SetItems(items);
        _list.Location = new Point(16, 0); _list.Size = new Size(Width - 32, Math.Min(6, Math.Max(2, _list.Items.Count)) * _list.ItemHeight);
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
        Body.Controls.Add(_list);
        AddFooterButton(confirm, ButtonKind.Primary, DialogResult.OK);
        AddFooterButton("Cancelar", ButtonKind.Link, DialogResult.Cancel);
        _list.DoubleClick += (_, _) => { if (_list.SelectedItem != null) { DialogResult = DialogResult.OK; Close(); } };
        SetBodyHeight(_list.Height);
    }

    public static object? Pick(IWin32Window owner, string title, IEnumerable<object> items, Func<object, PeopleList.Entry> describe, string confirm = "Selecionar")
    {
        using var f = new SelectForm(title, items, describe, confirm);
        return f.ShowModal(owner) == DialogResult.OK ? f._list.SelectedItem : null;
    }
}

/// <summary>Editar perfil: nome de exibição, bio, avatar (URL) e status.</summary>
internal sealed class ProfileForm : ModernModal
{
    readonly InputBox _name = new("Como os outros veem você");
    readonly InputBox _bio = new("Conte um pouco sobre você", multiline: true);
    readonly ImagePreview _preview = new();
    readonly List<ModernButton> _statusButtons = new();
    readonly string _currentAvatar;
    string _status;

    public string DisplayNameValue => _name.Text.Trim();
    public string BioValue => _bio.Text.Trim();
    /// <summary>Endereço atual (o upload de um novo avatar é feito depois de salvar, com PendingAvatar).</summary>
    public string AvatarValue => _currentAvatar;
    public string StatusValue => _status;
    /// <summary>v3.4: novo avatar escolhido (PNG 256x256) ou null.</summary>
    public byte[]? PendingAvatar { get; private set; }
    public bool RemoveAvatar { get; private set; }

    public ProfileForm(UserProfileItem p) : base("Meu perfil", "@" + p.Username, 500)
    {
        _status = string.IsNullOrWhiteSpace(p.Status) ? "Online" : p.Status;
        _currentAvatar = p.AvatarUrl ?? "";
        int w = Width - 32, y = 0;
        void field(string caption, Control c)
        {
            var cap = ModernTheme.Caption(caption); cap.Location = new Point(16, y); Body.Controls.Add(cap); y += 24;
            c.Location = new Point(16, y); c.Width = w; Body.Controls.Add(c); y += c.Height + 12;
        }

        // v3.4: avatar enviado como imagem (recortado em quadrado), como no Discord
        var avCap = ModernTheme.Caption("Avatar"); avCap.Location = new Point(16, y); Body.Controls.Add(avCap); y += 26;
        _preview.Location = new Point(16, y); _preview.Label = string.IsNullOrWhiteSpace(p.DisplayName) ? p.Username : p.DisplayName; _preview.Seed = p.Id; _preview.Url = _currentAvatar;
        Body.Controls.Add(_preview);
        var change = new ModernButton("Mudar avatar", ButtonKind.Primary) { Location = new Point(120, y + 12), Height = 34, Width = 140 };
        var remove = new ModernButton("Remover avatar", ButtonKind.Link) { Location = new Point(268, y + 12), Height = 34, Width = 140, Enabled = _currentAvatar.Length > 0 };
        var hint = new Label { Text = "PNG, JPG ou GIF. A imagem é recortada no centro.", Font = ModernTheme.F(8.75f), ForeColor = ModernTheme.Muted, Location = new Point(120, y + 52), Size = new Size(w - 110, 18), BackColor = Color.Transparent };
        change.Click += (_, _) =>
        {
            var png = ImageTools.Pick(this, "Escolha o seu avatar");
            if (png == null) return;
            PendingAvatar = png; RemoveAvatar = false; _preview.SetLocal(png); remove.Enabled = true;
        };
        remove.Click += (_, _) => { PendingAvatar = null; RemoveAvatar = true; _preview.SetLocal(null); _preview.Url = null; _preview.Invalidate(); remove.Enabled = false; };
        Body.Controls.Add(change); Body.Controls.Add(remove); Body.Controls.Add(hint);
        y += 100;

        _name.Text = p.DisplayName; _bio.Text = p.Bio;
        field("Nome de exibição", _name);
        field("Sobre mim", _bio);

        var statusCap = ModernTheme.Caption("Status"); statusCap.Location = new Point(16, y); Body.Controls.Add(statusCap); y += 24;
        int x = 16;
        foreach (var st in new[] { "Online", "Away", "Busy", "Offline" })
        {
            var b = new ModernButton(ModernTheme.StatusLabel(st), st.Equals(_status, StringComparison.OrdinalIgnoreCase) ? ButtonKind.Primary : ButtonKind.Secondary)
            { Location = new Point(x, y), Width = (w - 18) / 4, Height = 34, Tag = st, Font = ModernTheme.Semibold(9f) };
            b.Click += (_, _) => { _status = (string)b.Tag!; foreach (var o in _statusButtons) o.Kind = ReferenceEquals(o, b) ? ButtonKind.Primary : ButtonKind.Secondary; };
            _statusButtons.Add(b); Body.Controls.Add(b); x += b.Width + 6;
        }
        y += 40;
        AddFooterButton("Salvar alterações", ButtonKind.Success, DialogResult.OK);
        AddFooterButton("Cancelar", ButtonKind.Link, DialogResult.Cancel);
        SetBodyHeight(y);
    }
}
