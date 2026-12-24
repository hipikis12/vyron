using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using trtc;

namespace Vyron;

/// <summary>
/// v5.0 — Sala de voz "só áudio" no servidor de mídia próprio da VYRON (LiveKit), dentro do WebView2 (Web/room.html).
/// Sem custo por minuto. Microfone com anti-eco, anti-ruído, ganho automático, supressão de ruído com IA (RNNoise),
/// corte de sons de fundo e pressionar para falar; Opus com DTX e RED.
/// Quando alguém quer câmera ou tela, a janela principal pede ao servidor e a sala inteira passa para o Tencent.
/// v5.10: com "tudo no servidor próprio" no painel de administração (_info.Video), câmera e tela rodam aqui mesmo:
/// a página publica a câmera/tela no LiveKit, cada um clica em "Assistir" para ver uma tela, e o som da tela
/// sai só dos programas da janela/monitor escolhido (capturado pelo app e mandado em blocos para a página).
/// </summary>
internal sealed class LiveRoomForm : Form, ICallSurface, IServerRoom, IPhoneCamTarget, IVoiceRelief
{
    const string PageHost = "room.vyron.example";
    readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.Black };
    readonly Label _fallback = new() { Dock = DockStyle.Fill, Visible = false, TextAlign = ContentAlignment.MiddleCenter, ForeColor = ModernTheme.Muted, BackColor = Color.Black };
    readonly VoiceConnectInfo _info;
    readonly string _myName;
    readonly string? _myAvatar;
    readonly Queue<string> _pending = new();
    readonly System.Windows.Forms.Timer _pttTimer = new() { Interval = 20 };
    readonly Dictionary<int, string> _identities = new();   // userId → identidade na sala
    readonly Dictionary<int, int> _volumes = new();
    readonly HashSet<int> _mutedForMe = new();
    readonly HashSet<int> _peerDeaf = new();
    bool _ready, _closed, _pttOpen, _serverMute, _serverDeaf;
    DateTime _pttUp = DateTime.MinValue;

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetAsyncKeyState")] static extern short GetAsyncKeyState(int vKey);

    public int ChannelId => _info.ChannelId;
    public bool InitialMicMuted { get; init; }
    public bool InitialDeafened { get; init; }
    /// <summary>Nome/avatar de quem está na sala (a janela principal conhece os membros do servidor).</summary>
    public Func<string, (string Name, int Seed, string? Avatar)>? ResolveUser { get; set; }

    public event Action? DisconnectRequested;
    public event Action<bool>? MicStateChanged;
    public event Action<string>? RemoteJoined;
    public event Action<bool, bool>? MediaStateChanged;   // v5.10: câmera/tela no servidor próprio
    /// <summary>v5.10: começou/parou de assistir a tela de alguém (identidade, assistindo).</summary>
    public event Action<string, bool>? WatchingChanged;
    /// <summary>v5.11: pergunta ao servidor se ainda dá para ligar câmera/tela no servidor próprio (VPS no limite → não).</summary>
    public Func<string?, Task<(bool Ok, string Reason, bool CanTencent, bool Upgrade)>>? VideoCheck { get; set; }
    /// <summary>v6.0: a pessoa quer ver os planos.</summary>
    public event Action? PremiumRequested;
    /// <summary>v6.0: o servidor recusou câmera/tela (fora do plano): a página desliga.</summary>
    public void StopMedia() => Post(new { type = "stopMedia" });
    /// <summary>v6.24: abre a transmissão de tela da sala (o player de TV pede; a pessoa escolhe a janela "VYRON TV").</summary>
    public void StartScreenShare() => Post(new { type = "shareScreen" });
    /// <summary>v6.33: transmitir a TV com a qualidade e o som já escolhidos no player (sem a janela de qualidade da sala).</summary>
    public void StartScreenShare(string quality, bool audio) => Post(new { type = "shareScreen", quality, audio });
    /// <summary>v6.33: parar a transmissão da tela (o player de TV pede).</summary>
    public void StopScreenShare() => Post(new { type = "stopScreen" });
    /// <summary>v6.38: aviso de processador no limite dentro da sala.</summary>
    public void CpuWarn(string text) => Post(new { type = "cpuWarn", text });
    // v6.39: escada para proteger a voz (Web/relief.js) e selo de quem está com o PC no limite
    // v7.17.1: a tela pela placa de vídeo também desce na escada (antes só a tela pelo navegador descia — com o jogo pesado
    // no processador a tela nativa ficava em 1080p60). A página cuida da IA de ruído; o processo da tela, do ritmo e da resolução.
    int _pageRelief, _nativeRelief;
    void RaiseRelief(string text) => ReliefChanged?.Invoke(_pageRelief + _nativeRelief, text);
    public void Relieve() { Post(new { type = "relieve" }); _native?.Relief("down"); }
    void OnGameChanged(GameInfo? g) { if (!IsDisposed && IsHandleCreated) try { BeginInvoke(new Action(() => Post(new { type = "gaming", name = g?.Name ?? "" }))); } catch { } }
    public void RestoreQuality() { Post(new { type = "reliefRestore" }); _native?.Relief("restore"); }
    public void Recover() { if (_nativeRelief > 0) _native?.Relief("up"); else Post(new { type = "reliefUp" }); }   // v6.41; v7.17.1: primeiro volta a tela
    public void SetHotNow(bool on) { }                          // sala do servidor: o selo vai pelo servidor (VoiceHot)
    public event Action<int, string>? ReliefChanged;
    /// <summary>v7.37: ordem de entrada na sala (ids), para os blocos ficarem na mesma ordem da lista ao lado.</summary>
    public void SetJoinOrder(IReadOnlyList<int> userIds) => Post(new { type = "order", ids = userIds });
    public void SetUserHot(int userId, bool hot) { if (_identities.TryGetValue(userId, out var identity)) Post(new { type = "peerHot", identity, on = hot }); }
    /// <summary>v6.33: terminou a escolha da janela (true = começou a transmitir).</summary>
    public event Action<bool>? ScreenPickDone;
    // v6.31: celular como câmera (a página publica a imagem do celular como a sua câmera)
    public string? PhoneCamCheck() => _closed ? "A sala já foi fechada." : !_ready ? "A sala ainda está conectando. Tente de novo em alguns segundos." : null;
    public void PhoneCamPost(object message) => Post(message);
    ScreenAudioCapture? _screenAudio;
    public event Action<IReadOnlyCollection<string>>? SpeakingChanged;
    /// <summary>Clique direito no bloco de alguém (userId, posição na tela).</summary>
    public event Action<int, Point>? TileMenuRequested;
    /// <summary>Você clicou em câmera ("camera") ou tela ("screen").</summary>
    public event Action<string>? VideoRequested;
    /// <summary>v7.92: câmera ou tela pelo navegador pedida com a voz nativa (a página não publica) — o app reabre a sala com a voz pela página.</summary>
    public event Action<string>? PageVoiceRequested;
    /// <summary>v7.92: "camera"/"screen" para ligar assim que a sala conectar (depois de voltar para a voz pela página).</summary>
    public string? PendingMedia { get; set; }
    /// <summary>Não deu para entrar na sala (mensagem para mostrar).</summary>
    public event Action<string>? ConnectFailed;
    /// <summary>v5.6: estava conectado e a conexão com o servidor de mídia caiu de vez (a janela principal entra de novo).</summary>
    public event Action<string>? Dropped;
    /// <summary>v6.18: motivo do Dropped quando a mesma conta entrou na sala em outro aparelho.</summary>
    public const string ElsewhereReason = "elsewhere";
    /// <summary>v5.6: servidores STUN/TURN do VYRON (JSON { iceServers }) — quem tem UDP bloqueado passa pelo TURN.</summary>
    public Func<Task<string>>? IceProvider { get; set; }

    // ── v6.6: miniatura (você foi para um canal de texto assistindo uma tela) ──
    readonly HashSet<string> _watching = new();
    readonly System.Windows.Forms.Timer _dragTimer = new() { Interval = 15 };
    Point _dragCursor, _dragOrigin;
    /// <summary>Está assistindo a tela de alguém agora.</summary>
    public bool IsWatchingScreen => _watching.Count > 0;
    /// <summary>A tela está numa janela flutuante do próprio navegador (por cima de tudo) — a miniatura do app não precisa aparecer.</summary>
    public bool NativePipActive { get; private set; }
    /// <summary>Miniatura: duplo clique ou botão "voltar para a sala".</summary>
    public event Action? PipReturnRequested;
    /// <summary>Miniatura: X (continua assistindo na sala).</summary>
    public event Action? PipCloseRequested;
    /// <summary>A miniatura foi arrastada (posição nova já aplicada) ou a janela flutuante abriu/fechou.</summary>
    public event Action? PipChanged;
    /// <summary>Liga/desliga o modo miniatura da página (só a tela, com a barrinha).</summary>
    public void SetPip(bool on) => Post(new { type = "pip", on });
    /// <summary>v7.17: economia — 2 = pausa a imagem das telas e câmeras que chegam (o som e a voz continuam).</summary>
    public void SetSaver(int level) => Post(new { type = "eco", level });
    /// <summary>v7.03: a página pediu tela cheia (true) ou voltar (false) — quem hospeda a sala cobre o monitor inteiro.</summary>
    public event Action<bool>? FullscreenRequested;
    /// <summary>v7.03: o app saiu da tela cheia por conta própria (ex.: trocou de canal): a página volta ao normal.</summary>
    public void ExitFullscreen() => Post(new { type = "exitFull" });

    /// <summary>Arrastar a miniatura pela barrinha da página: segue o mouse enquanto o botão estiver apertado.</summary>
    void StartPipDrag()
    {
        if (Parent == null || Dock != DockStyle.None) return;
        _dragCursor = Cursor.Position; _dragOrigin = Location;
        _dragTimer.Start();
    }

    void PipDragTick()
    {
        if (Parent == null || (GetAsyncKeyState(SystemInformation.MouseButtonsSwapped ? 0x02 : 0x01) & 0x8000) == 0)
        {
            _dragTimer.Stop(); PipChanged?.Invoke(); return;
        }
        var c = Cursor.Position;
        var host = Parent.ClientSize;
        int x = Math.Clamp(_dragOrigin.X + c.X - _dragCursor.X, 0, Math.Max(0, host.Width - Width));
        int y = Math.Clamp(_dragOrigin.Y + c.Y - _dragCursor.Y, 0, Math.Max(0, host.Height - Height));
        if (x != Left || y != Top) Location = new Point(x, y);
    }

    public LiveRoomForm(VoiceConnectInfo info, string myName, string? myAvatar)
    {
        _info = info; _myName = myName; _myAvatar = myAvatar;
        _nv = Vyron.NativeVoice.VyronCore.RoomsWanted && info.IsLiveKit && !string.IsNullOrEmpty(info.Viewer?.Token);   // v7.92
        Text = $"{info.ChannelName} • VYRON"; BackColor = Color.Black;
        _fallback.Font = ModernTheme.F(11f);
        Controls.Add(_web); Controls.Add(_fallback);
        _pttTimer.Tick += (_, _) => PushToTalkTick();
        _dragTimer.Tick += (_, _) => PipDragTick();   // v6.6
        AppSettings.Changed += OnSettingsChanged;
        GameDetector.Changed += OnGameChanged;   // v6.40
        HandleCreated += async (_, _) => await InitAsync();
        FormClosing += (_, _) => Shutdown();
        VisibleChanged += (_, _) => { HookHost(); SyncWebVisible(); };   // v7.92
        ParentChanged += (_, _) => HookHost();
    }

    // ── v7.92: a página só desenha quando a sala está na tela ─────────────────
    // No chat de texto (a sala fica escondida atrás) ou com o VYRON minimizado, o navegador interno não ficava sabendo
    // (a detecção de "janela coberta" é desligada de propósito) e seguia desenhando a sala que ninguém via: avatares
    // animados (GIF) recompondo a janela ~20×/s — ~8% de um núcleo na placa de vídeo + ~4% na página, na sala Geral.
    // Agora a página fica "escondida" para o navegador nesses casos: para de desenhar; o som, a conexão e os avisos de quem
    // fala continuam (o app já desliga a economia de segundo plano do navegador). Com a janela flutuante do navegador
    // (Picture-in-Picture) aberta, fica como antes.
    Form? _host;
    bool _webFailed;
    void HookHost()
    {
        var f = TopLevel ? this : FindForm();
        if (ReferenceEquals(f, _host)) return;
        if (_host != null && !ReferenceEquals(_host, this)) _host.Resize -= OnHostResize;
        _host = f;
        if (f != null && !ReferenceEquals(f, this)) f.Resize += OnHostResize;
    }
    void OnHostResize(object? s, EventArgs e) => SyncWebVisible();
    // O controle WinForms só repassa ao navegador as mudanças do PRÓPRIO Visible; aqui quem some é a janela da sala (o pai),
    // então o aviso vai direto no controlador do navegador, que o controle guarda internamente.
    static readonly System.Reflection.FieldInfo? ControllerField = typeof(Microsoft.Web.WebView2.WinForms.WebView2)
        .GetFields(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
        .FirstOrDefault(f => f.FieldType == typeof(CoreWebView2Controller));
    void SyncWebVisible()
    {
        if (_closed || IsDisposed || _webFailed) return;
        bool on = Visible && (_host == null || _host.WindowState != FormWindowState.Minimized) || NativePipActive;
        try
        {
            if (ControllerField?.GetValue(_web) is not CoreWebView2Controller ctl) return;   // ainda abrindo: vale ao terminar de abrir
            if (ctl.IsVisible != on) ctl.IsVisible = on;
            // v7.92: fora da tela, o navegador guarda menos memória para a sala (cache e lixo do JavaScript); a voz e a conexão seguem
            if (_web.CoreWebView2 is { } core) core.MemoryUsageTargetLevel = on ? CoreWebView2MemoryUsageTargetLevel.Normal : CoreWebView2MemoryUsageTargetLevel.Low;
        }
        catch { }
    }

    // ── WebView2 ───────────────────────────────────────────────
    static string RoomDir()
    {
        var dir = MessageView.WebDir();
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("room.html")
            ?? throw new InvalidOperationException("Recurso room.html não encontrado no executável.");
        using var r = new StreamReader(s, Encoding.UTF8);
        var html = MessageView.Themed(MessageView.WithItems(MessageView.WithPhoneCam(r.ReadToEnd())));   // v7.04: itens
        var path = Path.Combine(dir, "room.html");
        try { if (!File.Exists(path) || File.ReadAllText(path, Encoding.UTF8) != html) File.WriteAllText(path, html, Encoding.UTF8); }
        catch (IOException) { }
        // v7.37: anti-vazamento (processador e medida do atraso) e a IA forte (ponte e Worker) ao lado da sala
        foreach (var name in new[] { "pcecho-worklet.js", "pcecho.js", "deepfilter.js", "df-worker.js", "df-bridge-worklet.js" })
        {
            try
            {
                using var rs = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
                if (rs == null) continue;
                using var rr = new StreamReader(rs, Encoding.UTF8);
                var text = rr.ReadToEnd(); var file = Path.Combine(dir, name);
                if (!File.Exists(file) || File.ReadAllText(file, Encoding.UTF8) != text) File.WriteAllText(file, text, Encoding.UTF8);
            }
            catch (IOException) { }
        }
        return dir;
    }

    async Task InitAsync()
    {
        try
        {
            if (!await WebVendor.EnsureAsync(_info.Vendor)) throw new InvalidOperationException("Não foi possível baixar a biblioteca de voz do servidor VYRON.");
            if (_closed) return;
            var env = await MessageView.SharedEnvironment();
            await _web.EnsureCoreWebView2Async(env);
            if (_closed) return;
            var core = _web.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = System.Diagnostics.Debugger.IsAttached;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.SetVirtualHostNameToFolderMapping(PageHost, RoomDir(), CoreWebView2HostResourceAccessKind.Deny);
            core.PermissionRequested += (_, e) =>
            {
                bool ours = e.Uri.StartsWith($"https://{PageHost}/", StringComparison.OrdinalIgnoreCase);
                bool allowed = e.PermissionKind is CoreWebView2PermissionKind.Microphone or CoreWebView2PermissionKind.Autoplay
                               || (_info.Video && e.PermissionKind == CoreWebView2PermissionKind.Camera);   // v5.10
                e.State = ours && allowed ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
                e.Handled = true;
            };
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.NavigationStarting += (_, e) =>
            {
                if (e.Uri.StartsWith($"https://{PageHost}/", StringComparison.OrdinalIgnoreCase) || (_closed && e.Uri == "about:blank")) return;
                e.Cancel = true;
            };
            core.WebMessageReceived += OnWebMessage;
            core.Navigate($"https://{PageHost}/room.html");
            HookHost(); SyncWebVisible();   // v7.92: entrou com a sala fora da tela (troca de sala pelo chat, por exemplo)
        }
        catch (Exception ex)
        {
            if (_closed || IsDisposed) return;
            ErrorReporter.Capture("erro", "livekit:abrir", ex);   // v5.6
            _webFailed = true; _web.Visible = false;
            _fallback.Text = "Não foi possível entrar na sala de voz.\n\n" + ex.Message;
            _fallback.Visible = true;
            ConnectFailed?.Invoke(ex.Message);
        }
    }

    /// <summary>v7.93: reabre o microfone da página (o pedido ao Windows para não abaixar os outros sons só vale quando o som recomeça).</summary>
    public void RestartMicStream() => Post(new { type = "micRestart" });

    void Post(object message)
    {
        if (_closed || IsDisposed) return;
        var json = JsonSerializer.Serialize(message);
        try
        {
            if (_ready && _web.CoreWebView2 != null) _web.CoreWebView2.PostWebMessageAsJson(json);
            else _pending.Enqueue(json);
        }
        catch { }
    }

    // ── mensagens da página ────────────────────────────────────
    async void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            var d = JsonNode.Parse(e.WebMessageAsJson);
            switch ((string?)d?["type"])
            {
                case "ready": await SendInit((bool?)d!["livekit"] == true); break;
                case "participants": OnParticipants(d!["list"] as JsonArray); break;
                case "screenPicking":   // v6.3: a janela de escolher a tela aparece por cima do app, já na frente
                    { var f = TopLevel ? this : Parent?.FindForm(); if (f != null) { if (f.WindowState == FormWindowState.Minimized) f.WindowState = FormWindowState.Normal; f.Activate(); } _web.Focus(); }
                    break;
                case "speaking":
                    var ids = (d!["ids"] as JsonArray)?.Select(x => (string?)x ?? "").Where(x => x.Length > 0).ToList() ?? new();
                    SpeakingChanged?.Invoke(ids);
                    break;
                case "needAvatar": await SendAvatar((string?)d!["identity"] ?? "", (string?)d["avatarUrl"]); break;
                case "tileMenu":
                    if (MainForm.ParseUserId((string?)d!["identity"] ?? "") is int uid)
                        TileMenuRequested?.Invoke(uid, new Point((int?)d["x"] ?? Cursor.Position.X, (int?)d["y"] ?? Cursor.Position.Y));
                    break;
                case "mic": MicStateChanged?.Invoke((bool?)d!["muted"] == true || (bool?)d["deaf"] == true); break;
                case "phoneAnswer": case "phoneState": PhoneCamDialog.FromPage(this, d!); break;   // v6.31
                case "screenPickDone": ScreenPickDone?.Invoke((bool?)d!["ok"] == true); break;   // v6.33
                case "relief": _pageRelief = (int?)d!["level"] ?? 0; RaiseRelief((string?)d["text"] ?? ""); break;   // v6.39
                case "wantVideo": VideoRequested?.Invoke((string?)d!["kind"] == "screen" ? "screen" : "camera"); break;
                case "nativeCam":   // v7.92 (Etapa 5): câmera pelo motor
                    if (_nv) { if ((bool?)d!["on"] == true) StartNativeCamera(); else StopNativeCamera(); }
                    break;
                case "needPageVoice":   // v7.92
                    if (_nv) PageVoiceRequested?.Invoke((string?)d!["kind"] == "screen" ? "screen" : "camera");
                    break;
                case "connected":   // v7.92: a sala reabriu para ligar a câmera/tela pedida
                    if (PendingMedia is string pm && !_nv) { PendingMedia = null; Post(new { type = "startMedia", kind = pm }); }
                    break;
                case "hangup": DisconnectRequested?.Invoke(); break;
                case "openPremium": PremiumRequested?.Invoke(); break;   // v6.0
                // v5.10: câmera e tela no servidor próprio
                case "media":
                    MediaStateChanged?.Invoke((bool?)d!["video"] == true, (bool?)d["screen"] == true || (bool?)d["native"] == true);   // v6.55: tela nativa também é "transmitindo"
                    if ((bool?)d["screen"] == true) ScreenAudioSources.HideShareBarSoon();   // v5.11.1: sem a barrinha "Parar compartilhamento / Ocultar"
                    break;
                case "watch":
                {
                    var who = (string?)d!["identity"] ?? ""; bool on = (bool?)d["on"] == true;
                    if (on) _watching.Add(who); else _watching.Remove(who);   // v6.6: para a miniatura
                    WatchingChanged?.Invoke(who, on);
                    break;
                }
                // v6.6: miniatura e janela flutuante
                case "pipReturn": PipReturnRequested?.Invoke(); break;
                case "pipClose": PipCloseRequested?.Invoke(); break;
                case "pipDrag": StartPipDrag(); break;
                case "nativePip": NativePipActive = (bool?)d!["on"] == true; SyncWebVisible(); PipChanged?.Invoke(); break;
                case "screenQuality":   // v5.11: qualidade escolhida antes/durante a transmissão fica salva
                {
                    var q = ScreenQuality.Get((string?)d!["id"]);
                    if (AppSettings.Current.ScreenQuality != q.Id) { var st = AppSettings.Current.Clone(); st.ScreenQuality = q.Id; AppSettings.Save(st); }
                    break;
                }
                case "shareAudio":
                {
                    bool on = (bool?)d!["on"] == true;
                    if (AppSettings.Current.ShareScreenAudio != on) { var st = AppSettings.Current.Clone(); st.ShareScreenAudio = on; AppSettings.Save(st); }
                    break;
                }
                case "videoCheck":
                {
                    int id = (int?)d!["id"] ?? 0;
                    (bool ok, string reason, bool canTencent, bool upgrade) r = (true, "", true, false);
                    if (VideoCheck != null) { try { r = await VideoCheck((string?)d["kind"]); } catch { r = (true, "", true, false); } }   // sem resposta: deixa tentar
                    Post(new { type = "videoOk", id, ok = r.ok, reason = r.reason, canTencent = r.canTencent, upgrade = r.upgrade });
                    break;
                }
                case "screenAudio": if ((bool?)d!["on"] == true) StartScreenAudio(d); else StopScreenAudio(); break;
                case "nativeMic": _nvMicOpen = (bool?)d!["open"] == true; _nvDeaf = (bool?)d["deaf"] == true; ApplyNativeMic(); break;   // v7.92
                case "nativeOut": OnNativeOut(d!["off"] as JsonArray); OnNativeVolumes(d["vol"]); break;                            // v7.92
                case "nativeTestDrop":   // v7.92: só no teste com a porta de depuração do navegador interno — simula a voz caindo
                    if (_nv && Environment.GetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS")?.Contains("--remote-debugging-port") == true)
                        Vyron.NativeVoice.VyronCore.DebugDrop();
                    break;
                case "pcEcho": PcEchoReference((bool?)d!["on"] == true); break;   // v7.37
                case "pcEchoStats": ErrorReporter.Crumb("livekit", "anti-vazamento: " + ((string?)d!["text"] ?? "")); break;
                case "strongSlow": ErrorReporter.Crumb("livekit", "IA forte pesou: voltou para o RNNoise"); break;
                case "nativeScreen": await StartNative(); break;                                                   // v6.55
                case "stopNative": if (_native != null) _native.Stop(); else Post(new { type = "nativeShare", on = false }); break;
                case "fullscreen": FullscreenRequested?.Invoke((bool?)d!["on"] == true); break;   // v7.03: quem assiste pôs a tela em tela cheia
                case "failed":
                    if (_closed) break;
                    ErrorReporter.Report("livekit", "Não conectou ao servidor de mídia: " + ((string?)d!["message"] ?? "erro desconhecido"), (string?)d["name"], kind: "Conexão");
                    ConnectFailed?.Invoke((string?)d["message"] ?? "erro desconhecido");
                    break;
                case "disconnected":
                    // o servidor de mídia derrubou de vez (a moderação "desconectar" chega também pelo SignalR)
                    if (_closed) break;
                    // v5.6: queda de rede → a janela principal reconecta (antes: você saía da sala).
                    // Tirado pelo servidor: se foi um moderador, o aviso chega pelo tempo real e fecha a sala antes de reconectar.
                    bool kicked = (bool?)d!["kicked"] == true;
                    // v6.18: motivo 2 (DUPLICATE_IDENTITY) = a mesma conta entrou nesta sala em outro aparelho (app, web, outro PC).
                    // Não é queda: sai sem voltar sozinho (antes os dois aparelhos ficavam se derrubando e a sala ia para o Tencent).
                    bool elsewhere = !kicked && (string?)d["reason"] == "2";
                    if (kicked) ErrorReporter.Crumb("livekit", "removido da sala pelo servidor");
                    else if (elsewhere) ErrorReporter.Crumb("livekit", "a mesma conta entrou nesta sala em outro aparelho");
                    else ErrorReporter.Report("livekit", "Conexão com o servidor de mídia caiu (motivo " + ((string?)d["reason"] ?? "?") + ")", kind: "Queda");
                    if (Dropped != null) Dropped.Invoke(kicked ? "removido pelo servidor" : elsewhere ? ElsewhereReason : (string?)d["reason"] ?? "");
                    else if (!kicked) DisconnectRequested?.Invoke();
                    break;
                case "log": ErrorReporter.Crumb("livekit", (string?)d!["text"] ?? ""); break;   // v5.6
                case "jsError": ErrorReporter.FromPage("room.html", d!); break;               // v5.6
            }
        }
        catch (Exception ex) { ErrorReporter.Crumb("livekit", "mensagem da página falhou: " + ex.Message); }   // antes: erro engolido sem registro
    }

    bool _initStarted;
    async Task SendInit(bool hasLiveKit)
    {
        if (_ready || _initStarted) return;   // v5.6: um "ready" repetido não abre duas conexões
        _initStarted = true;
        if (!hasLiveKit)
        {
            if (!_closed) ConnectFailed?.Invoke("A biblioteca de voz não carregou.");
            return;
        }
        var avatar = await P2PCallForm.AvatarData(_myAvatar);
        // v5.6: TURN do servidor (no máximo 4 s esperando; sem ele a sala tenta do jeito de antes)
        JsonNode? ice = null;
        if (IceProvider != null)
        {
            try
            {
                var t = IceProvider();
                _ = t.ContinueWith(x => _ = x.Exception, TaskContinuationOptions.OnlyOnFaulted);   // demorou e falhou depois: não vira "erro não tratado"
                if (await Task.WhenAny(t, Task.Delay(4000)) == t) ice = JsonNode.Parse(await t)?["iceServers"];
            }
            catch (Exception ex) { ErrorReporter.Crumb("livekit", "sem TURN: " + ex.Message); }
        }
        if (_closed || IsDisposed) return;
        _ready = true;
        _nvIce = ice is JsonArray ? ice.ToJsonString() : null;   // v7.92: o motor nativo entra pelos mesmos servidores TURN
        var init = new JsonObject
        {
            ["type"] = "init",
            ["gaming"] = GameDetector.Current?.Name ?? "",   // v6.40: jogando → modo Jogo (placa de vídeo) já marcado
            ["me"] = JsonSerializer.SerializeToNode(new { id = ClientSession.UserId, name = _myName, identity = _info.Identity, avatar }),
            ["url"] = _info.Url,
            ["token"] = _nv ? _info.Viewer!.Token : _info.Token,   // v7.92: com a voz nativa a página entra escondida e só assiste
            ["nativeVoice"] = _nv,
            ["settings"] = JsonSerializer.SerializeToNode(PageSettings()),
            ["muted"] = InitialMicMuted || InitialDeafened,
            ["deaf"] = InitialDeafened,
            ["serverMute"] = _serverMute,
            ["serverDeaf"] = _serverDeaf,
            ["ice"] = ice?.DeepClone(),
            ["hasCamera"] = CameraProbe.HasCamera() || (_nv && Vyron.NativeVoice.CameraCapture.TestPattern),   // v5.8.1: sem câmera instalada o botão fica bloqueado (v7.92: a imagem de teste conta)
            ["video"] = _info.Video,                                                         // v5.10
            ["native"] = _info.Video && Vyron.NativeShare.NativeScreenShare.Available,           // v6.55: "Compartilhar tela" pela placa de vídeo
            ["quality"] = JsonSerializer.SerializeToNode(ScreenQuality.Get(AppSettings.Current.ScreenQuality).ToPage()),
            ["shareAudio"] = AppSettings.Current.ShareScreenAudio && ScreenAudioCapture.IsSupported,
            ["audioCapable"] = ScreenAudioCapture.IsSupported,                                // v5.11
            ["ent"] = _info.Ent == null ? null : JsonSerializer.SerializeToNode(new { camera = _info.Ent.Camera, screen = _info.Ent.Screen, maxQuality = _info.Ent.MaxQuality, watchHQ = _info.Ent.WatchHQ, plansOn = _info.Ent.PlansOn }),   // v6.0
            ["qualities"] = JsonSerializer.SerializeToNode(ScreenQuality.All.Select(q => new { id = q.Id, label = q.Label, hint = q.Hint, w = q.Width, h = q.Height, fps = q.Fps, kbps = q.Kbps }).ToArray()),
        };
        try { _web.CoreWebView2.PostWebMessageAsJson(init.ToJsonString()); } catch { }
        while (_pending.Count > 0) { try { _web.CoreWebView2.PostWebMessageAsJson(_pending.Dequeue()); } catch { } }
        ApplyPtt();
        if (_nv) await StartNativeVoice();   // v7.92: entra ao mesmo tempo que a página
    }

    // ── v7.92 (teste): som da sala pelo motor nativo (Rust) ────────────────
    // O motor entra com o passe normal (é ele quem os outros veem e ouvem); a página entra escondida ("….app") e só desenha:
    // não abre o microfone, não recebe o som de ninguém (menos trabalho no navegador interno). Ela avisa o estado do microfone
    // ("nativeMic": mudo, ensurdecido, apertar para falar, moderação) e quem você silenciou ("nativeOut"); o motor manda o
    // nível de cada um e a página acende os anéis ("nativeTalk").
    readonly bool _nv;
    bool _nvUp, _nvMicOpen, _nvDeaf;
    readonly HashSet<string> _nvOff = new();
    long _nvTalkSig;

    async Task StartNativeVoice()
    {
        Vyron.NativeVoice.VyronCore.Event += OnNativeVoice;
        _nvDeaf = InitialDeafened || _serverDeaf;
        bool muted = InitialMicMuted || InitialDeafened || _serverMute || _serverDeaf;
        _nvMicOpen = !muted;
        ErrorReporter.Crumb("voz", "voz nativa: entrando pelo motor (a página só assiste)");
        bool ok;
        ErrorReporter.Crumb("voz", $"voz nativa: {(_nvIce == null ? "sem servidores TURN do VYRON (usa os do LiveKit)" : JsonNode.Parse(_nvIce)!.AsArray().Count + " servidores ICE do VYRON")}");
        try { ok = await Vyron.NativeVoice.VyronCore.ConnectAsync(this, _info.Url!, _info.Token!, muted, _nvIce); }
        catch (Exception ex) { ok = false; ErrorReporter.Crumb("voz", "voz nativa: motor indisponível: " + ex.Message); }
        if (!ok && !_closed) NativeVoiceFailed("o motor não começou a entrar");
    }

    void NativeVoiceFailed(string why)
    {
        if (_closed) return;
        ErrorReporter.Report("livekit", "Voz nativa (teste) não entrou: " + why, kind: "Conexão");
        ConnectFailed?.Invoke("Voz nativa (teste): " + why);
    }

    // ── v7.92 (Etapa 5): câmera pelo motor ──
    Vyron.NativeVoice.CameraCapture? _nvCam;
    bool _nvCamOpening;

    async void StartNativeCamera()
    {
        if (_nvCam != null || _nvCamOpening) { Post(new { type = "nativeCamState", on = _nvCam != null }); return; }
        if (!_nvUp) { Post(new { type = "nativeCamState", on = false, error = "a voz ainda está conectando" }); return; }
        _nvCamOpening = true;
        Vyron.NativeVoice.CameraCapture? cap = null; string? err = null;
        try { cap = await Task.Run(Vyron.NativeVoice.CameraCapture.Open); }   // abrir a câmera pode demorar ~1 s
        catch (Exception ex) { err = ex.Message; }
        _nvCamOpening = false;
        if (cap == null || _closed || !_nvUp)
        {
            cap?.Dispose();
            if (!_closed) { ErrorReporter.Crumb("voz", "voz nativa: câmera não abriu: " + (err ?? "a voz caiu")); Post(new { type = "nativeCamState", on = false, error = err ?? "a voz caiu" }); }
            return;
        }
        if (!Vyron.NativeVoice.VyronCore.CameraStart(cap.Width, cap.Height, cap.Fps))
        {
            cap.Dispose();
            Post(new { type = "nativeCamState", on = false, error = "a voz não está na sala" });
            return;
        }
        _nvCam = cap;
        cap.Failed += why => { try { BeginInvoke(() => { if (ReferenceEquals(_nvCam, cap)) StopNativeCamera(why); }); } catch { } };
        cap.Start();
        ErrorReporter.Crumb("voz", $"voz nativa: câmera aberta ({cap.Name}, {cap.Width}×{cap.Height} a {cap.Fps})");
    }

    void StopNativeCamera(string? error = null)
    {
        var cap = _nvCam;
        _nvCam = null;
        if (cap != null)
        {
            Vyron.NativeVoice.VyronCore.CameraStop();
            _ = Task.Run(cap.Dispose);   // fecha a câmera fora da thread da janela
        }
        if (!_closed) Post(new { type = "nativeCamState", on = false, error });
    }

    void OnNativeVoice(JsonNode n)   // thread do motor
    {
        if (_closed || IsDisposed || !ReferenceEquals(Vyron.NativeVoice.VyronCore.Owner, this)) return;
        try { BeginInvoke(() => HandleNativeVoice(n)); } catch { }
    }

    void HandleNativeVoice(JsonNode n)
    {
        if (_closed) return;
        switch ((string?)n["t"])
        {
            case "connected":
                _nvUp = true;
                ErrorReporter.Crumb("voz", $"voz nativa: conectado em {(long?)n["ms"]} ms");
                ApplyNativeMic();
                foreach (var id in _nvOff) Vyron.NativeVoice.VyronCore.SetUserEnabled(id, false);
                if (_nvVol != null) Vyron.NativeVoice.VyronCore.SetVolumes(_nvVol);
                ApplyNativeDevices();
                if (_nvRetrying) { _nvRetrying = false; _nvTries = 0; Post(new { type = "nativeLink", up = true }); ErrorReporter.Crumb("voz", "voz nativa: voltou"); }
                break;
            case "error":
                if (_nvRetrying) { _ = NativeRetry((string?)n["msg"] ?? "erro desconhecido"); break; }
                NativeVoiceFailed((string?)n["msg"] ?? "erro desconhecido");
                break;
            // a rede piscou: o próprio motor está voltando (a sala continua; só o aviso na página)
            case "reconnecting": ErrorReporter.Crumb("voz", "voz nativa: reconectando"); Post(new { type = "nativeLink", up = false, text = "Reconectando a voz..." }); break;
            case "reconnected": ErrorReporter.Crumb("voz", "voz nativa: reconectado"); Post(new { type = "nativeLink", up = true }); break;
            case "disconnected":
            {
                var reason = (string?)n["reason"];
                if (reason is "saiu" or null) break;
                _nvUp = false;
                StopNativeCamera();   // a câmera do motor caiu junto (ligue de novo quando a voz voltar)
                SyncNativePc();
                int code = (int?)n["code"] ?? 0;
                if (code == 2)   // a mesma conta entrou nesta sala em outro aparelho: não é queda, não volta sozinho
                {
                    ErrorReporter.Crumb("livekit", "voz nativa: a mesma conta entrou nesta sala em outro aparelho");
                    if (Dropped != null) Dropped.Invoke(ElsewhereReason);
                    break;
                }
                if (code == 4)   // removido pelo servidor (moderação): o aviso chega pelo tempo real e fecha a sala
                {
                    ErrorReporter.Crumb("livekit", "voz nativa: removido da sala pelo servidor");
                    Dropped?.Invoke("removido pelo servidor");
                    break;
                }
                ErrorReporter.Report("livekit", "Voz nativa caiu: " + reason, kind: "Queda");
                _ = NativeRetry(reason);
                break;
            }
            case "mic": ErrorReporter.Crumb("voz", (bool?)n["capturing"] == true ? "voz nativa: microfone ligado" : "voz nativa: microfone parado (mudo)"); break;
            case "warn": case "fault": ErrorReporter.Crumb("voz", "voz nativa: " + (string?)n["msg"]); break;
            case "pcnap": NativePcNap(); break;   // v7.92: nada vaza do som do PC (fone): para a captura por 10 min
            case "camera":   // v7.92 (Etapa 5): a câmera pelo motor entrou no ar / parou
                if ((bool?)n["on"] == true)
                {
                    ErrorReporter.Crumb("livekit", $"câmera pelo motor no ar ({(int?)n["w"]}×{(int?)n["h"]} a {(int?)n["fps"]} quadros, {_nvCam?.Name})");
                    Post(new { type = "nativeCamState", on = _nvCam != null });
                }
                else if (n["error"] is JsonNode cerr)
                {
                    ErrorReporter.Crumb("livekit", "câmera pelo motor não publicou: " + (string?)cerr);
                    StopNativeCamera((string?)cerr);
                }
                else ErrorReporter.Crumb("livekit", $"câmera pelo motor parou ({(long?)n["frames"]} quadros enviados)");
                break;
            case "screenaudio":   // v7.92 (Etapa 2): o som da tela pelo motor entrou no ar / parou
                if ((bool?)n["on"] == true) ErrorReporter.Crumb("livekit", $"som da tela pelo motor no ar ({(int?)n["rate"]} Hz)");
                else if (n["error"] is JsonNode err)
                {
                    ErrorReporter.Crumb("livekit", "som da tela pelo motor não publicou: " + (string?)err);
                    StopScreenAudio();
                    Post(new { type = "screenAudioFailed", message = "Não foi possível transmitir o som do PC: " + (string?)err });
                }
                else ErrorReporter.Crumb("livekit", $"som da tela pelo motor parou (~{(long?)n["secs"]} s enviados, pico {(int?)n["peak"]}, nível na fonte {(double?)n["srcDb"]} dB)");
                break;
            case "talk":   // v7.92: o motor já manda quem fala (medido na hora, mesma regra da página)
            {
                var ids = (n["ids"] as JsonArray)?.Select(x => (string?)x ?? "").Where(x => x.Length > 0).ToArray() ?? Array.Empty<string>();
                Post(new { type = "nativeTalk", ids });
                break;
            }
            case "levels":   // motor antigo (nível do servidor)
            {
                // quem passa de ~-28 dB está falando (o anel segura um pouco na página)
                var ids = (n["l"] as JsonObject)?.Where(kv => ((float?)kv.Value ?? 0) > 0.04f).Select(kv => kv.Key).OrderBy(x => x, StringComparer.Ordinal).ToArray() ?? Array.Empty<string>();
                long sig = string.Join("|", ids).GetHashCode();
                if (sig == _nvTalkSig) break;
                _nvTalkSig = sig;
                Post(new { type = "nativeTalk", ids });
                break;
            }
        }
    }

    void ApplyNativeMic()
    {
        if (!_nvUp) return;   // ainda entrando: vale quando conectar
        Vyron.NativeVoice.VyronCore.SetDeaf(_nvDeaf);
        Vyron.NativeVoice.VyronCore.SetMicMuted(!_nvMicOpen);
        // para o suporte: quanto o tratamento do microfone já trabalhou (trechos de 10 ms: total, pela IA, cortados)
        if (!_nvMicOpen) ErrorReporter.Crumb("voz", "voz nativa: tratamento do microfone " + Vyron.NativeVoice.VyronCore.AudioStats());
        SyncNativePc();
    }

    // ── v7.92: anti-vazamento do som do PC na voz nativa ──
    // Mesmo comportamento da página: o som do PC (tudo menos o VYRON) só é capturado com o microfone aberto e a opção
    // ligada; o motor tira do microfone o que vazou dele. Sem vazamento por ~60 s com som tocando (fone): para 10 min.
    ProcessLoopbackCapture? _nvPc;
    /// v7.92: vale para o app todo (era por sala: cada entrada media de novo por um minuto ou mais, com o cancelador
    /// gastando ~5% de um núcleo, mesmo de fone)
    static DateTime _nvPcNapUntil = DateTime.MinValue;

    void SyncNativePc()
    {
        bool want = _nv && _nvUp && !_closed && _nvMicOpen && !_nvDeaf && AppSettings.Current.PcEchoCancel
                    && ProcessLoopbackCapture.IsSupported && DateTime.UtcNow >= _nvPcNapUntil;
        if (_nv) Vyron.NativeVoice.VyronCore.SetPcEcho(want);
        if (!want)
        {
            var old = _nvPc; _nvPc = null;
            if (old != null) { _ = Task.Run(old.Dispose); ErrorReporter.Crumb("voz", "voz nativa: anti-vazamento parado"); }   // parar espera a thread: fora da interface
            return;
        }
        if (_nvPc != null) return;
        var cap = new ProcessLoopbackCapture();
        cap.DataAvailable += (data, rate) =>   // thread de captura → direto para o motor
        {
            if (ReferenceEquals(_nvPc, cap)) Vyron.NativeVoice.VyronCore.PushPc(data, data.Length, rate, ProcessLoopbackCapture.Channels);
        };
        cap.Failed += msg =>
        {
            ErrorReporter.Crumb("voz", "voz nativa: som do PC não capturado: " + msg);
            try { BeginInvoke(() => { if (ReferenceEquals(_nvPc, cap)) { _nvPcNapUntil = DateTime.UtcNow.AddMinutes(10); SyncNativePc(); } }); } catch { }
        };
        _nvPc = cap;
        cap.StartExcludingSelf();
        ErrorReporter.Crumb("voz", "voz nativa: anti-vazamento ligado (som do PC como referência)");
    }

    async void NativePcNap()
    {
        _nvPcNapUntil = DateTime.UtcNow.AddMinutes(10);
        ErrorReporter.Crumb("voz", "voz nativa: o som do PC não vaza no microfone (fone?) — anti-vazamento pausado por 10 min " + Vyron.NativeVoice.VyronCore.AudioStats());
        SyncNativePc();
        await Task.Delay(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1));
        if (!_closed && !IsDisposed) SyncNativePc();
    }

    /// <summary>O microfone e a saída escolhidos no app (pelo nome do Windows); sem escolha = o padrão do Windows.</summary>
    void ApplyNativeDevices()
    {
        var s = AppSettings.Current;
        string mic = P2PCallForm.DeviceName(TXMediaDeviceType.TXMediaDeviceTypeMic, s.MicDevice) ?? "";
        string spk = P2PCallForm.DeviceName(TXMediaDeviceType.TXMediaDeviceTypeSpeaker, s.SpeakerDevice) ?? "";
        if (mic.Length == 0 && spk.Length == 0) return;
        _ = Task.Run(() =>
        {
            try
            {
                if (mic.Length > 0 && Vyron.NativeVoice.VyronCore.DeviceIdByName(true, mic) is { Length: > 0 } m) Vyron.NativeVoice.VyronCore.SetMicDevice(m);
                if (spk.Length > 0 && Vyron.NativeVoice.VyronCore.DeviceIdByName(false, spk) is { Length: > 0 } o) Vyron.NativeVoice.VyronCore.SetSpeakerDevice(o);
            }
            catch (Exception ex) { ErrorReporter.Crumb("voz", "voz nativa: dispositivo: " + ex.Message); }
        });
    }

    // ── v7.92: a voz caiu de vez (o motor desistiu de voltar sozinho) → entra de novo SÓ com o motor ─────────────
    // A página e a sala ficam como estão (antes: a sala inteira fechava e reabria). Mesmo passe de entrada; até 3 tentativas
    // (0,5 s, 2 s, 5 s). Não voltou, ou caiu mais de 3 vezes em 3 minutos → o app faz o caminho de sempre (passe novo, e
    // depois de várias quedas o servidor reserva).
    string? _nvVol;
    string? _nvIce;   // servidores STUN/TURN do VYRON (os mesmos da página), para o motor
    bool _nvRetrying;
    int _nvTries;
    readonly List<DateTime> _nvDrops = new();

    async Task NativeRetry(string why)
    {
        if (_closed || !ReferenceEquals(Vyron.NativeVoice.VyronCore.Owner, this)) return;
        var now = DateTime.UtcNow;
        if (!_nvRetrying) { _nvDrops.RemoveAll(t => (now - t).TotalMinutes > 3); _nvDrops.Add(now); }
        if (++_nvTries > 3 || _nvDrops.Count > 3)
        {
            ErrorReporter.Crumb("voz", $"voz nativa: não voltou sozinha ({why}); a sala entra de novo");
            _nvRetrying = false; _nvTries = 0; _nvDrops.Clear();
            if (Dropped != null) Dropped.Invoke("voz nativa: " + why); else DisconnectRequested?.Invoke();
            return;
        }
        _nvRetrying = true;
        Post(new { type = "nativeLink", up = false, text = "A voz caiu, entrando de novo..." });
        ErrorReporter.Crumb("voz", $"voz nativa: entrando de novo, tentativa {_nvTries} ({why})");
        await Task.Delay(_nvTries switch { 1 => 500, 2 => 2000, _ => 5000 });
        if (_closed || !ReferenceEquals(Vyron.NativeVoice.VyronCore.Owner, this)) return;
        await Vyron.NativeVoice.VyronCore.DisconnectAsync();   // solta a conexão morta (o "saiu" que ela avisa é ignorado)
        if (_closed) return;
        bool ok;
        try { ok = await Vyron.NativeVoice.VyronCore.ConnectAsync(this, _info.Url!, _info.Token!, !_nvMicOpen || _nvDeaf, _nvIce); }
        catch { ok = false; }
        if (!ok && !_closed) await NativeRetry("o motor não começou a entrar");
    }

    void OnNativeVolumes(JsonNode? vol)
    {
        if (vol is not JsonObject) return;
        _nvVol = vol.ToJsonString();
        if (_nvUp) Vyron.NativeVoice.VyronCore.SetVolumes(_nvVol);
    }

    void OnNativeOut(JsonArray? list)
    {
        var now = new HashSet<string>((list ?? new JsonArray()).Select(x => (string?)x ?? "").Where(x => x.Length > 0));
        foreach (var id in now.Except(_nvOff).ToList()) { _nvOff.Add(id); if (_nvUp) Vyron.NativeVoice.VyronCore.SetUserEnabled(id, false); }
        foreach (var id in _nvOff.Except(now).ToList()) { _nvOff.Remove(id); if (_nvUp) Vyron.NativeVoice.VyronCore.SetUserEnabled(id, true); }
    }

    void OnParticipants(JsonArray? list)
    {
        var seen = new HashSet<int>();
        foreach (var p in list ?? new JsonArray())
        {
            var identity = (string?)p?["identity"] ?? "";
            if (MainForm.ParseUserId(identity) is not int uid) continue;
            seen.Add(uid);
            if (!_identities.ContainsKey(uid))
            {
                _identities[uid] = identity;
                // v5.5: volume / silenciar salvos de outras vezes
                if (!_volumes.ContainsKey(uid) && UserAudioPrefs.Volume(uid) is int saved) _volumes[uid] = Math.Clamp(saved, 0, MaxVolume);
                if (UserAudioPrefs.Muted(uid)) _mutedForMe.Add(uid);
                RemoteJoined?.Invoke(identity);
                // o que você escolheu para essa pessoa vale também depois de reconectar
                if (_volumes.TryGetValue(uid, out var v)) Post(new { type = "volume", identity, v });
                if (_mutedForMe.Contains(uid)) Post(new { type = "mutedForMe", identity, on = true });
                if (_peerDeaf.Contains(uid)) Post(new { type = "peerDeaf", identity, on = true });
            }
        }
        foreach (var gone in _identities.Keys.Where(k => !seen.Contains(k)).ToList()) _identities.Remove(gone);
    }

    /// <summary>v5.10: som da tela transmitida — só os programas da janela/monitor escolhido no seletor.</summary>
    void StartScreenAudio(JsonNode? d)
    {
        if (_closed || _screenAudio != null) return;
        if (!ScreenAudioCapture.IsSupported) { Post(new { type = "screenAudioFailed", message = "Transmitir o som do PC precisa do Windows 10 versão 2004 ou mais novo." }); return; }
        var cap = new ScreenAudioCapture();
        if (_nv)   // v7.92 (Etapa 2): na voz nativa o som da tela sai pelo motor, com a identidade da voz
        {
            if (!Vyron.NativeVoice.VyronCore.ScreenAudioStart()) { Post(new { type = "screenAudioFailed", message = "A voz nativa ainda está entrando — tente de novo em instantes." }); cap.Dispose(); return; }
            cap.PcmReady += (data, len, rate) => { if (!_closed && ReferenceEquals(_screenAudio, cap)) Vyron.NativeVoice.VyronCore.ScreenAudioPush(data, len, rate); };
        }
        else cap.PcmReady += (data, len, rate) => { if (!_closed && _ready) WebPcm.Send(_web.CoreWebView2, data, len, rate, Post); };   // v6.12: memória compartilhada
        cap.Failed += msg => { if (!ReferenceEquals(_screenAudio, cap)) return; StopScreenAudio(); Post(new { type = "screenAudioFailed", message = "Não foi possível capturar o som do PC: " + msg }); };
        _screenAudio = cap;
        string surface = (string?)d?["surface"] ?? "", label = (string?)d?["label"] ?? "";
        // v6.57: janela pela tela nativa — o som é só desse programa
        if (long.TryParse((string?)d?["hwnd"], out var hw) && hw != 0)
        {
            cap.StartWindow(new IntPtr(hw));
            ErrorReporter.Crumb("livekit", "som da janela nativa: " + cap.Description);
            return;
        }
        // v6.55: tela nativa — o som é dos programas do monitor transmitido
        if (long.TryParse((string?)d?["hmon"], out var hm) && hm != 0)
        {
            var hmon = new IntPtr(hm);
            cap.StartMonitor(() => ScreenAudioSources.ForMonitorHandle(hmon));
            ErrorReporter.Crumb("livekit", "som da tela nativa: " + cap.Description);
            return;
        }
        int w = (int?)d?["width"] ?? 0, h = (int?)d?["height"] ?? 0;
        if (surface == "window" || label.StartsWith("window:", StringComparison.Ordinal))
        {
            var hwnd = ScreenAudioSources.WindowForDisplayMedia(label);
            if (hwnd != IntPtr.Zero) cap.StartWindow(hwnd); else cap.StartEverythingButSelf();
        }
        else
        {
            var mon = ScreenAudioSources.MonitorForDisplayMedia(label, w, h);
            if (mon != IntPtr.Zero) cap.StartMonitor(() => ScreenAudioSources.ForMonitorHandle(mon)); else cap.StartEverythingButSelf();
        }
        ErrorReporter.Crumb("livekit", "som da tela: " + cap.Description);
    }

    // ── v6.55: tela nativa (placa de vídeo) no botão "Compartilhar tela" ──
    Vyron.NativeShare.NativeScreenShare? _native;

    async Task StartNative()
    {
        if (_closed) return;
        if (_native != null) { _native.Stop(); return; }
        bool plansOn = _info.Ent?.PlansOn == true;
        int nativeMax = _info.Ent?.NativeMax ?? 1440;
        var (maxH, fps) = Vyron.NativeShare.NativeScreenShare.Caps(plansOn, _info.Ent?.MaxQuality, nativeMax);
        string limit = $"até {(maxH >= 2160 ? "4K" : maxH + "p")} e {fps} quadros/s, dentro do que o seu PC aguentar";
        Screen? screen; bool audio; IntPtr hwnd;
        using (var pick = new Vyron.NativeShare.NativeScreenPicker(limit))
        {
            if (pick.ShowModal(TopLevelControl as IWin32Window ?? this) != DialogResult.OK) return;
            screen = pick.Selected; audio = pick.ShareAudio; hwnd = pick.SelectedWindow;
        }
        if (screen == null || _closed) return;
        await Vyron.NativeShare.NativeScreenPicker.RestoreIfMinimized(hwnd);   // v6.58.1: minimizada não tem imagem (ia para o jeito antigo)
        var n = Vyron.NativeShare.NativeScreenShare.Start(_info.ChannelId, screen, audio, plansOn, _info.Ent?.MaxQuality,
            text => { if (!_closed) BeginInvoke(() => Post(new { type = "toast", text })); }, hwnd, nativeMax);   // v6.57: ou só uma janela
        _native = n;
        _nativeRelief = 0;
        n.ReliefChanged += (lv, text) =>   // v7.17.1
        {
            if (_closed || !ReferenceEquals(_native, n)) return;
            int prev = _nativeRelief; _nativeRelief = lv;
            if (text.Length > 0) { ErrorReporter.Crumb("livekit", "escada da tela: " + text); RaiseRelief((lv > prev ? "PC no limite: " : "PC normal: ") + text + "."); }
        };
        Post(new { type = "nativeStarting" });   // v7.03: "carregando" no bloco da sua tela até entrar no ar
        n.Live += text =>
        {
            if (_closed || !ReferenceEquals(_native, n)) return;
            ErrorReporter.Crumb("livekit", "tela nativa no ar: " + text);
            Post(new { type = "nativeShare", on = true, audio = n.ShareAudio, hmon = n.MonitorHandle.ToInt64().ToString(), hwnd = n.Window.ToInt64().ToString() });
        };
        n.Failed += why =>
        {
            if (!ReferenceEquals(_native, n)) return;
            _native = null;
            if (_closed) return;
            ErrorReporter.Crumb("livekit", "tela nativa não começou: " + why);
            Post(new { type = "nativeStartFailed" });   // v7.03
            Post(new { type = "toast", text = "A tela nativa não começou (" + why + ") — usando o navegador interno." });
            Post(new { type = "browserScreen" });
        };
        n.Ended += why =>
        {
            if (!ReferenceEquals(_native, n)) return;
            _native = null;
            if (_closed) return;
            if (_nativeRelief > 0) { _nativeRelief = 0; RaiseRelief(""); }   // v7.17.1
            Post(new { type = "nativeShare", on = false });
            if (why != null) Post(new { type = "toast", text = "A transmissão da tela parou: " + why });
        };
    }

    void StopScreenAudio()
    {
        var cap = _screenAudio; _screenAudio = null;
        cap?.Dispose();
        if (cap != null && _nv) Vyron.NativeVoice.VyronCore.ScreenAudioStop();   // v7.92: despublica o som da tela do motor
    }

    async Task SendAvatar(string identity, string? avatarUrl)
    {
        if (identity.Length == 0) return;
        string? url = avatarUrl;
        if (ResolveUser != null) { try { url = ResolveUser(identity).Avatar ?? url; } catch { } }
        var data = await P2PCallForm.AvatarData(url);
        if (data != null) Post(new { type = "avatar", identity, data });
    }

    // ── configurações de voz ───────────────────────────────────
    static object PageSettings()
    {
        var s = AppSettings.Current;
        return new
        {
            micName = P2PCallForm.DeviceName(TXMediaDeviceType.TXMediaDeviceTypeMic, s.MicDevice),
            speakerName = P2PCallForm.DeviceName(TXMediaDeviceType.TXMediaDeviceTypeSpeaker, s.SpeakerDevice),
            ns = s.NoiseSuppression, aec = s.EchoCancellation, agc = s.AutoGain,
            ai = s.AiNoiseSuppression && WebVendor.HasAi,
            inVol = s.InputVolume, outVol = s.OutputVolume, ptt = s.PushToTalk,
            gate = s.NoiseGate, gateAuto = s.NoiseGateAuto, gateDb = s.NoiseGateDb,
            pcEcho = s.PcEchoCancel && ProcessLoopbackCapture.IsSupported,                     // v7.37
            strong = s.StrongNoiseSuppression && s.AiNoiseSuppression && WebVendor.HasDeepFilter   // v7.37
        };
    }

    // ── v7.37: som do PC (tudo menos o VYRON) como referência do anti-vazamento ──
    ProcessLoopbackCapture? _pcRef;
    void PcEchoReference(bool on)
    {
        if (!on || _closed || !ProcessLoopbackCapture.IsSupported) { var old = _pcRef; _pcRef = null; old?.Dispose(); return; }
        if (_pcRef != null) return;
        var cap = new ProcessLoopbackCapture();
        cap.DataAvailable += (data, rate) =>
        {
            if (_closed || !ReferenceEquals(_pcRef, cap)) return;
            var copy = data;   // a captura entrega um bloco novo a cada vez
            try { BeginInvoke(() => { if (!_closed && _ready && ReferenceEquals(_pcRef, cap)) WebPcm.Send(_web.CoreWebView2, copy, copy.Length, rate, Post, "aecref"); }); } catch { }
        };
        cap.Failed += msg => { ErrorReporter.Crumb("livekit", "anti-vazamento: som do PC não capturado: " + msg); if (ReferenceEquals(_pcRef, cap)) BeginInvoke(() => PcEchoReference(false)); };
        _pcRef = cap;
        cap.StartExcludingSelf();
        ErrorReporter.Crumb("livekit", "anti-vazamento ligado (som do PC como referência)");
    }

    void OnSettingsChanged()
    {
        if (IsDisposed) return;
        void apply()
        {
            Post(new { type = "settings", settings = PageSettings() }); ApplyPtt();
            Post(new { type = "calm", on = Motion.Reduced });   // v7.92: Reduzir animações na hora
            if (_nv) { Vyron.NativeVoice.VyronCore.SetAudio(AppSettings.Current); SyncNativePc(); }   // v7.92: IA, corte, volume e anti-vazamento na hora
        }
        if (InvokeRequired) BeginInvoke(apply); else apply();
    }

    void ApplyPtt()
    {
        _pttOpen = false; _pttUp = DateTime.MinValue;
        if (AppSettings.Current.PushToTalk) _pttTimer.Start(); else _pttTimer.Stop();
        Post(new { type = "ptt", open = false });
    }

    void PushToTalkTick()
    {
        var s = AppSettings.Current;
        if (!s.PushToTalk) return;
        bool down = (GetAsyncKeyState(s.PushToTalkKey) & 0x8000) != 0;
        if (down)
        {
            _pttUp = DateTime.MinValue;
            if (!_pttOpen) { _pttOpen = true; Post(new { type = "ptt", open = true }); }
        }
        else if (_pttOpen)
        {
            if (_pttUp == DateTime.MinValue) _pttUp = DateTime.UtcNow;
            else if ((DateTime.UtcNow - _pttUp).TotalMilliseconds >= s.PushToTalkReleaseMs) { _pttOpen = false; _pttUp = DateTime.MinValue; Post(new { type = "ptt", open = false }); }
        }
    }

    // ── ICallSurface ───────────────────────────────────────────
    public void SetMicMuted(bool muted) => Post(new { type = "mute", muted });
    public void SetDeafened(bool deafened) => Post(new { type = "deafen", deaf = deafened });
    public void Disconnect() { Shutdown(); if (!IsDisposed) Close(); }

    // ── IServerRoom ────────────────────────────────────────────
    public bool HasUser(int userId) => _identities.ContainsKey(userId);
    public bool IsMutedForMe(int userId) => _mutedForMe.Contains(userId);
    public void SetMutedForMe(int userId, bool mute)
    {
        if (mute) _mutedForMe.Add(userId); else _mutedForMe.Remove(userId);
        UserAudioPrefs.SetMuted(userId, mute);   // v5.5
        if (_identities.TryGetValue(userId, out var identity)) Post(new { type = "mutedForMe", identity, on = mute });
    }
    /// <summary>v5.0.1: no servidor próprio o volume passa por um amplificador (até 200%).</summary>
    public int MaxVolume => 200;
    public int VolumeFor(int userId) => _volumes.TryGetValue(userId, out var v) ? v : 100;
    public void SetVolumeFor(int userId, int volume)
    {
        _volumes[userId] = Math.Clamp(volume, 0, MaxVolume);
        UserAudioPrefs.SetVolume(userId, _volumes[userId]);   // v5.5
        if (_identities.TryGetValue(userId, out var identity)) Post(new { type = "volume", identity, v = _volumes[userId] });
    }
    public void SetServerModeration(bool mute, bool deaf, string by)
    {
        bool changed = mute != _serverMute || deaf != _serverDeaf;
        _serverMute = mute; _serverDeaf = deaf;
        var who = string.IsNullOrWhiteSpace(by) ? "um moderador" : by;
        // sem "por quem" = o servidor só repetiu o estado ao (re)entrar na sala: não precisa avisar de novo
        string? note = !changed || string.IsNullOrWhiteSpace(by) ? null : deaf ? $"Você foi ensurdecido no servidor por {who}" : mute ? $"Você foi silenciado no servidor por {who}" : "Um moderador liberou sua voz";
        Post(new { type = "serverMod", mute, deaf, note });
    }
    public void SetUserDeafened(int userId, bool deafened)
    {
        if (deafened) _peerDeaf.Add(userId); else _peerDeaf.Remove(userId);
        if (_identities.TryGetValue(userId, out var identity)) Post(new { type = "peerDeaf", identity, on = deafened });
    }
    /// <summary>No servidor próprio cada sala é isolada pelo passe de entrada: ninguém de outra sala chega aqui.</summary>
    public void RecheckForeign() { }

    void Shutdown()
    {
        if (_closed) return;
        _closed = true;
        PhoneCamDialog.TargetGone(this);   // v6.31
        GameDetector.Changed -= OnGameChanged;   // v6.40
        AppSettings.Changed -= OnSettingsChanged;
        if (_host != null && !ReferenceEquals(_host, this)) _host.Resize -= OnHostResize;   // v7.92
        _pttTimer.Stop();
        _dragTimer.Stop();   // v6.6
        StopScreenAudio();   // v5.10
        PcEchoReference(false);   // v7.37
        if (ReferenceEquals(_native, Vyron.NativeShare.NativeScreenShare.Current)) Vyron.NativeShare.NativeScreenShare.StopCurrent();   // v6.55
        if (_nv)   // v7.92: o motor sai em segundo plano (a próxima sala espera ele terminar)
        {
            StopNativeCamera();   // v7.92 (Etapa 5)
            Vyron.NativeVoice.VyronCore.Event -= OnNativeVoice;
            _nvUp = false;
            SyncNativePc();   // para a captura do som do PC
            if (ReferenceEquals(Vyron.NativeVoice.VyronCore.Owner, this)) _ = Vyron.NativeVoice.VyronCore.DisconnectAsync();
        }
        try { _web.CoreWebView2?.PostWebMessageAsJson("{\"type\":\"leave\"}"); } catch { }
        try { _web.CoreWebView2?.Navigate("about:blank"); } catch { }   // solta o microfone na hora
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { Shutdown(); _pttTimer.Dispose(); _web.Dispose(); }
        base.Dispose(disposing);
    }
}
