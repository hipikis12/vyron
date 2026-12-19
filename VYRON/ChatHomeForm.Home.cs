using Microsoft.AspNetCore.SignalR.Client;

namespace Vyron;

/// <summary>
/// v3.1 — Home dentro da janela principal: botão de mensagens no topo da barra de servidores,
/// lista de DMs na coluna lateral, página "Amigos", DMs no mesmo renderizador dos canais
/// e chamadas de DM embutidas (com toque do outro lado).
/// </summary>
public sealed partial class ChatHomeForm
{
    enum Surface { Chat, Voice, Friends, Tv }   // v6.24: TV no centro

    readonly DmList _dmList = new() { Visible = false };
    readonly FriendsPage _friendsPage = new();
    readonly System.Windows.Forms.Timer _ringTimeout = new() { Interval = 30000 };
    List<DmItem> _dms = new();
    DmItem? _dm;
    long _dmId;
    bool _homeMode, _membersWanted = true;
    int _pendingIncoming;
    ChannelItem? _resumeChannel;
    Surface _surface = Surface.Chat;
    long _ringingDmId;
    IncomingCallDialog? _incoming;

    bool InDm => _homeMode && _dmId != 0;

    void InitHome()
    {
        _sidebar.Controls.Add(_dmList);
        _sidebar.Controls.SetChildIndex(_dmList, 0); // Fill: precisa ser o último a encaixar (depois do cabeçalho e do painel do usuário)
        _contentHost.Controls.Add(_friendsPage);

        _dmList.FriendsClicked += ShowFriends;
        _dmList.DmSelected += async d => await OpenDm(d);
        _dmList.NewDmClicked += async () => await PickNewDm();
        _dmList.DmContextRequested += (d, p) => DmMenu(d).Show(p);
        _friendsPage.MessageRequested += async (uid, name) => await OpenDmWith(uid, name);
        _friendsPage.CallRequested += async (uid, name) => { await OpenDmWith(uid, name); await StartDmCall(); };
        _friendsPage.PendingCountChanged += n => { _pendingIncoming = n; UpdateHomeBadge(); };
        _header.CallButton.ClickBusy(() => StartDmCall());
        _ringTimeout.Tick += (_, _) => { _ringTimeout.Stop(); _ = StopRinging(); };
        FormClosed += (_, _) => _ringTimeout.Dispose();
    }

    void RegisterHomeHandlers(HubConnection hub)
    {
        hub.On<DirectMessageItem>("DirectMessageCreated", m => BeginInvoke(() => OnDirectMessage(m)));
        hub.On<long, int, bool>("DirectTyping", (id, uid, on) => BeginInvoke(() =>
        {
            if (!InDm || id != _dmId) return;
            if (on) _typers[uid] = (_dm?.Name ?? "Alguém", DateTime.UtcNow.AddSeconds(9)); else _typers.Remove(uid);
            RenderTyping();
        }));
        hub.On<DirectNotificationItem>("DirectNotification", n => BeginInvoke(() => OnDirectNotification(n)));
        hub.On<System.Text.Json.JsonElement>("FriendRequestReceived", x => BeginInvoke(new Action(async () => { OnFriendRequest(x); await _friendsPage.RefreshAsync(); })));   // v7.13: também avisa
        hub.On<object>("FriendshipChanged", _ => BeginInvoke(new Action(async () => await _friendsPage.RefreshAsync())));
        hub.On<long, int, string, bool>("DirectRing", (conv, from, name, ringing) => BeginInvoke(new Action(async () => { if (!_callsV2) await OnRing(conv, from, name, ringing); })));   // v7.39: com a central de chamadas o toque vem por "CallRing"
        RegisterCallHandlers(hub);   // v7.39
        // v4.1: sinais da chamada P2P vindos do outro lado
        hub.On<long, int, string, string>("CallSignal", (conv, from, kind, payload) => BeginInvoke(() =>
        {
            if (_voice is P2PCallForm call && call.ConversationId == conv && from != ClientSession.UserId) call.Receive(kind, payload);
        }));
    }

    // ── entrar / sair do Home ──────────────────────────────────
    async Task EnterHome(bool showFriends = true)
    {
        if (!_homeMode)
        {
            CloseResults();
            _homeMode = true;
            if (_textChannel != null) { _resumeChannel = _textChannel; await LeaveTextChannel(); }
            _membersWanted = _members.Visible;
            _members.Visible = false;
            _sidebar.Channels.Visible = false; _dmList.Visible = true;
            _sidebar.Header.Title = "Mensagens diretas"; _sidebar.Header.Interactive = false;
        }
        _rail.SelectHome();
        if (showFriends || _dm == null) ShowFriends();
        else await OpenDm(_dm);
    }

    async Task ExitHome()
    {
        if (!_homeMode) return;
        await LeaveDm();
        _homeMode = false;
        _dmList.Visible = false; _sidebar.Channels.Visible = true;
        _members.Visible = _membersWanted;
        _header.SetMode(dm: false);
        if (_surface == Surface.Friends) ShowSurface(Surface.Chat);
    }

    void ShowSurface(Surface s)
    {
        _surface = s;
        _friendsPage.Visible = s == Surface.Friends;
        // v7.92: a página do chat precisa saber que saiu da frente (para de animar/desenhar atrás da sala). Esconder só o painel
        // não avisa o controle de dentro, então: ao esconder, a página primeiro; ao mostrar, o painel primeiro.
        if (s != Surface.Chat) _view.SetSurfaceShown(false);
        _chatHost.Visible = s == Surface.Chat;
        if (s == Surface.Chat) _view.SetSurfaceShown(true);
        if (_voice != null) _voice.Visible = s == Surface.Voice;
        _composer.Visible = s == Surface.Chat;
        _header.Visible = s != Surface.Friends;
        foreach (var tp in _tvPanels.Values) if (!tp.IsDisposed) tp.Visible = s == Surface.Tv && tp == _tvShown;   // v6.24
        _header.SetTvToggle(s == Surface.Tv || (s == Surface.Chat && !_homeMode && _textChannel != null && IsTv(_textChannel)), s == Surface.Tv);
        Control? front = s switch { Surface.Friends => _friendsPage, Surface.Chat => _chatHost, Surface.Tv => _tvShown, _ => _voice };
        front?.BringToFront();
        // v5.8.1: assistindo uma tela e foi para o chat → miniatura flutuante no canto; voltou para a sala → some
        if (_voice is MainForm mf)
        {
            if (s == Surface.Voice) mf.ClosePip(true);
            else if (mf.IsWatchingScreen) mf.ShowPip(this, () => BeginInvoke(new Action(() => { mf.ReturnFromPip(); ShowVoiceSurface(); })));
        }
        UpdateLivePip();   // v6.6: o mesmo nas salas do servidor próprio
    }

    void ShowFriends()
    {
        _ = LeaveDm();
        _dmList.SelectFriends();
        ShowSurface(Surface.Friends);
        _ = _friendsPage.RefreshAsync();
    }

    async Task LeaveDm()
    {
        if (_hub != null && _dmId != 0 && _hub.State == HubConnectionState.Connected)
            try { await _hub.InvokeAsync("LeaveDirect", _dmId); } catch { }
        _dmId = 0; _typers.Clear(); RenderTyping();
    }

    // ── lista de DMs ───────────────────────────────────────────
    async Task LoadDms()
    {
        try { _dms = await _api.Dms(); } catch { return; }
        if (_dmId != 0) _dms = _dms.Select(d => d.Id == _dmId ? d with { Unread = 0 } : d).ToList();
        _dmList.SetItems(_dms);
        if (_dm != null && _dms.FirstOrDefault(x => x.Id == _dm.Id) is DmItem fresh) _dm = fresh;
        UpdateHomeBadge();
    }

    void UpdateHomeBadge() { _rail.HomeBadge = _dms.Where(d => d.Id != _dmId || !InDm).Sum(d => d.Unread) + _pendingIncoming; UpdateAttention(); }

    ContextMenuStrip DmMenu(DmItem d)
    {
        var m = ModernTheme.Menu(); m.MinimumSize = new Size(200, 0);
        ModernTheme.Item(m, "Abrir conversa", async (_, _) => await OpenDm(d));
        ModernTheme.Item(m, "Iniciar chamada de voz", async (_, _) => { await OpenDm(d); await StartDmCall(); });
        if (d.Unread > 0) ModernTheme.Item(m, "Marcar como lida", async (_, _) => { try { await _api.ReadDm(d.Id); await LoadDms(); } catch { } });
        ModernTheme.Item(m, "Copiar nome de usuário", (_, _) => { try { Clipboard.SetText(d.Username); } catch { } });
        return m;
    }

    async Task PickNewDm()
    {
        var friends = _friendsPage.Friends.Count > 0 ? _friendsPage.Friends.ToList() : await _api.Friends();
        if (friends.Count == 0) { ModernDialog.ShowInfo(this, "Nova mensagem", "Você ainda não tem amigos. Adicione alguém na página Amigos."); return; }
        var picked = SelectForm.Pick(this, "Selecionar amigo", friends.Cast<object>(),
            o => o is SocialUserItem u ? new PeopleList.Entry($"{u.DisplayName} (@{u.Username})", ModernTheme.StatusLabel(u.Status), u.Id, u.Status, 0) : default, "Criar DM");
        if (picked is SocialUserItem f) await OpenDmWith(f.Id, f.DisplayName);
    }

    async Task OpenDmWith(int userId, string name)
    {
        try
        {
            var conv = await _api.OpenDm(userId);
            await LoadDms();
            var d = _dms.FirstOrDefault(x => x.Id == conv.Id) ?? new DmItem(conv.Id, userId, name, "", null, 0, name);
            await OpenDm(d);
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Mensagem direta", ex.Message); }
    }

    // ── conversa ───────────────────────────────────────────────
    async Task OpenDm(DmItem d)
    {
        if (!_homeMode) await EnterHome(showFriends: false);
        _dmList.SelectDm(d.Id);
        _dm = d;
        InAppToast.Dismiss($"dm-{d.Id}");   // v7.87: abriu → o aviso desta conversa some
        ShowSurface(Surface.Chat);
        _header.SetChannel(d.Name, false, "", "@");
        _header.SetMode(dm: true);
        _header.SetTools(true, true);
        if (_dmId == d.Id) return;
        await LeaveDm();
        CancelReply();
        if (_results.Visible) CloseResults();
        _header.Search.Text = "";
        _dmId = d.Id;
        _hasMore = false; _loadingOlder = false; _oldestId = 0;
        _composer.SetPlaceholder($"Conversar com @{d.Name}" + ExpiryHint(AppSettings.Current.ExpireDmMinutes), true, attach: true);
        _view.Reset(d.Name, "dm", ReadState.Get("dm" + d.Id), (d.OtherUserId, d.Name));
        _view.SetUsernames(new[] { ClientSession.Username, d.Username });
        try
        {
            if (_hub != null && _hub.State == HubConnectionState.Connected) await _hub.InvokeAsync("JoinDirect", d.Id);
            var history = await _api.DmHistory(d.Id);
            if (_dmId != d.Id) return;
            _hasMore = history.Count >= ApiClient.PageSize;
            _oldestId = history.Count > 0 ? history[0].Id : 0;
            _view.SetHistory(history.Select(m => ToView(m)), _hasMore);
            if (history.Count > 0) ReadState.Set("dm" + d.Id, history[^1].Id);
            await _api.ReadDm(d.Id);
            await LoadDms();
            _composer.Input.Focus();
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Mensagem direta", ex.Message); }
    }

    ViewMessage ToView(DirectMessageItem m)
    {
        bool mine = m.SenderUserId == ClientSession.UserId;
        var name = mine ? _myName : _dm?.Name ?? "Usuário";
        var username = mine ? ClientSession.Username : _dm?.Username ?? "";
        var avatar = mine ? _myAvatar : _dm?.AvatarUrl ?? "";
        string replyAvatar = m.Reply == null ? "" : m.Reply.UserId == ClientSession.UserId ? _myAvatar : _dm?.AvatarUrl ?? "";
        bool system = m.Type.Equals("Pin", StringComparison.OrdinalIgnoreCase) || m.Type.Equals("Sticker", StringComparison.OrdinalIgnoreCase);
        bool isFile = m.Attachment != null || AttachmentTypes.Contains(m.Type);
        return new ViewMessage(m.Id, m.SenderUserId, name, username, avatar, "#F2F3F5", m.Type, m.Content, m.CreatedAt, m.Attachment,
            m.Reply, m.EditedAt != null, m.Reactions, CanEdit: mine && !isFile && !system, CanDelete: mine, ReplyColor: "#F2F3F5", ReplyAvatar: replyAvatar,
            Pinned: m.PinnedAt != null, CanPin: !m.Type.Equals("Pin", StringComparison.OrdinalIgnoreCase), ExpiresAt: m.ExpiresAt, Sticker: m.Sticker);
    }

    void OnDirectMessage(DirectMessageItem m)
    {
        if (InDm && m.ConversationId == _dmId)
        {
            _typers.Remove(m.SenderUserId); RenderTyping();
            _view.Append(ToView(m));
            if (ContainsFocus || Form.ActiveForm == this) { ReadState.Set("dm" + m.ConversationId, m.Id); _ = _api.ReadDm(m.ConversationId); }
        }
        _ = LoadDms();
    }

    async Task SendDm(string text)
    {
        _composer.Clear();
        _lastTypingSent = DateTime.MinValue;
        var reply = TakeReply();
        try { await _api.SendDm(_dmId, text, "Text", reply); }
        catch (Exception ex) { _composer.Input.Text = text; ModernDialog.ShowError(this, "Mensagem não enviada", ex.Message); }
    }

    // ── chamadas de DM ─────────────────────────────────────────
    async Task StartDmCall(bool ring = true)
    {
        if (_dm is not DmItem d) return;
        var pseudo = new ChannelItem(-(int)Math.Min(d.Id, int.MaxValue), 0, d.Name, "Voice");
        if (_voice != null && _voiceChannel?.Id == pseudo.Id) { ShowVoiceSurface(); return; }
        try
        {
            // v4.1: chamada de DM em P2P (WebRTC) — áudio/vídeo direto entre os dois, sem custo por minuto
            string ice;
            try { ice = await _api.IceServers(); }
            catch { ice = "{\"iceServers\":[{\"urls\":[\"stun:stun.l.google.com:19302\"]}]}"; }   // servidor antigo: só STUN
            bool relay = PrivacyState.HideIp || !await IsFriend(d.OtherUserId);   // v5.2: IP oculto para quem não é amigo (v6.3: opção do plano, salva na conta)
            CloseVoice();
            var call = new P2PCallForm(new P2PCallOptions(d.Id, ClientSession.UserId, _myName, _myAvatar, d.OtherUserId, d.Name, d.AvatarUrl, ice, _micMuted || _deafened, _deafened, relay),
                (kind, payload) => SendCallSignal(d.Id, kind, payload))
            { TopLevel = false, FormBorderStyle = FormBorderStyle.None, Dock = DockStyle.Fill };
            AttachCall(call, pseudo, "Mensagem direta • P2P", null);
            if (_callsV2) _sidebar.Voice.SetAddPerson(true);   // v7.39: ➕ chamar mais pessoas
            if (ring && _hub != null && _hub.State == HubConnectionState.Connected && _callsV2)
            {
                // v7.39: central de chamadas — toca em todos os aparelhos da pessoa; o servidor encerra em 40 s ("não atendeu")
                try
                {
                    var r = await _hub.InvokeAsync<System.Text.Json.JsonElement>("CallStart", d.Id, false, "pc");
                    if (r.TryGetProperty("incoming", out var inc) && inc.ValueKind == System.Text.Json.JsonValueKind.Object)
                    {
                        // os dois ligaram juntos: a outra pessoa já está te ligando — atende essa
                        var a = await _hub.InvokeAsync<System.Text.Json.JsonElement>("CallAnswer", JS(inc, "callId"), "pc");
                        if (JB(a, "ok")) _callId = JS(inc, "callId");
                        return;
                    }
                    if (r.TryGetProperty("call", out var c2) && c2.ValueKind == System.Text.Json.JsonValueKind.Object)
                    {
                        _callId = JS(c2, "callId");
                        if (JL(r, "devices") == 0 && !JB(r, "push")) Toast($"{d.Name} está offline — fica chamando por 40 s.");
                    }
                }
                catch (Exception ex) { LeaveVoice(); ModernDialog.ShowInfo(this, "Chamada", Clean(ex.Message)); return; }
                _ringingDmId = d.Id;
                SoundBank.Play("ringOut", loop: true);
            }
            else if (ring && _hub != null && _hub.State == HubConnectionState.Connected)
            {
                _ringingDmId = d.Id;
                SoundBank.Play("ringOut", loop: true);   // v6.22: "chamando" até atenderem
                try { await _hub.InvokeAsync("RingDirect", d.Id, true); } catch { }
                _ringTimeout.Stop(); _ringTimeout.Start();
            }
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Chamada", ex.Message); }
    }

    /// <summary>v5.2: é seu amigo? (na dúvida, não — e o IP fica oculto)</summary>
    async Task<bool> IsFriend(int userId)
    {
        if (_friendsPage.Friends.Any(f => f.Id == userId)) return true;
        try { return (await _api.Friends()).Any(f => f.Id == userId); } catch { return false; }
    }

    /// <summary>v4.1: sinais da chamada P2P (oferta, resposta, candidatos ICE) pelo SignalR.</summary>
    async Task SendCallSignal(long conversationId, string kind, string payload)
    {
        if (_hub == null || _hub.State != HubConnectionState.Connected) return;
        await _hub.InvokeAsync("CallSignal", conversationId, kind, payload);
    }

    async Task StopRinging()
    {
        SoundBank.Stop("ringOut");   // v6.22
        if (_ringingDmId == 0) return;
        var id = _ringingDmId; _ringingDmId = 0; _ringTimeout.Stop();
        if (!_callsV2 && _hub != null && _hub.State == HubConnectionState.Connected) try { await _hub.InvokeAsync("RingDirect", id, false); } catch { }   // v7.39: com a central, o servidor para o toque
    }

    async Task OnRing(long conversationId, int fromUserId, string fromName, bool ringing)
    {
        if (!ringing)
        {
            if (_incoming != null && _incoming.ConversationId == conversationId) _incoming.Close();
            return;
        }
        if (_incoming != null) return; // já tem uma chamada tocando
        if (!Visible || WindowState == FormWindowState.Minimized) RestoreFromTray();   // v3.3: estava na bandeja
        if (!SoundBank.Play("ringIn", loop: true)) { try { System.Media.SystemSounds.Asterisk.Play(); } catch { } }   // v6.22: toque escolhido no painel
        using var dlg = new IncomingCallDialog(conversationId, fromUserId, fromName);
        _incoming = dlg;
        bool answer;
        try { answer = dlg.ShowModal(this) == DialogResult.OK; }
        finally { SoundBank.Stop("ringIn"); }
        _incoming = null;
        if (!answer) return;
        await LoadDms();
        var d = _dms.FirstOrDefault(x => x.Id == conversationId) ?? new DmItem(conversationId, fromUserId, fromName, "", null, 0, fromName);
        await OpenDm(d);
        await StartDmCall(ring: false);
    }
}

/// <summary>Modal "Chamada recebida" com Atender / Recusar.</summary>
internal sealed class IncomingCallDialog : ModernModal
{
    public long ConversationId { get; }

    /// <summary>v7.39: fechou sem ser pela pessoa (acabou o tempo, atenderam em outro aparelho, desistiram) — não é "recusar".</summary>
    public bool Silent { get; set; }

    public IncomingCallDialog(long conversationId, int fromUserId, string fromName, string? subtitle = null, int seconds = 0) : base("Chamada recebida", null, 360)
    {
        ConversationId = conversationId;
        var avatar = new Panel { Size = new Size(96, 96), Location = new Point((Width - 96) / 2, 4), BackColor = ModernTheme.Bg };
        avatar.Paint += (_, e) => Avatar.Draw(e.Graphics, new Rectangle(0, 0, 95, 95), fromName, fromUserId);
        var name = new Label { Text = fromName, Font = ModernTheme.Bold(14f), ForeColor = ModernTheme.Text, TextAlign = ContentAlignment.MiddleCenter, Bounds = new Rectangle(16, 108, Width - 32, 30), BackColor = Color.Transparent };
        var sub = new Label { Text = subtitle ?? "está te ligando...", Font = ModernTheme.F(10f), ForeColor = ModernTheme.Muted, TextAlign = ContentAlignment.MiddleCenter, Bounds = new Rectangle(16, 138, Width - 32, 22), BackColor = Color.Transparent };
        Body.Controls.AddRange(new Control[] { avatar, name, sub });
        AddFooterButton("Atender", ButtonKind.Success, DialogResult.OK);
        AddFooterButton("Recusar", ButtonKind.Danger, DialogResult.Cancel);
        SetBodyHeight(168);
        var timeout = new System.Windows.Forms.Timer { Interval = seconds > 0 ? (seconds + 3) * 1000 : 35000 };
        timeout.Tick += (_, _) => { timeout.Stop(); Silent = true; DialogResult = DialogResult.Cancel; Close(); };
        Shown += (_, _) => timeout.Start();
        FormClosed += (_, _) => timeout.Dispose();
    }
}
