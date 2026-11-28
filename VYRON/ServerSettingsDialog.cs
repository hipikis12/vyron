using System.Drawing.Drawing2D;

namespace Vyron;

/// <summary>
/// v3.4 — "Configurações do servidor" no estilo Discord (substitui o ServerAdminForm):
/// Visão geral (nome e ícone), Cargos (criar, cor, exibir separado, permissões, ordem) e Membros
/// (cargos personalizados, cargo base, expulsar, banir). Excluir servidor fica no fim da navegação (só o dono).
/// </summary>
internal sealed partial class ServerSettingsDialog : ModernModal
{
    static readonly string[] Palette =
    {
        "#1ABC9C", "#2ECC71", "#3498DB", "#9B59B6", "#E91E63", "#F1C40F", "#E67E22", "#E74C3C", "#95A5A6", "#607D8B",
        "#11806A", "#1F8B4C", "#206694", "#71368A", "#AD1457", "#C27C0E", "#A84300", "#992D22", "#979C9F", "#546E7A"
    };

    static readonly (Perm Perm, string Title, string Description)[] PermInfo =
    {
        (Perm.ManageServer, "Gerenciar servidor", "Mudar o nome e o ícone do servidor."),
        (Perm.ManageRoles, "Gerenciar cargos", "Criar e editar cargos abaixo do seu e dar ou tirar esses cargos das pessoas."),
        (Perm.ManageChannels, "Gerenciar canais", "Criar, renomear, excluir e reordenar canais e categorias."),
        (Perm.ManageMessages, "Gerenciar mensagens", "Excluir mensagens de outras pessoas, fixar mensagens e marcar todos com @all."),
        (Perm.KickMembers, "Expulsar membros", "Remover pessoas do servidor (elas podem voltar com convite)."),
        (Perm.BanMembers, "Banir membros", "Remover e impedir a volta com convites."),
        (Perm.ModerateVoice, "Moderar voz", "Silenciar, ensurdecer e desconectar pessoas nas salas de voz."),
        (Perm.UseTv, "Usar a TV", "Escolher canais, filmes e séries no canal de TV (app para Windows) e transmitir na sala de voz.")   // v6.25
    };

    readonly ApiClient _api = new();
    ServerItem _server;
    readonly Perm _perms;
    readonly MemberItem? _me;
    readonly Panel _nav = new() { Dock = DockStyle.Left, Width = 200, BackColor = ModernTheme.Panel, Padding = new Padding(10, 12, 8, 12) };
    readonly Panel _pages = new() { Dock = DockStyle.Fill, BackColor = ModernTheme.Bg };
    readonly Dictionary<string, (NavItem Item, Panel Page)> _sections = new();
    List<RoleItem> _roles = new();
    List<MemberItem> _members = new();

    // visão geral
    readonly InputBox _name = new("Nome do servidor");
    readonly ImagePreview _icon = new() { Rounded = true, Size = new Size(100, 100) };
    byte[]? _pendingIcon;
    bool _removeIcon;
    // v5.2: sala Ausente
    readonly ComboBox _afkRoom = SettingsDialog.Combo(), _afkTime = SettingsDialog.Combo();
    List<ChannelItem> _voiceRooms = new();
    static readonly (int Minutes, string Label)[] AfkTimes = { (1, "1 minuto"), (5, "5 minutos"), (10, "10 minutos"), (15, "15 minutos"), (30, "30 minutos"), (60, "1 hora"), (0, "Nunca mover sozinho") };

    // cargos
    readonly ListBox _roleList = new() { DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 34, BorderStyle = BorderStyle.None, IntegralHeight = false, BackColor = ModernTheme.Bg };
    readonly Panel _editor = new() { BackColor = ModernTheme.Bg, AutoScroll = true };
    readonly InputBox _roleName = new("novo cargo");
    readonly Panel _swatches = new() { BackColor = ModernTheme.Bg };
    readonly ToggleSwitch _hoist = new();
    readonly Dictionary<Perm, ToggleSwitch> _permToggles = new();
    readonly ModernButton _saveRole = new("Salvar alterações", ButtonKind.Success) { Height = 34, Width = 160 };
    readonly ModernButton _deleteRole = new("Excluir cargo", ButtonKind.Danger) { Height = 34, Width = 130 };
    readonly Label _roleHint = new() { Font = ModernTheme.F(9f), ForeColor = ModernTheme.Muted, BackColor = Color.Transparent, AutoSize = false };
    string _roleColor = "";

    // membros
    readonly PeopleList _memberList = new();

    /// <summary>Algo do servidor (nome/ícone) mudou: a barra de servidores precisa recarregar.</summary>
    public bool Changed { get; private set; }

    bool Can(Perm p) => (_perms & p) == p;
    bool IsAdmin => ModernTheme.RoleRank(_me?.Role ?? _server.Role) >= 3;
    int MyTop => _me == null ? -1 : (_me.RoleIds ?? new List<int>()).Select(id => _roles.FirstOrDefault(r => r.Id == id)?.Position ?? -1).DefaultIfEmpty(-1).Max();
    bool CanEditRole(RoleItem r) => Can(Perm.ManageRoles) && (IsAdmin || r.Position < MyTop);

    public ServerSettingsDialog(ServerItem server, Perm perms, MemberItem? me, string section = "overview") : base($"Configurações do servidor", server.Name, 900)
    {
        _server = server; _perms = perms; _me = me;
        Body.Padding = new Padding(0);
        Body.Controls.Add(_pages); Body.Controls.Add(_nav);

        AddSection("overview", "Visão geral", BuildOverview());
        AddSection("roles", "Cargos", BuildRoles());
        AddSection("members", "Membros", BuildMembers());
        AddSection("emojis", "Emojis", BuildEmojis());   // v5.7
        AddSection("alerts", "Avisos e arquivos", BuildAlerts());   // v6.22
        if (ModernTheme.RoleRank(me?.Role ?? server.Role) >= 2 || (perms & (Perm.ManageServer | Perm.KickMembers | Perm.BanMembers | Perm.ManageRoles)) != 0)
            AddSection("audit", "Registro de auditoria", BuildAudit());   // v3.5
        if (ModernTheme.RoleRank(server.Role) >= 4)
        {
            var del = new NavItem("Excluir servidor") { Dock = DockStyle.Bottom, TextColor = ModernTheme.Red };
            del.Click += async (_, _) => await DeleteServer();
            _nav.Controls.Add(del);
        }
        HideFooter();
        SetBodyHeight(580);
        ShowSection(_sections.ContainsKey(section) ? section : "overview");
        Shown += async (_, _) => await Reload();
    }

    // ── navegação ──────────────────────────────────────────────
    void AddSection(string key, string title, Panel page)
    {
        var item = new NavItem(title) { Dock = DockStyle.Top };
        item.Click += (_, _) => ShowSection(key);
        _nav.Controls.Add(item); _nav.Controls.SetChildIndex(item, 0);
        page.Dock = DockStyle.Fill; page.Visible = false;
        _pages.Controls.Add(page);
        _sections[key] = (item, page);
        if (_sections.Count == 1)
        {
            var cap = new Label { Text = _server.Name.ToUpperInvariant(), Font = ModernTheme.Bold(7.75f), ForeColor = ModernTheme.Muted, Dock = DockStyle.Top, Height = 26, Padding = new Padding(8, 6, 0, 0), BackColor = Color.Transparent, AutoEllipsis = true };
            _nav.Controls.Add(cap); _nav.Controls.SetChildIndex(cap, _nav.Controls.Count - 1);
        }
    }

    void ShowSection(string key)
    {
        foreach (var (k, v) in _sections) { v.Item.Selected = k == key; v.Page.Visible = k == key; }
        if (key == "audit") _ = LoadAudit();
        if (key == "emojis") _ = LoadEmojis();
    }

    static Panel Page(string title)
    {
        var p = new Panel { BackColor = ModernTheme.Bg };
        p.Controls.Add(new Label { Text = title, Font = ModernTheme.Bold(14f), ForeColor = ModernTheme.Text, AutoSize = false, Bounds = new Rectangle(28, 16, 600, 30), BackColor = Color.Transparent });
        return p;
    }

    async Task Reload()
    {
        try { _roles = await _api.Roles(_server.Id); } catch { _roles = new(); }
        try { _members = await _api.Members(_server.Id); } catch { _members = new(); }
        try { _voiceRooms = (await _api.Channels(_server.Id)).Where(c => c.Type.Equals("Voice", StringComparison.OrdinalIgnoreCase)).OrderBy(c => c.Position).ToList(); } catch { _voiceRooms = new(); }
        _afkRoom.Items.Clear(); _afkRoom.Items.Add("Nenhuma");
        foreach (var c in _voiceRooms) _afkRoom.Items.Add(c.Name);
        var idx = _voiceRooms.FindIndex(c => c.Id == _server.AfkChannelId);
        _afkRoom.SelectedIndex = idx + 1;
        FillRoles(null);
        FillMembers();
        await LoadAlerts();   // v6.22
    }

    void Err(string title, Exception ex) => ModernDialog.ShowError(this, title, ex.Message);

    // ── Visão geral ────────────────────────────────────────────
    Panel BuildOverview()
    {
        var p = Page("Visão geral do servidor");
        bool can = Can(Perm.ManageServer);
        _icon.Location = new Point(28, 64); _icon.Label = _server.Name; _icon.Url = _server.IconUrl;
        p.Controls.Add(_icon);
        var upload = new ModernButton("Enviar imagem", ButtonKind.Primary) { Location = new Point(146, 74), Height = 34, Width = 140, Enabled = can };
        var remove = new ModernButton("Remover", ButtonKind.Link) { Location = new Point(292, 74), Height = 34, Width = 100, Enabled = can && !string.IsNullOrEmpty(_server.IconUrl) };
        p.Controls.Add(upload); p.Controls.Add(remove);
        p.Controls.Add(new Label { Text = "Recomendado: imagem quadrada de pelo menos 512x512.", Font = ModernTheme.F(9f), ForeColor = ModernTheme.Muted, Bounds = new Rectangle(146, 116, 400, 20), BackColor = Color.Transparent });
        upload.Click += (_, _) =>
        {
            var png = ImageTools.Pick(this, "Ícone do servidor", 512);
            if (png == null) return;
            _pendingIcon = png; _removeIcon = false; _icon.SetLocal(png); remove.Enabled = true;
        };
        remove.Click += (_, _) => { _pendingIcon = null; _removeIcon = true; _icon.SetLocal(null); _icon.Url = null; _icon.Invalidate(); remove.Enabled = false; };

        var cap = ModernTheme.Caption("Nome do servidor"); cap.Location = new Point(28, 186); p.Controls.Add(cap);
        _name.SetBounds(28, 212, 420, 40); _name.Text = _server.Name; _name.Box.ReadOnly = !can; p.Controls.Add(_name);
        // v5.2: sala Ausente (AFK)
        var capAfk = ModernTheme.Caption("Sala Ausente"); capAfk.Location = new Point(28, 270); p.Controls.Add(capAfk);
        _afkRoom.SetBounds(28, 296, 260, 30); _afkRoom.Enabled = can; p.Controls.Add(_afkRoom);
        _afkTime.SetBounds(300, 296, 180, 30); _afkTime.Enabled = can; p.Controls.Add(_afkTime);
        foreach (var t in AfkTimes) _afkTime.Items.Add(t.Label);
        _afkTime.SelectedIndex = Math.Max(0, Array.FindIndex(AfkTimes, t => t.Minutes == _server.AfkTimeoutMinutes));
        p.Controls.Add(new Label { Text = "Quem ficar silenciado (microfone ou fone) por esse tempo vai para a sala Ausente, onde ninguém fala. Moderadores também podem mover pessoas para lá.", Font = ModernTheme.F(9f), ForeColor = ModernTheme.Muted, Bounds = new Rectangle(28, 332, 560, 36), BackColor = Color.Transparent });

        var save = new ModernButton("Salvar alterações", ButtonKind.Success) { Location = new Point(28, 380), Height = 36, Width = 170, Enabled = can };
        save.ClickBusy(SaveOverview, "Salvando...");
        p.Controls.Add(save);
        if (!can) p.Controls.Add(new Label { Text = "Você precisa da permissão Gerenciar servidor para mudar o nome, o ícone ou a sala Ausente.", Font = ModernTheme.F(9.5f), ForeColor = ModernTheme.Muted, Bounds = new Rectangle(28, 428, 560, 22), BackColor = Color.Transparent });
        return p;
    }

    async Task SaveOverview()
    {
        try
        {
            var name = _name.Text.Trim();
            if (name.Length == 0) { _name.Error = true; return; }
            if (name != _server.Name) { await _api.UpdateServer(_server.Id, name); _server = _server with { Name = name }; Changed = true; }
            if (_pendingIcon != null) { var url = await _api.UploadServerIcon(_server.Id, _pendingIcon); _server = _server with { IconUrl = url }; _pendingIcon = null; Changed = true; }
            else if (_removeIcon) { await _api.RemoveServerIcon(_server.Id); _server = _server with { IconUrl = "" }; _removeIcon = false; Changed = true; }
            // v5.2: sala Ausente
            int? afkId = _afkRoom.SelectedIndex > 0 && _afkRoom.SelectedIndex - 1 < _voiceRooms.Count ? _voiceRooms[_afkRoom.SelectedIndex - 1].Id : null;
            int minutes = AfkTimes[Math.Max(0, _afkTime.SelectedIndex)].Minutes;
            if (_voiceRooms.Count > 0 && (afkId != _server.AfkChannelId || minutes != _server.AfkTimeoutMinutes))
            { await _api.SetAfk(_server.Id, afkId, minutes); _server = _server with { AfkChannelId = afkId, AfkTimeoutMinutes = minutes }; Changed = true; }
            ModernDialog.ShowInfo(this, "Servidor", "Alterações salvas.");
        }
        catch (Exception ex) { Err("Salvar servidor", ex); }
    }

    async Task DeleteServer()
    {
        var typed = ModernPromptDialog.Show(this, $"Excluir '{_server.Name}'", _server.Name, "Digite o nome do servidor para confirmar", null,
            "Isso apaga o servidor para todo mundo e não pode ser desfeito.");
        if (typed == null) return;
        if (!typed.Equals(_server.Name, StringComparison.Ordinal)) { ModernDialog.ShowError(this, "Excluir servidor", "O nome digitado não confere."); return; }
        UseWaitCursor = true; _nav.Enabled = false;   // v5.9.1: nada de clicar de novo enquanto exclui
        try { await _api.DeleteServer(_server.Id); Changed = true; DialogResult = DialogResult.OK; Close(); }
        catch (Exception ex) { Err("Excluir servidor", ex); }
        finally { if (!IsDisposed) { UseWaitCursor = false; _nav.Enabled = true; } }
    }

    // ── v5.7: Emojis do servidor ───────────────────────────────
    readonly InputBox _emojiName = new("nome_do_emoji");
    readonly FlowLayoutPanel _emojiList = new() { AutoScroll = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = ModernTheme.Bg };
    readonly Label _emojiCount = new() { Font = ModernTheme.F(9f), ForeColor = ModernTheme.Muted, BackColor = Color.Transparent, AutoSize = false };
    List<EmojiItem> _emojis = new();
    readonly List<(PictureBox Box, string Url)> _emojiPics = new();

    Panel BuildEmojis()
    {
        var p = Page("Emojis");
        bool can = Can(Perm.ManageServer);
        p.Controls.Add(new Label
        {
            Text = "Emojis personalizados que todo mundo do servidor pode usar escrevendo :nome: nas mensagens e nas reações. " +
                   "Imagem PNG, JPG, GIF (pode ser animado) ou WEBP de até 512 KB; o tamanho ideal é 128x128.",
            Font = ModernTheme.F(9.5f), ForeColor = ModernTheme.Muted, Bounds = new Rectangle(28, 52, 620, 40), BackColor = Color.Transparent
        });
        var cap = ModernTheme.Caption("Nome do emoji"); cap.Location = new Point(28, 100); p.Controls.Add(cap);
        _emojiName.SetBounds(28, 126, 260, 40); _emojiName.Box.ReadOnly = !can; _emojiName.Box.MaxLength = 32; p.Controls.Add(_emojiName);
        var upload = new ModernButton("Escolher imagem e enviar", ButtonKind.Primary) { Location = new Point(300, 129), Height = 34, Width = 210, Enabled = can };
        p.Controls.Add(upload);
        _emojiCount.Bounds = new Rectangle(28, 172, 600, 20); p.Controls.Add(_emojiCount);
        _emojiList.Bounds = new Rectangle(28, 198, 640, 360); p.Controls.Add(_emojiList);
        if (!can) p.Controls.Add(new Label { Text = "Você precisa da permissão Gerenciar servidor para adicionar ou remover emojis.", Font = ModernTheme.F(9.5f), ForeColor = ModernTheme.Muted, Bounds = new Rectangle(520, 135, 300, 40), BackColor = Color.Transparent });
        upload.Click += async (_, _) => await UploadEmoji(upload);
        _emojiName.Box.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await UploadEmoji(upload); } };
        AvatarCache.Loaded += OnEmojiImageLoaded;
        Disposed += (_, _) => AvatarCache.Loaded -= OnEmojiImageLoaded;
        return p;
    }

    void OnEmojiImageLoaded()
    {
        if (IsDisposed) return;
        void Apply() { foreach (var (box, url) in _emojiPics) if (box.Image == null) box.Image = AvatarCache.Get(url); }
        if (InvokeRequired) { try { BeginInvoke(new Action(Apply)); } catch { } } else Apply();
    }

    async Task LoadEmojis()
    {
        try { _emojis = await _api.Emojis(_server.Id); }
        catch (Exception ex) { Err("Emojis", ex); _emojis = new(); }
        FillEmojis();
    }

    void FillEmojis()
    {
        _emojiList.SuspendLayout();
        foreach (Control c in _emojiList.Controls.Cast<Control>().ToList()) { _emojiList.Controls.Remove(c); c.Dispose(); }
        _emojiPics.Clear();
        _emojiCount.Text = $"{_emojis.Count} de 50 emojis";
        bool can = Can(Perm.ManageServer);
        foreach (var e in _emojis.OrderBy(x => x.Name))
        {
            var row = new Panel { Size = new Size(600, 44), BackColor = ModernTheme.Panel, Margin = new Padding(0, 0, 0, 6) };
            var pic = new PictureBox { Bounds = new Rectangle(10, 6, 32, 32), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Transparent, Image = AvatarCache.Get(e.Url) };
            _emojiPics.Add((pic, e.Url));
            var name = new Label { Text = $":{e.Name}:", Font = ModernTheme.Semibold(10.5f), ForeColor = ModernTheme.Text, BackColor = Color.Transparent, Bounds = new Rectangle(54, 12, 380, 22), AutoEllipsis = true };
            row.Controls.Add(pic); row.Controls.Add(name);
            if (can)
            {
                var del = new ModernButton("Remover", ButtonKind.Danger) { Bounds = new Rectangle(500, 8, 90, 28), Radius = 3 };
                var item = e;
                del.Click += async (_, _) =>
                {
                    if (!ModernDialog.Confirm(this, "Remover emoji", $"Remover :{item.Name}:? As reações com ele também somem.", "Remover", danger: true)) return;
                    try { await del.RunBusy(() => _api.DeleteEmoji(_server.Id, item.Id)); await LoadEmojis(); }
                    catch (Exception ex) { Err("Remover emoji", ex); }
                };
                row.Controls.Add(del);
            }
            _emojiList.Controls.Add(row);
        }
        _emojiList.ResumeLayout();
    }

    async Task UploadEmoji(ModernButton button)
    {
        var name = _emojiName.Text.Trim().Trim(':').ToLowerInvariant().Replace(' ', '_').Replace('-', '_');
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[a-z0-9_]{2,32}$"))
        {
            _emojiName.Error = true;
            ModernDialog.ShowError(this, "Emoji", "Dê um nome de 2 a 32 letras minúsculas, números ou _ (ex.: festa_boa).");
            return;
        }
        if (_emojis.Any(x => x.Name == name)) { ModernDialog.ShowError(this, "Emoji", $"Já existe um emoji :{name}:."); return; }
        var image = ImageTools.Pick(this, "Imagem do emoji", 128);
        if (image == null) return;
        if (image.Length > ServerLimits.MaxEmojiBytes) { ModernDialog.ShowError(this, "Emoji", $"A imagem ficou maior que {ServerLimits.Kb(ServerLimits.MaxEmojiBytes)}. Use uma imagem menor (GIFs animados costumam ser grandes)."); return; }
        button.BusyText = "Enviando..."; button.Busy = true;
        try
        {
            await _api.UploadEmoji(_server.Id, name, image);
            _emojiName.Text = ""; _emojiName.Error = false;
            await LoadEmojis();
        }
        catch (Exception ex) { Err("Enviar emoji", ex); }
        finally { if (!button.IsDisposed) button.Busy = false; }
    }

    // ── Cargos ─────────────────────────────────────────────────
    Panel BuildRoles()
    {
        var p = Page("Cargos");
        p.Controls.Add(new Label { Text = "Cargos dão cor ao nome, agrupam pessoas na lista de membros e liberam permissões. Quem tem vários cargos soma as permissões.",
            Font = ModernTheme.F(9.5f), ForeColor = ModernTheme.Muted, Bounds = new Rectangle(28, 48, 640, 36), BackColor = Color.Transparent });

        var create = new ModernButton("Criar cargo", ButtonKind.Primary) { Location = new Point(28, 92), Height = 32, Width = 120, Enabled = Can(Perm.ManageRoles) };
        var up = new IconButton("\uE70E", "Subir cargo", 32) { Location = new Point(156, 92), Back = ModernTheme.Bg, HoverBack = ModernTheme.Hover, Enabled = IsAdmin };
        var down = new IconButton(ModernTheme.Glyph.ChevronDown, "Descer cargo", 32) { Location = new Point(192, 92), Back = ModernTheme.Bg, HoverBack = ModernTheme.Hover, Enabled = IsAdmin };
        p.Controls.Add(create); p.Controls.Add(up); p.Controls.Add(down);
        _roleList.SetBounds(28, 132, 200, 400);
        DarkWindow.DarkScroll(_roleList);
        _roleList.DrawItem += DrawRole;
        _roleList.SelectedIndexChanged += (_, _) => LoadEditor(_roleList.SelectedItem as RoleItem);
        p.Controls.Add(_roleList);

        _editor.SetBounds(244, 92, 440, 470);
        DarkWindow.DarkScroll(_editor);
        int y = 0, w = 410;
        var c1 = ModernTheme.Caption("Nome do cargo"); c1.Location = new Point(0, y); _editor.Controls.Add(c1); y += 24;
        _roleName.SetBounds(0, y, w, 40); _editor.Controls.Add(_roleName); y += 52;
        var c2 = ModernTheme.Caption("Cor do cargo"); c2.Location = new Point(0, y); _editor.Controls.Add(c2); y += 24;
        _swatches.SetBounds(0, y, w, 64); BuildSwatches(); _editor.Controls.Add(_swatches); y += 72;
        _editor.Controls.Add(new Label { Text = "Exibir membros com este cargo separadamente", Font = ModernTheme.Semibold(10f), ForeColor = ModernTheme.Text, Bounds = new Rectangle(0, y + 2, w - 60, 22), BackColor = Color.Transparent });
        _hoist.Location = new Point(w - 44, y); _editor.Controls.Add(_hoist); y += 40;
        var c3 = ModernTheme.Caption("Permissões"); c3.Location = new Point(0, y); _editor.Controls.Add(c3); y += 28;
        foreach (var (perm, title, desc) in PermInfo)
        {
            var t = new ToggleSwitch { Location = new Point(w - 44, y) };
            _permToggles[perm] = t;
            _editor.Controls.Add(new Label { Text = title, Font = ModernTheme.Semibold(10f), ForeColor = ModernTheme.Text, Bounds = new Rectangle(0, y, w - 60, 20), BackColor = Color.Transparent });
            _editor.Controls.Add(new Label { Text = desc, Font = ModernTheme.F(8.75f), ForeColor = ModernTheme.Muted, Bounds = new Rectangle(0, y + 21, w - 60, 32), BackColor = Color.Transparent });
            _editor.Controls.Add(t);
            y += 58;
        }
        _roleHint.SetBounds(0, y, w, 36); _editor.Controls.Add(_roleHint); y += 40;
        _saveRole.Location = new Point(0, y); _deleteRole.Location = new Point(170, y);
        _editor.Controls.Add(_saveRole); _editor.Controls.Add(_deleteRole); y += 44;
        _editor.Controls.Add(new Panel { Bounds = new Rectangle(0, y, 10, 10), BackColor = ModernTheme.Bg });
        p.Controls.Add(_editor);

        create.ClickBusy(async () =>
        {
            try { var r = await _api.CreateRole(_server.Id, "novo cargo", "", false, 0); _roles = await _api.Roles(_server.Id); FillRoles(r.Id); }
            catch (Exception ex) { Err("Criar cargo", ex); }
        }, "Criando...");
        up.ClickBusy(() => MoveRole(-1));
        down.ClickBusy(() => MoveRole(1));
        _saveRole.ClickBusy(SaveRole, "Salvando...");
        _deleteRole.Click += async (_, _) => await DeleteRole();
        LoadEditor(null);
        return p;
    }

    void BuildSwatches()
    {
        _swatches.Controls.Clear();
        var none = new Swatch("") { Location = new Point(0, 0), Size = new Size(58, 58) };
        none.Click += (_, _) => PickColor("");
        _swatches.Controls.Add(none);
        for (int i = 0; i < Palette.Length; i++)
        {
            var hex = Palette[i];
            var sw = new Swatch(hex) { Location = new Point(66 + (i % 10) * 30, i < 10 ? 0 : 32), Size = new Size(26, 26) };
            sw.Click += (_, _) => PickColor(hex);
            _swatches.Controls.Add(sw);
        }
        var custom = new IconButton(ModernTheme.Glyph.Edit, "Cor personalizada", 26) { Location = new Point(66 + 10 * 30, 0), Back = ModernTheme.Bg, HoverBack = ModernTheme.Hover };
        custom.Click += (_, _) =>
        {
            using var d = new ColorDialog { FullOpen = true, AnyColor = true };
            if (_roleColor.Length == 7) try { d.Color = ColorTranslator.FromHtml(_roleColor); } catch { }
            if (d.ShowDialog(this) == DialogResult.OK) PickColor($"#{d.Color.R:X2}{d.Color.G:X2}{d.Color.B:X2}");
        };
        _swatches.Controls.Add(custom);
    }

    void PickColor(string hex)
    {
        _roleColor = hex;
        foreach (var s in _swatches.Controls.OfType<Swatch>())
        {
            if (s.Hex.Length == 0) { s.Display = hex; s.Selected = hex.Length == 0; }   // o primeiro mostra a cor atual
            else s.Selected = s.Hex.Equals(hex, StringComparison.OrdinalIgnoreCase);
        }
        _swatches.Invalidate(true);
    }

    void FillRoles(int? select)
    {
        var keep = select ?? (_roleList.SelectedItem as RoleItem)?.Id;
        _roleList.BeginUpdate();
        _roleList.Items.Clear();
        foreach (var r in _roles.OrderByDescending(r => r.Position)) _roleList.Items.Add(r);
        _roleList.EndUpdate();
        var idx = keep == null ? -1 : _roles.OrderByDescending(r => r.Position).ToList().FindIndex(r => r.Id == keep);
        if (idx >= 0) _roleList.SelectedIndex = idx; else LoadEditor(null);
    }

    void DrawRole(object? sender, DrawItemEventArgs e)
    {
        var g = e.Graphics;
        using (var bg = new SolidBrush(ModernTheme.Bg)) g.FillRectangle(bg, e.Bounds);
        if (e.Index < 0 || e.Index >= _roleList.Items.Count) return;
        var r = (RoleItem)_roleList.Items[e.Index];
        g.SmoothingMode = SmoothingMode.AntiAlias;
        bool sel = (e.State & DrawItemState.Selected) != 0;
        var rect = new Rectangle(e.Bounds.X, e.Bounds.Y + 1, e.Bounds.Width - 2, e.Bounds.Height - 2);
        if (sel) ModernTheme.FillRound(g, ModernTheme.Selected, rect, 4);
        var color = r.Color.Length == 7 ? ColorTranslator.FromHtml(r.Color) : ModernTheme.Offline;
        using (var b = new SolidBrush(color)) g.FillEllipse(b, rect.X + 10, rect.Y + rect.Height / 2 - 6, 12, 12);
        ModernTheme.DrawText(g, r.Name, ModernTheme.Semibold(10f), new Rectangle(rect.X + 30, rect.Y, rect.Width - 70, rect.Height), sel ? ModernTheme.Text : ModernTheme.TextNormal);
        ModernTheme.DrawText(g, r.Members.ToString(), ModernTheme.F(8.5f), new Rectangle(rect.Right - 36, rect.Y, 30, rect.Height), ModernTheme.Muted, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }

    void LoadEditor(RoleItem? r)
    {
        bool editable = r != null && CanEditRole(r);
        _roleName.Text = r?.Name ?? ""; _roleName.Box.ReadOnly = !editable;
        PickColor(r?.Color ?? "");
        _swatches.Enabled = editable;
        _hoist.Checked = r?.Hoist ?? false; _hoist.Enabled = editable;
        foreach (var (perm, toggle) in _permToggles)
        {
            toggle.Checked = r != null && ((Perm)r.Permissions & perm) == perm;
            toggle.Enabled = editable && Can(perm);   // ninguém dá permissão que não tem
        }
        _saveRole.Enabled = _deleteRole.Enabled = editable;
        _editor.Visible = true;
        _roleHint.Text = r == null ? (_roles.Count == 0 ? "Nenhum cargo ainda. Clique em Criar cargo." : "Selecione um cargo à esquerda.")
            : !Can(Perm.ManageRoles) ? "Você precisa da permissão Gerenciar cargos para editar."
            : !editable ? "Você só pode editar cargos abaixo do seu cargo mais alto." : "";
    }

    async Task SaveRole()
    {
        if (_roleList.SelectedItem is not RoleItem r) return;
        long perms = 0;
        foreach (var (perm, toggle) in _permToggles) if (toggle.Checked) perms |= (long)perm;
        var name = _roleName.Text.Trim(); if (name.Length == 0) { _roleName.Error = true; return; }
        try { await _api.UpdateRole(_server.Id, r.Id, name, _roleColor, _hoist.Checked, perms); _roles = await _api.Roles(_server.Id); FillRoles(r.Id); }
        catch (Exception ex) { Err("Salvar cargo", ex); }
    }

    async Task DeleteRole()
    {
        if (_roleList.SelectedItem is not RoleItem r) return;
        if (!ModernDialog.Confirm(this, "Excluir cargo", $"Excluir o cargo {r.Name}? Ele sai de todas as {r.Members} pessoa(s) que o têm.", "Excluir", danger: true)) return;
        try { await _deleteRole.RunBusy(async () => { await _api.DeleteRole(_server.Id, r.Id); _roles = await _api.Roles(_server.Id); }, "Excluindo..."); FillRoles(null); }
        catch (Exception ex) { Err("Excluir cargo", ex); }
    }

    async Task MoveRole(int delta)
    {
        if (_roleList.SelectedItem is not RoleItem r) return;
        var order = _roles.OrderByDescending(x => x.Position).ToList();
        int i = order.FindIndex(x => x.Id == r.Id), j = i + delta;
        if (i < 0 || j < 0 || j >= order.Count) return;
        (order[i], order[j]) = (order[j], order[i]);
        try { await _api.OrderRoles(_server.Id, order.Select(x => x.Id)); _roles = await _api.Roles(_server.Id); FillRoles(r.Id); }
        catch (Exception ex) { Err("Ordem dos cargos", ex); }
    }

    // ── v3.5: Registro de auditoria ────────────────────────────
    readonly ListBox _audit = new() { DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 52, BorderStyle = BorderStyle.None, IntegralHeight = false, BackColor = ModernTheme.Bg };

    Panel BuildAudit()
    {
        var p = Page("Registro de auditoria");
        p.Controls.Add(new Label { Text = "Quem fez o quê no servidor: expulsões, banimentos, cargos, canais, mensagens excluídas por moderadores e moderação de voz (últimas 100 ações).",
            Font = ModernTheme.F(9.5f), ForeColor = ModernTheme.Muted, Bounds = new Rectangle(28, 48, 640, 36), BackColor = Color.Transparent });
        var refresh = new ModernButton("Atualizar", ButtonKind.Secondary) { Location = new Point(28, 88), Height = 32, Width = 110 };
        refresh.ClickBusy(LoadAudit, "Atualizando...");
        p.Controls.Add(refresh);
        _audit.SetBounds(28, 128, 656, 430);
        DarkWindow.DarkScroll(_audit);
        _audit.DrawItem += (_, e) =>
        {
            var g = e.Graphics;
            using (var bg = new SolidBrush(ModernTheme.Bg)) g.FillRectangle(bg, e.Bounds);
            if (e.Index < 0 || e.Index >= _audit.Items.Count) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (_audit.Items[e.Index] is not AuditItem a) { ModernTheme.DrawText(g, _audit.Items[e.Index]?.ToString() ?? "", ModernTheme.F(10f), e.Bounds, ModernTheme.Muted); return; }
            var r = new Rectangle(e.Bounds.X, e.Bounds.Y + 2, e.Bounds.Width - 4, e.Bounds.Height - 4);
            ModernTheme.FillRound(g, ModernTheme.Panel, r, 6);
            Avatar.Draw(g, new Rectangle(r.X + 10, r.Y + 8, 32, 32), a.Actor, a.ActorUserId);
            var line = a.Target != null ? $"{a.Actor} — {a.Action} → {a.Target}" : $"{a.Actor} — {a.Action}";
            ModernTheme.DrawText(g, line, ModernTheme.Semibold(10f), new Rectangle(r.X + 52, r.Y + 5, r.Width - 190, 20), ModernTheme.Text);
            ModernTheme.DrawText(g, a.Detail, ModernTheme.F(9f), new Rectangle(r.X + 52, r.Y + 25, r.Width - 64, 18), ModernTheme.Muted);
            var when = DateTime.SpecifyKind(a.CreatedAt, DateTimeKind.Utc).ToLocalTime();
            ModernTheme.DrawText(g, when.ToString("dd/MM/yyyy HH:mm"), ModernTheme.F(8.5f), new Rectangle(r.Right - 130, r.Y + 5, 120, 20), ModernTheme.Muted, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        };
        p.Controls.Add(_audit);
        return p;
    }

    async Task LoadAudit()
    {
        try
        {
            var items = await _api.Audit(_server.Id);
            _audit.BeginUpdate(); _audit.Items.Clear();
            if (items.Count == 0) _audit.Items.Add("Nenhuma ação registrada ainda.");
            foreach (var a in items) _audit.Items.Add(a);
            _audit.EndUpdate();
        }
        catch (Exception ex) { _audit.Items.Clear(); _audit.Items.Add("Não foi possível carregar: " + ex.Message); }
    }

    // ── Membros ────────────────────────────────────────────────
    Panel BuildMembers()
    {
        var p = Page("Membros");
        var hint = new Label { Text = "Clique em alguém para dar cargos, mudar o cargo base, expulsar ou banir.", Font = ModernTheme.F(9.5f), ForeColor = ModernTheme.Muted, Bounds = new Rectangle(28, 48, 640, 20), BackColor = Color.Transparent };
        var invite = new ModernButton("Convidar pessoas", ButtonKind.Primary) { Location = new Point(28, 76), Height = 32, Width = 160 };
        invite.Click += (_, _) => { using var d = new InviteDialog(_server, null); d.ShowModal(this); };
        _memberList.SetBounds(28, 118, 656, 440);
        _memberList.Describe = o => o is MemberItem m ? new PeopleList.Entry(m.Name, $"@{m.Username} • {RoleName(m.Role)}{RoleSuffix(m)}", m.UserId, m.Status, 0) : default;
        _memberList.MouseUp += (_, e) =>
        {
            int i = _memberList.IndexFromPoint(e.Location);
            if (i < 0) return;
            _memberList.SelectedIndex = i;
            if (_memberList.Items[i] is MemberItem m) MemberMenu(m).Show(_memberList, e.Location);
        };
        p.Controls.Add(hint); p.Controls.Add(invite); p.Controls.Add(_memberList);
        return p;
    }

    static string RoleName(string? r) => (r ?? "").ToLowerInvariant() switch { "owner" => "Dono", "admin" => "Admin", "moderator" => "Moderador", _ => "Membro" };

    string RoleSuffix(MemberItem m)
    {
        var names = (m.RoleIds ?? new List<int>()).Select(id => _roles.FirstOrDefault(r => r.Id == id)).Where(r => r != null).OrderByDescending(r => r!.Position).Select(r => r!.Name).ToList();
        return names.Count == 0 ? "" : " • " + string.Join(", ", names);
    }

    void FillMembers() =>
        _memberList.SetItems(_members.OrderByDescending(m => ModernTheme.RoleRank(m.Role)).ThenBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).Cast<object>());

    bool Outranks(MemberItem target)
    {
        if (_me == null || target.UserId == _me.UserId) return false;
        int a = ModernTheme.RoleRank(_me.Role), b = ModernTheme.RoleRank(target.Role);
        if (b >= 4) return false;
        if (a >= 4) return true;
        if (a != b) return a > b;
        int top(MemberItem m) => (m.RoleIds ?? new List<int>()).Select(id => _roles.FirstOrDefault(r => r.Id == id)?.Position ?? -1).DefaultIfEmpty(-1).Max();
        return top(_me) > top(target);
    }

    ContextMenuStrip MemberMenu(MemberItem m)
    {
        var menu = ModernTheme.Menu(); menu.MinimumSize = new Size(220, 0); menu.ShowCheckMargin = true;
        bool self = _me != null && m.UserId == _me.UserId;
        if (Can(Perm.ManageRoles) && _roles.Count > 0 && (self || Outranks(m) || IsAdmin))
        {
            var current = (m.RoleIds ?? new List<int>()).ToHashSet();
            foreach (var r in _roles.OrderByDescending(r => r.Position))
            {
                var it = ModernTheme.MakeItem(r.Name, async (_, _) =>
                {
                    var next = current.ToHashSet(); if (!next.Remove(r.Id)) next.Add(r.Id);
                    try { await _api.SetMemberRoles(_server.Id, m.UserId, next); await Reload(); }
                    catch (Exception ex) { Err("Cargos", ex); }
                });
                it.Checked = current.Contains(r.Id);
                it.Enabled = IsAdmin || r.Position < MyTop;
                if (r.Color.Length == 7) try { it.ForeColor = ColorTranslator.FromHtml(r.Color); } catch { }
                menu.Items.Add(it);
            }
        }
        if (!self && Outranks(m))
        {
            if (menu.Items.Count > 0) menu.Items.Add(new ToolStripSeparator());
            if (IsAdmin) ModernTheme.Item(menu, "Alterar cargo base", async (_, _) => await ChangeBase(m));
            if (Can(Perm.KickMembers)) ModernTheme.Item(menu, $"Expulsar {m.Name}", async (_, _) =>
            {
                if (!ModernDialog.Confirm(this, $"Expulsar {m.Name}", $"Expulsar @{m.Username}? A pessoa pode voltar com um convite.", "Expulsar", danger: true)) return;
                try { await _api.Kick(_server.Id, m.UserId); await Reload(); } catch (Exception ex) { Err("Expulsar", ex); }
            }, danger: true);
            if (Can(Perm.BanMembers)) ModernTheme.Item(menu, $"Banir {m.Name}", async (_, _) =>
            {
                if (!ModernDialog.Confirm(this, $"Banir {m.Name}", $"Banir @{m.Username}? A pessoa sai e não volta com convites.", "Banir", danger: true)) return;
                try { await _api.Ban(_server.Id, m.UserId); await Reload(); } catch (Exception ex) { Err("Banir", ex); }
            }, danger: true);
        }
        if (menu.Items.Count == 0) menu.Items.Add(new ToolStripMenuItem("Nada que você possa mudar nesta pessoa") { Enabled = false, Padding = new Padding(2, 5, 2, 5) });
        return menu;
    }

    async Task ChangeBase(MemberItem m)
    {
        var options = new List<(string, string, string, string)>
        {
            ("Admin", ModernTheme.Glyph.Settings, "Admin", "Todas as permissões, abaixo só do dono"),
            ("Moderator", ModernTheme.Glyph.People, "Moderador", "Gerenciar mensagens, expulsar, banir e moderar voz"),
            ("Member", ModernTheme.Glyph.Message, "Membro", "Só as permissões dos cargos personalizados")
        };
        var role = ModernChoiceDialog.Show(this, "Alterar cargo base", $"Cargo base de {m.Name}", options, m.Role == "Owner" ? "Member" : m.Role);
        if (role == null || role == m.Role) return;
        try { await _api.ChangeRole(_server.Id, m.UserId, role); await Reload(); } catch (Exception ex) { Err("Cargo base", ex); }
    }

    /// <summary>Quadradinho de cor (o primeiro, maior, mostra a cor atual / "sem cor").</summary>
    sealed class Swatch : Control
    {
        public string Hex { get; }
        public string Display { get; set; } = "";
        bool _selected;
        public bool Selected { get => _selected; set { _selected = value; Invalidate(); } }

        public Swatch(string hex)
        {
            Hex = hex; Display = hex; Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(ModernTheme.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var shown = Hex.Length == 0 ? Display : Hex;
            var c = shown.Length == 7 ? ColorTranslator.FromHtml(shown) : ModernTheme.Offline;
            ModernTheme.FillRound(g, c, new RectangleF(0, 0, Width - 1, Height - 1), 4);
            if (_selected && Hex.Length > 0) ModernTheme.DrawCenter(g, "\uE73E", ModernTheme.Icon(10f), ClientRectangle, Color.White);
            if (Hex.Length == 0 && Display.Length == 0) ModernTheme.DrawCenter(g, "sem cor", ModernTheme.Semibold(7.5f), ClientRectangle, Color.White);
            if (!Enabled) { using var veil = new SolidBrush(Color.FromArgb(120, ModernTheme.Bg)); g.FillRectangle(veil, ClientRectangle); }
        }
    }
}
