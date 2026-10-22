using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Vyron;

/// <summary>
/// v6.61 — "Chat do TikTok": uma janela com a página da sua live (tiktok.com/@perfil/live) que lê os comentários, os
/// presentes e quem começou a seguir (Web/tiktokchat.js roda dentro dela) e passa para o Estúdio.
/// • Navegador separado (perfil "tiktok" só dele): o login do TikTok fica aqui, longe das páginas do VYRON, e as páginas
///   do VYRON não ficam com cookies do TikTok.
/// • Só abre endereços do tiktok.com; janelas novas, downloads e permissões (câmera, microfone, local) são negados.
/// • O som da live é desligado (não volta para o microfone/ao vivo).
/// • Tudo o que a página manda é conferido aqui (tipos, tamanhos, quantidade por segundo) antes de chegar ao Estúdio.
/// Não é um caminho oficial do TikTok: se o TikTok mudar a página, a leitura pode parar — o ao vivo continua normal.
/// </summary>
internal sealed class TikTokChatWindow : Form
{
    static Task<CoreWebView2Environment>? _env;
    readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(18, 18, 18) };
    readonly string _user;
    bool _closing;
    int _second; long _secondStart;
    string _mode = "";

    /// <summary>Comentário, presente ou novo seguidor (já conferido).</summary>
    public event Action<JsonObject>? ChatEvent;
    /// <summary>Situação: "abrindo", "procurando", "login", "eventos", "pagina", "erro", "fechado" + texto para a pessoa.</summary>
    public event Action<string, string>? StatusChanged;

    public static string LogPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VYRON", "tiktok-chat.log");

    /// <summary>O @ do perfil, só com os caracteres que o TikTok aceita (ou null).</summary>
    public static string? CleanUser(string? s)
    {
        s = (s ?? "").Trim();
        var m = Regex.Match(s, @"tiktok\.com/@([A-Za-z0-9._]{2,24})", RegexOptions.IgnoreCase);
        if (m.Success) s = m.Groups[1].Value;
        s = s.TrimStart('@');
        return Regex.IsMatch(s, @"^[A-Za-z0-9._]{2,24}$") ? s : null;
    }

    public TikTokChatWindow(string user)
    {
        _user = user;
        Text = "Chat do TikTok — VYRON (pode deixar atrás das outras janelas)";
        StartPosition = FormStartPosition.Manual;
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        Size = new Size(460, Math.Min(780, area.Height - 40));
        Location = new Point(area.Left + 20, area.Top + 20);
        MinimumSize = new Size(360, 420);
        BackColor = Color.FromArgb(18, 18, 18); ShowInTaskbar = true;
        DarkWindow.Apply(this);
        Controls.Add(_web);
        HandleCreated += async (_, _) => await InitAsync();
    }

    static Task<CoreWebView2Environment> Environment2()
    {
        return _env ??= Create();
        static async Task<CoreWebView2Environment> Create()
        {
            var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VYRON", "WebView2-tiktok");
            Directory.CreateDirectory(data);
            // como as páginas do VYRON: continua lendo com a janela atrás de outras
            var options = new CoreWebView2EnvironmentOptions("--disable-background-timer-throttling --disable-renderer-backgrounding --disable-backgrounding-occluded-windows --disable-features=CalculateNativeWinOcclusion")
            { Language = "pt-BR" };
            return await CoreWebView2Environment.CreateAsync(null, data, options);
        }
    }

    static bool IsTikTok(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https" &&
        (u.Host.Equals("tiktok.com", StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith(".tiktok.com", StringComparison.OrdinalIgnoreCase));

    async Task InitAsync()
    {
        try
        {
            Status("abrindo", "Abrindo a página da sua live…");
            var env = await Environment2();
            await _web.EnsureCoreWebView2Async(env);
            if (_closing) return;
            var core = _web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.IsMuted = true;
            core.PermissionRequested += (_, e) => { e.State = CoreWebView2PermissionState.Deny; e.Handled = true; };
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (IsTikTok(e.Uri)) core.Navigate(e.Uri);   // login do TikTok que abre em outra janela: aqui mesmo
            };
            core.DownloadStarting += (_, e) => { e.Cancel = true; e.Handled = true; };
            core.NavigationStarting += (_, e) => { if (!IsTikTok(e.Uri) && !(_closing && e.Uri == "about:blank")) e.Cancel = true; };
            core.WebMessageReceived += OnMessage;
            await core.AddScriptToExecuteOnDocumentCreatedAsync(Script());
            core.Navigate($"https://www.tiktok.com/@{_user}/live");
            Log($"abrindo @{_user}");
        }
        catch (Exception ex)
        {
            Log("não abriu: " + ex.Message);
            Status("erro", "A janela do chat não abriu: " + ex.Message);
        }
    }

    static string Script()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("tiktokchat.js")
            ?? throw new InvalidOperationException("Recurso tiktokchat.js não encontrado no executável.");
        using var r = new StreamReader(s, Encoding.UTF8);
        return r.ReadToEnd();
    }

    void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_closing || !IsTikTok(e.Source)) return;
        if (e.WebMessageAsJson.Length > 4000) return;
        JsonObject? d;
        try { d = JsonNode.Parse(e.WebMessageAsJson) as JsonObject; } catch { return; }
        if (d == null) return;
        // no máximo 40 por segundo (um ataque de mensagens no chat não trava o Estúdio)
        long now = System.Environment.TickCount64;
        if (now - _secondStart >= 1000) { _secondStart = now; _second = 0; }
        if (++_second > 40) return;
        try
        {
            switch (Str(d, "t", 10))
            {
                case "chat":
                    {
                        var text = Str(d, "text", 300);
                        if (text.Length == 0) return;
                        ChatEvent?.Invoke(new JsonObject { ["kind"] = "chat", ["name"] = Str(d, "name", 40), ["handle"] = Str(d, "handle", 40), ["text"] = text });
                        break;
                    }
                case "gift":
                    ChatEvent?.Invoke(new JsonObject
                    {
                        ["kind"] = "gift", ["name"] = Str(d, "name", 40), ["handle"] = Str(d, "handle", 40), ["gift"] = Str(d, "gift", 40),
                        ["count"] = Math.Clamp(Int(d, "count"), 1, 100000), ["diamonds"] = Math.Clamp(Int(d, "diamonds"), 0, 1000000),
                        ["icon"] = StudioGiftIcons.Allowed(Str(d, "icon", 600)) ? Str(d, "icon", 600) : "",   // v6.71: só endereço de imagem do TikTok
                    });
                    break;
                case "follow":
                    ChatEvent?.Invoke(new JsonObject { ["kind"] = "follow", ["name"] = Str(d, "name", 40), ["handle"] = Str(d, "handle", 40) });
                    break;
                case "status":
                    {
                        var mode = Str(d, "mode", 20);
                        if (mode == _mode) return;
                        _mode = mode;
                        Log("modo: " + mode);
                        switch (mode)
                        {
                            case "eventos": Status(mode, "Lendo o chat da live (comentários, presentes e quem segue)."); break;
                            case "pagina": Status(mode, "Lendo os comentários pela tela da live (os presentes não aparecem por este caminho)."); break;
                            case "login": Status(mode, "Entre na sua conta do TikTok na janela \"Chat do TikTok\"."); break;
                            default: Status("procurando", "Procurando o chat… A live precisa estar no ar. Se pedir, entre na conta do TikTok na janela do chat."); break;
                        }
                        break;
                    }
                case "keys":
                    {
                        // só os nomes dos campos (para ajustar o leitor se o TikTok mudar) — nada do que as pessoas escreveram
                        static string L(JsonNode? n) => n is JsonArray a ? string.Join(",", a.Take(40).Select(x => Regex.Replace((string?)x ?? "", @"[^A-Za-z0-9_]", "")).Where(x => x.Length is > 0 and < 40)) : "";
                        Log($"campos {Str(d, "kind", 10)}: [{L(d["top"])}] user:[{L(d["user"])}] gift:[{L(d["gift"])}]");
                        break;
                    }
                case "stats":
                    Log($"lidos: {Int(d, "chat")} comentários, {Int(d, "gift")} presentes, {Int(d, "follow")} seguidores ({Str(d, "mode", 20)})");
                    break;
            }
        }
        catch { }
    }

    static string Str(JsonObject d, string k, int max)
    {
        string s;
        try { s = d[k] is JsonValue v && v.TryGetValue<string>(out var x) ? x : ""; } catch { s = ""; }
        s = Regex.Replace(s, @"[\u0000-\u001f\u007f‪-‮⁦-⁩]", " ").Trim();   // sem controles nem troca de direção do texto
        return s.Length > max ? s[..max] : s;
    }

    static int Int(JsonObject d, string k)
    {
        try { return d[k] is JsonValue v ? (v.TryGetValue<int>(out var i) ? i : v.TryGetValue<double>(out var f) && double.IsFinite(f) ? (int)Math.Clamp(f, int.MinValue, int.MaxValue) : 0) : 0; } catch { return 0; }
    }

    void Status(string mode, string text) => StatusChanged?.Invoke(mode, text);

    static readonly object LogLock = new();
    static void Log(string line)
    {
        try
        {
            lock (LogLock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                var fi = new FileInfo(LogPath);
                if (fi.Exists && fi.Length > 256 * 1024) File.Delete(LogPath);
                File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}\r\n", Encoding.UTF8);
            }
        }
        catch { }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _closing = true;
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        Log("fechado");
        Status("fechado", "Desligado.");
        try { _web.Dispose(); } catch { }
        base.OnFormClosed(e);
    }
}
