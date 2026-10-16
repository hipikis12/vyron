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

/// <summary>
/// v5.2 — Som das telas transmitidas nas salas em modo vídeo (Tencent), separado da voz.
/// O vídeo da tela continua no Tencent; o som vai por uma sala paralela no servidor próprio (LiveKit, Web/screenaudio.html):
///  • quem transmite manda o som do PC (sem o VYRON) — silenciar o microfone não corta a transmissão;
///  • só quem está assistindo aquela tela recebe o som, e ele começa mudo (a pessoa liga no alto-falante sobre a tela).
/// v6.7: se a sala de som cair, o app tenta de novo (o som nunca vai misturado na voz). Só um servidor sem o recurso (404) usa o jeito antigo.
/// </summary>
internal sealed class ScreenAudioLink : IDisposable
{
    const string PageHost = "screenaudio.vyron.example";
    readonly WebView2 _web = new() { Size = new Size(1, 1), Location = new Point(0, 0), TabStop = false };
    readonly Control _host;
    readonly int _channelId;
    readonly Queue<string> _pending = new();
    bool _ready, _closed, _connected;

    /// <summary>v6.7: o servidor não tem a sala de som separada (404) — só aí o som pode ir misturado na voz.</summary>
    public bool Unsupported { get; private set; }
    /// <summary>Conectado à sala do som das telas.</summary>
    public bool Connected => _connected && !_closed;
    /// <summary>(identidade, tem som de tela agora)</summary>
    public event Action<string, bool>? AvailabilityChanged;
    public event Action<string>? Failed;

    public ScreenAudioLink(Control host, int channelId)
    {
        _host = host; _channelId = channelId;
    }

    static readonly HttpClient Http = NetFix.Client(TimeSpan.FromSeconds(10));

    /// <summary>Pede o passe ao servidor e abre a página. false = indisponível (servidor antigo, sem LiveKit...).</summary>
    public async Task<bool> StartAsync()
    {
        JsonNode? info = null;
        for (int attempt = 0; attempt < 3 && info == null && !_closed; attempt++)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, ClientSession.ServerUrl.TrimEnd('/') + $"/api/voice/channels/{_channelId}/screen-audio");
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", ClientSession.Token);
                using var r = await Http.SendAsync(req);
                if (r.StatusCode == System.Net.HttpStatusCode.NotFound) { Unsupported = true; return false; }   // servidor sem o recurso
                if (r.IsSuccessStatusCode) info = JsonNode.Parse(await r.Content.ReadAsStringAsync());
            }
            catch { }
            if (info == null) await Task.Delay(2000);   // talvez a entrada na sala ainda não chegou ao servidor
        }
        if (info == null || _closed) return false;
        if (!await WebVendor.EnsureAsync((string?)info["vendor"])) return false;
        if (_closed || _host.IsDisposed) return false;

        _host.Controls.Add(_web); _web.SendToBack();
        var env = await MessageView.SharedEnvironment();
        await _web.EnsureCoreWebView2Async(env);
        if (_closed) return false;
        var core = _web.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = System.Diagnostics.Debugger.IsAttached;
        core.Settings.AreHostObjectsAllowed = false;
        core.SetVirtualHostNameToFolderMapping(PageHost, PageDir(), CoreWebView2HostResourceAccessKind.Deny);
        core.PermissionRequested += (_, e) =>
        {
            // microfone só para ler os nomes dos alto-falantes (a página solta na hora; nada é enviado)
            e.State = e.Uri.StartsWith($"https://{PageHost}/", StringComparison.OrdinalIgnoreCase) && e.PermissionKind is CoreWebView2PermissionKind.Autoplay or CoreWebView2PermissionKind.Microphone
                ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
            e.Handled = true;
        };
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.NavigationStarting += (_, e) =>
        {
            if (e.Uri.StartsWith($"https://{PageHost}/", StringComparison.OrdinalIgnoreCase) || (_closed && e.Uri == "about:blank")) return;
            e.Cancel = true;
        };
        var init = new JsonObject
        {
            ["type"] = "init", ["url"] = (string?)info["url"], ["token"] = (string?)info["token"],
            ["settings"] = JsonSerializer.SerializeToNode(PageSettings()), ["deaf"] = false
        }.ToJsonString();
        core.WebMessageReceived += (_, e) => OnMessage(e.WebMessageAsJson, init);
        core.Navigate($"https://{PageHost}/screenaudio.html");
        AppSettings.Changed += OnSettingsChanged;
        return true;
    }

    static string PageDir()
    {
        var dir = MessageView.WebDir();
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("screenaudio.html")
            ?? throw new InvalidOperationException("Recurso screenaudio.html não encontrado no executável.");
        using var r = new StreamReader(s, Encoding.UTF8);
        var html = r.ReadToEnd();
        var path = Path.Combine(dir, "screenaudio.html");
        try { if (!File.Exists(path) || File.ReadAllText(path, Encoding.UTF8) != html) File.WriteAllText(path, html, Encoding.UTF8); }
        catch (IOException) { }
        return dir;
    }

    static object PageSettings()
    {
        var s = AppSettings.Current;
        return new { speakerName = P2PCallForm.DeviceName(TXMediaDeviceType.TXMediaDeviceTypeSpeaker, s.SpeakerDevice), outVol = s.OutputVolume };
    }

    void OnSettingsChanged() { if (!_closed) _host.BeginInvoke(() => Post(new { type = "settings", settings = PageSettings() })); }

    void OnMessage(string json, string init)
    {
        try
        {
            var d = JsonNode.Parse(json);
            switch ((string?)d?["type"])
            {
                case "ready":
                    if (_ready || _closed) return;
                    _ready = true;
                    _web.CoreWebView2.PostWebMessageAsJson(init);
                    while (_pending.Count > 0) _web.CoreWebView2.PostWebMessageAsJson(_pending.Dequeue());
                    break;
                case "connected": _connected = true; ErrorReporter.Crumb("som-tela", "conectado"); break;
                case "jsError": ErrorReporter.FromPage("screenaudio.html", d!); break;   // v5.6
                case "disconnected": _connected = false; if (!_closed) Failed?.Invoke("a conexão com o servidor de voz caiu"); break;
                case "available": AvailabilityChanged?.Invoke((string?)d!["identity"] ?? "", (bool?)d["on"] == true); break;
                case "failed": _connected = false; ErrorReporter.Report("som-tela", "Falha na sala do som das telas: " + ((string?)d!["message"] ?? "")); Failed?.Invoke((string?)d!["message"] ?? ""); break;
                case "error": Failed?.Invoke((string?)d!["message"] ?? ""); break;
            }
        }
        catch { }
    }

    void Post(object message)
    {
        if (_closed) return;
        var json = JsonSerializer.Serialize(message);
        try
        {
            if (_ready && _web.CoreWebView2 != null) _web.CoreWebView2.PostWebMessageAsJson(json);
            else _pending.Enqueue(json);
        }
        catch { }
    }

    // ── quem transmite ─────────────────────────────────────────
    ScreenAudioCapture? _capture;

    /// <summary>
    /// Começa a mandar o som da transmissão. <paramref name="start"/> escolhe a fonte na captura
    /// (StartWindow / StartMonitor / StartEverythingButSelf). false = indisponível.
    /// </summary>
    public bool StartPublishing(Action<ScreenAudioCapture> start)
    {
        if (_closed || !ScreenAudioCapture.IsSupported) return false;
        StopCapture();
        var cap = new ScreenAudioCapture();
        cap.PcmReady += (data, len, rate) => { if (!_closed && _ready) WebPcm.Send(_web.CoreWebView2, data, len, rate, Post); };   // v6.12: memória compartilhada
        cap.Failed += msg => { if (!ReferenceEquals(_capture, cap)) return; StopPublishing(); Failed?.Invoke("Não foi possível capturar o som do PC: " + msg); };
        _capture = cap;
        start(cap);
        Post(new { type = "publish", on = true });
        return true;
    }

    /// <summary>De onde está vindo o som agora (para o log).</summary>
    public string PublishingDescription => _capture?.Description ?? "";

    public void StopPublishing()
    {
        StopCapture();
        Post(new { type = "publish", on = false });
    }

    void StopCapture()
    {
        var cap = _capture; _capture = null;
        cap?.Dispose();
    }

    // ── quem assiste ───────────────────────────────────────────
    public void SetWatching(string identity, bool on) => Post(new { type = "watch", identity, on });
    public void SetAudio(string identity, bool muted, int volume) => Post(new { type = "audio", identity, muted, v = volume });
    public void SetDeafened(bool deaf) => Post(new { type = "deaf", on = deaf });

    public void Dispose()
    {
        if (_closed) return;
        _closed = true; _connected = false;
        AppSettings.Changed -= OnSettingsChanged;
        StopCapture();
        try { _web.CoreWebView2?.PostWebMessageAsJson("{\"type\":\"leave\"}"); } catch { }
        try { _web.CoreWebView2?.Navigate("about:blank"); } catch { }
        try { _host.Controls.Remove(_web); } catch { }
        var web = _web;
        try { _host.BeginInvoke(() => { try { web.Dispose(); } catch { } }); } catch { try { web.Dispose(); } catch { } }
    }
}
