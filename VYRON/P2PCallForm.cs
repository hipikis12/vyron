using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using trtc;

namespace Vyron;

/// <summary>Quem está na chamada de DM e os servidores ICE (STUN/TURN) vindos do servidor.</summary>
internal sealed record P2PCallOptions(long ConversationId, int MyId, string MyName, string? MyAvatar,
    int PeerId, string PeerName, string? PeerAvatar, string IceJson, bool Muted, bool Deafened, bool RelayOnly = false);

/// <summary>
/// v4.1 — Chamada de DM em P2P (WebRTC dentro do WebView2, Web/call.html).
/// Áudio, câmera e tela vão direto entre os dois computadores; o servidor só repassa os sinais (SignalR)
/// e, se a conexão direta não fechar, o TURN da VPS retransmite. Sem custo por minuto.
/// Usa as Configurações de voz (microfone, alto-falante, volumes, anti-ruído, anti-eco, ganho e pressionar para falar).
/// </summary>
internal sealed class P2PCallForm : Form, ICallSurface, IPhoneCamTarget, IVoiceRelief
{
    const string PageHost = "call.vyron.example";
    readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.Black };
    readonly Label _fallback = new() { Dock = DockStyle.Fill, Visible = false, TextAlign = ContentAlignment.MiddleCenter, ForeColor = ModernTheme.Muted, BackColor = Color.Black };
    readonly P2PCallOptions _o;
    readonly Func<string, string, Task> _send;          // (kind, payload) → hub.CallSignal
    readonly Queue<string> _pending = new();
    readonly System.Windows.Forms.Timer _pttTimer = new() { Interval = 20 };
    Task _sendChain = Task.CompletedTask;               // sinais saem na ordem (oferta antes dos candidatos ICE)
    // v4.2: som do PC na transmissão de tela (sem o som do próprio VYRON)
    ScreenAudioCapture? _capture;   // v5.10: só o som da janela/monitor escolhido
    bool _ready, _closed, _pttOpen;
    DateTime _pttUp = DateTime.MinValue;

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetAsyncKeyState")] static extern short GetAsyncKeyState(int vKey);

    public long ConversationId => _o.ConversationId;

    public event Action? DisconnectRequested;
    public event Action<bool>? MicStateChanged;
    public event Action<string>? RemoteJoined;
    public event Action<bool, bool>? MediaStateChanged;
#pragma warning disable CS0067   // a janela principal só usa o "falando" das salas de servidor; a chamada mostra o anel na própria página
    public event Action<IReadOnlyCollection<string>>? SpeakingChanged;
#pragma warning restore CS0067

    public P2PCallForm(P2PCallOptions options, Func<string, string, Task> send)
    {
        _o = options; _send = send;
        Text = $"{options.PeerName} • VYRON"; BackColor = Color.Black;
        _fallback.Font = ModernTheme.F(11f);
        Controls.Add(_web); Controls.Add(_fallback);
        _pttTimer.Tick += (_, _) => PushToTalkTick();
        AppSettings.Changed += OnSettingsChanged;
        HandleCreated += async (_, _) => await InitAsync();
        FormClosing += (_, _) => Shutdown();
    }

    // ── WebView2 ───────────────────────────────────────────────
    static string CallDir()
    {
        var dir = MessageView.WebDir();   // mesma pasta da página do chat
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("call.html")
            ?? throw new InvalidOperationException("Recurso call.html não encontrado no executável.");
        using var r = new StreamReader(s, Encoding.UTF8);
        var html = MessageView.Themed(MessageView.WithPhoneCam(r.ReadToEnd()));
        var path = Path.Combine(dir, "call.html");
        try { if (!File.Exists(path) || File.ReadAllText(path, Encoding.UTF8) != html) File.WriteAllText(path, html, Encoding.UTF8); }
        catch (IOException) { }
        return dir;
    }

    async Task InitAsync()
    {
        try
        {
            if (AppSettings.Current.AiNoiseSuppression) await WebVendor.EnsureAsync(needLiveKit: false);   // v5.0: RNNoise (opcional)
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
            core.SetVirtualHostNameToFolderMapping(PageHost, CallDir(), CoreWebView2HostResourceAccessKind.Deny);
            // microfone, câmera e tela só para a página da chamada (sem perguntar: quem pediu foi você, no botão)
            core.PermissionRequested += (_, e) =>
            {
                bool ours = e.Uri.StartsWith($"https://{PageHost}/", StringComparison.OrdinalIgnoreCase);
                e.State = ours && (e.PermissionKind is CoreWebView2PermissionKind.Microphone or CoreWebView2PermissionKind.Camera or CoreWebView2PermissionKind.Autoplay)
                    ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
                e.Handled = true;
            };
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.NavigationStarting += (_, e) =>
            {
                if (e.Uri.StartsWith($"https://{PageHost}/", StringComparison.OrdinalIgnoreCase) || (_closed && e.Uri == "about:blank")) return;
                e.Cancel = true;
            };
            core.WebMessageReceived += OnWebMessage;
            core.Navigate($"https://{PageHost}/call.html");
        }
        catch (Exception ex)
        {
            _web.Visible = false;
            _fallback.Text = "Não foi possível iniciar a chamada.\nInstale o Microsoft Edge WebView2 Runtime e tente de novo.\n\n" + ex.Message;
            _fallback.Visible = true;
        }
    }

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
                case "ready": await SendInit(); break;
                case "signal": Send((string?)d!["kind"] ?? "", (string?)d["payload"] ?? ""); break;
                case "remoteJoined": RemoteJoined?.Invoke(_o.PeerName); break;
                case "mic": MicStateChanged?.Invoke((bool?)d!["muted"] == true || (bool?)d["deaf"] == true); break;
                case "media":
                    MediaStateChanged?.Invoke((bool?)d!["video"] == true, (bool?)d["screen"] == true);
                    if ((bool?)d["screen"] == true) ScreenAudioSources.HideShareBarSoon();   // v5.11.1: sem a barrinha "Parar compartilhamento / Ocultar"
                    break;
                case "hangup": DisconnectRequested?.Invoke(); break;
                case "phoneAnswer": case "phoneState": PhoneCamDialog.FromPage(this, d!); break;   // v6.31
                case "relief": ReliefChanged?.Invoke((int?)d!["level"] ?? 0, (string?)d["text"] ?? ""); break;   // v6.39
                case "screenPicking":   // v6.3: a janela de escolher a tela aparece por cima do app, já na frente
                    { var f = TopLevel ? this : Parent?.FindForm(); if (f != null) { if (f.WindowState == FormWindowState.Minimized) f.WindowState = FormWindowState.Normal; f.Activate(); } _web.Focus(); }
                    break;
                case "screenAudio": if ((bool?)d!["on"] == true) StartSystemAudio(d); else StopSystemAudio(); break;
                case "screenQuality":   // v5.6: escolheu outra qualidade no botão ao lado da tela → salva e devolve à página
                {
                    var q = ScreenQuality.Get((string?)d!["id"]);
                    if (AppSettings.Current.ScreenQuality != q.Id) { var st = AppSettings.Current.Clone(); st.ScreenQuality = q.Id; AppSettings.Save(st); }
                    break;
                }
                case "jsError": ErrorReporter.FromPage("call.html", d!); break;   // v5.6
            }
        }
        catch { }
    }

    void Send(string kind, string payload)
    {
        if (kind.Length == 0) return;
        _sendChain = _sendChain.ContinueWith(async _ => { try { await _send(kind, payload); } catch { } }, TaskScheduler.Default).Unwrap();
    }

    async Task SendInit()
    {
        if (_ready) return;
        var me = new { id = _o.MyId, name = _o.MyName, avatar = await AvatarData(_o.MyAvatar), color = Hex(ModernTheme.AvatarColor(_o.MyId)) };
        var peer = new { id = _o.PeerId, name = _o.PeerName, avatar = await AvatarData(_o.PeerAvatar), color = Hex(ModernTheme.AvatarColor(_o.PeerId)) };
        JsonNode? ice = null;
        try { ice = JsonNode.Parse(_o.IceJson)?["iceServers"]; } catch { }
        ice ??= JsonNode.Parse("[{\"urls\":[\"stun:stun.l.google.com:19302\"]}]");
        if (_closed || IsDisposed) return;   // desligou enquanto os avatares baixavam
        _ready = true;
        var init = new JsonObject
        {
            ["type"] = "init",
            ["me"] = JsonSerializer.SerializeToNode(me),
            ["peer"] = JsonSerializer.SerializeToNode(peer),
            ["ice"] = ice?.DeepClone(),
            ["settings"] = JsonSerializer.SerializeToNode(PageSettings()),
            ["muted"] = _o.Muted || _o.Deafened,
            ["deaf"] = _o.Deafened,
            ["relayOnly"] = _o.RelayOnly,   // v5.2: ocultar o IP (só pelo TURN do servidor)
            ["qualities"] = JsonSerializer.SerializeToNode(ScreenQuality.PageList()),   // v5.6
        };
        try { _web.CoreWebView2.PostWebMessageAsJson(init.ToJsonString()); } catch { }
        while (_pending.Count > 0) { try { _web.CoreWebView2.PostWebMessageAsJson(_pending.Dequeue()); } catch { } }
        ApplyPtt();
    }

    static string Hex(Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";

    static readonly HttpClient Http = NetFix.Client(TimeSpan.FromSeconds(8));
    /// <summary>Avatar como data: URL (a página não acessa a rede; GIF continua animado).</summary>
    internal static async Task<string?> AvatarData(string? url)
    {
        var full = ClientSession.MediaUrl(url);
        if (string.IsNullOrWhiteSpace(full)) return null;
        try
        {
            using var r = await Http.GetAsync(full);
            if (!r.IsSuccessStatusCode) return null;
            var bytes = await r.Content.ReadAsByteArrayAsync();
            if (bytes.Length > 8 * 1024 * 1024) return null;
            var type = r.Content.Headers.ContentType?.MediaType ?? "image/png";
            return $"data:{type};base64,{Convert.ToBase64String(bytes)}";
        }
        catch { return null; }
    }

    // ── configurações de voz ───────────────────────────────────
    /// <summary>As Configurações guardam o id do dispositivo do TRTC; a página procura pelo nome.</summary>
    internal static string DeviceName(TXMediaDeviceType type, string id)
    {
        if (string.IsNullOrEmpty(id)) return "";
        try
        {
            var list = TrtcEngine.Cloud?.getDeviceManager()?.getDevicesList(type);
            var d = list?.FirstOrDefault(x => x.devicePID == id);
            return d?.deviceName ?? "";
        }
        catch { return ""; }
    }

    static object PageSettings()
    {
        var s = AppSettings.Current;
        return new
        {
            micName = DeviceName(TXMediaDeviceType.TXMediaDeviceTypeMic, s.MicDevice),
            speakerName = DeviceName(TXMediaDeviceType.TXMediaDeviceTypeSpeaker, s.SpeakerDevice),
            ns = s.NoiseSuppression, aec = s.EchoCancellation, agc = s.AutoGain,
            ai = s.AiNoiseSuppression && WebVendor.HasAi,   // v5.0
            inVol = s.InputVolume, outVol = s.OutputVolume, ptt = s.PushToTalk,
            gate = s.NoiseGate, gateAuto = s.NoiseGateAuto, gateDb = s.NoiseGateDb, screenAudio = s.ShareScreenAudio,   // v4.2
            quality = ScreenQuality.Get(s.ScreenQuality).ToPage()   // v5.6
        };
    }

    void OnSettingsChanged()
    {
        if (IsDisposed) return;
        void apply() { Post(new { type = "settings", settings = PageSettings() }); ApplyPtt(); }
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

    // ── v4.2: som do PC na transmissão ─────────────────────────
    /// <summary>
    /// v5.10: o som vai só da fonte escolhida no seletor: janela = só o programa dela; tela inteira = só os programas
    /// com janela naquele monitor. Sem saber a fonte, tudo menos o VYRON (a voz da chamada não volta).
    /// </summary>
    void StartSystemAudio(JsonNode? d)
    {
        if (_capture != null || _closed) return;
        if (!ScreenAudioCapture.IsSupported)
        {
            Post(new { type = "screenAudioFailed", message = "Transmitir o som do PC precisa do Windows 10 versão 2004 ou mais novo." });
            return;
        }
        var cap = new ScreenAudioCapture();
        cap.PcmReady += (data, len, rate) => { if (!_closed && _ready) WebPcm.Send(_web.CoreWebView2, data, len, rate, Post); };   // v6.12: memória compartilhada
        cap.Failed += msg => { if (!ReferenceEquals(_capture, cap)) return; StopSystemAudio(); Post(new { type = "screenAudioFailed", message = "Não foi possível capturar o som do PC: " + msg }); };
        _capture = cap;
        string surface = (string?)d?["surface"] ?? "", label = (string?)d?["label"] ?? "";
        int w = (int?)d?["width"] ?? 0, h = (int?)d?["height"] ?? 0;
        if (surface == "window" || label.StartsWith("window:", StringComparison.Ordinal))
        {
            var hwnd = ScreenAudioSources.WindowForDisplayMedia(label);
            if (hwnd != IntPtr.Zero) cap.StartWindow(hwnd); else cap.StartEverythingButSelf();
        }
        else if (surface == "monitor" || label.StartsWith("screen:", StringComparison.Ordinal))
        {
            var mon = ScreenAudioSources.MonitorForDisplayMedia(label, w, h);
            if (mon != IntPtr.Zero) cap.StartMonitor(() => ScreenAudioSources.ForMonitorHandle(mon)); else cap.StartEverythingButSelf();
        }
        else cap.StartEverythingButSelf();
        ErrorReporter.Crumb("chamada", "som da tela: " + cap.Description);
    }

    void StopSystemAudio()
    {
        var cap = _capture; _capture = null;
        cap?.Dispose();
    }

    // ── chamados pela janela principal ─────────────────────────
    /// <summary>Sinal vindo do outro lado (pelo servidor).</summary>
    public void Receive(string kind, string payload) => Post(new { type = "signal", kind, payload });
    // v6.31: celular como câmera (a página troca a câmera do PC pela imagem do celular)
    public string? PhoneCamCheck() => _closed ? "A chamada já terminou." : !_ready ? "A chamada ainda está abrindo. Tente de novo em alguns segundos." : null;
    public void PhoneCamPost(object message) => Post(message);
    // v6.39: escada para proteger a voz (Web/relief.js)
    public void Relieve() => Post(new { type = "relieve" });
    public void RestoreQuality() => Post(new { type = "reliefRestore" });
    public void Recover() => Post(new { type = "reliefUp" });             // v6.41
    public void SetHotNow(bool on) => Post(new { type = "hotState", on });  // v6.41: o aviso para a outra pessoa
    public event Action<int, string>? ReliefChanged;

    public void SetMicMuted(bool muted) => Post(new { type = "mute", muted });
    public void SetDeafened(bool deafened) => Post(new { type = "deafen", deaf = deafened });

    public void Disconnect() { Shutdown(); if (!IsDisposed) Close(); }

    void Shutdown()
    {
        if (_closed) return;
        _closed = true;
        PhoneCamDialog.TargetGone(this);   // v6.31
        AppSettings.Changed -= OnSettingsChanged;
        _pttTimer.Stop();
        StopSystemAudio();
        // avisa o outro lado direto pelo servidor (a página pode não ter tempo de mandar)
        Send("bye", "{\"sid\":\"\"}");
        try { _web.CoreWebView2?.PostWebMessageAsJson("{\"type\":\"leave\"}"); } catch { }
        try { _web.CoreWebView2?.Navigate("about:blank"); } catch { }   // solta microfone e câmera na hora
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { Shutdown(); _pttTimer.Dispose(); _web.Dispose(); }
        base.Dispose(disposing);
    }
}
