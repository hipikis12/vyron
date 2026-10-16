using Microsoft.AspNetCore.SignalR.Client;

namespace Vyron;

/// <summary>
/// v3.4 — Servidor no estilo Discord: permissões (cargo base + cargos personalizados), cores e grupos
/// dos cargos na lista de membros, categorias de canais (criar, renomear, excluir, arrastar para reordenar),
/// renomear canal, sair/excluir servidor e atualização ao vivo quando alguém muda algo.
/// </summary>
public sealed partial class ChatHomeForm
{
    List<RoleItem> _roles = new();

    void InitServerFeatures()
    {
        _sidebar.Channels.CreateRequested += async cat => await CreateChannel(GuessType(cat), cat?.Id);
        _sidebar.Channels.CategoryContextRequested += (c, p) => CategoryMenu(c).Show(p);
        _sidebar.Channels.LayoutChanged += async (cats, chans) =>
        {
            if (_server is not ServerItem s) return;
            try { await _api.SaveLayout(s.Id, cats, chans); }
            catch (Exception ex) { ModernDialog.ShowError(this, "Reordenar canais", ex.Message); await LoadChannels(s.Id, false); }
        };
        _members.NameColor = MemberColor;
        _members.HoistGroup = HoistOf;
    }

    void RegisterServerHandlers(HubConnection hub)
    {
        hub.On<int>("ChannelsChanged", sid => BeginInvoke(new Action(async () => { if (!_homeMode && _server?.Id == sid) await LoadChannels(sid, false); })));
        hub.On<int>("RolesChanged", sid => BeginInvoke(new Action(async () =>
        {
            if (_server?.Id != sid) return;
            await LoadMembers(sid);
            _view.SetUsernames(_members.Members.Select(m => m.Username));
            _sidebar.Channels.CanManage = Can(Perm.ManageChannels);
            _sidebar.Channels.Invalidate();
        })));
        hub.On<int>("ServerUpdated", sid => BeginInvoke(new Action(async () => await RefreshServerList())));
        hub.On<int>("ServerDeleted", sid => BeginInvoke(new Action(async () =>
        {
            await Task.Delay(800);   // o servidor apaga os membros logo depois do aviso
            if (_server?.Id == sid) { if (_voiceServer?.Id == sid) LeaveVoice(); await LeaveTextChannel(); _server = null; await LoadServers(null); }
            else await RefreshServerList();
        })));
    }

    /// <summary>Atualiza nomes e ícones na barra de servidores sem trocar de canal.</summary>
    async Task RefreshServerList()
    {
        try
        {
            var servers = await _api.Servers();
            _serverList = servers;
            _rail.SetServers(servers);
            if (_server != null && servers.FirstOrDefault(x => x.Id == _server.Id) is ServerItem fresh)
            {
                _server = fresh;
                _sidebar.Channels.AfkChannelId = fresh.AfkChannelId; _sidebar.Channels.Invalidate();   // v5.2
                if (_voiceServer?.Id == fresh.Id && _voiceChannel != null)
                {
                    _voiceServer = fresh;
                    bool afk = IsAfk(fresh, _voiceChannel);
                    if (afk != _afkMuted) { _afkMuted = afk; if (_voice is MainForm mf) mf.BlockMedia = afk; ApplyAudio(); }   // mudaram a sala Ausente
                }
                if (!_homeMode) { _sidebar.Header.Title = fresh.Name; _rail.Select(fresh.Id); }
            }
        }
        catch { }
    }

    // ── permissões ─────────────────────────────────────────────
    static Perm BasePerms(string? role) => ModernTheme.RoleRank(role) switch
    {
        >= 3 => Perm.All,
        2 => Perm.ManageMessages | Perm.KickMembers | Perm.BanMembers | Perm.ModerateVoice,
        _ => Perm.None
    };

    /// <summary>Minhas permissões no servidor aberto (o servidor já soma cargo base + cargos personalizados).</summary>
    Perm MyPerms => Me is MemberItem me ? ((Perm)me.Permissions | BasePerms(me.Role)) : BasePerms(_server?.Role);
    bool Can(Perm p) => (MyPerms & p) == p;

    int TopPosition(MemberItem m) => (m.RoleIds ?? new List<int>()).Select(id => _roles.FirstOrDefault(r => r.Id == id)?.Position ?? -1).DefaultIfEmpty(-1).Max();

    /// <summary>Mesma regra do servidor: cargo base primeiro, depois o cargo personalizado mais alto. Dono nunca é alvo.</summary>
    bool Outranks(MemberItem target)
    {
        var me = Me; if (me == null || target.UserId == me.UserId) return false;
        int a = ModernTheme.RoleRank(me.Role), b = ModernTheme.RoleRank(target.Role);
        if (b >= 4) return false;
        if (a >= 4) return true;
        if (a != b) return a > b;
        return TopPosition(me) > TopPosition(target);
    }

    // ── cores e grupos dos cargos ──────────────────────────────
    IEnumerable<RoleItem> RolesOf(MemberItem m) =>
        (m.RoleIds ?? new List<int>()).Select(id => _roles.FirstOrDefault(r => r.Id == id)).Where(r => r != null).Select(r => r!).OrderByDescending(r => r.Position);

    static Color? ParseColor(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex) || hex.Length != 7 || hex[0] != '#') return null;
        try { return ColorTranslator.FromHtml(hex); } catch { return null; }
    }

    /// <summary>Cor do nome: cargo personalizado mais alto que tem cor; senão a do cargo base.</summary>
    Color MemberColor(MemberItem m) => RolesOf(m).Select(r => ParseColor(r.Color)).FirstOrDefault(c => c != null) ?? ModernTheme.RoleColor(m.Role);

    /// <summary>Grupo separado na lista de membros (cargo com "Exibir separado").</summary>
    (string Title, int Rank)? HoistOf(MemberItem m)
    {
        var r = RolesOf(m).FirstOrDefault(x => x.Hoist);
        return r == null ? null : (r.Name, r.Position);
    }

    // ── categorias e canais ────────────────────────────────────
    static string GuessType(CategoryItem? cat) => cat != null && cat.Name.Contains("voz", StringComparison.OrdinalIgnoreCase) ? "Voice" : "Text";

    ContextMenuStrip CategoryMenu(CategoryItem c)
    {
        var m = ModernTheme.Menu(); m.MinimumSize = new Size(210, 0);
        if (Can(Perm.ManageChannels))
        {
            ModernTheme.Item(m, "Criar canal", async (_, _) => await CreateChannel(GuessType(c), c.Id));
            ModernTheme.Item(m, "Editar categoria", async (_, _) =>
            {
                if (_server is not ServerItem s) return;
                var name = ModernPromptDialog.Show(this, "Editar categoria", "Nome da categoria", "Nome da categoria", c.Name);
                if (name == null || name == c.Name) return;
                try { await _api.RenameCategory(s.Id, c.Id, name); } catch (Exception ex) { ModernDialog.ShowError(this, "Categoria", ex.Message); }
            });
            ModernTheme.Item(m, "Criar categoria", async (_, _) => await CreateCategory());
            m.Items.Add(new ToolStripSeparator());
            ModernTheme.Item(m, "Excluir categoria", async (_, _) =>
            {
                if (_server is not ServerItem s) return;
                if (!ModernDialog.Confirm(this, "Excluir categoria", $"Excluir a categoria {c.Name}? Os canais dela não são apagados: ficam no topo, sem categoria.", "Excluir categoria", danger: true)) return;
                try { await _api.DeleteCategory(s.Id, c.Id); } catch (Exception ex) { ModernDialog.ShowError(this, "Categoria", ex.Message); }
            }, danger: true);
        }
        else ModernTheme.Item(m, "Copiar nome da categoria", (_, _) => { try { Clipboard.SetText(c.Name); } catch { } });
        return m;
    }

    async Task CreateCategory()
    {
        if (_server is not ServerItem s) return;
        var name = ModernPromptDialog.Show(this, "Criar categoria", "Nova categoria", "Nome da categoria", null, "Categorias agrupam canais. Arraste canais para dentro dela depois.");
        if (name == null) return;
        try { await _api.CreateCategory(s.Id, name); }
        catch (Exception ex) { ModernDialog.ShowError(this, "Criar categoria", ex.Message); }
    }

    async Task RenameChannel(ChannelItem c)
    {
        if (_server is not ServerItem s) return;
        var name = ModernPromptDialog.Show(this, "Editar canal", c.Name, "Nome do canal", c.Name);
        if (name == null || name == c.Name) return;
        try { await _api.RenameChannel(s.Id, c.Id, name); }
        catch (Exception ex) { ModernDialog.ShowError(this, "Editar canal", ex.Message); }
    }

    async Task LeaveServer(ServerItem s)
    {
        if (!ModernDialog.Confirm(this, $"Sair de '{s.Name}'", $"Tem certeza de que quer sair de {s.Name}? Você só volta com um novo convite.", "Sair do servidor", danger: true)) return;
        try
        {
            await _api.LeaveServer(s.Id);
            if (_voiceServer?.Id == s.Id) LeaveVoice();
            if (_server?.Id == s.Id) { await LeaveTextChannel(); _server = null; }
            await LoadServers(null);
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Sair do servidor", ex.Message); }
    }

    // ── cargos de um membro (menu do membro) ───────────────────
    ToolStripMenuItem? RolesSubmenu(MemberItem target)
    {
        if (_server == null || _roles.Count == 0 || !Can(Perm.ManageRoles)) return null;
        var me = Me; if (me == null) return null;
        bool admin = ModernTheme.RoleRank(me.Role) >= 3;
        if (target.UserId != me.UserId && !Outranks(target) && !admin) return null;
        int myTop = TopPosition(me);
        var sid = _server.Id;
        var sub = new ToolStripMenuItem("Cargos") { Padding = new Padding(2, 5, 2, 5) };
        var current = (target.RoleIds ?? new List<int>()).ToHashSet();
        foreach (var r in _roles.OrderByDescending(r => r.Position))
        {
            var it = new ToolStripMenuItem(r.Name) { Checked = current.Contains(r.Id), CheckOnClick = false, Padding = new Padding(2, 4, 2, 4), Enabled = admin || r.Position < myTop };
            if (ParseColor(r.Color) is Color col) it.ForeColor = col;
            it.Click += async (_, _) =>
            {
                var next = current.ToHashSet();
                if (!next.Remove(r.Id)) next.Add(r.Id);
                try { await _api.SetMemberRoles(sid, target.UserId, next); }
                catch (Exception ex) { ModernDialog.ShowError(this, "Cargos", ex.Message); }
            };
            sub.DropDownItems.Add(it);
        }
        sub.DropDown.Renderer = new DarkMenuRenderer(); sub.DropDown.BackColor = ModernTheme.MenuBg; sub.DropDown.ForeColor = ModernTheme.TextNormal;
        ((ToolStripDropDownMenu)sub.DropDown).ShowCheckMargin = true; ((ToolStripDropDownMenu)sub.DropDown).ShowImageMargin = false;
        return sub;
    }

    void OpenServerSettings(ServerItem s, string section = "overview")
    {
        bool current = _server?.Id == s.Id;
        using var d = new ServerSettingsDialog(s, current ? MyPerms : BasePerms(s.Role), current ? Me : null, section);
        d.ShowModal(this);
        if (d.Changed) _ = RefreshServerList();
        if (current) _ = LoadMembers(s.Id);
    }
}
