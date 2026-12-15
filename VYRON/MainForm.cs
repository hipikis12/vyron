using trtc;

namespace Vyron;

/// <summary>
/// Sala de voz/vídeo TRTC. v3.0: palco no estilo Discord — um bloco por participante (avatar quando a câmera
/// está desligada), câmeras remotas aparecem sozinhas, telas compartilhadas viram cartões "AO VIVO" com
/// "Assistir transmissão", anel verde em quem está falando e controles redondos embaixo.
/// Também roda sozinha (modo de teste com SDKAppID/SecretKey) e como chamada de DM.
/// </summary>
public sealed partial class MainForm : Form, ICallSurface, IServerRoom, IPhoneCamTarget, IVoiceRelief
{
    private ITRTCCloud? _trtc;   // v3.8: instância única do app (TrtcEngine)
    private readonly VoiceSession? _voiceSession;
    private readonly VoiceStage _stage = new();
    private readonly Dictionary<string, VideoTile> _tiles = new();          // um por participante (câmera/avatar)
    private readonly Dictionary<string, VideoTile> _screenTiles = new();    // telas compartilhadas remotas
    private readonly Dictionary<string, TransmissionViewerForm> _viewers = new();
    private readonly HashSet<string> _remoteCamera = new(), _remoteScreen = new(), _mutedRemoteAudio = new(), _hiddenVideo = new();
    private readonly Dictionary<string, int> _remoteVolume = new();
    private readonly Dictionary<string, DateTime> _lastSpoke = new();
    private readonly System.Windows.Forms.Timer _speakTimer = new() { Interval = 150 };
    private VideoTile? _localTile, _localScreenTile;
    private bool _sysAudio;   // v4.2: som do PC indo junto com a tela
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    private string _localId = "";
    private bool _inRoom, _micOn = true, _cameraOn, _screenOn, _deafened, _shutdown;
    // v3.1: silenciado / ensurdecido por um moderador (não dá para desfazer pelo próprio botão)
    private bool _serverMuted, _serverDeafened;
    // v5.2: som das telas por uma sala paralela no servidor próprio (separado da voz; só quem assiste ouve; começa mudo)
    private ScreenAudioLink? _sal;
    private bool _salPublishing, _salPaused;
    private TRTCScreenCaptureSourceInfo? _salSource;
    // v6.7: o som da tela NUNCA vai misturado na voz quando o servidor tem a sala de som das telas — se ela cair, tenta de novo.
    // Só servidores sem o recurso (404: sem servidor de voz próprio) usam o jeito antigo (misturado).
    private bool _salUnsupported;
    private System.Windows.Forms.Timer? _salRetry;
    private readonly HashSet<string> _screenAudioOn = new();            // telas cujo som você ligou (o resto começa mudo)
    private readonly Dictionary<string, int> _screenAudioVol = new();
    private bool MicOff => !_micOn || _serverMuted || _serverDeafened;
    // v3.3: pressionar para falar — o microfone só transmite com a tecla segurada
    private bool _ptt, _pttOpen;
    private int _pttKey = (int)Keys.Oemtilde, _pttReleaseMs = 200;
    private DateTime _pttUp = DateTime.MinValue;
    private readonly System.Windows.Forms.Timer _pttTimer = new() { Interval = 20 };
    private bool TransmitOff => MicOff || (_ptt && !_pttOpen);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetAsyncKeyState")] static extern short GetAsyncKeyState(int vKey);
    private bool HearingOff => _deafened || _serverDeafened;

    // modo de teste (sem servidor)
    private readonly TextBox txtAppId = new() { Width = 115, PlaceholderText = "SDKAppID" };
    private readonly TextBox txtRoom = new() { Width = 90, PlaceholderText = "Room ID", Text = "1" };
    private readonly TextBox txtUser = new() { Width = 125, PlaceholderText = "User ID" };
    private readonly TextBox txtSecret = new() { Width = 235, PlaceholderText = "SecretKey (TESTE)", UseSystemPasswordChar = true };
    private readonly ComboBox cmbMode = new ModernCombo { Width = 110 };
    private readonly ComboBox cmbRole = new ModernCombo { Width = 95 };
    private readonly ModernButton btnJoin = new("Entrar", ButtonKind.Primary) { AutoSize = true, Margin = new Padding(6, 0, 0, 0) };
    private readonly TextBox log = new() { Dock = DockStyle.Bottom, Height = 95, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = ModernTheme.MenuBg, ForeColor = ModernTheme.Muted, BorderStyle = BorderStyle.None };

    // controles da chamada
    private readonly RoundButton btnCam = new(ModernTheme.Glyph.Video, "Ligar câmera");
    private readonly RoundButton btnScreen = new(ModernTheme.Glyph.Screen, "Compartilhar tela");
    private readonly RoundButton btnMic = new(ModernTheme.Glyph.Mic, "Silenciar");
    private readonly RoundButton btnInvite = new(ModernTheme.Glyph.AddFriend, "Convidar para a sala") { Visible = false };
    private readonly RoundButton btnLeave = new(ModernTheme.Glyph.HangUp, "Desconectar") { Danger = true };

    // integração com a janela principal
    public bool InitialMicMuted { get; set; }
    public bool InitialDeafened { get; set; }
    /// <summary>Resolve o userId do TRTC ("u12_ana") em nome, semente de cor e avatar.</summary>
    public Func<string, (string Name, int Seed, string? Avatar)>? ResolveUser { get; set; }
    public event Action? DisconnectRequested;
    public event Action<bool>? MicStateChanged;
    public event Action? InviteRequested;
    /// <summary>Câmera ligada / transmitindo tela mudou (para avisar os outros pelo servidor).</summary>
    public event Action<bool, bool>? MediaStateChanged;
    /// <summary>userIds TRTC que estão falando agora (inclui o seu).</summary>
    public event Action<IReadOnlyCollection<string>>? SpeakingChanged;
    /// <summary>v3.1: itens extras (moderação) no menu do bloco de um participante remoto.</summary>
    public Func<string, IEnumerable<ToolStripItem>>? ExtraTileMenu { get; set; }
    /// <summary>Alguém entrou na sala (usado para parar o toque da chamada de DM).</summary>
    public event Action<string>? RemoteJoined;
    /// <summary>
    /// v3.8: em qual sala de voz o servidor diz que a pessoa está (null = não sabe).
    /// Quem aparece nesta sala do TRTC mas, segundo o servidor, está em OUTRA sala é silenciado e escondido
    /// (protege contra clientes antigos/travados que não saíram da sala anterior).
    /// </summary>
    public Func<int, int?>? ServerVoiceChannelOf { get; set; }
    private readonly HashSet<string> _foreign = new();
    private readonly Dictionary<string, DateTime> _enteredAt = new();
    private readonly System.Windows.Forms.Timer _foreignTimer = new() { Interval = 2000 };

    public MainForm() : this(null) { }

    public MainForm(VoiceSession? voiceSession)
    {
        _voiceSession = voiceSession;
        Text = "VYRON • Salas de voz"; Width = 1280; Height = 800; MinimumSize = new Size(900, 600);
        BackColor = Color.Black; ForeColor = ModernTheme.TextNormal; Font = ModernTheme.F(10f);
        cmbMode.Items.AddRange(new object[] { "VideoCall", "LIVE" }); cmbMode.SelectedIndex = 0;
        cmbRole.Items.AddRange(new object[] { "Host", "Audience" }); cmbRole.SelectedIndex = 0; cmbRole.Enabled = false;
        cmbMode.SelectedIndexChanged += (_, _) => cmbRole.Enabled = !_inRoom && cmbMode.SelectedIndex == 1;

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 58, Padding = new Padding(12), BackColor = ModernTheme.UserBar, WrapContents = false };
        top.Controls.AddRange(new Control[] { txtAppId, txtRoom, txtUser, txtSecret, cmbMode, cmbRole, btnJoin });

        foreach (var b in new[] { btnCam, btnScreen, btnMic, btnInvite, btnLeave }) _stage.AddControl(b);
        Controls.Add(_stage); Controls.Add(log); Controls.Add(top);

        btnJoin.Click += (_, _) => JoinRoom();
        btnLeave.Click += (_, _) => { if (_voiceSession is not null && DisconnectRequested != null) DisconnectRequested(); else LeaveRoom(); };
        btnMic.Click += (_, _) => ToggleMic();
        btnCam.Click += (_, _) => ToggleCamera();
        btnScreen.Click += (_, _) => ToggleScreen();
        btnInvite.Click += (_, _) => InviteRequested?.Invoke();
        _speakTimer.Tick += (_, _) => RefreshSpeaking();
        _pttTimer.Tick += (_, _) => PushToTalkTick();
        _foreignTimer.Tick += (_, _) => RecheckForeign();
        AppSettings.Changed += OnSettingsChanged;
        FormClosing += (_, _) => Shutdown();
        GlobalMouse.Subscribe(OnStageDoubleClick);   // v5.8.1: duplo clique sobre o vídeo (a janela nativa do TRTC engole o DoubleClick)
        Disposed += (_, _) => { GlobalMouse.Unsubscribe(OnStageDoubleClick); ClosePip(false); };
        // v6.10: câmeras que ninguém vê (você no chat de texto ou o VYRON minimizado) não são recebidas nem desenhadas
        VisibleChanged += (_, _) => SyncCamsShown();
        HandleCreated += (_, _) => { if (TopLevelControl is Form tl && !ReferenceEquals(tl, this)) tl.Resize += (_, _) => SyncCamsShown(); };

        ModernTheme.Apply(this);
        DarkWindow.Apply(this);
        SetControls(false); InitializeTrtc();
        _stage.SetStatus("Desconectado");

        if (_voiceSession is not null)
        {
            Text = $"{_voiceSession.ChannelName} • VYRON";
            txtAppId.Text = _voiceSession.SdkAppId.ToString(); txtRoom.Text = _voiceSession.RoomId.ToString(); txtUser.Text = _voiceSession.UserId;
            top.Visible = false; log.Visible = false; btnJoin.Visible = false;
            btnInvite.Visible = _voiceSession.ChannelId > 0; // salas de canal (DMs usam ids negativos)
            Shown += (_, _) => JoinAuthenticatedRoom();
        }
    }

    // ── nomes ──────────────────────────────────────────────────
    (string Name, int Seed, string? Avatar) Who(string trtcId)
    {
        if (ResolveUser != null) { try { return ResolveUser(trtcId); } catch { } }
        return ParseTrtcId(trtcId);
    }

    /// <summary>"u12_ana" → ("ana", 12). Outros formatos ficam como estão.</summary>
    public static (string Name, int Seed, string? Avatar) ParseTrtcId(string trtcId)
    {
        var i = trtcId.IndexOf('_');
        if (trtcId.StartsWith('u') && i > 1 && int.TryParse(trtcId[1..i], out var id)) return (trtcId[(i + 1)..], id, null);
        return (trtcId, trtcId.GetHashCode(), null);
    }

    public static int? ParseUserId(string trtcId)
    {
        var i = trtcId.IndexOf('_');
        return trtcId.StartsWith('u') && i > 1 && int.TryParse(trtcId[1..i], out var id) ? id : null;
    }

    VideoTile NewTile(string trtcId, bool local, bool screen)
    {
        var w = Who(trtcId);
        var t = new VideoTile(trtcId, local ? w.Name + (screen ? "" : " (você)") : w.Name, w.Seed, local, screen) { AvatarUrl = w.Avatar };
        t.ContextRequested += (tile, p) => TileMenu(tile).Show(p);
        t.WatchRequested += (_, _) => Watch(trtcId);
        t.StopWatchRequested += (_, _) => StopWatching(trtcId);   // v5.4: sair da transmissão sem sair da sala
        t.StopShareRequested += (_, _) => { if (_screenOn) StopLocalScreenShare(); };   // v5.8.1: parar a sua transmissão sem sair da sala
        return t;
    }

    // ── entrar / sair ──────────────────────────────────────────
    private void InitializeTrtc()
    {
        _trtc = TrtcEngine.Cloud;
        if (_trtc == null) { ModernDialog.ShowError(this, "TRTC", "Falha ao iniciar o TRTC (SDK indisponível)."); return; }
        try { Log($"TRTC SDK: {_trtc.getSDKVersion()}"); } catch { }
    }

    private void PrepareLocal(string userId)
    {
        _localId = userId;
        _stage.Clear(); _tiles.Clear(); _screenTiles.Clear();
        _localTile = NewTile(userId, true, false);
        _tiles[userId] = _localTile;
        _stage.Add(_localTile);
    }

    private void StartVolumeEvaluation()
    {
        try { _trtc?.enableAudioVolumeEvaluation(true, new TRTCAudioVolumeEvaluateParams { interval = 200, enableVadDetection = true }); } catch { }
        _speakTimer.Start();
    }

    private bool _joining;

    private async void JoinAuthenticatedRoom()
    {
        if (_trtc == null || _voiceSession is null || _inRoom || _joining) return;
        _joining = true;
        var p = new TRTCParams { sdkAppId = _voiceSession.SdkAppId, roomId = _voiceSession.RoomId, userId = _voiceSession.UserId, userSig = _voiceSession.UserSig, role = TRTCRoleType.TRTCRoleAnchor,
            privateMapKey = _voiceSession.PrivateMapKey };   // v6.1: com o controle avançado ligado, o Tencent só deixa enviar o que está aqui
        // v3.8: uma sala por vez — desconecta a anterior e só entra quando ela terminar de sair
        TrtcEngine.Acquire(this);
        PrepareLocal(p.userId);
        _stage.SetStatus("Conectando...", ModernTheme.Yellow);
        await TrtcEngine.WaitIdleAsync();
        _joining = false;
        if (_shutdown || IsDisposed) return;
        _trtc.startLocalAudio(TRTCAudioQuality.TRTCAudioQualityDefault);
        ApplyAudioSettings();
        _micOn = !(InitialMicMuted || InitialDeafened); ApplyTransmit(); UpdateMicButton();
        _deafened = InitialDeafened; if (HearingOff) _trtc.muteAllRemoteAudio(true);
        _localTile!.Deafened = HearingOff;
        StartVolumeEvaluation();
        TrtcEngine.Enter(this, ref p, TRTCAppScene.TRTCAppSceneVideoCall);
        if (_voiceSession.ChannelId > 0) _foreignTimer.Start();
        Log($"Entrando no canal {_voiceSession.ChannelName} (Room {_voiceSession.RoomId}) como {p.userId}.");
    }

    private async void JoinRoom()
    {
        if (_trtc == null || _joining) return;
        if (!uint.TryParse(txtAppId.Text, out uint appId) || appId == 0 || !uint.TryParse(txtRoom.Text, out uint roomId) || roomId == 0 || string.IsNullOrWhiteSpace(txtUser.Text) || string.IsNullOrWhiteSpace(txtSecret.Text))
        { ModernDialog.ShowInfo(this, "Dados da sala", "Informe SDKAppID, Room ID, User ID e SecretKey de TESTE."); return; }
        bool live = cmbMode.SelectedIndex == 1; var role = cmbRole.SelectedIndex == 0 ? TRTCRoleType.TRTCRoleAnchor : TRTCRoleType.TRTCRoleAudience;
        string sig;
#if DEBUG
        try { sig = TestUserSigService.Generate(appId, txtSecret.Text, txtUser.Text.Trim()); } catch (Exception ex) { ModernDialog.ShowError(this, "UserSig", ex.Message); return; }
#else
        // v3.5: na versão Release não existe modo de teste com SecretKey (ela ficaria exposta no app)
        if (DateTime.Now.Year > 0) { ModernDialog.ShowInfo(this, "Modo de teste", "O modo de teste com SecretKey só existe na compilação Debug."); return; }
        sig = "";
#endif
        var p = new TRTCParams { sdkAppId = appId, roomId = roomId, userId = txtUser.Text.Trim(), userSig = sig, role = role };
        TrtcEngine.Acquire(this);
        btnJoin.Enabled = false; LockInputs(true);
        _joining = true; await TrtcEngine.WaitIdleAsync(); _joining = false;
        if (_shutdown || IsDisposed) return;
        PrepareLocal(p.userId);
        if (!live || role == TRTCRoleType.TRTCRoleAnchor) { _trtc.startLocalAudio(TRTCAudioQuality.TRTCAudioQualityDefault); ApplyAudioSettings(); ApplyTransmit(); }
        StartVolumeEvaluation();
        TrtcEngine.Enter(this, ref p, live ? TRTCAppScene.TRTCAppSceneLIVE : TRTCAppScene.TRTCAppSceneVideoCall);
        _stage.SetStatus("Conectando...", ModernTheme.Yellow); btnJoin.Enabled = false; LockInputs(true);
        Log($"Entrando na sala {roomId} como {p.userId}.");
    }

    private void LeaveRoom()
    {
        if (_trtc == null || !_inRoom) return;
        btnLeave.Enabled = false; _stage.SetStatus("Saindo..."); Log("Saindo da sala...");
        _trtc.exitRoom();
    }

    /// <summary>Sai da sala, libera o TRTC e fecha a sala embutida.</summary>
    public void Disconnect() { Shutdown(); if (!IsDisposed) Close(); }

    /// <summary>v3.8: outra sala/chamada foi aberta — esta é encerrada (como no Discord).</summary>
    public void ForceDisconnect(string reason)
    {
        Log(reason);
        Disconnect();   // quem abriu a sala recebe FormClosed e limpa a interface
    }

    // ── áudio ──────────────────────────────────────────────────
    private void ToggleMic()
    {
        if (_trtc == null || !_inRoom) return;
        if (_serverMuted || _serverDeafened) { _stage.SetStatus("Você foi silenciado no servidor por um moderador", ModernTheme.Red); return; }
        _micOn = !_micOn; ApplyTransmit(); UpdateMicButton();
        MicStateChanged?.Invoke(!_micOn);
    }

    private void UpdateMicButton()
    {
        btnMic.Strike = MicOff; btnMic.Glyph = MicOff ? ModernTheme.Glyph.MicOff : ModernTheme.Glyph.Mic;
        btnMic.SetTooltip(_serverMuted || _serverDeafened ? "Silenciado no servidor" : _micOn ? "Silenciar" : "Reativar microfone");
        if (_localTile != null) _localTile.Muted = MicOff;
    }

    /// <summary>Chamado pelo painel do usuário (mic) da janela principal.</summary>
    public void SetMicMuted(bool muted) { _micOn = !muted; if (_trtc != null && _inRoom) ApplyTransmit(); UpdateMicButton(); }

    /// <summary>Chamado pelo painel do usuário (fone): silencia todo o áudio recebido.</summary>
    public void SetDeafened(bool deafened)
    {
        _deafened = deafened;
        _sal?.SetDeafened(deafened || _serverDeafened);
        if (_trtc != null && _inRoom) { _trtc.muteAllRemoteAudio(HearingOff); ReapplyRemoteMutes(); }
        if (_localTile != null) _localTile.Deafened = HearingOff;
    }

    /// <summary>v3.8: depois de "ouvir todos" de novo, quem você silenciou (e quem é de outra sala) continua mudo.</summary>
    private void ReapplyRemoteMutes()
    {
        if (_trtc == null || HearingOff) return;
        foreach (var id in _mutedRemoteAudio.Concat(_foreign).Distinct()) { try { _trtc.muteRemoteAudio(id, true); } catch { } }
    }

    /// <summary>v3.1: um moderador silenciou/ensurdeceu você no servidor (ou removeu).</summary>
    public void SetServerModeration(bool mute, bool deaf, string by)
    {
        bool changed = mute != _serverMuted || deaf != _serverDeafened;
        _serverMuted = mute; _serverDeafened = deaf;
        if (_trtc != null && _inRoom) { ApplyTransmit(); _trtc.muteAllRemoteAudio(HearingOff); ReapplyRemoteMutes(); }
        // v5.2: moderador silenciou = o som da tela também para; liberou = volta
        _sal?.SetDeafened(HearingOff);
        if (_salPublishing && _sal != null)
        {
            if ((mute || deaf) && !_salPaused) { _salPaused = true; _sal.StopPublishing(); }
            else if (!mute && !deaf && _salPaused) { _salPaused = false; StartSalPublishing(); }
        }
        UpdateMicButton();
        if (_localTile != null) _localTile.Deafened = HearingOff;
        if (!changed) return;
        var who = string.IsNullOrWhiteSpace(by) ? "um moderador" : by;
        if (deaf) _stage.SetStatus($"Você foi ensurdecido no servidor por {who}", ModernTheme.Red);
        else if (mute) _stage.SetStatus($"Você foi silenciado no servidor por {who}", ModernTheme.Red);
        else _stage.SetStatus("Voz conectada", ModernTheme.Green);
    }

    // ── v3.1: silenciar / volume de alguém só para você (a partir da barra de canais) ──
    string? TrtcIdOf(int userId) => _tiles.Keys.FirstOrDefault(k => ParseUserId(k) == userId);
    public bool HasUser(int userId) => TrtcIdOf(userId) != null;
    public bool IsMutedForMe(int userId) => TrtcIdOf(userId) is string id && _mutedRemoteAudio.Contains(id);
    public void SetMutedForMe(int userId, bool mute) { if (TrtcIdOf(userId) is string id) SetRemoteAudioMuted(id, mute); }
    public int VolumeFor(int userId) => TrtcIdOf(userId) is string id && _remoteVolume.TryGetValue(id, out var v) ? v : 100;
    public void SetVolumeFor(int userId, int volume) { if (TrtcIdOf(userId) is string id) SetRemoteVolume(id, volume); }
    /// <summary>Mostra no bloco que a pessoa está ensurdecida (vem do servidor).</summary>
    public void SetUserDeafened(int userId, bool deafened) { if (TrtcIdOf(userId) is string id && _tiles.TryGetValue(id, out var t) && !t.IsLocal) t.Deafened = deafened; }

    private void SetRemoteAudioMuted(string userId, bool mute, bool remember = true)
    {
        if (_trtc == null || !_inRoom) return;
        _trtc.muteRemoteAudio(userId, mute || _foreign.Contains(userId));
        if (mute) _mutedRemoteAudio.Add(userId); else _mutedRemoteAudio.Remove(userId);
        if (remember && ParseUserId(userId) is int uid) UserAudioPrefs.SetMuted(uid, mute);   // v5.5: fica salvo (a voz da pessoa; o som de uma tela não)
        SyncScreenAudio(userId);
        Log(mute ? $"Áudio de {userId} silenciado para você." : $"Áudio de {userId} restaurado para você.");
    }

    private void SetRemoteVolume(string userId, int volume, bool remember = true)
    {
        if (_trtc == null || !_inRoom) return;
        volume = Math.Clamp(volume, 0, MaxVolume);
        _trtc.setRemoteAudioVolume(userId, VolumeCurve.Sdk(volume)); _remoteVolume[userId] = volume;   // v7.37: curva do ouvido
        if (remember && ParseUserId(userId) is int uid) UserAudioPrefs.SetVolume(uid, volume);   // v5.5: fica salvo
        SyncScreenAudio(userId);
    }

    /// <summary>v5.0.1: o TRTC aceita até 150% (acima de 100 amplifica).</summary>
    public int MaxVolume => 150;

    /// <summary>v5.0.1: os controles sobre a tela transmitida mostram o estado atual.</summary>
    void SyncScreenAudio(string userId)
    {
        if (!_screenTiles.TryGetValue(userId, out var st)) return;
        if (_sal != null) st.SetAudioState(!_screenAudioOn.Contains(userId), _screenAudioVol.TryGetValue(userId, out var sv) ? sv : 100, MaxVolume);
        else st.SetAudioState(_mutedRemoteAudio.Contains(userId), _remoteVolume.TryGetValue(userId, out var v) ? v : 100, MaxVolume);
    }

    // ── v5.2: som das telas separado da voz ────────────────────
    async void StartScreenAudioLink()
    {
        if (_voiceSession is null) return;
        var link = new ScreenAudioLink(this, _voiceSession.ChannelId);
        _sal = link;
        bool ok = false;
        try { ok = await link.StartAsync(); } catch { }
        if (!ReferenceEquals(_sal, link)) { link.Dispose(); return; }
        if (!ok)
        {
            _sal = null; bool unsupported = link.Unsupported; link.Dispose();
            if (!unsupported)
            {
                // v6.7: indisponível agora — a transmissão segue sem o som do PC (separado da voz) e tenta de novo
                Log("Som das telas: servidor de som indisponível agora — tentando de novo em 20 s (o som da tela não vai misturado na voz).");
                ScheduleSalRetry();
                foreach (var id in _screenTiles.Keys) SyncScreenAudio(id);
                return;
            }
            _salUnsupported = true;
            Log("Som das telas: este servidor não tem a sala de som separada (o som vai junto com a voz).");
            var src = _salSource; bool was = _salPublishing;
            _salPublishing = false; _salPaused = false; _salSource = null;
            if (was && _screenOn && src is TRTCScreenCaptureSourceInfo s0) StartSystemAudio(s0);   // já transmitia: usa o jeito antigo
            foreach (var id in _screenTiles.Keys) SyncScreenAudio(id);
            return;
        }
        link.Failed += msg => UI(() =>
        {
            Log("Som das telas: " + msg);
            if (!ReferenceEquals(_sal, link) || link.Connected) return;
            // v6.7: caiu a sala paralela — continua separado: tenta conectar de novo (antes: misturava na voz)
            _sal = null; link.Dispose();
            ScheduleSalRetry();
            foreach (var id in _screenTiles.Keys) SyncScreenAudio(id);
        });
        // v6.7: estava transmitindo enquanto a sala de som estava fora: volta a mandar o som separado
        if (_salPublishing && !_salPaused && _salSource != null) StartSalPublishing();
        link.SetDeafened(HearingOff);
        foreach (var (id, tile) in _screenTiles) { if (tile.Watching) link.SetWatching(id, true); ApplyScreenAudio(id); SyncScreenAudio(id); }
        foreach (var (id, v) in _viewers) if (!v.IsDisposed && v.Text.StartsWith("Compartilhamento")) link.SetWatching(id, true);
    }

    /// <summary>v6.7: tenta abrir a sala do som das telas de novo daqui a 20 s (enquanto estiver na sala).</summary>
    void ScheduleSalRetry()
    {
        if (_shutdown || _salUnsupported || _salRetry != null) return;
        _salRetry = new System.Windows.Forms.Timer { Interval = 20000 };
        _salRetry.Tick += (_, _) =>
        {
            _salRetry?.Stop(); _salRetry?.Dispose(); _salRetry = null;
            if (_shutdown || IsDisposed || _sal != null || _voiceSession is not { ChannelId: > 0 }) return;
            StartScreenAudioLink();
        };
        _salRetry.Start();
    }

    void ApplyScreenAudio(string userId) => _sal?.SetAudio(userId, !_screenAudioOn.Contains(userId), _screenAudioVol.TryGetValue(userId, out var v) ? v : 100);

    /// <summary>Silenciar/ativar o som de uma tela transmitida (servidor próprio) — sem ele, o da pessoa toda.</summary>
    void ScreenAudioMute(string userId, bool mute)
    {
        if (_sal == null) { SetRemoteAudioMuted(userId, mute, remember: false); SyncScreenAudio(userId); return; }
        if (mute) _screenAudioOn.Remove(userId); else _screenAudioOn.Add(userId);
        ApplyScreenAudio(userId); SyncScreenAudio(userId);
    }

    void ScreenAudioVolume(string userId, int volume)
    {
        if (_sal == null) { SetRemoteVolume(userId, volume, remember: false); return; }
        _screenAudioVol[userId] = Math.Clamp(volume, 0, MaxVolume);
        if (volume > 0) _screenAudioOn.Add(userId);   // mexeu no volume = quer ouvir
        ApplyScreenAudio(userId); SyncScreenAudio(userId);
    }

    void StopScreenAudioLink()
    {
        _salRetry?.Stop(); _salRetry?.Dispose(); _salRetry = null;   // v6.7
        var link = _sal; _sal = null;
        _salPublishing = _salPaused = false; _salSource = null;
        _screenAudioOn.Clear(); _screenAudioVol.Clear();
        link?.Dispose();
    }

    // ── v3.3: dispositivos, volumes, processamento de voz e push-to-talk ──
    /// <summary>Aplica as Configurações de usuário › Voz e vídeo (na entrada da sala e quando são salvas).</summary>
    public void ApplyAudioSettings()
    {
        var s = AppSettings.Current;
        if (_trtc != null)
        {
            try
            {
                var dm = _trtc.getDeviceManager();
                if (s.MicDevice.Length > 0) dm.setCurrentDevice(TXMediaDeviceType.TXMediaDeviceTypeMic, s.MicDevice);
                if (s.SpeakerDevice.Length > 0) dm.setCurrentDevice(TXMediaDeviceType.TXMediaDeviceTypeSpeaker, s.SpeakerDevice);
            }
            catch (Exception ex) { Log("Dispositivo de áudio: " + ex.Message); }
            try { _trtc.setAudioCaptureVolume(s.InputVolume); _trtc.setAudioPlayoutVolume(VolumeCurve.Sdk(s.OutputVolume)); } catch { }   // v7.37: curva do ouvido
            // APIs experimentais do TRTC para PC (ignoradas por versões do SDK que não as conhecem)
            Experimental("enableAudioANS", s.NoiseSuppression);
            Experimental("enableAudioAEC", s.EchoCancellation);
            Experimental("enableAudioAGC", s.AutoGain);
        }
        _ptt = s.PushToTalk; _pttKey = s.PushToTalkKey; _pttReleaseMs = s.PushToTalkReleaseMs;
        _pttOpen = false; _pttUp = DateTime.MinValue;
        if (_ptt) _pttTimer.Start(); else _pttTimer.Stop();
        if (_trtc != null && _inRoom) ApplyTransmit();
        if (_ptt && _voiceSession is not null && _inRoom) _stage.SetStatus($"Pressionar para falar: segure {AppSettings.KeyName(_pttKey)}", ModernTheme.Green);
    }

    void OnSettingsChanged() => UI(ApplyAudioSettings);

    void Experimental(string api, bool enable)
    {
        try { _trtc?.callExperimentalAPI("{\"api\":\"" + api + "\",\"params\":{\"enable\":" + (enable ? 1 : 0) + ",\"level\":100}}"); } catch { }
    }

    void PushToTalkTick()
    {
        if (!_ptt || _trtc == null || !_inRoom) return;
        bool down = (GetAsyncKeyState(_pttKey) & 0x8000) != 0;
        if (down)
        {
            _pttUp = DateTime.MinValue;
            if (!_pttOpen) { _pttOpen = true; ApplyTransmit(); }
        }
        else if (_pttOpen)
        {
            if (_pttUp == DateTime.MinValue) _pttUp = DateTime.UtcNow;
            else if ((DateTime.UtcNow - _pttUp).TotalMilliseconds >= _pttReleaseMs) { _pttOpen = false; _pttUp = DateTime.MinValue; ApplyTransmit(); }
        }
    }

    // ── indicador de fala ──────────────────────────────────────
    public void VoiceVolumes(TRTCVolumeInfo[] volumes, uint count) => UI(() =>
    {
        var now = DateTime.UtcNow;
        for (int i = 0; i < Math.Min(count, (uint)volumes.Length); i++)
        {
            var v = volumes[i];
            var id = string.IsNullOrEmpty(v.userId) ? _localId : v.userId;
            if (id == _localId && TransmitOff) continue;
            if (_foreign.Contains(id)) continue;
            if (v.volume >= 25 || (v.vad == 1 && v.volume >= 8)) _lastSpoke[id] = now;
        }
    });

    HashSet<string> _speaking = new();
    private void RefreshSpeaking()
    {
        var now = DateTime.UtcNow;
        var speaking = _lastSpoke.Where(x => (now - x.Value).TotalMilliseconds < 450 && (x.Key == _localId || !_mutedRemoteAudio.Contains(x.Key))).Select(x => x.Key).ToHashSet();
        foreach (var (id, tile) in _tiles) tile.Speaking = speaking.Contains(id);
        if (!speaking.SetEquals(_speaking)) { _speaking = speaking; SpeakingChanged?.Invoke(speaking); }
    }

    // ── câmera e tela ──────────────────────────────────────────
    /// <summary>v5.4: você começou/parou de assistir a tela de alguém (id do TRTC). A janela principal avisa o servidor.</summary>
    public event Action<string, bool>? WatchingChanged;

    readonly Dictionary<int, IReadOnlyList<string>> _viewerNames = new();
    /// <summary>v5.4: quem está assistindo a tela de alguém (vem do servidor).</summary>
    public void SetScreenViewers(int sharerUserId, IReadOnlyList<string> names)
    {
        if (names.Count == 0) _viewerNames.Remove(sharerUserId); else _viewerNames[sharerUserId] = names;
        if (ParseUserId(_localId) == sharerUserId) { _localScreenTile?.SetViewers(names); return; }
        foreach (var (id, tile) in _screenTiles) if (ParseUserId(id) == sharerUserId) tile.SetViewers(names);
    }

    /// <summary>v5.2: sala Ausente — sem câmera nem tela.</summary>
    public bool BlockMedia { get; set; }

    // ── v6.0: planos — o servidor confere de novo (e manda parar o que não estiver liberado) ──
    /// <summary>O que o plano da pessoa libera nesta sala (null = servidor antigo: tudo).</summary>
    public PlanInfo? Plan { get; set; }
    /// <summary>A sala é de um servidor com Tencent próprio (o dono paga): o Tencent do VYRON não conta.</summary>
    public bool OwnTencent { get; set; }
    /// <summary>A pessoa quer ver os planos (clicou em "Ver planos" num aviso).</summary>
    public event Action? PremiumRequested;

    /// <summary>v6.1: a sala usa permissões protegidas no Tencent (entrou com PrivateMapKey).</summary>
    public bool ProtectedRoom => !string.IsNullOrEmpty(_voiceSession?.PrivateMapKey);

    /// <summary>v6.1: troca o passe do Tencent sem sair da sala (ex.: virou Premium no meio da chamada).</summary>
    public void UpdatePrivateMapKey(string key) => UI(() =>
    {
        if (_trtc == null || !_inRoom || string.IsNullOrEmpty(key)) return;
        try { _trtc.callExperimentalAPI(System.Text.Json.JsonSerializer.Serialize(new { api = "updatePrivateMapKey", @params = new { privateMapKey = key } })); Log("Permissões da sala atualizadas."); }
        catch (Exception ex) { Log("Falha ao atualizar as permissões: " + ex.Message); }
    });

    bool PlanBlocks(string kind)
    {
        var p = Plan;
        if (p == null) return false;
        string? why = kind == "camera" && !p.Camera ? "A câmera não está liberada no seu plano."
            : kind == "screen" && !p.Screen ? "Transmitir a tela não está liberado no seu plano."
            : !OwnTencent && !p.CanUseVyronTencent ? "Câmera e tela nesta sala usam o Tencent do VYRON, que é do Premium. No servidor do VYRON elas funcionam quando houver capacidade."
            : null;
        if (why == null) return false;
        if (p.PlansOn && ModernDialog.Confirm(this, "💎 Premium", why + "\n\nVer os planos?", "Ver planos")) PremiumRequested?.Invoke();
        else if (!p.PlansOn) ModernDialog.ShowInfo(this, "Câmera e tela", why);
        return true;
    }

    /// <summary>O servidor recusou câmera/tela (fora do plano): desliga.</summary>
    public void StopMediaDenied() => UI(() =>
    {
        if (_cameraOn) ToggleCamera();
        if (_screenOn) StopLocalScreenShare();
    });

    private void ToggleCamera()
    {
        if (_trtc == null || !_inRoom || _localTile == null) return;
        if (_phoneCam) { StopPhoneIfOn(); return; }   // v6.31: a câmera ligada é a do celular
        if (BlockMedia && !_cameraOn) { ModernDialog.ShowInfo(this, "Sala Ausente", "Na sala Ausente não dá para ligar a câmera."); return; }
        if (!_cameraOn && PlanBlocks("camera")) return;   // v6.0
        if (!_cameraOn && !CameraProbe.HasCamera()) { btnCam.Enabled = false; ModernDialog.ShowInfo(this, "Câmera", "Nenhuma câmera foi encontrada neste computador. Conecte uma câmera e tente de novo."); return; }
        if (!_cameraOn) { _trtc.startLocalPreview(true, _localTile.Surface.Handle); _cameraOn = true; _localTile.VideoOn = true; }
        else { _trtc.stopLocalPreview(); _cameraOn = false; _localTile.VideoOn = false; }
        btnCam.Active = _cameraOn; btnCam.SetTooltip(_cameraOn ? "Desligar câmera" : "Ligar câmera");
        MediaStateChanged?.Invoke(_cameraOn, _screenOn);
    }

    private void ToggleScreen()
    {
        if (_trtc == null || !_inRoom) return;
        if (_screenOn) { StopLocalScreenShare(); return; }
        if (BlockMedia) { ModernDialog.ShowInfo(this, "Sala Ausente", "Na sala Ausente não dá para compartilhar a tela."); return; }
        if (PlanBlocks("screen")) return;   // v6.0
        try
        {
            var thumb = new SIZE { width = 240, height = 135 }; var icon = new SIZE { width = 32, height = 32 };
            var sources = _trtc.getScreenCaptureSources(thumb, icon);
            if (sources == null || sources.Length == 0) { ModernDialog.ShowInfo(this, "Compartilhar", "Nenhuma tela ou janela disponível para captura."); return; }
            using var picker = new ScreenSharePickerForm(sources, Plan?.MaxQuality);   // v6.0: até a qualidade do plano
            if (picker.ShowDialog(TopLevelControl ?? this) != DialogResult.OK || !picker.SelectedSource.HasValue) return;
            if (IsDisposed || _trtc == null || !_inRoom) return;   // v5.0: a sala pode ter mudado de modo enquanto você escolhia
            BeginShare(picker.SelectedSource.Value, picker.Quality, picker.ShareAudio);
        }
        catch (Exception ex) { Log($"Erro ao compartilhar: {ex.Message}"); ModernDialog.ShowError(this, "Captura de tela", ex.Message); }
    }

    /// <summary>
    /// v6.24: transmite direto a janela do player de TV (sem o seletor), com o som do player — ele roda num processo
    /// próprio, então o som da sala não volta. Qualidade: a das configurações (até a do plano). Devolve o erro, ou null.
    /// </summary>
    public string? ShareWindow(IntPtr hwnd, bool audio = true, string? qualityId = null)
    {
        if (_trtc == null || !_inRoom) return "Entre numa sala de voz primeiro.";
        if (BlockMedia) return "Na sala Ausente não dá para transmitir.";
        if (PlanBlocks("screen")) return "";
        if (_screenOn) StopLocalScreenShare();
        try
        {
            var thumb = new SIZE { width = 16, height = 9 }; var icon = new SIZE { width = 16, height = 16 };
            var sources = _trtc.getScreenCaptureSources(thumb, icon) ?? Array.Empty<TRTCScreenCaptureSourceInfo>();
            TRTCScreenCaptureSourceInfo? found = null;
            foreach (var s in sources) if (s.type == TRTCScreenCaptureSourceType.TRTCScreenCaptureSourceTypeWindow && s.sourceId == hwnd) { found = s; break; }
            if (found == null) return "A janela não apareceu para transmitir. Deixe-a aberta (não minimizada) e tente de novo.";
            var max = Plan?.MaxQuality;
            int maxIdx = max == null ? -1 : Array.FindIndex(ScreenQuality.All, q => q.Id == max);
            var allowed = maxIdx < 0 ? ScreenQuality.All : ScreenQuality.All.Take(maxIdx + 1).ToArray();
            var want = ScreenQuality.Get(qualityId ?? AppSettings.Current.ScreenQuality);   // v6.33: a TV escolhe a qualidade no próprio player
            var quality = allowed.Contains(want) ? want : allowed[^1];
            LastShareQuality = quality.Id;
            BeginShare(found.Value, quality, audio && ScreenSharePickerForm.AudioSupported);
            return null;
        }
        catch (Exception ex) { Log($"Erro ao transmitir a TV: {ex.Message}"); return ex.Message; }
    }

    public bool IsSharingScreen => _screenOn;
    /// <summary>v6.33: qualidade usada na última transmissão (pode ser menor que a pedida, pelo plano).</summary>
    public string? LastShareQuality { get; private set; }
    public void StopScreenShare() { if (_screenOn) StopLocalScreenShare(); }

    void BeginShare(TRTCScreenCaptureSourceInfo source, ScreenQuality quality, bool shareAudio)
    {
        if (_trtc == null) return;
        {
            _trtc.selectScreenCaptureTarget(source, new System.Windows.Rect(0, 0, 0, 0), new TRTCScreenCaptureProperty { enableCaptureMouse = true, enableHighLight = false, enableHighPerformance = true });   // v5.7.1: sem a moldura amarela em volta da tela compartilhada
            // v5.6: qualidade escolhida no seletor (até 1080p a 30 fps)
            _screenQuality = quality;
            var enc = _screenQuality.TrtcParams();
            _trtc.setSubStreamEncoderParam(ref enc);
            ApplyScreenQos(_screenQuality);   // v6.20
            _localScreenTile = NewTile(_localId, true, true);
            if (ParseUserId(_localId) is int myUid && _viewerNames.TryGetValue(myUid, out var mine)) _localScreenTile.SetViewers(mine);
            _stage.Add(_localScreenTile);
            _localScreenTile.VideoOn = true; _localScreenTile.Live = true; _localScreenTile.Watching = true;
            _trtc.startScreenCapture(_localScreenTile.Surface.Handle, TRTCVideoStreamType.TRTCVideoStreamTypeSub, ref enc);
            _screenOn = true; btnScreen.Active = true; btnScreen.SetTooltip("Parar transmissão");
            if (shareAudio) StartSystemAudio(source);
            MediaStateChanged?.Invoke(_cameraOn, _screenOn);
            Log($"Compartilhando {(source.type == TRTCScreenCaptureSourceType.TRTCScreenCaptureSourceTypeScreen ? "tela" : "janela")} em {_screenQuality.Label}: {source.sourceName}");
        }
    }

    /// <summary>v3.8: o TRTC parou a captura sozinho (janela compartilhada fechada, tela desligada...).</summary>
    public void LocalScreenCaptureStopped(int reason) => UI(() =>
    {
        Log($"Compartilhamento de tela encerrado (motivo {reason}).");
        if (_screenOn) StopLocalScreenShare();
    });

    /// <summary>
    /// v4.2: som do PC na transmissão. Tela inteira: tudo menos o VYRON (a voz da sala não volta para a sala).
    /// Janela: só o som do programa daquela janela. O TRTC mistura esse som no áudio de quem transmite.
    /// </summary>
    private void StartSystemAudio(TRTCScreenCaptureSourceInfo source)
    {
        if (_trtc == null || !ScreenSharePickerForm.AudioSupported) return;
        // v5.2: com o servidor próprio, o som vai separado da voz (silenciar o microfone não corta a transmissão)
        // v6.7: também enquanto a sala de som está reconectando — o som entra quando ela voltar (nunca misturado na voz)
        if (_sal != null || (!_salUnsupported && _voiceSession is { ChannelId: > 0 }))
        {
            _salSource = source;
            _salPublishing = true; _salPaused = _serverMuted || _serverDeafened;
            if (_sal != null && !_salPaused) StartSalPublishing();
            else if (_sal == null) ScheduleSalRetry();
            Log("Som do PC na transmissão (separado da voz)" + (_sal == null ? " — esperando o servidor de som" : "") + ".");
            return;
        }
        string target = $"exclude_process_{System.Environment.ProcessId}";
        if (source.type == TRTCScreenCaptureSourceType.TRTCScreenCaptureSourceTypeWindow && source.sourceId != IntPtr.Zero)
        {
            if (ScreenAudioSources.ProcessOfWindow(source.sourceId) is int pid) target = $"process_{pid}";
        }
        else
        {
            // v5.9.2: tela inteira sem o servidor próprio — o Tencent só pega um programa por vez:
            // um programa naquele monitor = só ele; nenhum = sem som; vários = tudo menos o VYRON (como antes)
            var pids = ScreenAudioSources.ForMonitor(source);
            if (pids != null && pids.Count == 0) { Log("Som da tela: nenhum programa aberto nesse monitor."); return; }
            if (pids != null && pids.Count == 1) target = $"process_{pids.First()}";
        }
        try { _trtc.startSystemAudioLoopback(target); _sysAudio = true; ApplyTransmit(); Log($"Som do PC na transmissão ({target})."); }
        catch (Exception ex) { _sysAudio = false; Log("Som do PC: " + ex.Message); }
    }

    /// <summary>
    /// v5.9.2: começa a mandar o som da transmissão pelo servidor próprio.
    /// Janela = só o programa dela. Tela inteira = só os programas com janela aberta naquele monitor (antes: o PC todo).
    /// </summary>
    private void StartSalPublishing()
    {
        if (_sal == null || _salSource is not TRTCScreenCaptureSourceInfo src) return;
        bool window = src.type == TRTCScreenCaptureSourceType.TRTCScreenCaptureSourceTypeWindow;
        _sal.StartPublishing(c => { if (window) c.StartWindow(src.sourceId); else c.StartMonitor(() => ScreenAudioSources.ForMonitor(src)); });
        Log("Som da tela: " + _sal.PublishingDescription);
    }

    private void StopSystemAudio()
    {
        if (_salPublishing) { _salPublishing = false; _salPaused = false; _salSource = null; _sal?.StopPublishing(); }
        if (!_sysAudio) return;
        _sysAudio = false;
        try { _trtc?.stopSystemAudioLoopback(); } catch { }
        ApplyTransmit();
    }

    /// <summary>
    /// Liga/desliga o envio do microfone. v4.2: com o som do PC na transmissão, "mudo" zera só o microfone
    /// (o muteLocalAudio do TRTC cortaria também o som da transmissão, que vai misturado no mesmo áudio).
    /// </summary>
    private void ApplyTransmit()
    {
        if (_trtc == null) return;
        try
        {
            // silenciado/ensurdecido por um moderador: corta tudo, inclusive o som do PC
            if (_sysAudio && !_serverMuted && !_serverDeafened) { _trtc.muteLocalAudio(false); _trtc.setAudioCaptureVolume(TransmitOff ? 0 : AppSettings.Current.InputVolume); }
            else { _trtc.setAudioCaptureVolume(AppSettings.Current.InputVolume); _trtc.muteLocalAudio(TransmitOff); }
        }
        catch { }
    }

    ScreenQuality _screenQuality = ScreenQuality.Get(null);

    /// <summary>v6.20: 60 fps prefere fluidez; o resto (e sem transmissão) prefere nitidez.</summary>
    void ApplyScreenQos(ScreenQuality? q)
    {
        try { var qos = (q ?? ScreenQuality.Get("720p30")).TrtcQos(); _trtc?.setNetworkQosParam(ref qos); } catch (Exception ex) { Log("Preferência de rede: " + ex.Message); }
    }

    /// <summary>
    /// v6.20 — o que está chegando de cada tela que você assiste (e saindo da sua), a cada 2 s, com o motivo quando piora:
    /// perda na internet de quem transmite, na sua, ou imagem travando. Vem do Tencent (onStatistics, em outra thread).
    /// </summary>
    public void Statistics(TRTCStatistics st)
    {
        if (IsDisposed || !IsHandleCreated) return;
        var remote = st.remoteStatisticsArray ?? Array.Empty<TRTCRemoteStatistics>();
        var local = st.localStatisticsArray ?? Array.Empty<TRTCLocalStatistics>();
        uint downLoss = st.downLoss;
        try
        {
            BeginInvoke(() =>
            {
                if (IsDisposed) return;
                foreach (var r in remote)
                {
                    if (r.streamType != TRTCVideoStreamType.TRTCVideoStreamTypeSub || r.userId == null) continue;
                    if (!_screenTiles.TryGetValue(r.userId, out var tile) || !tile.Watching) continue;
                    var (text, tip) = RecvText(r, downLoss);
                    tile.SetQualityText(text, tip);
                }
                foreach (var l in local)
                {
                    if (l.streamType != TRTCVideoStreamType.TRTCVideoStreamTypeSub || _localScreenTile == null) continue;
                    _localScreenTile.SetQualityText(l.width == 0 ? "" : $"Saindo: {l.width}×{l.height} • {l.frameRate} fps • {Mbps(l.videoBitrate)}",
                        $"Pedido: {_screenQuality.Label} (até {Mbps((uint)_screenQuality.Kbps)})");
                }
            });
        }
        catch (InvalidOperationException) { }
    }

    static string Mbps(uint kbps) => (kbps / 1000.0).ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("pt-BR")) + " Mbps";

    internal static (string Text, string Tip) RecvText(TRTCRemoteStatistics r, uint downLoss)
    {
        if (r.width == 0) return ("", "");
        var text = $"Chegando: {r.width}×{r.height} • {r.frameRate} fps • {Mbps(r.videoBitrate)}";
        string why = r.remoteNetworkUplinkLoss >= 5 ? "a internet de quem transmite está perdendo pacotes"
                   : Math.Max(downLoss, r.finalLoss) >= 5 ? "a sua internet está perdendo pacotes"
                   : r.videoBlockRate >= 5 ? "a imagem está travando"
                   : "";
        var tip = (why.Length > 0 ? "⚠ " + char.ToUpper(why[0]) + why[1..] + "\n\n" : "") + "O que está chegando de verdade para você." +
                  $"\nPerda: sua {downLoss}% • de quem transmite {r.remoteNetworkUplinkLoss}% • final {r.finalLoss}%" +
                  $"\nAtraso: {r.point2PointDelay} ms • travadas: {r.videoBlockRate}%" +
                  (why.Length > 0 ? "\n\n" + WhyHint(why) : "");
        return (why.Length > 0 ? text + " • " + why : text, tip);
    }

    static string WhyHint(string why) => why.StartsWith("a internet de quem")
        ? "Quem transmite deve usar cabo no lugar do Wi-Fi ou escolher uma qualidade menor."
        : why.StartsWith("a sua")
            ? "Use cabo no lugar do Wi-Fi, pause downloads e rode Configurações › Diagnóstico › Testar conexão."
            : "Pode ser o PC ou a internet de quem transmite. Peça para a pessoa escolher uma qualidade menor.";

    /// <summary>v5.6: muda a qualidade com a transmissão no ar (menu do seu bloco de tela).</summary>
    void SetScreenQuality(ScreenQuality q)
    {
        if (_trtc == null || !_screenOn) return;
        _screenQuality = q;
        try { var enc = q.TrtcParams(); _trtc.setSubStreamEncoderParam(ref enc); ApplyScreenQos(q); } catch (Exception ex) { Log("Qualidade da tela: " + ex.Message); return; }
        if (AppSettings.Current.ScreenQuality != q.Id) { var s = AppSettings.Current.Clone(); s.ScreenQuality = q.Id; AppSettings.Save(s); }
        _stage.SetStatus($"Transmitindo em {q.Label}", ModernTheme.Green);
        Log($"Qualidade da transmissão: {q.Label}");
    }

    private void StopLocalScreenShare()
    {
        StopSystemAudio();
        try { _trtc?.stopScreenCapture(); } catch { }
        ApplyScreenQos(null);   // v6.20: de volta para "nitidez" (o padrão do Tencent)
        ResetRelief();          // v6.39
        _screenOn = false; btnScreen.Active = false; btnScreen.SetTooltip("Compartilhar tela");
        if (_localScreenTile != null) { _stage.Remove(_localScreenTile); _localScreenTile = null; }
        MediaStateChanged?.Invoke(_cameraOn, _screenOn);
        Log("Compartilhamento encerrado.");
    }

    // ── transmissões remotas ───────────────────────────────────
    private void ShowRemoteCamera(string userId, bool on)
    {
        if (_trtc == null || !_tiles.TryGetValue(userId, out var tile)) return;
        if (on && !_hiddenVideo.Contains(userId))
        {
            _trtc.startRemoteView(userId, TRTCVideoStreamType.TRTCVideoStreamTypeBig, tile.Surface.Handle);
            var rp = new TRTCRenderParams { fillMode = TRTCVideoFillMode.TRTCVideoFillMode_Fill };
            _trtc.setRemoteRenderParams(userId, TRTCVideoStreamType.TRTCVideoStreamTypeBig, ref rp);
            tile.VideoOn = true;
            if (_camsPaused) _trtc.muteRemoteVideoStream(userId, TRTCVideoStreamType.TRTCVideoStreamTypeBig, true);   // v6.10: ligou enquanto a sala está escondida
        }
        else { _trtc.stopRemoteView(userId, TRTCVideoStreamType.TRTCVideoStreamTypeBig); tile.VideoOn = false; }
    }

    /// <summary>
    /// v6.10: sala escondida (você foi para o chat, DM...) ou o VYRON minimizado → para de receber as câmeras dos outros
    /// (economiza placa de vídeo, processador e internet). Continua na sala; ao voltar, as câmeras voltam na hora.
    /// A tela que você assiste (bloco, miniatura ou janela separada) e câmeras abertas em outra janela não param.
    /// </summary>
    bool _camsPaused;
    void SyncCamsShown()
    {
        if (_trtc == null || _shutdown || IsDisposed) return;
        bool shown = Visible && (TopLevelControl as Form)?.WindowState != FormWindowState.Minimized;
        if (shown != _camsPaused) return;   // nada mudou
        _camsPaused = !shown;
        foreach (var id in _remoteCamera)
        {
            if (_hiddenVideo.Contains(id) || _viewers.ContainsKey(id)) continue;
            try { _trtc.muteRemoteVideoStream(id, TRTCVideoStreamType.TRTCVideoStreamTypeBig, _camsPaused); } catch { }
        }
        Log(_camsPaused ? "Sala escondida: câmeras pausadas (a tela que você assiste continua)." : "Câmeras de volta.");
    }

    /// <summary>"Assistir transmissão": passa a receber a tela no próprio bloco e o amplia.</summary>
    private void Watch(string userId)
    {
        if (_trtc == null || !_screenTiles.TryGetValue(userId, out var tile)) return;
        if (_viewers.TryGetValue(userId, out var w) && !w.IsDisposed) w.Close();
        _trtc.muteRemoteVideoStream(userId, TRTCVideoStreamType.TRTCVideoStreamTypeSub, false);
        _trtc.startRemoteView(userId, TRTCVideoStreamType.TRTCVideoStreamTypeSub, tile.Surface.Handle);
        var rp = new TRTCRenderParams { fillMode = TRTCVideoFillMode.TRTCVideoFillMode_Fit };
        _trtc.setRemoteRenderParams(userId, TRTCVideoStreamType.TRTCVideoStreamTypeSub, ref rp);
        tile.Watching = true; tile.VideoOn = true;
        _stage.Focus(tile);
        if (_sal != null) { _sal.SetWatching(userId, true); ApplyScreenAudio(userId); tile.FlashAudioControls(); }   // v5.2: só quem assiste ouve (começa mudo)
        WatchingChanged?.Invoke(userId, true);   // v5.4: conta quem está assistindo
        Log($"Assistindo a transmissão de {userId}.");
    }

    private void StopWatching(string userId)
    {
        if (!_screenTiles.TryGetValue(userId, out var tile)) return;
        if (tile.Watching) WatchingChanged?.Invoke(userId, false);   // v5.4
        _trtc?.stopRemoteView(userId, TRTCVideoStreamType.TRTCVideoStreamTypeSub);
        tile.Watching = false; tile.VideoOn = false;
        _sal?.SetWatching(userId, false);
        if (_stage.FocusedTile == tile) { if (_stage.Theater) _stage.ExitTheater(); else _stage.ToggleFocus(tile); }
        if (_pipTile == tile) ClosePip(false);   // v5.8.1
    }

    /// <summary>Abre a transmissão numa janela separada (tela cheia em outro monitor, por exemplo).</summary>
    private void OpenTransmissionWindow(string userId, bool screen)
    {
        if (_trtc == null) return;
        if (_viewers.TryGetValue(userId, out var existing) && !existing.IsDisposed) { existing.Activate(); return; }
        if (screen) StopWatching(userId); else ShowRemoteCamera(userId, false);
        var type = screen ? TRTCVideoStreamType.TRTCVideoStreamTypeSub : TRTCVideoStreamType.TRTCVideoStreamTypeBig;
        var viewer = new TransmissionViewerForm(Who(userId).Name, screen); _viewers[userId] = viewer;
        if (screen && _sal != null) viewer.SetAudioMuted(!_screenAudioOn.Contains(userId));   // v5.2: começa como está (mudo até você ligar) viewer.CreateControl(); viewer.Surface.CreateControl();
        _trtc.muteRemoteVideoStream(userId, type, false); _trtc.startRemoteView(userId, type, viewer.Surface.Handle);
        if (screen && _sal != null) { _sal.SetWatching(userId, true); ApplyScreenAudio(userId); }
        if (screen) WatchingChanged?.Invoke(userId, true);   // v5.4
        viewer.AudioMuteChanged += mute => { if (screen) ScreenAudioMute(userId, mute); else SetRemoteAudioMuted(userId, mute); };
        viewer.VideoMuteChanged += mute => _trtc?.muteRemoteVideoStream(userId, type, mute);
        viewer.FormClosed += (_, _) =>
        {
            _viewers.Remove(userId);
            if (_shutdown || IsDisposed) return;
            _trtc?.stopRemoteView(userId, type);
            if (screen) { _sal?.SetWatching(userId, false); if (!(_screenTiles.TryGetValue(userId, out var st2) && st2.Watching)) WatchingChanged?.Invoke(userId, false); }
            if (!screen && _remoteCamera.Contains(userId)) ShowRemoteCamera(userId, true);
        };
        viewer.Show(TopLevelControl ?? this);
    }

    // ── v5.8.1: duplo clique no vídeo e miniatura flutuante ─────
    void OnStageDoubleClick(Point screen)
    {
        if (IsDisposed || !Visible || !_stage.Visible || _shutdown) return;
        var top = (TopLevelControl as Form ?? this);
        if (!top.IsHandleCreated || !GlobalMouse.IsOver(top.Handle, screen)) return;
        foreach (var t in _stage.Tiles)
        {
            if (!t.Visible || !t.RectangleToScreen(t.ClientRectangle).Contains(screen)) continue;
            // clique em botão do bloco (assistir, sair, parar, som) não conta
            var child = t.GetChildAtPoint(t.PointToClient(screen));
            if (child != null && child != t.Surface) return;
            _stage.ToggleTheater(t);
            return;
        }
    }

    PipWindow? _pip; string? _pipUser; VideoTile? _pipTile;

    /// <summary>Tela de outra pessoa que você está assistindo na sala (para a miniatura).</summary>
    public bool IsWatchingScreen => _screenTiles.Values.Any(t => t.Watching && !t.IsLocal && !t.IsDisposed);

    /// <summary>Você saiu da sala para um canal de texto: a transmissão vai para uma miniatura no canto.</summary>
    public void ShowPip(Form owner, Action onReturn)
    {
        if (_pip != null || _trtc == null || _shutdown) return;
        var tile = (_stage.FocusedTile is VideoTile f && f.IsScreenShare && f.Watching && !f.IsLocal ? f : null)
                   ?? _screenTiles.Values.FirstOrDefault(t => t.Watching && !t.IsLocal);
        if (tile == null) return;
        var userId = tile.UserId;
        var pip = new PipWindow(owner, Who(userId).Name + " — tela");
        pip.CreateControl(); pip.Surface.CreateControl();
        var h = pip.Surface.Handle;
        try
        {
            _trtc.stopRemoteView(userId, TRTCVideoStreamType.TRTCVideoStreamTypeSub);
            _trtc.startRemoteView(userId, TRTCVideoStreamType.TRTCVideoStreamTypeSub, h);
            var rp = new TRTCRenderParams { fillMode = TRTCVideoFillMode.TRTCVideoFillMode_Fit };
            _trtc.setRemoteRenderParams(userId, TRTCVideoStreamType.TRTCVideoStreamTypeSub, ref rp);
        }
        catch (Exception ex) { Log("Miniatura: " + ex.Message); pip.Dispose(); return; }
        _pip = pip; _pipUser = userId; _pipTile = tile;
        pip.ReturnRequested += onReturn;
        pip.CloseRequested += () => ClosePip(true);
        tile.Disposed += PipTileGone;
        pip.ShowAtCorner();
    }

    void PipTileGone(object? s, EventArgs e) => ClosePip(false);   // a pessoa parou de transmitir / saiu

    /// <summary>Fecha a miniatura. restore = a imagem volta para o bloco na sala (você continua assistindo).</summary>
    public void ClosePip(bool restore)
    {
        if (_pip == null) return;
        var pip = _pip; var user = _pipUser; var tile = _pipTile;
        _pip = null; _pipUser = null; _pipTile = null;
        if (tile != null) tile.Disposed -= PipTileGone;
        if (_trtc != null && user != null && !_shutdown)
        {
            try
            {
                _trtc.stopRemoteView(user, TRTCVideoStreamType.TRTCVideoStreamTypeSub);
                if (restore && tile != null && !tile.IsDisposed && tile.Watching)
                {
                    _trtc.startRemoteView(user, TRTCVideoStreamType.TRTCVideoStreamTypeSub, tile.Surface.Handle);
                    var rp = new TRTCRenderParams { fillMode = TRTCVideoFillMode.TRTCVideoFillMode_Fit };
                    _trtc.setRemoteRenderParams(user, TRTCVideoStreamType.TRTCVideoStreamTypeSub, ref rp);
                }
            }
            catch (Exception ex) { Log("Miniatura: " + ex.Message); }
        }
        try { if (!pip.IsDisposed) { pip.Close(); pip.Dispose(); } } catch { }
    }

    /// <summary>Voltou para a sala pela miniatura: a tela fica grande (ocupando todo o espaço).</summary>
    public void ReturnFromPip()
    {
        var tile = _pipTile;
        ClosePip(true);
        if (tile != null && !tile.IsDisposed) _stage.SetTheater(tile);
    }

    /// <summary>v5.7.2: Esc sai do modo "ocupar todo o espaço".</summary>
    protected override bool ProcessCmdKey(ref System.Windows.Forms.Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && _stage.ExitTheater()) return true;
        return base.ProcessCmdKey(ref msg, keyData);
    }

    ContextMenuStrip TileMenu(VideoTile tile)
    {
        var m = ModernTheme.Menu(); m.MinimumSize = new Size(220, 0);
        var id = tile.UserId;
        ModernTheme.Item(m, _stage.FocusedTile == tile && !_stage.Theater ? "Sair do foco" : "Focar", (_, _) => _stage.ToggleFocus(tile));
        ModernTheme.Item(m, _stage.FocusedTile == tile && _stage.Theater ? "Voltar para a grade" : "Ocupar todo o espaço (duplo clique)", (_, _) => _stage.ToggleTheater(tile));   // v5.7.2
        if (tile.IsLocal)
        {
            if (!tile.IsScreenShare)
            {
                ModernTheme.Item(m, _cameraOn ? "Desligar câmera" : "Ligar câmera", (_, _) => ToggleCamera());
                if (!_phoneCam) ModernTheme.Item(m, "Usar o celular como câmera", (_, _) => PhoneCamDialog.Open(this, this));   // v6.31
            }
            else
            {
                // v5.6: qualidade da transmissão sem parar de compartilhar
                var qm = new ToolStripMenuItem("Qualidade da transmissão") { Padding = new Padding(2, 5, 2, 5) };
                var mq = Plan?.MaxQuality; int maxQ = mq == null ? -1 : Array.FindIndex(ScreenQuality.All, x => x.Id == mq);   // v6.9: só até o plano (como na escolha da tela)
                foreach (var q in maxQ < 0 ? ScreenQuality.All : ScreenQuality.All.Take(maxQ + 1))
                {
                    var pick = q;
                    qm.DropDownItems.Add(ModernTheme.MakeItem((q.Id == _screenQuality.Id ? "●  " : "     ") + q.Label + "  —  " + q.Hint, (_, _) => SetScreenQuality(pick)));
                }
                qm.DropDown.Renderer = new DarkMenuRenderer(); qm.DropDown.BackColor = ModernTheme.MenuBg; qm.DropDown.ForeColor = ModernTheme.TextNormal;
                ((ToolStripDropDownMenu)qm.DropDown).ShowImageMargin = false;
                m.Items.Add(qm);
                m.Items.Add(new ToolStripSeparator());
                ModernTheme.Item(m, "Parar transmissão", (_, _) => StopLocalScreenShare(), danger: true);
            }
            return m;
        }
        if (tile.IsScreenShare)
        {
            if (tile.Watching) ModernTheme.Item(m, "Sair da transmissão", (_, _) => StopWatching(id));
            else ModernTheme.Item(m, "Assistir transmissão", (_, _) => Watch(id));
            ModernTheme.Item(m, "Abrir em outra janela", (_, _) => OpenTransmissionWindow(id, true));
            // v4.2: som da transmissão (nas salas do servidor ele chega junto com a voz de quem transmite)
            m.Items.Add(new ToolStripSeparator());
            bool screenMuted = _sal != null ? !_screenAudioOn.Contains(id) : _mutedRemoteAudio.Contains(id);
            ModernTheme.Item(m, screenMuted ? "Ativar som da transmissão" : "Silenciar som da transmissão", (_, _) => ScreenAudioMute(id, !screenMuted), danger: !screenMuted);
            if (_sal != null) m.Items.Add(new VolumeSliderItem("Volume da transmissão", _screenAudioVol.TryGetValue(id, out var sv) ? sv : 100, MaxVolume, v => ScreenAudioVolume(id, v)));
            else
            {
                m.Items.Add(VolumeMenu(id, "Volume da transmissão"));
                m.Items.Add(new ToolStripMenuItem("O som da transmissão vem junto com a voz de quem transmite") { Enabled = false, Padding = new Padding(2, 5, 2, 5) });
            }
            return m;
        }
        m.Items.Add(new ToolStripSeparator());
        bool muted = _mutedRemoteAudio.Contains(id);
        ModernTheme.Item(m, muted ? "Reativar áudio para você" : "Silenciar para você", (_, _) => SetRemoteAudioMuted(id, !muted), danger: !muted);
        if (ExtraTileMenu != null)
        {
            var extra = ExtraTileMenu(id).ToList();
            if (extra.Count > 0) { m.Items.Add(new ToolStripSeparator()); foreach (var it in extra) m.Items.Add(it); }
        }
        m.Items.Add(VolumeMenu(id, "Volume do usuário"));
        if (_remoteCamera.Contains(id))
        {
            bool hidden = _hiddenVideo.Contains(id);
            ModernTheme.Item(m, hidden ? "Mostrar vídeo" : "Ocultar vídeo", (_, _) =>
            {
                if (hidden) _hiddenVideo.Remove(id); else _hiddenVideo.Add(id);
                _trtc?.muteRemoteVideoStream(id, TRTCVideoStreamType.TRTCVideoStreamTypeBig, !hidden);
                ShowRemoteCamera(id, hidden);
            });
            ModernTheme.Item(m, "Abrir câmera em outra janela", (_, _) => OpenTransmissionWindow(id, false));
        }
        return m;
    }

    /// <summary>v5.0.1: barra de volume (arrastar aumenta/diminui na hora; duplo clique volta a 100%).</summary>
    ToolStripItem VolumeMenu(string id, string title) =>
        new VolumeSliderItem(title, _remoteVolume.TryGetValue(id, out var cv) ? cv : 100, MaxVolume, v => SetRemoteVolume(id, v));

    // ── callbacks do TRTC (chegam via TrtcCallback) ─────────────
    /// <summary>v5.6: o Tencent recusou a entrada (código &lt; 0) ou tirou você da sala sem você pedir (exited = true, código = motivo).</summary>
    public event Action<int, bool>? TrtcTrouble;
    /// <summary>v5.6: entrou na sala (zera a contagem de tentativas da janela principal).</summary>
    public event Action? Entered;

    public void RoomEntered(int result) => UI(() =>
    {
        if (result < 0) { _stage.SetStatus($"Erro ao entrar ({result})", ModernTheme.Red); ResetRoomUi(); if (_voiceSession is not null && !_shutdown) TrtcTrouble?.Invoke(result, false); return; }
        Entered?.Invoke();
        _inRoom = true; SetControls(true);
        _stage.SetStatus(_ptt ? $"Voz conectada • segure {AppSettings.KeyName(_pttKey)} para falar" : "Voz conectada", ModernTheme.Green);
        Log($"Sala conectada em {result} ms.");
        if (_voiceSession is { ChannelId: > 0 } && _sal == null) StartScreenAudioLink();   // v5.2
        foreach (var id in _tiles.Keys.Where(k => k != _localId).ToList()) ApplySavedAudio(id);   // v5.5
        // v5.0: a sala acabou de passar para o modo vídeo porque você pediu câmera/tela → liga agora
        var pending = PendingMedia; PendingMedia = null;
        if (pending == "camera" && !_cameraOn) ToggleCamera();
        else if (pending == "screen" && !_screenOn) BeginInvoke(new Action(ToggleScreen));
    });

    /// <summary>v5.0: "camera" ou "screen" para ligar assim que entrar (a sala mudou para o modo vídeo a seu pedido).</summary>
    public string? PendingMedia { get; set; }

    public void RoomExited(int reason) => UI(() =>
    {
        Log($"Saiu da sala. Motivo: {reason}");
        bool unexpected = _inRoom && _voiceSession is not null && !_shutdown;   // v5.6: não fomos nós que saímos
        ResetRoomUi();
        if (unexpected) TrtcTrouble?.Invoke(reason, true);
    });

    public void RemoteUserEntered(string userId) => UI(() => AddRemoteUser(userId));

    /// <summary>v5.5: volume / silenciar que você escolheu para essa pessoa (salvo de outras vezes).</summary>
    void ApplySavedAudio(string userId)
    {
        if (ParseUserId(userId) is not int uid || _trtc == null || !_inRoom) return;
        if (UserAudioPrefs.Volume(uid) is int v) { v = Math.Clamp(v, 0, MaxVolume); try { _trtc.setRemoteAudioVolume(userId, VolumeCurve.Sdk(v)); } catch { } _remoteVolume[userId] = v; }
        if (UserAudioPrefs.Muted(uid)) { try { _trtc.muteRemoteAudio(userId, true); } catch { } _mutedRemoteAudio.Add(userId); }
    }

    private void AddRemoteUser(string userId)
    {
        if (!_enteredAt.ContainsKey(userId)) _enteredAt[userId] = DateTime.UtcNow;
        if (_tiles.ContainsKey(userId) || _foreign.Contains(userId)) return;
        var t = NewTile(userId, false, false);
        _tiles[userId] = t; _stage.Add(t);
        ApplySavedAudio(userId);   // v5.5
        RemoteJoined?.Invoke(userId);
        Log($"Participante entrou: {userId}");
    }

    public void RemoteUserLeft(string userId, int reason) => UI(() =>
    {
        _trtc?.stopRemoteView(userId, TRTCVideoStreamType.TRTCVideoStreamTypeBig);
        _trtc?.stopRemoteView(userId, TRTCVideoStreamType.TRTCVideoStreamTypeSub);
        if (_tiles.Remove(userId, out var t)) _stage.Remove(t);
        if (_screenTiles.Remove(userId, out var s)) _stage.Remove(s);
        if (_viewers.Remove(userId, out var v) && !v.IsDisposed) v.Close();
        _remoteCamera.Remove(userId); _remoteScreen.Remove(userId); _mutedRemoteAudio.Remove(userId); _hiddenVideo.Remove(userId); _lastSpoke.Remove(userId); _remoteVolume.Remove(userId);
        _foreign.Remove(userId); _enteredAt.Remove(userId);
        _screenAudioOn.Remove(userId); _screenAudioVol.Remove(userId); _sal?.SetWatching(userId, false);
        Log($"Participante saiu: {userId}");
    });

    public void RemoteAudioChanged(string userId, bool available) => UI(() => { if (_tiles.TryGetValue(userId, out var t)) t.Muted = !available; });

    public void RemoteVideoChanged(string userId, bool available, bool subStream) => UI(() =>
    {
        if (_foreign.Contains(userId))
        {   // pessoa de outra sala: só guarda o estado, nada aparece aqui
            var set = subStream ? _remoteScreen : _remoteCamera;
            if (available) set.Add(userId); else set.Remove(userId);
            return;
        }
        if (!_tiles.ContainsKey(userId)) AddRemoteUser(userId);
        if (subStream)
        {
            if (available)
            {
                _remoteScreen.Add(userId);
                AddScreenTile(userId);
                Log($"{userId} iniciou compartilhamento de tela.");
            }
            else
            {
                _remoteScreen.Remove(userId);
                _screenAudioOn.Remove(userId); _screenAudioVol.Remove(userId); _sal?.SetWatching(userId, false);   // v5.2: a próxima transmissão começa muda de novo
                if (_screenTiles.TryGetValue(userId, out var was) && was.Watching) WatchingChanged?.Invoke(userId, false);   // v5.4
                _trtc?.stopRemoteView(userId, TRTCVideoStreamType.TRTCVideoStreamTypeSub);
                if (_screenTiles.Remove(userId, out var st)) _stage.Remove(st);
                if (_viewers.TryGetValue(userId, out var v) && !v.IsDisposed && v.Text.StartsWith("Compartilhamento")) v.Close();
            }
        }
        else
        {
            if (available) _remoteCamera.Add(userId); else _remoteCamera.Remove(userId);
            if (_viewers.TryGetValue(userId, out var v) && !v.IsDisposed && !v.Text.StartsWith("Compartilhamento")) { if (!available) v.Close(); return; }
            ShowRemoteCamera(userId, available);
        }
    });

    void AddScreenTile(string userId)
    {
        if (_screenTiles.ContainsKey(userId)) return;
        var st = NewTile(userId, false, true);
        st.Live = true; _screenTiles[userId] = st; _stage.Add(st);
        if (ParseUserId(userId) is int sharer && _viewerNames.TryGetValue(sharer, out var vn)) st.SetViewers(vn);   // v5.4
        // v5.0.1: silenciar e volume da transmissão direto sobre a tela (no Tencent o som vem junto com a voz de quem transmite)
        st.EnableAudioControls(true, 100, MaxVolume);
        st.AudioMuteToggled += m => ScreenAudioMute(userId, m);
        st.AudioVolumeChanged += v => ScreenAudioVolume(userId, v);
        SyncScreenAudio(userId);
    }

    // ── v3.8: proteção contra quem está em outra sala ───────────
    /// <summary>Confere (a cada 2 s e quando o servidor avisa mudanças) se alguém nesta sala do TRTC está, na verdade, em outra sala.</summary>
    public void RecheckForeign()
    {
        if (_trtc == null || !_inRoom || _voiceSession is null || _voiceSession.ChannelId <= 0 || ServerVoiceChannelOf == null) return;
        var now = DateTime.UtcNow;
        foreach (var (id, since) in _enteredAt.ToList())
        {
            if (id == _localId || ParseUserId(id) is not int uid) continue;
            int? where; try { where = ServerVoiceChannelOf(uid); } catch { continue; }
            bool foreign = where is int ch && ch != _voiceSession.ChannelId && (now - since).TotalSeconds >= 3;
            if (foreign && !_foreign.Contains(id)) MarkForeign(id);
            else if (!foreign && _foreign.Contains(id) && where == _voiceSession.ChannelId) UnmarkForeign(id);
        }
    }

    void MarkForeign(string id)
    {
        _foreign.Add(id);
        try { _trtc?.muteRemoteAudio(id, true); } catch { }
        try { _trtc?.stopRemoteView(id, TRTCVideoStreamType.TRTCVideoStreamTypeBig); _trtc?.stopRemoteView(id, TRTCVideoStreamType.TRTCVideoStreamTypeSub); } catch { }
        if (_tiles.Remove(id, out var t)) _stage.Remove(t);
        if (_screenTiles.Remove(id, out var s)) _stage.Remove(s);
        if (_viewers.Remove(id, out var v) && !v.IsDisposed) v.Close();
        _lastSpoke.Remove(id);
        Log($"{id} está em outra sala segundo o servidor: áudio e vídeo bloqueados aqui.");
    }

    void UnmarkForeign(string id)
    {
        _foreign.Remove(id);
        if (!_mutedRemoteAudio.Contains(id) && !HearingOff) { try { _trtc?.muteRemoteAudio(id, false); } catch { } }
        AddRemoteUser(id);
        if (_remoteCamera.Contains(id)) ShowRemoteCamera(id, true);
        if (_remoteScreen.Contains(id)) AddScreenTile(id);
    }

    public void SdkError(string code, string message) => UI(() => { Log($"ERRO {code}: {message}"); _stage.SetStatus($"Erro: {code}", ModernTheme.Red); });

    public void SetConnection(string value) => UI(() =>
        _stage.SetStatus(value == "Conectado" ? "Voz conectada" : value, value == "Conectado" ? ModernTheme.Green : value.StartsWith("Reconect") ? ModernTheme.Yellow : ModernTheme.Red));

    public void Log(string message)
    {
        ErrorReporter.Crumb("sala", message);   // v5.6: rastro para os relatórios de erro (thread-safe)
        UI(() => log.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}"));
    }

    private void ResetRoomUi()
    {
        bool hadMedia = _cameraOn || _screenOn;
        ClosePhone();   // v6.31
        StopSystemAudio();
        StopScreenAudioLink();   // v5.2
        _inRoom = false; _speakTimer.Stop(); _foreignTimer.Stop();
        _foreign.Clear(); _enteredAt.Clear();
        if (_screenOn) _trtc?.stopScreenCapture();
        _trtc?.stopLocalPreview();
        try { _trtc?.stopAllRemoteView(); } catch { }
        foreach (var v in _viewers.Values.ToArray()) if (!v.IsDisposed) v.Close();
        _viewers.Clear(); _remoteCamera.Clear(); _remoteScreen.Clear(); _mutedRemoteAudio.Clear(); _hiddenVideo.Clear(); _lastSpoke.Clear(); _remoteVolume.Clear();
        _stage.Clear(); _tiles.Clear(); _screenTiles.Clear();
        _localTile = null; _localScreenTile = null; _micOn = true; _cameraOn = false; _screenOn = false; _serverMuted = _serverDeafened = false;
        btnCam.Active = false; btnScreen.Active = false; UpdateMicButton();
        _stage.SetStatus("Desconectado"); btnJoin.Enabled = true;
        if (_voiceSession is null) LockInputs(false);
        SetControls(false);
        if (hadMedia) MediaStateChanged?.Invoke(false, false);   // v3.8: some o "AO VIVO" para os outros
    }

    private void SetControls(bool active)
    {
        btnMic.Enabled = btnScreen.Enabled = btnLeave.Enabled = active;
        // v5.8.1: sem câmera instalada o botão fica bloqueado (antes ligava e mostrava um quadro preto)
        bool cam = CameraProbe.HasCamera();
        btnCam.Enabled = active && (cam || _cameraOn);
        if (!cam && !_cameraOn) btnCam.SetTooltip("Nenhuma câmera encontrada neste computador");
    }
    private void LockInputs(bool locked) { txtAppId.Enabled = txtRoom.Enabled = txtUser.Enabled = txtSecret.Enabled = cmbMode.Enabled = !locked; cmbRole.Enabled = !locked && cmbMode.SelectedIndex == 1; }
    private void Shutdown()
    {
        if (_shutdown) return; _shutdown = true;
        AppSettings.Changed -= OnSettingsChanged; _speakTimer.Stop(); _pttTimer.Stop(); _foreignTimer.Stop();
        StopScreenAudioLink();   // v5.2
        bool hadMedia = _cameraOn || _screenOn;
        try { ClosePhone(); } catch { }   // v6.31
        _cameraOn = _screenOn = false;
        foreach (var v in _viewers.Values.ToArray()) { try { if (!v.IsDisposed) v.Close(); } catch { } }
        ClosePip(false);   // v5.8.1
        // v3.8: a instância do TRTC é do app inteiro — aqui só para tudo e sai da sala (não destrói)
        TrtcEngine.Release(this);
        _inRoom = false;
        if (hadMedia) { try { MediaStateChanged?.Invoke(false, false); } catch { } }
    }
    private void UI(Action action) { if (IsDisposed || Disposing) return; if (InvokeRequired) { try { BeginInvoke(action); } catch (InvalidOperationException) { } } else action(); }

    protected override void Dispose(bool disposing) { if (disposing) { _speakTimer.Dispose(); _pttTimer.Dispose(); _foreignTimer.Dispose(); } base.Dispose(disposing); }
}
