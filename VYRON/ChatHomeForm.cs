using Microsoft.AspNetCore.SignalR.Client;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace Vyron;

/// <summary>
/// v2.8–v3.1 — Shell no layout do Discord: server rail (72) | canais (240) | conteúdo | membros (240).
/// O painel do usuário e o bloco "Voz conectada" ficam no rodapé da coluna de canais.
/// A sala de voz continua conectada enquanto você navega pelos canais de texto.
/// </summary>
public sealed partial class ChatHomeForm : Form
{
    readonly ApiClient _api = new();
    readonly ServerRail _rail = new();
    readonly ChannelSidebar _sidebar = new();
    readonly ChannelHeader _header = new();
    readonly MemberSidebar _members = new();
    readonly Composer _composer = new();
    readonly TransferBar _transfer = new();
    readonly MessageView _view = new() { Dock = DockStyle.Fill };
    readonly Panel _contentHost = new() { Dock = DockStyle.Fill, BackColor = ModernTheme.Bg };
    readonly Panel _chatHost = new() { Dock = DockStyle.Fill, BackColor = ModernTheme.Bg };
    readonly System.Windows.Forms.Timer _typingTick = new() { Interval = 1000 };
    readonly Dictionary<int, (string Name, DateTime Until)> _typers = new();
    DateTime _lastTypingSent = DateTime.MinValue;
    bool _hasMore, _loadingOlder;
    long _oldestId;

    HubConnection? _hub;
    ServerItem? _server;
    ChannelItem? _textChannel;
    int _channelId;
    Form? _voice;                                   // v4.1: sala TRTC (MainForm) ou chamada P2P (P2PCallForm)
    IServerRoom? Room => _voice as IServerRoom;   // v5.0: Tencent (vídeo) ou servidor próprio (só áudio)
    ICallSurface? Call => _voice as ICallSurface;
    ChannelItem? _voiceChannel;
    ServerItem? _voiceServer;
    string _voiceServerName = "";
    bool _micMuted, _deafened, _video, _streaming;
    string _myName = ClientSession.Username, _myStatus = "Online", _myAvatar = "";

    [System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
    sealed record ProfileUpdate(int UserId, string DisplayName, string Bio, string AvatarUrl, string Status);

    readonly TitleBar _titleBar = new();

    /// <summary>v5.1: sem a barra de título do Windows (a nossa fica no lugar), mantendo bordas, sombra e Aero Snap.</summary>
    CustomFrame.WndProcHandler? _baseProc;
    protected override void WndProc(ref Message m)
    {
        if (HandleTaskbarMessage(ref m)) return;   // v7.81: botões da miniatura na barra de tarefas
        CustomFrame.WndProc(this, ref m, _baseProc ??= base.WndProc, TitleBar.BarHeight);
    }

    public ChatHomeForm()
    {
        Text = "VYRON"; WindowState = FormWindowState.Maximized; MinimumSize = new Size(1040, 620);
        BackColor = ModernTheme.Bg; ForeColor = ModernTheme.TextNormal; Font = ModernTheme.F(10f);
        DarkWindow.Apply(this);
        _chatHost.Controls.Add(_view);
        _contentHost.Controls.Add(_chatHost);

        var center = new Panel { Dock = DockStyle.Fill, BackColor = ModernTheme.Bg };
        center.Controls.Add(_contentHost); center.Controls.Add(_transfer); center.Controls.Add(_composer); center.Controls.Add(_header);

        Controls.Add(center); Controls.Add(_members); Controls.Add(_sidebar); Controls.Add(_rail);
        // v5.1: barra de título própria (com o ícone de atualização ao lado de minimizar); adicionada por último = ocupa a largura toda
        Controls.Add(_titleBar);
        _titleBar.UpdateClicked += () => AppUpdater.ApplyLatest(this, inCall: _voice != null);   // v5.4: confere se há uma ainda mais nova
        Activated += (_, _) => { _titleBar.Invalidate(); _view.SetWindowActive(true); }; Deactivate += (_, _) => { _titleBar.Invalidate(); _view.SetWindowActive(false); };   // v5.5: menção vista só com a janela ativa
        Resize += (_, _) => _titleBar.Invalidate();
        HandleCreated += (_, _) => CustomFrame.Init(this);

        _header.Clear("Selecione um canal");
        _header.SetMembersVisible(true);
        _composer.SetPlaceholder("Selecione um canal de texto", false);
        _sidebar.Header.Title = "Carregando...";
        _sidebar.Header.Interactive = false;
        _sidebar.User.SetUser(_myName, _myStatus, null);
        _sidebar.User.SetAudio(_micMuted, _deafened);

        // Rail
        _rail.ServerSelected += async s => await SelectServer(s, fromRail: true);   // v6.6: servidor da sala de voz → volta para a sala
        _rail.ServerContextRequested += (s, p) => ServerMenu(s).Show(p);
        _rail.AddClicked += async () => await CreateServer();
        // v6.0: planos (💎 na barra de servidores)
        _rail.ArsenalClicked += () => OpenArsenal();   // v7.06: Arsenal Abissal dentro do app
        _rail.GamesClicked += () => ArsenalForm.OpenPlay(this);   // v7.45: 🕹️ Jogos à vista na barra (antes só no menu do status)
        _rail.PremiumClicked += () => { using var d = new PremiumDialog(_api); d.ShowModal(this); _ = PlanState.RefreshAsync(_api); };
        PlanState.Changed += () => { try { BeginInvoke(() => _rail.SetPremium(PlanState.PlansOn, PlanState.PlansOn && PlanState.Current.Premium)); } catch { } };
        _rail.JoinClicked += async () => await JoinInvite();
        _rail.HomeClicked += async () => await EnterHome();

        // Canais
        _sidebar.Header.Click += (_, _) => { if (_server != null) ServerMenu(_server).Show(_sidebar.Header, new Point(8, _sidebar.Header.Height - 2)); };
        _sidebar.Channels.ChannelSelected += async c =>
        {
            // v7.87: o clique solto logo depois de arrastar outra pessoa para uma sala não leva quem arrastou para lá
            if (c.Type.Equals("Voice", StringComparison.OrdinalIgnoreCase) && Environment.TickCount64 - _lastMoveOtherAt < 1500) return;
            await OpenChannel(c);
        };
        InitFeedback();   // v6.18: 💬 fale-com-o-vyron
        _sidebar.Channels.ChannelContextRequested += (c, p) => ChannelMenu(c).Show(p);
        _sidebar.Channels.InviteRequested += c => { if (_server != null) ShowInvite(_server, c); };
        _sidebar.Channels.VoiceUserContextRequested += (u, c, p) => VoiceUserMenu(u, c).Show(p);
        // v6.11: arrastar pessoas entre as salas de voz (você mesmo, ou quem você pode moderar)
        _sidebar.Channels.CanDragUser = uid => uid == ClientSession.UserId || CanModerate(uid);
        _sidebar.Channels.VoiceUserDropped += async (u, from, to) => await DropVoiceUser(u, to);
        _sidebar.Voice.ReturnClicked += ShowVoiceSurface;
        _sidebar.Voice.DisconnectClicked += LeaveVoice;   // v6.14: saiu de propósito (não volta sozinho)
        _sidebar.Voice.PhoneCamClicked += OpenPhoneCam;   // v6.31
        _sidebar.Voice.AddPersonClicked += () => BeginInvoke(new Action(async () => await AddPeopleToCall()));   // v7.39: ➕ chamar mais pessoas
        _sidebar.Voice.ScreenCamClicked += OpenStudioQuick;   // v6.34
        _sidebar.Voice.GamesClicked += () => { if (_voice != null && _voiceChannel is { Id: > 0 } vc) ArsenalForm.OpenPlay(this, vc.Id); else ArsenalForm.OpenPlay(this); };   // v7.45
        _sidebar.Voice.NativeLabClicked += OpenNativeLab;     // v6.44
        if (Vyron.NativeVoice.VyronCore.Available) _sidebar.Voice.NativeVoiceLabClicked += OpenNativeVoiceLab;   // v7.92: só aparece com o motor ao lado do app
        _sidebar.Voice.NativeVoiceRoomsToggled += on => ModernDialog.ShowInfo(this, "Voz nativa nas salas",
            (on ? "Ligada" : "Desligada") + ". Vale na próxima vez que você entrar numa sala (saia e entre de novo para usar agora).");
        // v7.88: a verificação do processador saiu (avisos "Processador no limite", selo e escada por processador)
        _hotTimer.Tick += async (_, _) => await HotTick();   // v6.41: sobe a qualidade quando a transmissão normaliza (v7.89: só durante a sala/chamada)

        // Usuário
        _sidebar.User.MicClicked += ToggleMic;
        _sidebar.User.DeafenClicked += ToggleDeafen;
        _sidebar.User.SettingsClicked += () => OpenSettings();
        _sidebar.User.StudioClicked += () => OpenStudio();   // v6.26
        _sidebar.User.ProfileClicked += _ => StatusMenu().Show(_sidebar.User, new Point(4, 0), ToolStripDropDownDirection.AboveRight);

        // Centro
        _header.MembersToggle.Click += (_, _) => { CloseResults(); _members.Visible = !_members.Visible; _membersWanted = _members.Visible; _header.SetMembersVisible(_members.Visible); };
        _composer.SendRequested += async t => await Send(t);
        _composer.AttachRequested += async () => await Upload();
        _members.MemberContextRequested += (m, p) => MemberMenu(m).Show(p);
        _composer.Input.TextChanged += async (_, __) => await SendTyping();

        // Lista de mensagens (WebView2)
        _view.LoadOlderRequested += async before => await LoadOlder(before);
        _view.DownloadRequested += async a => await Download(a);
        _view.OpenCodeRequested += async a => await OpenCode(a);
        _view.JoinInviteRequested += async code => await JoinByCode(code);
        // v3.8: clicar no autor ou numa menção abre o cartão de perfil (mensagem direta / adicionar amigo)
        _view.UserClicked += uid => ShowProfile(uid, Cursor.Position);
        _view.MentionClicked += name => { var m = _members.Members.FirstOrDefault(x => x.Username.Equals(name, StringComparison.OrdinalIgnoreCase)); if (m != null) ShowProfile(m.UserId, Cursor.Position); };
        _view.QuoteRequested += q => InsertInComposer(q, newLineBefore: true);
        _view.TypeToComposer += k => InsertInComposer(k, newLineBefore: false);
        _typingTick.Tick += (_, __) => RenderTyping();   // v7.89: liga só quando alguém digita (RenderTyping)

        // convites abertos a partir das DMs (outra janela)
        Action<string> onInvite = code => BeginInvoke(new Action(async () => { Activate(); await JoinByCode(code); }));
        InviteBus.JoinRequested += onInvite;
        FormClosed += (_, __) => { InviteBus.JoinRequested -= onInvite; _typingTick.Dispose(); };

        InitHome();
        InitMessageActions();
        InitThreads();   // v5.7: tópicos, emojis do servidor
        InitShop();      // v7.31: botões dos cartões da loja
        InitAccountReminder();   // v5.8: contas sem e-mail
        InitTraySleep();   // v7.42: na bandeja sem chamada a página do chat dorme e a memória volta ao Windows
        InitGameSaver();   // v7.17: economia com o VYRON atrás de um jogo ou minimizado (a voz não muda)
        InitSearch();
        InitUploads();
        InitVoiceMessages();   // v6.21: mensagem de áudio
        InitAlerts();          // v6.22: aviso de sala de voz e sons do painel
        InitNotifications();
        InitServerFeatures();
        InitSecurity();
        InitProfiles();
        _view.ReportRequested += m => OpenReport(InDm ? "dm" : "message", m.Id, null, m.AuthorName);   // v6.3
        _view.ConcernRequested += m => _ = SupportUi.Concern(this, _api, m.UserId, m.AuthorName);   // v6.3 passo 4
        InitActivity();
        InitResilience();   // v5.6: reconexão sem desistir e relatórios de erro com o estado da voz
        InitLivePip();      // v6.6: miniatura da tela nas salas do servidor próprio
        InitOps();   // v6.3: manutenção, avisos e mensagens do VYRON
        Action hint = () => { if (!IsDisposed) BeginInvoke(new Action(RefreshComposerHint)); };   // v5.5
        AppSettings.Changed += hint; FormClosed += (_, _) => AppSettings.Changed -= hint;
        AudioDucking.WindowsPreferenceChanged += OnWindowsDuckingChanged; FormClosed += (_, _) => AudioDucking.WindowsPreferenceChanged -= OnWindowsDuckingChanged;   // v7.93
        Shown += async (_, __) => await Init();
        FormClosed += (_, e) => { if (e.CloseReason == CloseReason.UserClosing && !_keepVoiceOnRestart) ClearVoiceResume(); };   // v6.14: fechou o app de propósito
        FormClosed += async (_, __) => { CloseVoice(); UserAudioPrefs.Flush(); if (_hub != null) await _hub.DisposeAsync(); };   // v5.5: grava volumes pendentes
    }

    // ── v4.0: tela de carregamento ──────────────────────────────
    readonly TaskCompletionSource _loaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>Tudo carregado (servidores, canais, mensagens, DMs, amigos): a janela pode aparecer.</summary>
    public Task Loaded => _loaded.Task;
    /// <summary>Texto para a tela de carregamento ("Carregando servidores...").</summary>
    public event Action<string>? LoadStatus;
    void Status(string text) { try { LoadStatus?.Invoke(text); } catch { } }

    // ── Inicialização / SignalR ─────────────────────────────────
    async Task Init()
    {
        try { await InitCore(); }
        finally { _loaded.TrySetResult(); }
    }

    async Task InitCore()
    {
        await WaitWhileMaintenance();   // v6.3: em manutenção, a tela de carregamento avisa e espera (a equipe entra normalmente)
        Status("Conectando ao servidor...");
        // v7.92: abertura mais rápida — o tempo real conecta (~0,9 s) enquanto perfil, limites, plano e privacidade chegam
        // (antes: um depois do outro). O resultado é o mesmo: os servidores só abrem com o tempo real pronto (o canal de
        // texto entra no grupo dele) e a sua atividade vai quando os dois terminarem, em qualquer ordem.
        var hub = ConnectHubAtStartup();
        var serversAhead = Ahead(_api.Servers());   // a lista de servidores não depende do tempo real
        var profile = LoadProfileAtStartup();
        var limits = ServerLimits.RefreshAsync(_api);   // v5.10: limites de envio definidos no painel
        _ = LoadFeedbackUnread();                        // v6.18: resposta da equipe que você ainda não viu
        var plan = PlanState.RefreshAsync(_api);         // v6.0: plano da pessoa (💎)
        var privacy = PrivacyState.RefreshAsync(_api);   // v6.3: ocultar IP (do plano, salvo na conta)
        await Task.WhenAll(hub, profile, limits, plan, privacy);
        StartupTrace.Mark("tempo real/perfil/plano");
        Status("Carregando servidores e canais...");
        // v7.92: DMs, amigos, avisos e a caixa do VYRON não dependem do servidor aberto: chegam enquanto ele carrega. As
        // não lidas continuam depois (o canal que abriu não conta como não lido).
        var dms = LoadDms();
        var friends = _friendsPage.RefreshAsync();
        var site = RefreshSiteStatus();     // v6.3: avisos gerais
        var inbox = LoadVyronInbox(false);  // v6.3: mensagens do VYRON
        await LoadServers(null, serversAhead);
        StartupTrace.Mark("servidores");
        Status("Carregando mensagens...");
        await LoadUnread();
        await Task.WhenAll(dms, friends, site, inbox, _hubExtras ?? Task.CompletedTask);
        StartupTrace.Mark("mensagens/amigos/avisos");
        Status("Preparando o chat...");
        await Task.WhenAny(_view.PageReady, Task.Delay(8000));
        StartupTrace.Mark("chat desenhado");   // a lista de mensagens (WebView2) já desenhada
        _ = TryResumeVoice("app aberto");   // v6.14: atualizou/reiniciou/travou numa sala → volta para ela

        // v3.4: procura atualização agora e a cada hora
        _ = AppUpdater.CheckAsync(this);
        var updates = new System.Windows.Forms.Timer { Interval = 60 * 60 * 1000 };   // v5.1: de hora em hora (o aviso agora é só o ícone)
        updates.Tick += async (_, _) => await AppUpdater.CheckAsync(this);
        updates.Start();
        FormClosed += (_, _) => updates.Dispose();

        // v6.1: visual Premium da conta — confere depois que a janela aparecer (mudou em outro PC/na web, ou o plano mudou)
        var themeCheck = new System.Windows.Forms.Timer { Interval = 2500 };
        themeCheck.Tick += async (_, _) =>
        {
            if (!Visible || WindowState == FormWindowState.Minimized) return;
            themeCheck.Dispose();
            await ThemeSync.RefreshAsync(_api, this);
        };
        themeCheck.Start();
    }

    Task? _hubExtras;   // v7.92: chamadas tocando e jogos, pedidos logo depois de conectar

    /// <summary>Conecta o tempo real na abertura (falhou: continua tentando em segundo plano e avisa).</summary>
    async Task ConnectHubAtStartup()
    {
        try
        {
            _hub = new HubConnectionBuilder().WithUrl(ClientSession.ServerUrl.TrimEnd('/') + "/hubs/chat", o => { o.AccessTokenProvider = () => Task.FromResult<string?>(ClientSession.Token); o.Headers["X-Vyron-Version"] = ApiClient.AppVersion; NetFix.UseFor(o); }).WithAutomaticReconnect(new ForeverRetry()).Build();   // v5.6: nunca desiste de reconectar
            _hub.On<ChatMessage>("MessageCreated", m => BeginInvoke(() => { if (m.ChannelId == _channelId && m.ThreadId == null) AddMessage(m); }));
            _hub.On<UploadResult>("FileCreated", x => BeginInvoke(() => { if (x.Message.ChannelId == _channelId) AddMessage(x.Message, x.Attachment); }));
            _hub.On<int, int, string, bool>("ChannelTyping", (cid, uid, name, on) => BeginInvoke(() =>
            {
                if (cid != _channelId) return;
                if (on) _typers[uid] = (name, DateTime.UtcNow.AddSeconds(9)); else _typers.Remove(uid);
                RenderTyping();
            }));
            _hub.On<int, int, string[]>("ScreenViewers", (channelId, sharer, names) => BeginInvoke(() =>   // v5.4
            {
                if (_voiceChannel?.Id == channelId && _voice is MainForm mf) mf.SetScreenViewers(sharer, names ?? Array.Empty<string>());
            }));
            _hub.On<VoiceMemberItem, bool>("VoiceStateChanged", (m, joined) => BeginInvoke(() => { RoomSoundFor(m, joined); OnVoiceState(m, joined); }));
            _hub.On<int, string>("PresenceChanged", (uid, status) => BeginInvoke(() => { _members.SetStatus(uid, status); _friendsPage.SetStatus(uid, status); if (status == "Offline" && uid != ClientSession.UserId) Activities.Set(uid, null, null); }));
            _hub.On<ProfileUpdate>("ProfileUpdated", p => BeginInvoke(() => { _myName = p.DisplayName; _myStatus = p.Status; _myAvatar = p.AvatarUrl; _sidebar.User.SetUser(_myName, _myStatus, _myAvatar); _members.SetStatus(p.UserId, p.Status); _ = PushMyActivity(); }));
            RegisterHomeHandlers(_hub);
            RegisterMessageHandlers(_hub);
            RegisterVoiceMessageHandlers(_hub);   // v6.21
            RegisterAlertHandlers(_hub);          // v6.22
            RegisterModerationHandlers(_hub);
            RegisterVoiceModeHandlers(_hub);
            RegisterActivityHandlers(_hub);
            RegisterAfkHandlers(_hub);
            RegisterSearchHandlers(_hub);
            RegisterNotificationHandlers(_hub);
            RegisterItemHandlers(_hub);   // v7.13: itens ao vivo, presentes, pérolas e pedidos de amizade
            RegisterServerHandlers(_hub);
            RegisterShopHandlers(_hub);   // v7.31
            RegisterSecurityHandlers(_hub);
            RegisterResilienceHandlers(_hub);   // v5.6
            RegisterThreadHandlers(_hub);   // v5.7
            _hub.On<ServerLimits.Info>("SiteConfigChanged", i => ServerLimits.Apply(i));   // v5.10: o admin mudou limites/servidor de voz
            RegisterPlanHandlers(_hub);   // v6.0
            RegisterReportHandlers(_hub);   // v6.3
            RegisterOpsHandlers(_hub);      // v6.3: manutenção, avisos e mensagens do VYRON
            RegisterFeedbackHandlers(_hub); // v6.18: fale com o VYRON
            // v5.6: tudo na thread da janela (antes parte rodava fora dela e mexia na interface)
            _hub.Reconnected += _ =>
            {
                try
                {
                    BeginInvoke(new Action(async () =>
                    {
                        try { await RejoinAfterReconnect(); }
                        catch (Exception ex) { ErrorReporter.Crumb("tempo-real", "voltar às salas falhou: " + ex.Message); }
                    }));
                }
                catch (InvalidOperationException) { }
                return Task.CompletedTask;
            };
            await _hub.StartAsync();
            StartupTrace.Mark("tempo real");
            // v7.92: as duas perguntas ao tempo real juntas (cada uma ~1 ida e volta)
            // v7.92: as duas perguntas ao tempo real seguem enquanto os servidores carregam; a janela só aparece com elas prontas
            _hubExtras = Task.WhenAll(CallsHello(), SyncActivities());   // v7.39: central de chamadas (o que está tocando agora); v5.1: jogos
        }
        catch (Exception ex)
        {
            // v5.6: continua tentando em segundo plano (internet ruim na hora de abrir o app)
            ErrorReporter.Crumb("tempo-real", "não conectou ao abrir: " + ex.Message);
            _ = KeepHubAlive();
            ModernDialog.ShowError(this, "Tempo real indisponível", "Não foi possível conectar ao tempo real agora: " + ex.Message + "\n\nO VYRON continua tentando sozinho em segundo plano.");
        }
    }

    async Task LoadProfileAtStartup()
    {
        try
        {
            var me = await _api.MyProfile();
            _myName = me.DisplayName; _myStatus = me.Status; _myAvatar = me.AvatarUrl;
            _sidebar.User.SetUser(_myName, _myStatus, _myAvatar);
        }
        catch { /* perfil é opcional */ }
        _profileReady = true; _ = PushMyActivity();   // v5.1: só agora sabemos se você está "Invisível"
    }

    /// <summary>v7.92: busca adiantada (o resultado é usado depois, na mesma ordem de antes); erro não vira relatório solto.</summary>
    static Task<T> Ahead<T>(Task<T> t)
    {
        _ = t.ContinueWith(x => _ = x.Exception, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
        return t;
    }

    async Task LoadServers(int? selectId, Task<List<ServerItem>>? ahead = null)
    {
        try
        {
            var servers = await (ahead ?? _api.Servers());
            _serverList = servers;
            _rail.SetServers(servers);
            var target = servers.FirstOrDefault(s => s.Id == selectId) ?? servers.FirstOrDefault(s => s.Id == _server?.Id) ?? servers.FirstOrDefault();
            if (target != null) await SelectServer(target);
            else
            {
                _server = null;
                SyncFeedbackRow();   // v6.18
                _sidebar.Header.Title = "Nenhum servidor"; _sidebar.Header.Interactive = false;
                _sidebar.Channels.EmptyText = "Você ainda não participa de nenhum servidor.\n\nUse o + na barra à esquerda para criar um, ou a bússola para entrar com um convite.";
                _sidebar.Channels.SetLayout(Array.Empty<CategoryItem>(), Array.Empty<ChannelItem>());
                _members.SetMembers(Array.Empty<MemberItem>());
                _view.ShowNotice("Nenhum servidor ainda", "Crie um servidor com o + ou entre com um convite usando a bússola.");
            }
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Servidores", ex.Message); }
    }

    /// <param name="fromRail">v6.6: clicou no ícone do servidor — se você está numa sala de voz dele, volta para a sala.</param>
    async Task SelectServer(ServerItem s, bool fromRail = false)
    {
        bool toVoice = fromRail && _voice != null && _voiceChannel is { Id: > 0 } && _voiceServer?.Id == s.Id;
        if (_homeMode) await ExitHome();
        if (_textChannel != null && _textChannel.ServerId != s.Id) await LeaveTextChannel();
        if (_server?.Id != s.Id) { CloseResults(); _header.Search.Text = ""; }
        _server = s;
        SyncFeedbackRow();   // v6.18
        _rail.Select(s.Id);
        _sidebar.Header.Title = s.Name; _sidebar.Header.Interactive = true;
        _sidebar.Channels.AfkChannelId = s.AfkChannelId;   // v5.2
        _sidebar.Channels.EmptyText = "Este servidor ainda não tem canais.";
        // v7.92: emojis e canais já pedidos junto com os membros (antes um depois do outro); aplicados na mesma ordem
        var emojisAhead = _emojiServer == s.Id ? null : Ahead(_api.Emojis(s.Id));
        var channelsAhead = Ahead(_api.Channels(s.Id));
        var categoriesAhead = Ahead(_api.Categories(s.Id));
        await LoadMembers(s.Id);      // antes do histórico: as cores de cargo dos nomes dependem dos membros
        _sidebar.Channels.CanManage = Can(Perm.ManageChannels);   // v3.4: permissão (cargo base ou personalizado)
        _view.SetUsernames(_members.Members.Select(m => m.Username));
        await LoadEmojis(s.Id, pre: emojisAhead);   // v5.7: emojis do servidor (:nome:)
        await LoadChannels(s.Id, false, channelsAhead, categoriesAhead);
        if (toVoice && _voice != null && _voiceServer?.Id == s.Id) ShowVoiceSurface();   // v6.6: o canal de texto continua onde estava
        else if (_textChannel == null)
        {
            var items = _sidebar.Channels.Items;
            var target = (_resumeChannel != null ? items.FirstOrDefault(c => c.Id == _resumeChannel.Id) : null)
                ?? items.FirstOrDefault(c => c.Type.Equals("Text", StringComparison.OrdinalIgnoreCase))   // v6.23: texto antes da TV
                ?? items.FirstOrDefault(c => !c.Type.Equals("Voice", StringComparison.OrdinalIgnoreCase));
            _resumeChannel = null;
            if (target != null) await OpenText(target);
            else { _view.ShowNotice("Nenhum canal de texto", "Este servidor ainda não tem canais de texto."); _header.Clear("Sem canais de texto"); }
        }
        else ShowTextSurface();
        RefreshUnreadUi();
        await LoadVoiceStates(s.Id);
    }

    async Task LoadChannels(int serverId, bool openFirst, Task<List<ChannelItem>>? channelsAhead = null, Task<List<CategoryItem>>? categoriesAhead = null)
    {
        try
        {
            var channelsTask = channelsAhead ?? _api.Channels(serverId);
            var categoriesTask = categoriesAhead ?? Ahead(_api.Categories(serverId));
            var channels = await channelsTask;
            List<CategoryItem> categories;
            try { categories = await categoriesTask; } catch { categories = new(); }   // servidor antigo sem categorias
            if (_server?.Id != serverId) return;
            _sidebar.Channels.SetLayout(categories, channels);
            if (_textChannel != null && channels.FirstOrDefault(c => c.Id == _textChannel.Id) is ChannelItem fresh && fresh.Name != _textChannel.Name)
            { _textChannel = fresh; if (!_homeMode && _surface == Surface.Chat) _header.SetChannel(fresh.Name, false); }
            if (openFirst || (_textChannel != null && channels.All(c => c.Id != _textChannel.Id)))
            {
                var first = channels.FirstOrDefault(c => c.Type.Equals("Text", StringComparison.OrdinalIgnoreCase))
                            ?? channels.FirstOrDefault(c => !c.Type.Equals("Voice", StringComparison.OrdinalIgnoreCase));
                if (first != null) await OpenText(first);
                else { await LeaveTextChannel(); _view.ShowNotice("Nenhum canal de texto", "Este servidor ainda não tem canais de texto."); }
            }
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Canais", ex.Message); }
    }

    async Task LoadMembers(int serverId)
    {
        var roles = Ahead(_api.Roles(serverId)); var members = Ahead(_api.Members(serverId));   // v7.92: os dois juntos
        try { _roles = await roles; } catch { _roles = new(); }   // v3.4: cores e grupos dos cargos
        try { _members.SetMembers(await members); }
        catch { _members.SetMembers(Array.Empty<MemberItem>(), "Não foi possível carregar os membros."); }
    }

    MemberItem? Me => _members.Members.FirstOrDefault(m => m.UserId == ClientSession.UserId);

    // ── Canais de texto ─────────────────────────────────────────
    async Task OpenChannel(ChannelItem c)
    {
        if (c.Type.Equals("Voice", StringComparison.OrdinalIgnoreCase)) await OpenVoice(c);
        else { await OpenText(c); if (IsTv(c)) OpenTv(c); }   // v6.24: canal de TV = a TV no centro (o chat fica no botão do cabeçalho)
    }

    async Task LeaveTextChannel()
    {
        if (_hub != null && _channelId != 0 && _hub.State == HubConnectionState.Connected)
            try { await _hub.InvokeAsync("LeaveChannel", _channelId); } catch { }
        _channelId = 0; _textChannel = null; _typers.Clear(); RenderTyping();
        CancelReply();
        _sidebar.Channels.Select(null);
        _view.Reset("", "text", 0);
        _composer.SetPlaceholder("Selecione um canal de texto", false);
        _header.SetTools(false, false);
    }

    async Task OpenText(ChannelItem c, long? around = null)
    {
        ShowTextSurface();
        _header.SetChannel(c.Name, false);
        _sidebar.Channels.Select(c.Id);
        if (_channelId == c.Id) { if (around is long same) await JumpToMessage(same, null); return; }
        if (_hub != null && _channelId != 0 && _hub.State == HubConnectionState.Connected)
            try { await _hub.InvokeAsync("LeaveChannel", _channelId); } catch { }
        _channelId = c.Id; _textChannel = c; _typers.Clear(); RenderTyping();
        CancelReply(); _latestInChannel = 0;
        _header.SetTools(true, true);
        _hasMore = false; _loadingOlder = false; _oldestId = 0;
        _composer.SetPlaceholder($"Conversar em #{c.Name}" + ExpiryHint(AppSettings.Current.ExpireChannelMinutes), true);
        _view.Reset(c.Name, "text", ReadState.Get(ReadKey(c.Id)));
        try
        {
            if (_hub != null && _hub.State == HubConnectionState.Connected) await _hub.InvokeAsync("JoinChannel", _channelId);
            if (_results.Visible && _results.Mode == "pins") _ = ShowPins();
            if (around is long aid) { await LoadAround(c.Id, aid); _composer.Input.Focus(); return; }
            var history = await _api.History(_channelId);
            if (_channelId != c.Id) return; // o usuário trocou de canal durante o carregamento
            _hasMore = history.Count >= ApiClient.PageSize;
            _oldestId = history.Count > 0 ? history[0].Id : 0;
            _view.SetHistory(history.Select(m => ToView(m)), _hasMore);
            if (history.Count > 0) { ReadState.Set(ReadKey(c.Id), history[^1].Id); _latestInChannel = history[^1].Id; MarkChannelRead(c.Id, _latestInChannel); }
            else { _unread.Remove(c.Id); RefreshUnreadUi(); }
            _composer.Input.Focus();
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Canal", ex.Message); }
    }

    static string ReadKey(int channelId) => "c" + channelId;

    async Task LoadOlder(long before)
    {
        if ((_channelId == 0 && !InDm) || !_hasMore || _loadingOlder) return;
        _loadingOlder = true;
        if (InDm)
        {
            var dm = _dmId;
            try
            {
                var olderDm = await _api.DmHistory(dm, before);
                if (dm != _dmId) return;
                _hasMore = olderDm.Count >= ApiClient.PageSize;
                if (olderDm.Count > 0) _oldestId = olderDm[0].Id;
                _view.Prepend(olderDm.Select(m => ToView(m)), _hasMore);
            }
            catch { _view.Prepend(Array.Empty<ViewMessage>(), false); _hasMore = false; }
            finally { _loadingOlder = false; }
            return;
        }
        var cid = _channelId;
        try
        {
            var older = await _api.History(cid, before);
            if (cid != _channelId) return;
            _hasMore = older.Count >= ApiClient.PageSize;
            if (older.Count > 0) _oldestId = older[0].Id;
            _view.Prepend(older.Select(m => ToView(m)), _hasMore);
        }
        catch { _view.Prepend(Array.Empty<ViewMessage>(), false); _hasMore = false; }
        finally { _loadingOlder = false; }
    }

    ViewMessage ToView(RichMessage m) =>
        ToView(new ChatMessage(m.Id, m.ChannelId, m.UserId, m.Type, m.Content, m.CreatedAt, m.Username, m.DisplayName, m.AvatarUrl, m.ReplyToId, m.Reply, m.EditedAt, m.Reactions, m.PinnedAt, m.ExpiresAt,
            m.ThreadId, m.ThreadCount, m.ThreadLastAt, m.Bot, m.Deco, m.Card, m.Sticker), m.Attachment);   // v7.04: itens; v7.31: cartão; v7.68: figurinha

    ViewMessage ToView(ChatMessage m, AttachmentItem? a)
    {
        var member = m.Bot ? null : _members.Members.FirstOrDefault(x => x.UserId == m.UserId);   // v5.7: bot não é membro
        var color = member == null ? ModernTheme.Text : MemberColor(member);
        var avatar = !string.IsNullOrWhiteSpace(m.AvatarUrl) ? m.AvatarUrl : member?.AvatarUrl ?? "";
        var username = !string.IsNullOrWhiteSpace(m.Username) ? m.Username : member?.Username ?? $"usuario{m.UserId}";
        var reply = m.Reply != null ? LookOf(m.Reply.UserId) : ("", "");
        bool mine = m.UserId == ClientSession.UserId;
        bool isFile = a != null || AttachmentTypes.Contains(m.Type);
        bool system = m.Type.Equals("Pin", StringComparison.OrdinalIgnoreCase) || m.Type.Equals("Sticker", StringComparison.OrdinalIgnoreCase);   // v7.64: figurinha não se edita
        bool canPin = !system && Can(Perm.ManageMessages);
        return new ViewMessage(m.Id, m.UserId, m.AuthorName, username, avatar, ColorTranslator.ToHtml(Color.FromArgb(color.R, color.G, color.B)), m.Type, m.Content, m.CreatedAt, a,
            m.Reply, m.EditedAt != null, m.Reactions, CanEdit: mine && !isFile && !system, CanDelete: CanDeleteChannelMessage(m.UserId), ReplyColor: reply.Item1, ReplyAvatar: reply.Item2,
            Pinned: m.PinnedAt != null, CanPin: canPin && m.ThreadId == null, ChannelId: m.ChannelId, ExpiresAt: m.ExpiresAt,
            ThreadId: m.ThreadId, ThreadCount: m.ThreadCount, ThreadLastAt: m.ThreadLastAt, Bot: m.Bot, Deco: m.Deco, Card: m.Card, Sticker: m.Sticker);   // v7.04; v7.31: cartão; v7.64: figurinha
    }

    void AddMessage(ChatMessage m, AttachmentItem? a = null)
    {
        _typers.Remove(m.UserId); RenderTyping();
        _view.Append(ToView(m, a));
        _latestInChannel = Math.Max(_latestInChannel, m.Id);
        if (ContainsFocus || Form.ActiveForm == this) ReadState.Set(ReadKey(m.ChannelId), m.Id);
    }

    void InsertInComposer(string text, bool newLineBefore)
    {
        if ((_channelId == 0 && !InDm) || !_composer.Visible) return;
        var t = _composer.Input;
        if (newLineBefore && t.TextLength > 0 && !t.Text.EndsWith("\n")) t.AppendText(Environment.NewLine);
        t.AppendText(text.Replace("\n", Environment.NewLine));
        t.Focus(); t.SelectionStart = t.TextLength;
    }

    // ── "Fulano está digitando..." ─────────────────────────────
    async Task SendTyping()
    {
        if (_hub == null || (_channelId == 0 && !InDm) || _composer.Input.TextLength == 0 || _hub.State != HubConnectionState.Connected) return;
        if ((DateTime.UtcNow - _lastTypingSent).TotalSeconds < 5) return;
        _lastTypingSent = DateTime.UtcNow;
        try
        {
            if (InDm) await _hub.InvokeAsync("TypingDirect", _dmId, true);
            else await _hub.InvokeAsync("TypingChannel", _channelId, true);
        }
        catch { }
    }

    void RenderTyping()
    {
        foreach (var k in _typers.Where(x => x.Value.Until < DateTime.UtcNow).Select(x => x.Key).ToList()) _typers.Remove(k);
        var names = _typers.Values.Select(v => "<b>" + MessageView.Html(v.Name) + "</b>").ToList();
        var text = names.Count switch
        {
            0 => "",
            1 => $"{names[0]} está digitando...",
            2 => $"{names[0]} e {names[1]} estão digitando...",
            3 => $"{names[0]}, {names[1]} e {names[2]} estão digitando...",
            _ => "Várias pessoas estão digitando..."
        };
        if (text != _lastTypingText) { _lastTypingText = text; _view.SetTyping(text); }
        // v7.89: o relógio do "digitando" só roda enquanto alguém está digitando (antes: 1×/s o tempo todo)
        if (_typers.Count > 0) { if (!_typingTick.Enabled) _typingTick.Start(); } else _typingTick.Stop();
    }
    string _lastTypingText = "";

    void ShowTextSurface()
    {
        if (_homeMode)
        {
            if (_dm != null && _dmId != 0) { ShowSurface(Surface.Chat); _header.SetChannel(_dm.Name, false, "", "@"); _header.SetMode(dm: true); _header.SetTools(true, true); }
            else ShowFriends();
            return;
        }
        ShowSurface(Surface.Chat);
        _header.SetMode(dm: false);
        _header.SetTools(_textChannel != null, _textChannel != null);
        if (_textChannel != null) _header.SetChannel(_textChannel.Name, false);
    }

    // ── Voz / vídeo embutidos ───────────────────────────────────
    async Task OpenVoice(ChannelItem c)
    {
        if (_voice != null && _voiceChannel?.Id == c.Id) { ShowVoiceSurface(); return; }
        await ConnectVoice(c, _server, _server?.Name ?? "", switching: false);   // v5.0: só áudio (servidor próprio) ou vídeo (Tencent)
    }

    /// <summary>Abre a sala TRTC embutida (canais de voz dos servidores).</summary>
    void StartVoice(VoiceSession session, ChannelItem c, string where, ServerItem? server, bool show = true, string? pendingMedia = null)
    {
        CloseVoice();
        var v = new MainForm(session) { TopLevel = false, FormBorderStyle = FormBorderStyle.None, Dock = DockStyle.Fill, InitialMicMuted = _micMuted || IsAfk(server, c), InitialDeafened = _deafened, PendingMedia = pendingMedia, BlockMedia = IsAfk(server, c) };
        v.InviteRequested += () => BeginInvoke(new Action(() => { if (_voiceServer != null && _voiceChannel != null) ShowInvite(_voiceServer, _voiceChannel); }));
        v.ResolveUser = ResolveTrtcUser;
        if (server != null) v.ExtraTileMenu = TileModerationItems;
        if (c.Id > 0) v.ServerVoiceChannelOf = ServerVoiceChannelOf;   // v3.8: bloqueia quem está em outra sala
        // v5.6: entrada recusada / tirado da sala pelo Tencent → tenta de novo (antes ficava uma sala "morta" na tela)
        v.TrtcTrouble += (code, exited) => BeginInvoke(new Action(async () => await OnTrtcTrouble(v, code, exited)));
        v.Entered += () => _enterFailures = 0;
        // v5.4: avisa o servidor quem você está assistindo (para mostrar "N assistindo")
        v.WatchingChanged += (trtcId, on) => BeginInvoke(new Action(async () =>
        {
            if (MainForm.ParseUserId(trtcId) is not int sharer || _hub == null || _hub.State != HubConnectionState.Connected) return;
            try { await _hub.InvokeAsync("WatchScreen", sharer, on); } catch { }
        }));
        AttachCall(v, c, where, server, show);
    }

    /// <summary>v4.1: liga uma sala/chamada (TRTC ou P2P) à janela: painel "Voz conectada", microfone, fone e toque.</summary>
    void AttachCall<T>(T v, ChannelItem c, string where, ServerItem? server, bool show = true) where T : Form, ICallSurface
    {
        v.DisconnectRequested += () => BeginInvoke(new Action(LeaveVoice));   // v6.14
        v.MicStateChanged += muted => BeginInvoke(() =>
        {
            if (_afkMuted && !muted) { v.SetMicMuted(true); ShowAfkInfo(); return; }   // v5.2: na sala Ausente ninguém fala
            _micMuted = muted; if (!muted) _deafened = false; SyncAudioUi(); _ = PushVoiceState();
        });
        v.FormClosed += (_, __) => { if (ReferenceEquals(_voice, v)) { _voice = null; AfterVoiceClosed(); } };
        v.SpeakingChanged += ids => BeginInvoke(() => ApplySpeaking(ids));
        v.RemoteJoined += _ => BeginInvoke(new Action(async () => { await StopRinging(); if (v is P2PCallForm && !SoundsMuted) VoiceSounds.Join("otherJoin"); }));   // v5.3: atenderam a DM
        v.MediaStateChanged += (video, streaming) => BeginInvoke(new Action(async () => { _video = video; _streaming = streaming; UpdateAttention(); await PushVoiceState(); }));
        if (v is IVoiceRelief vr) vr.ReliefChanged += (level, text) => BeginInvoke(new Action(async () => await OnRelief(v, level, text)));   // v6.39
        _video = _streaming = false; _serverMuted = _serverDeafened = false;
        _afkMuted = IsAfk(server, c);   // v5.2
        _voice = v; _voiceChannel = c; _voiceServer = server; _voiceServerName = where;
        VoiceGuard.Start();   // v6.38: voz com prioridade (v7.88: sem a verificação do processador)
        _hotTimer.Start();    // v7.89: só durante a sala/chamada (antes rodava a cada 5 s desde que o app abria)
        if (c.Id > 0) SaveVoiceResume(); else ClearVoiceResume();   // v6.14: lembra a sala (chamada de DM não volta sozinha)
        _sidebar.Voice.SetGames(c.Id > 0);   // v7.45: 🕹️ "Jogar com a sala" na barra da voz
        _contentHost.Controls.Add(v);
        v.Show();
        _sidebar.Voice.Show(c.Name, where);
        if (c.Id > 0)
        {
            PutVoiceUser(c.Id, new VoiceUser { Name = _myName, Seed = ClientSession.UserId, AvatarUrl = _myAvatar, Muted = MicOff, Deafened = _deafened });
            _sidebar.Channels.RefreshVoice();
        }
        if (show) ShowVoiceSurface();
        else ShowSurface(_surface);
        // v5.3: som de "conectou" (não na troca entre só áudio e vídeo) e quem já está na sala
        if (!_keepVoiceSeat)
        {
            if (!SoundsMuted) VoiceSounds.Join();
            if (c.Id > 0 && server != null) _ = LoadRoomPeople(server.Id, c.Id); else { _roomPeople.Clear(); _roomPeopleChannel = 0; }
        }   // v5.0: troca de modo da sala sem tirar você da tela em que está
        UpdateAttention();   // v7.81: selo de chamada na barra de tarefas
    }

    void ShowVoiceSurface()
    {
        if (_voice == null || _voiceChannel == null) return;
        CloseResults();
        ShowSurface(Surface.Voice);
        _header.SetTools(false, false);
        bool dmCall = _voiceChannel.Id < 0;
        _header.SetMode(dm: false, showMembersToggle: !_homeMode);
        if (dmCall) _header.SetChannel(_voiceChannel.Name, false, "Chamada de voz", "@");
        else _header.SetChannel(_voiceChannel.Name, true, "Áudio, vídeo e compartilhamento de tela");
    }

    void CloseVoice()
    {
        EndCallOnServer("fechou no PC");   // v7.39: a central de chamadas avisa o outro lado na hora
        _sidebar.Voice.SetAddPerson(false);
        if (_voice == null) return;
        ExitRoomFullscreen();   // v7.03
        var v = _voice; _voice = null;
        var ducker = _ducker; _ducker = null; ducker?.Dispose();   // v7.37: devolve o volume dos outros programas
        try { (v as ICallSurface)?.Disconnect(); } catch { }
        if (_contentHost.Controls.Contains(v)) _contentHost.Controls.Remove(v);
        if (!v.IsDisposed) v.Dispose();
        Vyron.NativeShare.NativeShareLabForm.StopForVoiceLeave();   // v6.44: a sala do LiveKit acabou (saiu ou mudou de modo)
        AfterVoiceClosed();
    }

    /// <summary>v6.44: laboratório da tela nativa — só nas salas do servidor próprio (LiveKit).</summary>
    void OpenNativeLab()
    {
        if (_voice is not LiveRoomForm || _voiceChannel is not { Id: > 0 } ch)
        {
            ModernDialog.ShowInfo(this, "Laboratório: tela nativa", "O teste funciona nas salas de voz do servidor próprio do VYRON. Esta sala está no Tencent (modo vídeo) ou não é uma sala de servidor.");
            return;
        }
        Vyron.NativeShare.NativeShareLabForm.Open(this, ch.Id, ch.Name);
    }

    /// <summary>v7.92: laboratório da voz nativa (motor em Rust) — troca a página da sala pelo motor, na mesma sala.</summary>
    void OpenNativeVoiceLab()
    {
        if (_voice is not LiveRoomForm || _voiceChannel is not { Id: > 0 } ch)
        {
            ModernDialog.ShowInfo(this, "Laboratório: voz nativa", "O teste funciona nas salas de voz do servidor próprio do VYRON. Esta sala está no Tencent (modo vídeo) ou não é uma sala de servidor.");
            return;
        }
        Vyron.NativeVoice.NativeVoiceLabForm.Open(this, ch.Id, ch.Name,
            leavePage: () => { if (_voice != null) LeaveVoice(); return Task.CompletedTask; },
            pass: id => _api.VoiceConnect(id),
            hubJoin: async id => { if (_hub is { State: HubConnectionState.Connected }) await _hub.InvokeAsync("VoiceJoin", id); },
            hubLeave: async () => { if (_hub is { State: HubConnectionState.Connected } && _voiceChannel == null) await _hub.InvokeAsync("VoiceLeave"); });
    }

    void AfterVoiceClosed()
    {
        if (_keepVoiceSeat) return;   // v5.0: troca entre só áudio e vídeo — continua na mesma sala
        VoiceGuard.Stop(); CornerToast.CloseIfOpen();   // v6.38
        _hotTimer.Stop();   // v7.89
        _reliefLevel = 0; _hotSent = false; _lastPressure = DateTime.MinValue; _upWait = TimeSpan.FromSeconds(60); _lastUp = DateTime.MinValue;   // v6.39; v7.21 (o servidor tira o selo junto com a saída da sala)
        _voiceGen++;
        if (!SoundsMuted && !_roomHop) VoiceSounds.Leave();   // v5.3: desconectou (v7.87: não ao pular para outra sala — toca só o "entrou")
        _roomPeople.Clear(); _roomPeopleChannel = 0;                  // v5.0: uma troca de modo em andamento não te coloca de volta na sala
        RemoveVoiceUser(ClientSession.UserId);
        _sidebar.Channels.RefreshVoice();
        if (_voiceChannel != null && _voiceChannel.Id > 0 && _hub != null && _hub.State == HubConnectionState.Connected) _ = _hub.InvokeAsync("VoiceLeave").ContinueWith(_ => { }, TaskScheduler.Default);
        _voiceChannel = null; _voiceServer = null; _afkMuted = false;
        _video = _streaming = false;   // v3.8: sem sala não existe câmera/transmissão ("AO VIVO" preso)
        _serverMuted = _serverDeafened = false; SyncAudioUi();
        _ = StopRinging();
        if (_roomHop) return;   // v7.87: a sala nova abre já em seguida e acerta a barra de voz e a tela — não pisca o chat nem faz a limpeza de memória no meio da conexão
        _sidebar.Voice.SetGames(false);
        _sidebar.Voice.Visible = false;
        MemoryTrim.Now();   // v7.42: saiu da sala/chamada — a memória da página da sala volta ao Windows
        if (_surface == Surface.Voice)
        {
            ShowTextSurface();
            if (!_homeMode && _textChannel == null) _header.Clear("Selecione um canal");
        }
    }

    void ToggleMic()
    {
        if (_voice != null && (_serverMuted || _serverDeafened)) { ModernDialog.ShowInfo(this, "Silenciado no servidor", "Um moderador silenciou você neste servidor. Só um moderador pode remover."); return; }
        if (_voice != null && _afkMuted) { ShowAfkInfo(); return; }
        if (_deafened) { _deafened = false; _micMuted = false; }
        else _micMuted = !_micMuted;
        ApplyAudio();
    }

    void ToggleDeafen()
    {
        if (_voice != null && _serverDeafened) { ModernDialog.ShowInfo(this, "Ensurdecido no servidor", "Um moderador ensurdeceu você neste servidor. Só um moderador pode remover."); return; }
        _deafened = !_deafened; ApplyAudio();
    }

    void ApplyAudio()
    {
        Call?.SetMicMuted(MicOff);
        Call?.SetDeafened(_deafened);
        SyncAudioUi();
        _ = PushVoiceState();
    }

    void SyncAudioUi()
    {
        _sidebar.User.SetAudio(_micMuted || _serverMuted || _afkMuted, _deafened || _serverDeafened);
        if (_voiceChannel != null && _sidebar.Channels.VoiceUsers.TryGetValue(_voiceChannel.Id, out var users))
            foreach (var u in users.Where(x => x.UserId == ClientSession.UserId)) { u.Muted = MicOff; u.Deafened = _deafened; u.Video = _video; u.Streaming = _streaming; }
        _sidebar.Channels.RefreshVoice();
        UpdateAttention();   // v7.81: selo/botões da chamada na barra de tarefas
    }

    // ── v3.0: quem está em cada sala de voz ─────────────────────
    // ── v6.39: escada para proteger a voz ─────────────────────
    int _reliefLevel;
    bool _hotSent;

    // v6.41: o selo "⚠ PC no limite" = no limite AGORA (some ~30 s depois do PC normalizar), não "qualidade reduzida".
    // E a qualidade volta sozinha: ~1 min tranquilo → sobe um degrau; depois um a cada ~30 s.
    readonly System.Windows.Forms.Timer _hotTimer = new() { Interval = 5000 };
    DateTime _lastPressure = DateTime.MinValue, _lastUp = DateTime.MinValue;
    TimeSpan _upWait = TimeSpan.FromSeconds(60);   // v7.21: espera para subir um degrau (dobra a cada "subiu e não aguentou")

    async Task OnRelief(Form v, int level, string text)
    {
        if (!ReferenceEquals(_voice, v)) return;
        bool down = level > _reliefLevel;   // desceu um degrau (a página também desce sozinha quando o navegador vê o PC no limite)
        _reliefLevel = level;
        // v7.21: subiu e o PC não aguentou (desceu de novo em até 3 min) → espera o dobro antes de tentar subir outra vez (até 10 min)
        if (down && _lastUp != DateTime.MinValue && DateTime.UtcNow - _lastUp < TimeSpan.FromMinutes(3)) _upWait = TimeSpan.FromSeconds(Math.Min(600, _upWait.TotalSeconds * 2));
        if (level == 0) _upWait = TimeSpan.FromSeconds(60);
        if (down) _lastPressure = DateTime.UtcNow;   // v7.89: sem selo "PC no limite" (a escada é silenciosa)
        if (text.Length > 0)
        {
            _sidebar.Voice.Note((down ? "⚠ " : "") + text, 5000);
            if (down) CornerToast.Show(this, "⚠ " + text);
        }
    }

    async Task HotTick()
    {
        if (_voice == null || IsDisposed) return;
        var calm = DateTime.UtcNow - _lastPressure;
        if (_hotSent && calm > TimeSpan.FromSeconds(30)) await SetHot(false);
        if (_reliefLevel > 0 && calm > _upWait && DateTime.UtcNow - _lastUp > TimeSpan.FromSeconds(30) && _voice is IVoiceRelief r)
        {
            _lastUp = DateTime.UtcNow;
            r.Recover();
        }
    }

    async Task SetHot(bool hot)
    {
        if (hot == _hotSent) return;
        _hotSent = hot;
        if (_voice is IVoiceRelief r) r.SetHotNow(hot);   // chamada privada: o aviso para a outra pessoa
        if (_voiceChannel != null && _sidebar.Channels.VoiceUsers.TryGetValue(_voiceChannel.Id, out var users))
        {
            foreach (var u in users.Where(x => x.UserId == ClientSession.UserId)) u.Hot = hot;
            _sidebar.Channels.RefreshVoice();
        }
        if (_hub == null || _voiceChannel == null || _voiceChannel.Id <= 0 || _hub.State != HubConnectionState.Connected) return;
        try { await _hub.InvokeAsync("VoiceHot", hot); } catch { }
    }

    async Task PushVoiceState()
    {
        SyncAudioUiLight();
        if (_voice != null && _voiceChannel?.Id > 0) SaveVoiceResume();   // v6.14: microfone/fone como estão agora
        if (_hub == null || _voiceChannel == null || _hub.State != HubConnectionState.Connected) return;
        try { await _hub.InvokeAsync("VoiceUpdate", MicOff, _deafened, _video, _streaming); } catch { }
    }

    void SyncAudioUiLight()
    {
        if (_voiceChannel != null && _sidebar.Channels.VoiceUsers.TryGetValue(_voiceChannel.Id, out var users))
            foreach (var u in users.Where(x => x.UserId == ClientSession.UserId)) { u.Muted = MicOff; u.Deafened = _deafened; u.Video = _video; u.Streaming = _streaming; }
        _sidebar.Channels.RefreshVoice();
    }

    async Task LoadVoiceStates(int serverId)
    {
        List<VoiceMemberItem> states;
        try { states = await _api.VoiceStates(serverId); } catch { return; }
        if (_server?.Id != serverId) return;
        var speaking = _sidebar.Channels.VoiceUsers.Values.SelectMany(x => x).Where(x => x.Speaking).Select(x => x.UserId).ToHashSet();
        _sidebar.Channels.VoiceUsers.Clear();
        foreach (var m in states) PutVoiceUser(m.ChannelId, FromState(m, speaking.Contains(m.UserId)));
        if (_voiceChannel != null && _voiceServer?.Id == serverId && !_sidebar.Channels.VoiceUsers.Values.SelectMany(x => x).Any(x => x.UserId == ClientSession.UserId))
            PutVoiceUser(_voiceChannel.Id, new VoiceUser { Name = _myName, Seed = ClientSession.UserId, AvatarUrl = _myAvatar, Muted = MicOff, Deafened = _deafened, Video = _video, Streaming = _streaming });
        _sidebar.Channels.RefreshVoice();
        SyncRoomOrder();   // v7.37
        Room?.RecheckForeign();
    }

    /// <summary>v7.37: a sala (blocos) segue a ordem de entrada da lista lateral.</summary>
    void SyncRoomOrder()
    {
        if (_voice is not LiveRoomForm lrf || _voiceChannel == null || !_sidebar.Channels.VoiceUsers.TryGetValue(_voiceChannel.Id, out var users)) return;
        lrf.SetJoinOrder(users.Select(u => u.UserId).ToList());
    }

    static VoiceUser FromState(VoiceMemberItem m, bool speaking) => new()
    {
        Name = m.Name, Seed = m.UserId, AvatarUrl = string.IsNullOrWhiteSpace(m.AvatarUrl) ? null : m.AvatarUrl,
        Muted = m.Muted, Deafened = m.Deafened, Video = m.Video, Streaming = m.Streaming, Speaking = speaking,
        ServerMuted = m.ServerMuted, ServerDeafened = m.ServerDeafened, Hot = false, Mobile = m.Mobile,   // v7.88: sem selo "PC no limite"
        JoinedAt = m.JoinedAt is { } j && j.Year > 2000 ? j.ToUniversalTime() : DateTime.MaxValue, Dropping = m.Dropping,   // v7.37
        RoomSince = m.RoomSince is { } rs && rs.Year > 2000 ? (rs.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(rs, DateTimeKind.Utc) : rs.ToUniversalTime()) : DateTime.MaxValue   // v7.87
    };

    void OnVoiceState(VoiceMemberItem m, bool joined)
    {
        if (_server?.Id != m.ServerId) return;
        var wasSpeaking = _sidebar.Channels.VoiceUsers.Values.SelectMany(x => x).Any(x => x.UserId == m.UserId && x.Speaking);
        RemoveVoiceUser(m.UserId);
        if (joined) PutVoiceUser(m.ChannelId, FromState(m, wasSpeaking));
        _sidebar.Channels.RefreshVoice();
        SyncRoomOrder();   // v7.37
        if (joined && _voiceChannel?.Id == m.ChannelId) { Room?.SetUserDeafened(m.UserId, m.Deafened || m.ServerDeafened); }   // v6.39 (v7.88: sem selo "PC no limite")
        Room?.RecheckForeign();
    }

    /// <summary>v3.8: em que sala de voz do servidor da sua chamada a pessoa está (null = não sabemos).</summary>
    int? ServerVoiceChannelOf(int userId)
    {
        if (_voiceServer == null || _server?.Id != _voiceServer.Id) return null;   // a lista lateral é de outro servidor
        foreach (var (channelId, users) in _sidebar.Channels.VoiceUsers)
            if (users.Any(u => u.UserId == userId)) return channelId;
        return null;
    }

    void PutVoiceUser(int channelId, VoiceUser u)
    {
        RemoveVoiceUser(u.UserId);
        if (!_sidebar.Channels.VoiceUsers.TryGetValue(channelId, out var list)) _sidebar.Channels.VoiceUsers[channelId] = list = new List<VoiceUser>();
        // v7.37: em ordem de entrada na sala (reconectar ou o servidor reiniciar não embaralha); sem horário = no fim
        int at = list.FindIndex(x => x.JoinedAt > u.JoinedAt || (x.JoinedAt == u.JoinedAt && x.UserId > u.UserId));
        if (at < 0) list.Add(u); else list.Insert(at, u);
    }

    void RemoveVoiceUser(int userId)
    {
        foreach (var key in _sidebar.Channels.VoiceUsers.Keys.ToList())
        {
            var list = _sidebar.Channels.VoiceUsers[key];
            list.RemoveAll(x => x.UserId == userId);
            if (list.Count == 0) _sidebar.Channels.VoiceUsers.Remove(key);
        }
    }

    OtherAppsDucker? _ducker;   // v7.37

    void ApplySpeaking(IReadOnlyCollection<string> trtcIds)
    {
        var ids = trtcIds.Select(MainForm.ParseUserId).Where(x => x != null).Select(x => x!.Value).ToHashSet();
        // v7.37: "abaixar os outros sons quando alguém falar" (você mesmo não conta)
        // v7.93: antes da lista da sala — se a lista ainda não tinha chegado (entrada, reconexão), o abaixar não acontecia
        if (AppSettings.Current.DuckOthers || _ducker != null) (_ducker ??= new OtherAppsDucker()).Speaking(ids.Any(id => id != ClientSession.UserId));
        if (_voiceChannel == null || !_sidebar.Channels.VoiceUsers.TryGetValue(_voiceChannel.Id, out var users)) return;
        foreach (var u in users) u.Speaking = ids.Contains(u.UserId);
        _sidebar.Channels.RefreshVoice();
    }

    (string Name, int Seed, string? Avatar) ResolveTrtcUser(string trtcId)
    {
        var uid = MainForm.ParseUserId(trtcId);
        var m = uid == null ? null : _members.Members.FirstOrDefault(x => x.UserId == uid.Value);
        if (m == null) return MainForm.ParseTrtcId(trtcId);
        return (m.Name, m.UserId, string.IsNullOrWhiteSpace(m.AvatarUrl) ? null : m.AvatarUrl);
    }

    // ── Menus ───────────────────────────────────────────────────
    ContextMenuStrip ServerMenu(ServerItem s)
    {
        var m = ModernTheme.Menu(); m.MinimumSize = new Size(220, 0);
        var invite = ModernTheme.Item(m, "Convidar pessoas", (_, __) => ShowInvite(s, _server?.Id == s.Id ? _textChannel : null));
        invite.ForeColor = ModernTheme.AccentLight;
        var perms = _server?.Id == s.Id ? MyPerms : BasePerms(s.Role);
        if ((perms & (Perm.ManageServer | Perm.ManageRoles | Perm.KickMembers | Perm.BanMembers)) != 0)
            ModernTheme.Item(m, "Configurações do servidor", (_, __) => OpenServerSettings(s));
        if ((perms & Perm.ManageChannels) != 0)
        {
            ModernTheme.Item(m, "Criar canal", async (_, __) => { if (_server?.Id != s.Id) await SelectServer(s); await CreateChannel("Text", _sidebar.Channels.Categories.FirstOrDefault(c => GuessType(c) == "Text")?.Id); });
            ModernTheme.Item(m, "Criar categoria", async (_, __) => { if (_server?.Id != s.Id) await SelectServer(s); await CreateCategory(); });
        }
        if (ServerLimits.SteamEnabled) ModernTheme.Item(m, "🎮 Jogos e ranking (Steam)", (_, __) => ArsenalForm.OpenGames(this, s.Id, s.Name));   // v7.16
        if ((perms & (Perm.ManageServer | Perm.ManageMessages)) != 0) ModernTheme.Item(m, "🛍️ Loja do servidor", (_, __) => ArsenalForm.OpenShop(this, s.Id, s.Name));   // v7.31
        AddAlertMenu(m, _serverList.FirstOrDefault(x => x.Id == s.Id) ?? s);   // v6.22
        if (m.Items.Count > 0) m.Items.Add(new ToolStripSeparator());
        ModernTheme.Item(m, "Entrar com convite", async (_, __) => await JoinInvite());
        ModernTheme.Item(m, "Copiar nome do servidor", (_, __) => { try { Clipboard.SetText(s.Name); } catch { } });
        if (!s.Role.Equals("Owner", StringComparison.OrdinalIgnoreCase))
        {
            m.Items.Add(new ToolStripSeparator());
            ModernTheme.Item(m, "Sair do servidor", async (_, __) => await LeaveServer(s), danger: true);
        }
        return m;
    }

    ContextMenuStrip ChannelMenu(ChannelItem c)
    {
        var m = ModernTheme.Menu(); m.MinimumSize = new Size(200, 0);
        ModernTheme.Item(m, c.Type.Equals("Voice", StringComparison.OrdinalIgnoreCase) ? "Entrar no canal" : "Abrir canal", async (_, __) => await OpenChannel(c));
        if (_server != null)
        {
            var inv = ModernTheme.Item(m, c.Type.Equals("Voice", StringComparison.OrdinalIgnoreCase) ? "Convidar para a sala" : "Convidar para o canal", (_, __) => ShowInvite(_server, c));
            inv.ForeColor = ModernTheme.AccentLight;
        }
        if (IsTv(c)) ModernTheme.Item(m, "Ver o chat do canal", async (_, __) => { await OpenText(c); ShowTextSurface(); });   // v6.24
        ModernTheme.Item(m, "Copiar nome do canal", (_, __) => { try { Clipboard.SetText(c.Name); } catch { } });
        if (_server != null && Can(Perm.ManageChannels))
        {
            ModernTheme.Item(m, "Editar canal", async (_, __) => await RenameChannel(c));
            if (!c.Type.Equals("Voice", StringComparison.OrdinalIgnoreCase))
                ModernTheme.Item(m, "Integrações (webhooks e bots)", (_, __) => ShowWebhooks(c));   // v5.7
            m.Items.Add(new ToolStripSeparator());
            ModernTheme.Item(m, "Excluir canal", async (_, __) => await DeleteChannel(c), danger: true);
        }
        return m;
    }

    /// <summary>v7.06: o Arsenal (loja de itens, inventário, certificado) abre numa janela do próprio app.</summary>
    void OpenArsenal(string tab = "loja") => ArsenalForm.Open(this, tab);
    void OpenSteam() => ArsenalForm.OpenSteam(this);   // v7.15

    ContextMenuStrip StatusMenu()
    {
        var m = ModernTheme.Menu(); m.ShowImageMargin = true; m.MinimumSize = new Size(220, 0);
        foreach (var st in new[] { "Online", "Away", "Busy", "Offline" })
        {
            var it = ModernTheme.Item(m, ModernTheme.StatusLabel(st), async (_, __) => await SetStatus(st));
            it.Image = StatusBitmap(st);
        }
        m.Items.Add(new ToolStripSeparator());
        ModernTheme.Item(m, "Editar perfil", async (_, __) => await OpenProfileSettings());
        ModernTheme.Item(m, "Configurações de usuário", (_, __) => OpenSettings());
        ModernTheme.Item(m, "🔱 Arsenal Abissal (loja de itens e pérolas)", (_, __) => OpenArsenal());   // v7.06: dentro do app
        ModernTheme.Item(m, "🎒 Meus itens (equipar)", (_, __) => OpenArsenal("inventario"));
        if (ServerLimits.SteamEnabled) ModernTheme.Item(m, "🎮 Steam (jogos no meu perfil)", (_, __) => OpenSteam());   // v7.15
        ModernTheme.Item(m, "🛍️ Minhas compras", (_, __) => ArsenalForm.OpenPurchases(this));   // v7.31
        ModernTheme.Item(m, "🕹️ Jogos", (_, __) => ArsenalForm.OpenPlay(this));   // v7.43
        if (_voice != null && _voiceChannel is { Id: > 0 } vc) ModernTheme.Item(m, "🕹️ Jogar com a sala (" + vc.Name + ")", (_, __) => ArsenalForm.OpenPlay(this, vc.Id));   // v7.43
        ModernTheme.Item(m, "Estúdio (gravar tela e câmera)", (_, __) => OpenStudio());   // v6.26
        if (_voice is IPhoneCamTarget) ModernTheme.Item(m, "Usar o celular como câmera na chamada", (_, __) => OpenPhoneCam());   // v6.31
        if (_reliefLevel > 0 && _voice is IVoiceRelief rv) ModernTheme.Item(m, "Voltar à qualidade anterior da transmissão", (_, __) => rv.RestoreQuality());   // v6.39
        if (_voice != null) ModernTheme.Item(m, "Transmitir tela + câmera no canto", (_, __) => OpenStudioQuick());   // v6.34
        ModernTheme.Item(m, "Copiar nome de usuário", (_, __) => { try { Clipboard.SetText(ClientSession.Username); } catch { } });
        m.Items.Add(new ToolStripSeparator());
        ModernTheme.Item(m, "Sair", (_, __) => SignOut(null), danger: true);
        return m;
    }

    static Bitmap StatusBitmap(string status)
    {
        var bmp = new Bitmap(14, 14);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        Avatar.DrawStatus(g, new Rectangle(1, 1, 12, 12), status, ModernTheme.MenuBg);
        return bmp;
    }

    ContextMenuStrip MemberMenu(MemberItem target)
    {
        var m = ModernTheme.Menu(); m.MinimumSize = new Size(200, 0);
        // v3.8: perfil e mensagem direta para qualquer membro (não precisa ser amigo)
        ModernTheme.Item(m, "Perfil", (_, __) => ShowProfile(target.UserId, Cursor.Position));
        if (target.UserId != ClientSession.UserId)
            ModernTheme.Item(m, "Enviar mensagem", async (_, __) => await OpenDmWith(target.UserId, target.Name));
        m.Items.Add(new ToolStripSeparator());
        ModernTheme.Item(m, "Copiar nome de usuário", (_, __) => { try { Clipboard.SetText(target.Username); } catch { } });
        ModernTheme.Item(m, "Mencionar", (_, __) => InsertInComposer($"@{target.Username} ", newLineBefore: false));
        var me = Me;
        if (_server == null || me == null) return m;
        var roles = RolesSubmenu(target);           // v3.4: cargos personalizados
        if (roles != null) { m.Items.Add(new ToolStripSeparator()); m.Items.Add(roles); }
        if (target.UserId != ClientSession.UserId && Outranks(target))
        {
            m.Items.Add(new ToolStripSeparator());
            if (ModernTheme.AtLeast(me.Role, "Admin")) ModernTheme.Item(m, "Alterar cargo base", async (_, __) => await ChangeRole(target));
            if (Can(Perm.KickMembers))   // v6.3: silenciar por um tempo (timeout)
            {
                var tm = new ToolStripMenuItem($"⏱ Silenciar {target.Name}") { Padding = new Padding(2, 5, 2, 5) };
                foreach (var (min, label) in new[] { (10, "10 minutos"), (60, "1 hora"), (24 * 60, "24 horas"), (3 * 24 * 60, "3 dias"), (7 * 24 * 60, "7 dias") })
                    tm.DropDownItems.Add(ModernTheme.MakeItem(label, async (_, __) => await TimeoutMember(target, min, label)));
                m.Items.Add(tm);
            }
            if (Can(Perm.KickMembers)) ModernTheme.Item(m, $"Expulsar {target.Name}", async (_, __) => await Kick(target), danger: true);
            if (Can(Perm.BanMembers)) ModernTheme.Item(m, $"Banir {target.Name}", async (_, __) => await Ban(target), danger: true);
        }
        return m;
    }

    // ── Ações ───────────────────────────────────────────────────
    async Task CreateServer()
    {
        var n = ModernPromptDialog.Show(this, "Crie seu servidor", "Nome do servidor", "Nome do servidor", $"Servidor de {_myName}",
            "Dê uma personalidade ao seu servidor com um nome. Você pode mudar depois.");
        if (n == null) return;
        try { var s = await _api.CreateServer(n); await LoadServers(s.Id); }
        catch (Exception ex) { ModernDialog.ShowError(this, "Criar servidor", ex.Message); }
    }

    async Task JoinInvite()
    {
        var text = ModernPromptDialog.Show(this, "Entrar em um servidor", "trtc://convite/a1b2c3d4e5f6", "Link ou código do convite", null, "Insira o convite que alguém enviou para você.");
        if (text == null) return;
        var code = InviteBus.ParseCode(text);
        if (code == null) { ModernDialog.ShowError(this, "Convite", "Esse link de convite não parece válido."); return; }
        await JoinByCode(code);
    }

    /// <summary>Entra pelo convite e abre direto o canal de texto ou a sala de voz do convite.</summary>
    async Task JoinByCode(string code)
    {
        try
        {
            var r = await _api.JoinInvite(code);
            _view.RefreshInvite(code);
            await LoadServers(r.ServerId);
            if (r.ChannelId is int cid)
            {
                var c = _sidebar.Channels.Items.FirstOrDefault(x => x.Id == cid);
                if (c != null) await OpenChannel(c);
            }
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Convite", ex.Message); }
    }

    void ShowInvite(ServerItem s, ChannelItem? c)
    {
        using var d = new InviteDialog(s, c);
        d.ShowModal(this);
    }

    async Task CreateChannel(string type, int? categoryId = null)
    {
        if (_server is not ServerItem s) return;
        using var d = new ChannelCreateDialog(type);
        if (d.ShowModal(this) != DialogResult.OK || d.ChannelName.Length == 0) return;
        try
        {
            var c = await _api.CreateChannel(s.Id, d.ChannelName, d.ChannelType, d.IsPrivate, categoryId);
            await LoadChannels(s.Id, false);
            if (c != null && d.ChannelType != "Voice") await OpenChannel(c);
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Criar canal", ex.Message); }
    }

    async Task DeleteChannel(ChannelItem c)
    {
        if (_server is not ServerItem s) return;
        if (!ModernDialog.Confirm(this, "Excluir canal", $"Tem certeza de que deseja excluir {(c.Type == "Voice" || IsTv(c) ? "" : "#")}{c.Name}? Isso não pode ser desfeito.", "Excluir canal", danger: true)) return;
        try
        {
            if (_voiceChannel?.Id == c.Id) LeaveVoice();
            await _api.DeleteChannel(s.Id, c.Id);
            bool wasOpen = _channelId == c.Id;
            await LoadChannels(s.Id, wasOpen);
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Excluir canal", ex.Message); }
    }

    async Task ChangeRole(MemberItem target)
    {
        if (_server == null) return;
        var options = new List<(string, string, string, string)>
        {
            ("Admin", ModernTheme.Glyph.Settings, "Admin", "Gerencia canais, cargos abaixo de Dono e moderação"),
            ("Moderator", ModernTheme.Glyph.People, "Moderador", "Gerencia membros, convites e moderação"),
            ("Member", ModernTheme.Glyph.Message, "Membro", "Chat, arquivos e voz nos canais permitidos")
        };
        var role = ModernChoiceDialog.Show(this, "Alterar cargo", $"Cargo de {target.Name}", options, target.Role);
        if (role == null || role == target.Role) return;
        try { await _api.ChangeRole(_server.Id, target.UserId, role); await LoadMembers(_server.Id); }
        catch (Exception ex) { ModernDialog.ShowError(this, "Alterar cargo", ex.Message); }
    }

    async Task Kick(MemberItem target)
    {
        if (_server == null || !ModernDialog.Confirm(this, $"Expulsar {target.Name}", $"Tem certeza de que deseja expulsar @{target.Username} do servidor? A pessoa poderá voltar com um novo convite.", "Expulsar", danger: true)) return;
        try { await _api.Kick(_server.Id, target.UserId); await LoadMembers(_server.Id); }
        catch (Exception ex) { ModernDialog.ShowError(this, "Expulsar", ex.Message); }
    }

    async Task Ban(MemberItem target)
    {
        if (_server == null || !ModernDialog.Confirm(this, $"Banir {target.Name}", $"Tem certeza de que deseja banir @{target.Username}? A pessoa será removida e não poderá voltar com convites.", "Banir", danger: true)) return;
        try { await _api.Ban(_server.Id, target.UserId); await LoadMembers(_server.Id); }
        catch (Exception ex) { ModernDialog.ShowError(this, "Banir", ex.Message); }
    }

    async Task SetStatus(string status)
    {
        _myStatus = status;
        _sidebar.User.SetUser(_myName, _myStatus, _myAvatar);
        try { if (_hub != null) await _hub.InvokeAsync("SetPresence", status); }
        catch (Exception ex) { ModernDialog.ShowError(this, "Status", ex.Message); }
        _members.SetStatus(ClientSession.UserId, status);
        await PushMyActivity();   // v5.1: "Invisível" esconde o jogo
    }

    async Task OpenProfileSettings()
    {
        try
        {
            var p = await _api.MyProfile();
            using var f = new ProfileForm(p);
            if (f.ShowModal(this) != DialogResult.OK) return;
            await _api.UpdateProfile(f.DisplayNameValue, f.BioValue, f.AvatarValue, f.StatusValue);
            if (_hub != null) await _hub.InvokeAsync("SetPresence", f.StatusValue);
            _myName = string.IsNullOrWhiteSpace(f.DisplayNameValue) ? ClientSession.Username : f.DisplayNameValue;
            _myStatus = f.StatusValue; _myAvatar = f.AvatarValue;
            // v3.4: avatar enviado como imagem
            if (f.PendingAvatar != null) _myAvatar = await _api.UploadAvatar(f.PendingAvatar);
            else if (f.RemoveAvatar) { await _api.RemoveAvatar(); _myAvatar = ""; }
            _sidebar.User.SetUser(_myName, _myStatus, _myAvatar);
            if (_server != null) await LoadMembers(_server.Id);
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Perfil", ex.Message); }
    }

    // ── Mensagens ───────────────────────────────────────────────
    async Task Send(string t)
    {
        if (t.Length == 0) return;
        if (InDm) { await SendDm(t); return; }
        if (_channelId == 0) return;
        _composer.Clear();
        _lastTypingSent = DateTime.MinValue;
        var reply = TakeReply();
        try { await _api.Send(_channelId, t, DetectType(t), reply); }
        catch (Exception ex) { _composer.Input.Text = t; ModernDialog.ShowError(this, "Mensagem não enviada", ex.Message); }
    }

    static string DetectType(string t)
    {
        if (Regex.IsMatch(t, @"^```[\s\S]*```$")) return "Code";
        if (Regex.IsMatch(t, @"(?:youtube\.com/(?:watch\?v=|shorts/|embed/)|youtu\.be/)([A-Za-z0-9_-]{11})", RegexOptions.IgnoreCase)) return "YouTube";
        if (Uri.TryCreate(t, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https")) return "Link";
        return "Text";
    }

    async Task OpenCode(AttachmentItem att)
    {
        try
        {
            var text = await _api.GetCodeText(att.Id);
            using var f = new CodeViewerForm(att.OriginalName, CodeFiles.Language(att.OriginalName), text, async () => await Download(att));
            f.ShowDialog(this);
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Código", ex.Message); }
    }

    // ── Download com barra visível (o envio fica em ChatHomeForm.Uploads.cs) ──
    static readonly HashSet<string> RiskyExtensions = new(StringComparer.OrdinalIgnoreCase)
    { ".exe", ".msi", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".jar", ".scr", ".com", ".dll", ".reg", ".lnk", ".hta", ".iso", ".appx", ".msix" };

    async Task Download(AttachmentItem a)
    {
        // v3.5: aviso antes de salvar programas/scripts, como o Discord faz
        if (RiskyExtensions.Contains(Path.GetExtension(a.OriginalName)) &&
            !ModernDialog.Confirm(this, "Arquivo pode ser perigoso", $"\"{a.OriginalName}\" é um programa ou script. Só abra se você confia em quem enviou.", "Baixar mesmo assim", danger: true)) return;
        using var d = new SaveFileDialog { FileName = a.OriginalName, Title = "Salvar arquivo" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            _transfer.SetProgress($"Baixando {a.OriginalName}", 0);
            var p = new Progress<int>(v => _transfer.SetProgress($"Baixando {a.OriginalName}", v));
            await _api.DownloadFile(a.Id, d.FileName, p);
            _transfer.SetProgress($"{a.OriginalName} salvo", 100);
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Download", ex.Message); }
        finally { await Task.Delay(700); _transfer.Visible = false; }
    }
}
