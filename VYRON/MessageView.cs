using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Vyron;

/// <summary>Mensagem pronta para exibição (canal ou DM).</summary>
internal sealed record ViewMessage(long Id, int UserId, string AuthorName, string Username, string AvatarUrl, string Color,
    string Type, string Content, DateTime CreatedAt, AttachmentItem? Attachment,
    // v3.2
    ReplyItem? Reply = null, bool Edited = false, IReadOnlyList<ReactionItem>? Reactions = null, bool CanEdit = false, bool CanDelete = false,
    string ReplyColor = "", string ReplyAvatar = "",
    // v3.3
    bool Pinned = false, bool CanPin = false, int ChannelId = 0,
    // v5.5: mensagem temporária
    DateTime? ExpiresAt = null,
    // v5.7: tópicos (ThreadId = resposta dentro do tópico da mensagem informada) e mensagens de bots/webhooks
    long? ThreadId = null, int ThreadCount = 0, DateTime? ThreadLastAt = null, bool Bot = false,
    // v7.04: itens do Arsenal (moldura, efeito no nome, selo, bolha)
    ItemDeco? Deco = null,
    // v7.31: cartão com botões (loja: produto, ticket, avaliação)
    System.Text.Json.JsonElement? Card = null,
    // v7.64: figurinha
    StickerItem? Sticker = null);

/// <summary>Ajudantes de arquivos de código / tipos de mídia (compartilhados entre canal e DM).</summary>
internal static class CodeFiles
{
    static readonly HashSet<string> Code = new(StringComparer.OrdinalIgnoreCase)
    { ".cs", ".py", ".js", ".ts", ".dart", ".cpp", ".c", ".h", ".hpp", ".java", ".html", ".htm", ".css", ".json", ".sql", ".ps1", ".sh", ".xml", ".yaml", ".yml", ".go", ".rs", ".php", ".rb", ".kt", ".swift" };

    public static bool IsCode(string name) => Code.Contains(Path.GetExtension(name));

    public static string Language(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".cs" => "C#", ".py" => "Python", ".js" => "JavaScript", ".ts" => "TypeScript", ".dart" => "Dart", ".cpp" or ".c" or ".h" or ".hpp" => "C/C++",
        ".java" => "Java", ".html" or ".htm" => "HTML", ".css" => "CSS", ".json" => "JSON", ".sql" => "SQL", ".ps1" => "PowerShell", ".sh" => "Shell",
        ".xml" => "XML", ".yaml" or ".yml" => "YAML", ".go" => "Go", ".rs" => "Rust", ".php" => "PHP", ".rb" => "Ruby", ".kt" => "Kotlin", ".swift" => "Swift", _ => "Código"
    };

    /// <summary>Tipo de mídia efetivo: usa a extensão quando o upload veio como application/octet-stream.</summary>
    public static string ContentType(AttachmentItem a)
    {
        if (!string.IsNullOrWhiteSpace(a.ContentType) && !a.ContentType.Equals("application/octet-stream", StringComparison.OrdinalIgnoreCase)) return a.ContentType;
        return Path.GetExtension(a.OriginalName).ToLowerInvariant() switch
        {
            ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".gif" => "image/gif", ".webp" => "image/webp", ".bmp" => "image/bmp",
            ".mp4" => "video/mp4", ".webm" => "video/webm", ".mov" => "video/quicktime", _ => "application/octet-stream"
        };
    }
}

/// <summary>
/// v2.9 — Lista de mensagens no estilo Discord renderizada num único WebView2 (Web/chat.html).
/// Substitui o FlowLayoutPanel com um controle por mensagem: avatar, agrupamento, separadores de data,
/// linha "NOVO", markdown, realce de código, imagens/vídeos inline, YouTube no clique e convites.
/// Imagens e vídeos dos anexos passam por um proxy local (https://media.trtc.example) que injeta o token.
/// </summary>
internal sealed class MessageView : UserControl
{
    const string PageHost = "chat.trtc.example", MediaHost = "media.trtc.example";
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    static readonly HttpClient Media = NetFix.Client(Timeout.InfiniteTimeSpan, false);
    static Task<CoreWebView2Environment>? _env;
    static string? _webDir;

    readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = ModernTheme.Bg };
    readonly Label _fallback = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = ModernTheme.Muted, BackColor = ModernTheme.Bg, Visible = false };
    readonly ApiClient _api = new();
    readonly Queue<string> _pending = new();
    readonly Dictionary<long, ViewMessage> _messages = new();
    readonly Dictionary<long, AttachmentItem> _attachments = new();
    readonly Dictionary<long, ViewMessage> _side = new();   // v3.6: mensagens mostradas na gaveta lateral
    readonly Dictionary<long, ViewMessage> _thread = new();   // v5.7: respostas do tópico aberto (e a mensagem que abriu)
    long? _threadRoot;
    readonly Dictionary<string, InvitePreviewItem?> _inviteCache = new();
    bool _ready, _initStarted;
    readonly TaskCompletionSource _pageReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>v4.0: a página do chat terminou de carregar (a tela de carregamento espera por isso).</summary>
    public Task PageReady => _pageReady.Task;

    public event Action<long>? LoadOlderRequested;
    public event Action<AttachmentItem>? DownloadRequested;

    public event Action<AttachmentItem>? OpenCodeRequested;
    public event Action<string>? JoinInviteRequested;
    public event Action<int>? UserClicked;
    /// <summary>v7.31: botão de um cartão (loja) — id da mensagem e a ação (buy, sold, close, terms).</summary>
    public event Action<long, string>? CardActionRequested;
    public event Action<string>? MentionClicked;
    public event Action<string>? QuoteRequested;
    public event Action<string>? TypeToComposer;
    // v3.2
    public event Action<ViewMessage>? ReplyRequested;
    public event Action<long, string>? EditRequested;
    public event Action<ViewMessage>? DeleteRequested;
    /// <summary>v6.3: denunciar a mensagem de outra pessoa.</summary>
    public event Action<ViewMessage>? ReportRequested;
    public event Action<ViewMessage>? ConcernRequested;   // v6.3 passo 4
    public event Action<long, string>? ReactRequested;
    // v3.3: arquivos arrastados, Ctrl+V, pular para mensagem, fixadas e painel de resultados
    public event Action<List<string>, bool>? FilesDropped;
    public event Action? PasteRequested;
    public event Action<long>? JumpRequested;
    public event Action? JumpPresentRequested;
    public event Action? OpenPinsRequested;
    public event Action<ViewMessage, bool>? PinRequested;
    public event Action<long, int>? ResultJumpRequested;
    public event Action<long>? UnpinRequested;
    public event Action<int>? ResultsPageRequested;
    /// <summary>v3.6: o usuário fechou a gaveta de busca/fixadas (X ou Esc).</summary>
    public event Action? ResultsClosed;
    // v5.7: tópicos
    public event Action<long>? ThreadRequested;
    public event Action<long, string, long?>? ThreadSendRequested;
    public event Action<long, long>? ThreadOlderRequested;
    public event Action<long>? ThreadClosed;
    /// <summary>v5.7.2: emoji escolhido no seletor aberto pelo botão do campo de mensagem.</summary>
    public event Action<string>? EmojiInsertRequested;
    // v7.68: figurinhas
    public event Action<string>? StickerPicked, StickerSaveRequested, StickerRemoveRequested;
    public event Action<StickerDraft>? StickerCreateRequested;
    /// <summary>v6.21: áudio gravado na página (bytes, tipo, extensão, duração em ms, ondas, temporário).</summary>
    public event Action<byte[], string, string, int, string, bool>? VoiceRecorded;
    public event Action? VoiceCancelled;
    /// <summary>v6.21: aviso curto vindo da página (ex.: "você já ouviu este áudio temporário").</summary>
    public event Action<string>? NoticeRequested;
    /// <summary>Nome a mostrar no "quem reagiu" das reações.</summary>
    public Func<int, string>? NameOf { get; set; }

    public MessageView()
    {
        BackColor = ModernTheme.Bg;
        _fallback.Font = ModernTheme.F(11f);
        Controls.Add(_web); Controls.Add(_fallback);
        HandleCreated += async (_, _) => await InitAsync();
        // v7.92: Reduzir animações vale na hora (antes só ao reabrir o app): a página liga/desliga sem recarregar
        bool calm = Motion.Reduced;
        void onSettings()
        {
            bool now = Motion.Reduced;
            if (IsDisposed || now == calm) return;
            calm = now;
            try { if (InvokeRequired) BeginInvoke(() => Post(new { type = "calm", on = now })); else Post(new { type = "calm", on = now }); } catch { }
        }
        AppSettings.Changed += onSettings;
        Disposed += (_, _) => AppSettings.Changed -= onSettings;
    }

    // ── inicialização do WebView2 ──────────────────────────────
    internal static Task<CoreWebView2Environment> SharedEnvironment()   // v4.1: também usado pela chamada P2P
    {
        return _env ??= Create();
        static async Task<CoreWebView2Environment> Create()
        {
            var data = Path.Combine(AppPaths.LocalAppData, "VYRON", "WebView2");
            Directory.CreateDirectory(data);
            // v4.1: áudio da chamada P2P toca sem precisar de clique (a página é do próprio app)
            // v5.0.1: a sala de voz continua em tempo real mesmo escondida (você no chat de texto): sem "economia" do navegador
            // v6.9: e sem "janela coberta = escondida" (outro programa por cima do VYRON pausava a tela que você assistia)
            var args = "--autoplay-policy=no-user-gesture-required --disable-background-timer-throttling --disable-renderer-backgrounding --disable-backgrounding-occluded-windows" +
                // v7.42: Chromium enxuto — sem os serviços do Edge que o VYRON não usa (tradutor, sincronização, atualização de
                // componentes, autopreenchimento, dicas de otimização, transmitir para TV, verificações em segundo plano):
                // menos processos e memória. As páginas são todas do próprio app.
                " --disable-features=CalculateNativeWinOcclusion,Translate,msEdgeTranslate,OptimizationHints,OptimizationGuideModelDownloading,MediaRouter,AutofillServerCommunication,msSmartScreenProtection,msEdgeShoppingAssistant,msEdgeCollections,AudioServiceOutOfProcess" +
                // v7.92: um processo a menos na lista — o som do navegador embutido roda dentro do processo principal dele.
                // (--in-process-gpu tirava mais um, mas deixava a sala preta: a placa de vídeo continua separada)
                " --disable-background-networking --disable-component-update --disable-sync --disable-default-apps --disable-extensions --no-pings --disable-domain-reliability --disable-client-side-phishing-detection";
            // v6.13: se o DNS do Windows não achar o servidor (ou o de voz), o navegador embutido usa o endereço que o DNS seguro achou
            await NetFix.WaitWarm(TimeSpan.FromSeconds(3), new Uri(ServerConfig.Primary).Host, new Uri(ServerConfig.Media).Host);
            var rules = string.Join(",", NetFix.DohOnlyHosts.Select(h => "MAP " + h.Host + " " + (h.Addr.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? "[" + h.Addr + "]" : h.Addr.ToString())));
            if (rules.Length > 0) args += " --host-resolver-rules=\"" + rules + "\"";
            var options = new CoreWebView2EnvironmentOptions(args);
            options.Language = "pt-BR";
            options.EnableTrackingPrevention = false;   // v7.42: a lista de rastreadores (componente do Edge) não é carregada — as páginas são do app   // v6.3: janelas do próprio navegador (escolher a tela a transmitir) em português
            return await CoreWebView2Environment.CreateAsync(null, data, options);
        }
    }

    internal static string WebDir()
    {
        if (_webDir != null) return _webDir;
        var dir = Path.Combine(AppPaths.LocalAppData, "VYRON", "web");
        Directory.CreateDirectory(dir);
        CopyWebFonts(dir);   // v7.03: Outfit e Unbounded para as páginas do app (servidas pelo mesmo endereço local)
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("chat.html")
            ?? throw new InvalidOperationException("Recurso chat.html não encontrado no executável.");
        using var r = new StreamReader(s, Encoding.UTF8);
        var raw = r.ReadToEnd();
        // v6.21: mensagem de áudio — o mesmo voicemsg.js da versão web, dentro da página (o CSP dela só aceita script embutido)
        using (var vs = Assembly.GetExecutingAssembly().GetManifestResourceStream("voicemsg.js"))
            if (vs != null) { using var vr = new StreamReader(vs, Encoding.UTF8); raw = raw.Replace("<script>/*VYVOICE*/</script>", "<script>\n" + vr.ReadToEnd().Replace("</script", "<\\/script") + "\n</script>"); }
        var html = Themed(WithItems(raw));
        var path = Path.Combine(dir, "chat.html");
        try { if (!File.Exists(path) || File.ReadAllText(path, Encoding.UTF8) != html) File.WriteAllText(path, html, Encoding.UTF8); }
        catch (IOException) { /* outra janela acabou de gravar o mesmo arquivo */ }
        return _webDir = dir;
    }

    /// <summary>v7.04: itens (molduras, efeitos no nome, selos, bolhas, entrada) — o mesmo items.js da versão web, embutido.</summary>
    internal static string WithItems(string html)
    {
        const string slot = "<script>/*VYITEMS*/</script>";
        if (!html.Contains(slot)) return html;
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("items.js");
        if (s == null) return html.Replace(slot, "");
        using var r = new StreamReader(s, Encoding.UTF8);
        return html.Replace(slot, "<script>\n" + r.ReadToEnd().Replace("</script", "<\\/script") + "\n</script>");
    }

    /// <summary>
    /// v6.42: troca a dica nativa do navegador (atributo title) por uma desenhada na própria página (Web/tips.js).
    /// A nativa é uma janela do Windows por cima de tudo e podia ficar presa no canto da tela (com o seu nome de usuário,
    /// por exemplo) — até dentro da transmissão de tela. Vai em todas as páginas que passam por Themed().
    /// </summary>
    internal static string WithTips(string html)
    {
        if (html.Contains("window.__vyTips", StringComparison.Ordinal)) return html;
        // v6.43: no fim do <head> (antes do conteúdo): o observador já vigia a página desde o primeiro elemento
        var i = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        if (i < 0) i = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        if (i < 0) return html;
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("tips.js");
        if (s == null) return html;
        using var r = new StreamReader(s, Encoding.UTF8);
        return html.Insert(i, "<script>\n" + r.ReadToEnd().Replace("</script", "<\\/script") + "\n</script>\n");
    }

    /// <summary>v6.31: põe o módulo da câmera do celular (Web/phonecam.js) dentro da página (o CSP só aceita script embutido).</summary>
    internal static string WithPhoneCam(string html)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("phonecam.js");
        if (s == null) return html;
        using var r = new StreamReader(s, Encoding.UTF8);
        html = html.Replace("<script>/*VYPHONECAM*/</script>", "<script>\n" + r.ReadToEnd().Replace("</script", "<\\/script") + "\n</script>");
        // v6.39: escada para proteger a voz (Web/relief.js)
        using var rs = Assembly.GetExecutingAssembly().GetManifestResourceStream("relief.js");
        if (rs != null) { using var rr = new StreamReader(rs, Encoding.UTF8); html = html.Replace("<script>/*VYRELIEF*/</script>", "<script>\n" + rr.ReadToEnd().Replace("</script", "<\\/script") + "\n</script>"); }
        return html;
    }

    /// <summary>
    /// v3.9: troca as cores originais da página (paleta do Discord) pelas do tema VYRON atual.
    /// Uma passada só (Regex), para uma cor trocada não ser trocada de novo.
    /// </summary>
    /// <summary>v7.03: as fontes da marca ao lado das páginas (fonts/…), tiradas de dentro do VYRON.exe.</summary>
    static void CopyWebFonts(string dir)
    {
        try
        {
            var fd = Path.Combine(dir, "fonts"); Directory.CreateDirectory(fd);
            foreach (var name in new[] { "outfit.woff2", "unbounded.woff" })
            {
                using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("fonts/" + name);
                if (s == null) continue;
                var path = Path.Combine(fd, name);
                if (File.Exists(path) && new FileInfo(path).Length == s.Length) continue;
                var tmp = path + "." + Environment.ProcessId + ".tmp";
                using (var f = File.Create(tmp)) s.CopyTo(f);
                try { File.Move(tmp, path, true); } catch (IOException) { try { File.Delete(tmp); } catch { } }
            }
        }
        catch { /* sem as fontes a página usa a do Windows */ }
    }

    const string BrandFontFaces = "<style>@font-face{font-family:\"Outfit\";src:url(fonts/outfit.woff2) format(\"woff2\");font-weight:100 900;font-display:swap}" +
        "@font-face{font-family:\"Unbounded\";src:url(fonts/unbounded.woff) format(\"woff\");font-weight:400 800;font-display:swap}</style>";

    internal static string Themed(string html)
    {
        html = WithTips(html);   // v6.42: dicas dentro da página (a nativa do navegador ficava presa no canto da tela)
        if (ModernTheme.Cosmic)   // v7.05: desenho Mergulho Cósmico nas páginas (html[data-cosmic] no CSS de cada uma)
        {
            int hi = html.IndexOf("<html", StringComparison.OrdinalIgnoreCase);
            if (hi >= 0) html = html.Insert(hi + 5, ModernTheme.IsLight ? " data-cosmic data-light" : " data-cosmic");
        }
        if (Motion.Reduced)   // v7.91: reduzir animações (html[data-calm] no items.js: nomes com cor parada, sem efeitos de entrada)
        {
            int hi = html.IndexOf("<html", StringComparison.OrdinalIgnoreCase);
            if (hi >= 0) html = html.Insert(hi + 5, " data-calm");
        }
        if (ModernTheme.Family == "Outfit")   // v7.03: tema Mergulho Cósmico — a fonte vem junto com a página
        {
            int head = html.IndexOf("<head>", StringComparison.OrdinalIgnoreCase);
            if (head >= 0) html = html.Insert(head + 6, BrandFontFaces);
        }
        static string Hex(Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";
        var t = ModernTheme.Accent;
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["#313338"] = Hex(ModernTheme.Bg), ["#2e3035"] = Hex(ModernTheme.MessageHover), ["#2b2d31"] = Hex(ModernTheme.Panel),
            ["#1e1f22"] = Hex(ModernTheme.Rail), ["#232428"] = Hex(ModernTheme.UserBar), ["#383a40"] = Hex(ModernTheme.Input),
            ["#35373c"] = Hex(ModernTheme.Hover), ["#404249"] = Hex(ModernTheme.Selected), ["#1f2023"] = Hex(ModernTheme.Divider),
            ["#3f4147"] = Hex(ModernTheme.Separator), ["#4e5058"] = Hex(ModernTheme.Secondary), ["#6d6f78"] = Hex(ModernTheme.SecondaryHover),
            ["#41434a"] = Hex(ModernTheme.Secondary), ["#26272b"] = Hex(ModernTheme.Hover), ["#1a1b1e"] = Hex(ModernTheme.MenuBg),
            ["#949ba4"] = Hex(ModernTheme.Muted), ["#00a8fc"] = Hex(ModernTheme.Link),
            ["#5865f2"] = Hex(t), ["#4752c4"] = Hex(ModernTheme.AccentHover),
            ["#c9cdfb"] = Hex(ModernTheme.AccentLight), ["#dee0fc"] = Hex(ModernTheme.Blend(t, Color.White, .8f)),
            ["rgba(88,101,242,"] = $"rgba({t.R},{t.G},{t.B},",
            // menções a você: faixa e fundo na cor do tema (no Discord são amarelos)
            ["#f0b232"] = Hex(t), ["rgba(240,178,50,"] = $"rgba({t.R},{t.G},{t.B},",
            // v6.1: texto (o visual Premium troca também; nos temas padrão continua igual) e texto sobre os botões cinza
            ["#f2f3f5"] = Hex(ModernTheme.Text), ["#dbdee1"] = Hex(ModernTheme.TextNormal), ["#b5bac1"] = Hex(ModernTheme.Interactive),
            ["#fefefe"] = Hex(ModernTheme.OnSecondary),
            ["--onacc:#fff"] = "--onacc:" + Hex(ModernTheme.AccentText),   // v7.03: texto sobre o destaque (escuro quando o destaque é claro)
        };
        if (ModernTheme.Family is not ("gg sans" or "Segoe UI"))   // v6.1: fonte do visual Premium • v7.03: ou a do tema (Outfit)
        {
            map["font-family:\"gg sans\""] = $"font-family:\"{ModernTheme.Family}\",\"gg sans\"";   // v6.1: fonte do visual Premium (chat)
            map["font-family:\"Segoe UI\",\"Noto Sans\""] = $"font-family:\"{ModernTheme.Family}\",\"Segoe UI\",\"Noto Sans\"";   // sala e chamada
        }
        var rx = new System.Text.RegularExpressions.Regex(string.Join("|", map.Keys.Select(k => System.Text.RegularExpressions.Regex.Escape(k) + (k.StartsWith('#') ? "(?![0-9a-fA-F])" : ""))),
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return rx.Replace(html, m => map.TryGetValue(m.Value, out var v) ? v : m.Value);
    }

    async Task InitAsync()
    {
        if (_initStarted) return;
        _initStarted = true;
        try
        {
            var env = await SharedEnvironment();
            await _web.EnsureCoreWebView2Async(env);
            var core = _web.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = Debugger.IsAttached;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            // v3.5: a página não guarda senhas/formulários e não expõe objetos do app
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.SetVirtualHostNameToFolderMapping(PageHost, WebDir(), CoreWebView2HostResourceAccessKind.Deny);
            core.AddWebResourceRequestedFilter($"https://{MediaHost}/*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += OnMediaRequested;
            core.WebMessageReceived += OnWebMessage;
            // v6.21: mensagem de áudio — a página do chat grava pelo microfone (só a nossa página; o resto continua recusado)
            core.PermissionRequested += (_, e) =>
            {
                bool ours = e.Uri.StartsWith($"https://{PageHost}/", StringComparison.OrdinalIgnoreCase);
                e.State = ours && e.PermissionKind == CoreWebView2PermissionKind.Microphone ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
            };
            core.NewWindowRequested += (_, e) => { e.Handled = true; OpenExternal(e.Uri); };
            core.NavigationStarting += (_, e) =>
            {
                if (e.Uri.StartsWith($"https://{PageHost}/", StringComparison.OrdinalIgnoreCase)) return;
                e.Cancel = true; OpenExternal(e.Uri);
            };
            core.Navigate($"https://{PageHost}/chat.html");
            // v6.12: chat fora da vista (VYRON minimizado ou outra tela no lugar) → o navegador libera memória e cache dele
            void syncMemory()
            {
                try
                {
                    var top = FindForm();
                    bool away = !Visible || top == null || top.WindowState == FormWindowState.Minimized;
                    core.MemoryUsageTargetLevel = away ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal;
                }
                catch { }
            }
            VisibleChanged += (_, _) => syncMemory();
            if (FindForm() is Form owner) owner.Resize += (_, _) => syncMemory();
            syncMemory();
        }
        catch (Exception ex)
        {
            _broken = true;
            _web.Visible = false;
            _fallback.Text = "Não foi possível iniciar a lista de mensagens.\nInstale o Microsoft Edge WebView2 Runtime e reinicie o app.\n\n" + ex.Message;
            _fallback.Visible = true;
        }
    }

    static void OpenExternal(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps)) return;
        try { Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true }); } catch { }
    }

    /// <summary>Proxy local: /file/{id} → /api/files/{id} com o token (v6.11: /thumb/{id} → miniatura); /proxy?url= → avatar externo.</summary>
    async void OnMediaRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var core = _web.CoreWebView2;
        var deferral = e.GetDeferral();
        try
        {
            var uri = new Uri(e.Request.Uri);
            HttpRequestMessage req;
            bool once = false;
            if (uri.AbsolutePath.StartsWith("/file/", StringComparison.OrdinalIgnoreCase) && long.TryParse(uri.AbsolutePath[6..], out var id))
            {
                req = new HttpRequestMessage(HttpMethod.Get, ClientSession.ServerUrl.TrimEnd('/') + "/api/files/" + id);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ClientSession.Token);
            }
            else if (uri.AbsolutePath.StartsWith("/thumb/", StringComparison.OrdinalIgnoreCase) && long.TryParse(uri.AbsolutePath[7..], out var tid))
            {
                // v6.11: miniatura leve da imagem (a original só ao abrir)
                req = new HttpRequestMessage(HttpMethod.Get, ClientSession.ServerUrl.TrimEnd('/') + "/api/files/" + tid + "/thumb");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ClientSession.Token);
            }
            else if (uri.AbsolutePath.StartsWith("/voice/", StringComparison.OrdinalIgnoreCase) && long.TryParse(uri.AbsolutePath[7..], out var vid))
            {
                // v6.21: áudio temporário — o servidor entrega uma vez só (e marca como ouvido): sem Range e sem guardar em cache
                req = new HttpRequestMessage(HttpMethod.Post, ClientSession.ServerUrl.TrimEnd('/') + "/api/files/" + vid + "/listen");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ClientSession.Token);
                once = true;
            }
            else if (System.Text.RegularExpressions.Regex.Match(uri.AbsolutePath, "^/sticker/([a-f0-9]{32})/(img|snd)$") is { Success: true } sm)
            {
                // v7.64: figurinha (imagem animada) e o som dela
                req = new HttpRequestMessage(HttpMethod.Get, ClientSession.ServerUrl.TrimEnd('/') + "/api/stickers/" + sm.Groups[1].Value + "/" + sm.Groups[2].Value);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ClientSession.Token);
            }
            else if (uri.AbsolutePath.Equals("/embed", StringComparison.OrdinalIgnoreCase))
            {
                // v7.01: imagem da prévia de link — regravada e assinada pelo servidor (só serve o que a prévia trouxe)
                req = new HttpRequestMessage(HttpMethod.Get, ClientSession.ServerUrl.TrimEnd('/') + "/api/embeds/img" + uri.Query);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ClientSession.Token);
            }
            else if (uri.AbsolutePath.Equals("/proxy", StringComparison.OrdinalIgnoreCase))
            {
                var target = System.Web.HttpUtility.ParseQueryString(uri.Query)["url"];
                if (!Uri.TryCreate(target, UriKind.Absolute, out var t) || (t.Scheme != Uri.UriSchemeHttp && t.Scheme != Uri.UriSchemeHttps)) throw new InvalidOperationException();
                // v3.5: o proxy só busca imagens do próprio servidor (/media/...) — nada de links externos que rastreiam IP
                if (!Uri.TryCreate(ClientSession.ServerUrl, UriKind.Absolute, out var home) || !t.Host.Equals(home.Host, StringComparison.OrdinalIgnoreCase) || t.Port != home.Port
                    || !t.AbsolutePath.StartsWith("/media/", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException();
                req = new HttpRequestMessage(HttpMethod.Get, t);
            }
            else throw new InvalidOperationException();

            if (!once && e.Request.Headers.Contains("Range")) req.Headers.TryAddWithoutValidation("Range", e.Request.Headers.GetHeader("Range"));
            var resp = await Media.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
            Stream stream = await resp.Content.ReadAsStreamAsync();
            // arquivos pequenos (imagens) são lidos de forma assíncrona antes de entregar ao WebView2,
            // para que a leitura da rede não aconteça na thread da interface
            if (resp.Content.Headers.ContentLength is long small && small <= 16 * 1024 * 1024)
            {
                var ms = new MemoryStream((int)small);
                await stream.CopyToAsync(ms); stream.Dispose(); ms.Position = 0; stream = ms;
            }
            var h = new StringBuilder();
            if (resp.Content.Headers.ContentType != null) h.Append("Content-Type: ").Append(resp.Content.Headers.ContentType).Append("\r\n");
            if (resp.Content.Headers.ContentLength is long len) h.Append("Content-Length: ").Append(len).Append("\r\n");
            if (resp.Content.Headers.ContentRange != null) h.Append("Content-Range: ").Append(resp.Content.Headers.ContentRange).Append("\r\n");
            h.Append(once ? "Cache-Control: no-store\r\n" : "Accept-Ranges: bytes\r\nCache-Control: private, max-age=3600\r\n");
            h.Append($"Access-Control-Allow-Origin: https://{PageHost}\r\n");   // v6.21: a página lê o áudio com fetch()
            e.Response = core.Environment.CreateWebResourceResponse(stream, (int)resp.StatusCode, resp.ReasonPhrase ?? "OK", h.ToString());
        }
        catch
        {
            try { e.Response = core.Environment.CreateWebResourceResponse(null, 404, "Not Found", ""); } catch { }
        }
        finally { deferral.Complete(); }
    }

    // ── mensagens vindas da página ─────────────────────────────
    async void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var d = doc.RootElement;
            switch (d.GetProperty("type").GetString())
            {
                case "jsError": ErrorReporter.FromPage("chat.html", System.Text.Json.Nodes.JsonNode.Parse(e.WebMessageAsJson)!); break;   // v5.6
                case "ready":
                    _ready = true;
                    while (_pending.Count > 0) _web.CoreWebView2.PostWebMessageAsJson(_pending.Dequeue());
                    _pageReady.TrySetResult();
                    break;
                case "loadOlder": LoadOlderRequested?.Invoke(d.GetProperty("beforeId").GetInt64()); break;
                case "voiceRecorded":   // v6.21
                {
                    byte[] bytes;
                    try { bytes = Convert.FromBase64String(d.GetProperty("data").GetString() ?? ""); } catch { break; }
                    VoiceRecorded?.Invoke(bytes, d.GetProperty("mime").GetString() ?? "audio/webm", d.GetProperty("ext").GetString() ?? "webm",
                        d.GetProperty("ms").GetInt32(), d.GetProperty("wave").GetString() ?? "", d.GetProperty("once").GetBoolean());
                    break;
                }
                case "voiceCancelled": VoiceCancelled?.Invoke(); break;
                case "toast": NoticeRequested?.Invoke(d.GetProperty("text").GetString() ?? ""); break;
                case "download": if (_attachments.TryGetValue(d.GetProperty("attachmentId").GetInt64(), out var a1)) DownloadRequested?.Invoke(a1); break;   // v7.83: temporária também baixa (antes de sumir)
                case "openCode": if (_attachments.TryGetValue(d.GetProperty("attachmentId").GetInt64(), out var a2)) OpenCodeRequested?.Invoke(a2); break;
                case "codePreview": await SendCodePreview(d.GetProperty("attachmentId").GetInt64()); break;
                case "invitePreview": await SendInvitePreview(d.GetProperty("code").GetString() ?? ""); break;
                case "linkPreview": await SendLinkPreview(d.GetProperty("url").GetString() ?? ""); break;   // v7.01
                case "joinInvite": JoinInviteRequested?.Invoke(d.GetProperty("code").GetString() ?? ""); break;
                case "openUrl": OpenExternal(d.GetProperty("url").GetString() ?? ""); break;
                case "user": UserClicked?.Invoke(d.GetProperty("userId").GetInt32()); break;
                case "mention": MentionClicked?.Invoke(d.GetProperty("username").GetString() ?? ""); break;
                case "quote": if (Lookup(d.GetProperty("id").GetInt64()) is { } mq) QuoteRequested?.Invoke(QuoteOf(mq)); break;
                case "copy": if (Lookup(d.GetProperty("id").GetInt64()) is { } mc) Copy(mc.Content); break;
                case "copyText":
                    var text = d.GetProperty("text").GetString() ?? "";
                    if (d.TryGetProperty("menu", out _)) { var m = ModernTheme.Menu(); ModernTheme.Item(m, "Copiar", (_, _) => Copy(text)); m.Show(Cursor.Position); }
                    else Copy(text);
                    break;
                case "context": if (Lookup(d.GetProperty("id").GetInt64()) is { } mx) MessageMenu(mx).Show(Cursor.Position); break;
                case "focusComposer": TypeToComposer?.Invoke(d.GetProperty("key").GetString() ?? ""); break;
                case "reply": if (Lookup(d.GetProperty("id").GetInt64()) is { } mr) Reply(mr); break;
                case "edit": EditRequested?.Invoke(d.GetProperty("id").GetInt64(), d.GetProperty("content").GetString() ?? ""); break;
                case "delete": if (Lookup(d.GetProperty("id").GetInt64()) is { } md) DeleteRequested?.Invoke(md); break;
                case "stickerPick": StickerPicked?.Invoke(d.GetProperty("key").GetString() ?? ""); break;   // v7.68
                case "stickerSave": StickerSaveRequested?.Invoke(d.GetProperty("key").GetString() ?? ""); break;
                case "stickerRemove": StickerRemoveRequested?.Invoke(d.GetProperty("key").GetString() ?? ""); break;
                case "stickerCreate":
                {
                    static string S(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                    byte[] img, snd = Array.Empty<byte>();
                    try { img = Convert.FromBase64String(S(d, "image")); var s64 = S(d, "sound"); if (s64.Length > 0) snd = Convert.FromBase64String(s64); }
                    catch { SetStickers(null, error: "Arquivo inválido."); break; }
                    int ms = d.TryGetProperty("soundMs", out var msv) && msv.ValueKind == JsonValueKind.Number ? msv.GetInt32() : 0;
                    bool sendNow = d.TryGetProperty("send", out var sv) && sv.ValueKind == JsonValueKind.True;
                    StickerCreateRequested?.Invoke(new StickerDraft(img, S(d, "imageName"), S(d, "imageType"), snd.Length > 0 ? snd : null, S(d, "soundName"), S(d, "soundType"), ms, sendNow));
                    break;
                }
                case "react": ReactRequested?.Invoke(d.GetProperty("id").GetInt64(), d.GetProperty("emoji").GetString() ?? ""); break;
                case "jumpMissing":
                case "jumpTo": if (d.TryGetProperty("id", out var jid)) JumpRequested?.Invoke(jid.GetInt64()); break;
                case "jumpPresent": JumpPresentRequested?.Invoke(); break;
                case "openPins": OpenPinsRequested?.Invoke(); break;
                case "paste": PasteRequested?.Invoke(); break;
                case "dropFiles":
                    var paths = (e.AdditionalObjects ?? (IEnumerable<object>)Array.Empty<object>()).OfType<CoreWebView2File>().Select(f => f.Path).Where(File.Exists).ToList();
                    if (paths.Count > 0) FilesDropped?.Invoke(paths, d.TryGetProperty("direct", out var dir) && dir.ValueKind == JsonValueKind.True);
                    break;
                case "jumpResult": ResultJumpRequested?.Invoke(d.GetProperty("id").GetInt64(), d.TryGetProperty("channelId", out var rc) ? rc.GetInt32() : 0); break;
                case "unpin": UnpinRequested?.Invoke(d.GetProperty("id").GetInt64()); break;
                case "page": ResultsPageRequested?.Invoke(d.GetProperty("skip").GetInt32()); break;
                case "closeResults": ResultsClosed?.Invoke(); break;
                // v5.7: tópicos
                case "openThread": ThreadRequested?.Invoke(d.GetProperty("id").GetInt64()); break;
                case "cardAction": CardActionRequested?.Invoke(d.GetProperty("id").GetInt64(), d.GetProperty("action").GetString() ?? ""); break;   // v7.31
                case "insertEmoji": { var em = d.GetProperty("text").GetString() ?? ""; if (em.Length is > 0 and <= 40) EmojiInsertRequested?.Invoke(em); break; }
                case "threadSend":
                    var tc = d.GetProperty("content").GetString() ?? "";
                    long? treply = d.TryGetProperty("replyTo", out var tr) && tr.ValueKind == JsonValueKind.Number ? tr.GetInt64() : null;
                    if (tc.Trim().Length > 0) ThreadSendRequested?.Invoke(d.GetProperty("id").GetInt64(), tc, treply);
                    break;
                case "threadOlder": ThreadOlderRequested?.Invoke(d.GetProperty("id").GetInt64(), d.GetProperty("beforeId").GetInt64()); break;
                case "closeThread": { var root = _threadRoot; _thread.Clear(); _threadRoot = null; if (root is long r) ThreadClosed?.Invoke(r); break; }
            }
        }
        catch { /* mensagem malformada da página: ignora */ }
    }

    /// <summary>v5.7: mensagem carregada no canal, no tópico aberto ou na gaveta de resultados.</summary>
    ViewMessage? Lookup(long id) =>
        _messages.TryGetValue(id, out var m) ? m : _thread.TryGetValue(id, out var t) ? t : _side.TryGetValue(id, out var s) ? s : null;

    /// <summary>Mensagem do canal, do tópico aberto ou da gaveta de busca/fixadas.</summary>
    public ViewMessage? LookupAny(long id) => Lookup(id);

    bool InThread(ViewMessage m) => m.ThreadId != null && _threadRoot == m.ThreadId;

    /// <summary>Responder: dentro do tópico a resposta fica no campo do tópico; no canal, no campo de baixo.</summary>
    void Reply(ViewMessage m)
    {
        if (InThread(m)) Post(new { type = "threadReplying", id = m.Id });
        else ReplyRequested?.Invoke(m);
    }

    static string QuoteOf(ViewMessage m)
    {
        var body = m.Attachment != null ? m.Attachment.OriginalName : m.Content;
        var lines = body.Replace("\r\n", "\n").Split('\n').Take(6).Select(l => "> " + l);
        return string.Join("\n", lines) + $"\n@{m.Username} ";
    }

    static void Copy(string text) { try { if (text.Length > 0) Clipboard.SetText(text); } catch { } }

    ContextMenuStrip MessageMenu(ViewMessage m)
    {
        var menu = ModernTheme.Menu(); menu.MinimumSize = new Size(200, 0);
        if (m.Type.Equals("Pin", StringComparison.OrdinalIgnoreCase))
        {
            if (long.TryParse(m.Content, out var target)) ModernTheme.Item(menu, "Ir para a mensagem", (_, _) => JumpRequested?.Invoke(target));
            ModernTheme.Item(menu, "Ver mensagens fixadas", (_, _) => OpenPinsRequested?.Invoke());
            if (m.CanDelete) { menu.Items.Add(new ToolStripSeparator()); ModernTheme.Item(menu, "Excluir aviso", (_, _) => DeleteRequested?.Invoke(m), danger: true); }
            return menu;
        }
        var react = new ToolStripMenuItem("Adicionar reação") { Padding = new Padding(2, 5, 2, 5) };
        foreach (var e in new[] { "👍", "❤️", "😂", "😮", "😢", "🎉", "🔥", "👀" })
        {
            var it = new ToolStripMenuItem(e) { Padding = new Padding(2, 4, 2, 4), Font = new Font("Segoe UI Emoji", 12f) };
            it.Click += (_, _) => ReactRequested?.Invoke(m.Id, e);
            react.DropDownItems.Add(it);
        }
        EmojiGridRenderer.Apply(react, 4);   // v5.7.1: emojis num fundo próprio, em grade
        menu.Items.Add(react);
        if (m.CanEdit) ModernTheme.Item(menu, "Editar mensagem", (_, _) => Post(InThread(m) ? new { type = "threadEdit", only = m.Id } : new { type = "editLast", only = m.Id }));
        ModernTheme.Item(menu, "Responder", (_, _) => Reply(m));
        // v5.7: abrir/continuar um tópico a partir de uma mensagem do canal
        if (m.ChannelId > 0 && m.ThreadId == null && m.Id > 0)
            ModernTheme.Item(menu, m.ThreadCount > 0 ? $"Abrir tópico ({m.ThreadCount})" : "Criar tópico", (_, _) => ThreadRequested?.Invoke(m.Id));
        ModernTheme.Item(menu, "Citar", (_, _) => QuoteRequested?.Invoke(QuoteOf(m)));
        if (m.CanPin) ModernTheme.Item(menu, m.Pinned ? "Desafixar mensagem" : "Fixar mensagem", (_, _) => PinRequested?.Invoke(m, !m.Pinned));
        ModernTheme.Item(menu, "Copiar texto", (_, _) => Copy(m.Attachment?.OriginalName ?? m.Content));
        if (m.Attachment != null) ModernTheme.Item(menu, "Baixar anexo", (_, _) => DownloadRequested?.Invoke(m.Attachment));   // v7.83: temporária também baixa
        menu.Items.Add(new ToolStripSeparator());
        if (!m.Bot) ModernTheme.Item(menu, $"Mencionar @{m.Username}", (_, _) => TypeToComposer?.Invoke($"@{m.Username} "));
        ModernTheme.Item(menu, "Copiar ID da mensagem", (_, _) => Copy(m.Id.ToString()));
        if (!m.Bot && m.UserId > 0 && m.UserId != ClientSession.UserId && m.Id > 0)
        { menu.Items.Add(new ToolStripSeparator()); ModernTheme.Item(menu, "💛 Estou preocupado com essa pessoa", (_, _) => ConcernRequested?.Invoke(m)); ModernTheme.Item(menu, "⚑ Denunciar mensagem", (_, _) => ReportRequested?.Invoke(m), danger: true); }   // v6.3 (+ passo 4)
        if (m.CanDelete)
        {
            menu.Items.Add(new ToolStripSeparator());
            ModernTheme.Item(menu, "Excluir mensagem", (_, _) => DeleteRequested?.Invoke(m), danger: true);
        }
        return menu;
    }

    async Task SendCodePreview(long attachmentId)
    {
        string text;
        try
        {
            var all = await _api.GetCodeText(attachmentId);
            text = string.Join("\n", all.Replace("\r\n", "\n").Split('\n').Take(6));
        }
        catch (Exception ex) { text = "// Não foi possível carregar o preview: " + ex.Message; }
        var ext = _attachments.TryGetValue(attachmentId, out var a) ? Path.GetExtension(a.OriginalName).TrimStart('.') : "";
        Post(new { type = "codePreview", attachmentId, text, ext });
    }

    async Task SendInvitePreview(string code)
    {
        if (!_inviteCache.TryGetValue(code, out var p))
        {
            try { p = await _api.InvitePreview(code); } catch { p = null; }
            _inviteCache[code] = p;
        }
        Post(new { type = "invite", code, data = p });
    }

    // v7.01: prévia de links (o servidor busca a página; aqui só guardamos para não pedir de novo a cada mensagem)
    readonly Dictionary<string, JsonElement?> _linkCache = new();
    async Task SendLinkPreview(string url)
    {
        if (url.Length is < 10 or > 2048 || !(url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))) return;
        if (!_linkCache.TryGetValue(url, out var p))
        {
            try { p = await _api.LinkPreview(url); } catch { p = null; }
            if (_linkCache.Count > 600) _linkCache.Clear();
            _linkCache[url] = p;
        }
        Post(new { type = "linkPreview", url, data = p });
    }

    /// <summary>Esquece a prévia de um convite (ex.: depois de entrar, para o botão virar "Abrir").</summary>
    public void RefreshInvite(string code) { _inviteCache.Remove(code); _ = SendInvitePreview(code); }

    // ── v6.21: mensagem de áudio ────────────────────────────────
    /// <summary>Mostra a barra de gravação na página (o áudio volta por VoiceRecorded).</summary>
    public void StartVoiceRecording() => Post(new { type = "recStart" });
    public void CancelVoiceRecording() => Post(new { type = "recCancel" });
    /// <summary>Alguém ouviu um áudio temporário: atualiza o "ouvido" (e "apagado" na DM).</summary>
    public void VoiceHeard(long attachmentId, int userId, bool gone)
    {
        if (_attachments.TryGetValue(attachmentId, out var a))
            _attachments[attachmentId] = a with { HeardBy = (a.HeardBy ?? new List<int>()).Where(x => x != userId).Append(userId).ToList(), Gone = a.Gone || gone };
        foreach (var dict in new[] { _messages, _thread, _side })
            foreach (var m in dict.Values.Where(x => x.Attachment?.Id == attachmentId).ToList())
                dict[m.Id] = m with { Attachment = _attachments.GetValueOrDefault(attachmentId, m.Attachment!) };
        Post(new { type = "voiceHeard", attachmentId, userId, gone });
    }

    /// <summary>v6.22: alguém baixou um arquivo "apagar depois de baixado" — atualiza o "baixado por N".</summary>
    public void FileDownloaded(long attachmentId, int userId)
    {
        if (_attachments.TryGetValue(attachmentId, out var a))
            _attachments[attachmentId] = a with { DownloadedBy = (a.DownloadedBy ?? new List<int>()).Where(x => x != userId).Append(userId).ToList() };
        foreach (var dict in new[] { _messages, _thread, _side })
            foreach (var m in dict.Values.Where(x => x.Attachment?.Id == attachmentId).ToList())
                dict[m.Id] = m with { Attachment = _attachments.GetValueOrDefault(attachmentId, m.Attachment!) };
        Post(new { type = "fileDownloaded", attachmentId, userId });
    }

    // ── API para as janelas ─────────────────────────────────────
    /// <summary>v5.5: janela em primeiro plano? (a menção só conta como vista com a janela ativa)</summary>
    public void SetWindowActive(bool on) => Post(new { type = "active", on });

    /// <summary>v7.17: economia (0 normal, 1 leve: animações paradas, 2 profunda: e menos memória). Volta na hora.</summary>
    /// <param name="minimized">v7.17.1: a janela está minimizada/na bandeja — a página do chat é "adormecida" (TrySuspend:
    /// para scripts, animações e o processador dela; o Windows pode reaproveitar a memória). Acorda sozinha ao aparecer.</param>
    public void SetSaver(int level, bool minimized = false)
    {
        Post(new { type = "eco", level });
        try
        {
            if (_web.CoreWebView2 is { } core)
            {
                // v7.92: a economia não devolve memória "normal" a um chat que está escondido atrás da sala (ele pediu pouca)
                core.MemoryUsageTargetLevel = level >= 2 || _surfaceHidden || !Visible ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal;
                if (level >= 2 && minimized && _ready && !_asleep)
                {
                    _asleep = true;
                    _web.Visible = false;   // TrySuspend só funciona com a página escondida
                    _ = SuspendSoon(core);
                }
                else if (_asleep && (level < 2 || !minimized)) Wake();
            }
        }
        catch { }
    }
    bool _asleep, _broken, _surfaceHidden;

    /// <summary>v7.92: o chat saiu/voltou para a frente (sala, amigos, TV na frente dele). A página do WebView2 só fica sabendo
    /// que está escondida quando o próprio controle muda de visível — esconder só o painel de fora não bastava quando a
    /// troca acontecia na abertura (o app volta direto para a sala): o chat seguia animando e desenhando 60×/s atrás da
    /// sala (~12% de um núcleo na página e na placa). Escondida, o navegador para animações e desenho; scripts e mensagens
    /// novas continuam chegando.</summary>
    public void SetSurfaceShown(bool shown)
    {
        _surfaceHidden = !shown;
        if (_asleep || _broken) return;
        try { _web.Visible = shown; } catch { }   // sem comparar: com o painel escondido Visible já lê false
        try { if (_web.CoreWebView2 is { } core) core.MemoryUsageTargetLevel = shown ? CoreWebView2MemoryUsageTargetLevel.Normal : CoreWebView2MemoryUsageTargetLevel.Low; } catch { }   // v7.92
    }

    async Task SuspendSoon(CoreWebView2 core)
    {
        try { await Task.Delay(1500); if (_asleep && !_web.Visible && !core.IsSuspended) await core.TrySuspendAsync(); } catch { }
    }
    /// <summary>v7.17.1: a janela voltou — mostra e acorda a página do chat na hora.</summary>
    public void Wake()
    {
        if (!_asleep) return;
        _asleep = false;
        try { _web.Visible = !_surfaceHidden && !_broken; if (_web.CoreWebView2?.IsSuspended == true) _web.CoreWebView2.Resume(); } catch { }
    }

    void Post(object payload)
    {
        var json = JsonSerializer.Serialize(payload, Json);
        if (_ready && _web.CoreWebView2 != null) _web.CoreWebView2.PostWebMessageAsJson(json);
        else _pending.Enqueue(json);
    }

    /// <summary>store = false para itens da gaveta de busca/fixadas: não contam como "carregados no chat" (Has/Find).</summary>
    object Dto(ViewMessage m) => Dto(m, _messages);

    object Dto(ViewMessage m, bool store) => Dto(m, store ? _messages : _side);

    object Dto(ViewMessage m, Dictionary<long, ViewMessage> into)
    {
        into[m.Id] = m;
        object? att = null;
        if (m.Attachment is AttachmentItem a)
        {
            _attachments[a.Id] = a;
            att = new { id = a.Id, name = a.OriginalName, size = a.Size, contentType = CodeFiles.ContentType(a), isCode = CodeFiles.IsCode(a.OriginalName),
                lang = CodeFiles.Language(a.OriginalName), ext = Path.GetExtension(a.OriginalName).TrimStart('.'),
                durationMs = a.DurationMs, waveform = a.Waveform ?? "", once = a.Once, gone = a.Gone, heardBy = a.HeardBy ?? new List<int>(),   // v6.21: áudio
                deleteMode = a.DeleteMode ?? "", downloadedBy = a.DownloadedBy ?? new List<int>() };   // v6.22: apagar depois de baixado
        }
        var utc = m.CreatedAt.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(m.CreatedAt, DateTimeKind.Utc) : m.CreatedAt.ToUniversalTime();
        return new { id = m.Id, userId = m.UserId, authorName = m.AuthorName, username = m.Username, avatarUrl = ClientSession.MediaUrl(m.AvatarUrl), color = m.Color,
            type = m.Type, content = m.Content, createdAt = utc.ToString("o"), attachment = att,
            reply = m.Reply is ReplyItem r ? new { id = r.Id, userId = r.UserId, authorName = r.AuthorName, content = r.Content, color = m.ReplyColor, avatarUrl = ClientSession.MediaUrl(m.ReplyAvatar) } : null,
            edited = m.Edited, canEdit = m.CanEdit, canDelete = m.CanDelete, reactions = ReactionsDto(m.Reactions),
            pinned = m.Pinned, canPin = m.CanPin, channelId = m.ChannelId,
            expiresAt = m.ExpiresAt is DateTime ex ? Utc(ex).ToString("o") : null,
            threadId = m.ThreadId, threadCount = m.ThreadCount, threadLastAt = m.ThreadLastAt is DateTime tl ? Utc(tl).ToString("o") : null, bot = m.Bot,
            deco = DecoDto(m.Deco), card = m.Card, cardImg = CardImage(m.Card),
            sticker = m.Sticker is StickerItem sk && System.Text.RegularExpressions.Regex.IsMatch(sk.Key ?? "", "^[a-f0-9]{32}$") ? new { key = sk.Key, animated = sk.Animated, sound = sk.Sound, soundMs = sk.SoundMs } : null };   // v7.64   // v7.31: cartão (a imagem com o endereço completo do servidor)
    }

    static string CardImage(System.Text.Json.JsonElement? c)
    {
        try { if (c is { ValueKind: System.Text.Json.JsonValueKind.Object } o && o.TryGetProperty("image", out var i) && i.ValueKind == System.Text.Json.JsonValueKind.String) return ClientSession.MediaUrl(i.GetString()); } catch { }
        return "";
    }

    static DateTime Utc(DateTime d) => d.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : d.ToUniversalTime();

    object ReactionsDto(IReadOnlyList<ReactionItem>? list) => (list ?? Array.Empty<ReactionItem>()).Select(r => new
    {
        emoji = r.Emoji, count = r.Count, me = r.UserIds.Contains(ClientSession.UserId),
        title = string.Join(", ", r.UserIds.Take(5).Select(u => u == ClientSession.UserId ? "Você" : NameOf?.Invoke(u) ?? $"Usuário {u}")) + (r.UserIds.Count > 5 ? $" e mais {r.UserIds.Count - 5}" : "")
    }).ToList();

    static object? DecoDto(ItemDeco? d) => d is null ? null : new { frame = d.Frame, name = d.Name, badge = d.Badge, bubble = d.Bubble };

    /// <summary>v7.13: alguém trocou de moldura/nome/selo/bolha — as mensagens dele já na tela mudam na hora.</summary>
    public void SetDeco(int userId, ItemDeco? deco)
    {
        foreach (var dict in new[] { _messages, _thread })
            foreach (var id in dict.Where(kv => kv.Value.UserId == userId).Select(kv => kv.Key).ToList())
                dict[id] = dict[id] with { Deco = deco };
        Post(new { type = "deco", userId, deco = DecoDto(deco) });
    }

    // ── v3.2: atualizações ao vivo ─────────────────────────────
    public void UpdateMessage(ViewMessage m)
    {
        if (m.Id == _threadRoot) _thread[m.Id] = m;
        Post(new { type = "update", message = Dto(m, m.ThreadId != null ? _thread : _messages) });
    }
    public void RemoveMessage(long id)
    {
        _messages.Remove(id); _thread.Remove(id);
        if (id == _threadRoot) { _thread.Clear(); _threadRoot = null; }
        Post(new { type = "remove", id });
    }
    public void SetReactions(long id, IReadOnlyList<ReactionItem> list)
    {
        if (_messages.TryGetValue(id, out var m)) _messages[id] = m with { Reactions = list };
        if (_thread.TryGetValue(id, out var t)) _thread[id] = t with { Reactions = list };
        Post(new { type = "reactions", id, reactions = ReactionsDto(list) });
    }

    // ── v5.7: tópicos e emojis do servidor ─────────────────────
    public long? ThreadRootId => _threadRoot;
    /// <summary>Mensagem carregada no canal ou no tópico aberto.</summary>
    public ViewMessage? FindAny(long id) => _messages.TryGetValue(id, out var m) ? m : _thread.TryGetValue(id, out var t) ? t : null;

    public void ShowThread(ViewMessage root, IEnumerable<ViewMessage> messages, bool hasMore, string title)
    {
        _thread.Clear(); _threadRoot = root.Id;
        _side.Clear();   // a gaveta de busca/fixadas fecha (uma gaveta por vez)
        Post(new { type = "thread", title, root = Dto(root, _thread), messages = messages.Select(x => Dto(x, _thread)).ToList(), hasMore });
    }
    public void AppendThread(long rootId, ViewMessage m)
    {
        if (_threadRoot != rootId) return;
        Post(new { type = "threadAppend", rootId, message = Dto(m, _thread) });
    }
    public void PrependThread(long rootId, IEnumerable<ViewMessage> messages, bool hasMore)
    {
        if (_threadRoot != rootId) return;
        Post(new { type = "threadPrepend", rootId, messages = messages.Select(x => Dto(x, _thread)).ToList(), hasMore });
    }
    public void CloseThread() { _thread.Clear(); _threadRoot = null; Post(new { type = "closeThread" }); }
    public void SetThreadInfo(long rootId, int count, DateTime? lastAt)
    {
        if (_messages.TryGetValue(rootId, out var m)) _messages[rootId] = m with { ThreadCount = count, ThreadLastAt = lastAt };
        if (_thread.TryGetValue(rootId, out var t)) _thread[rootId] = t with { ThreadCount = count, ThreadLastAt = lastAt };
        Post(new { type = "threadInfo", id = rootId, count, lastAt = lastAt is DateTime l ? Utc(l).ToString("o") : null });
    }
    /// <summary>v5.7.2: abre/fecha o seletor de emojis da página (cores de verdade, mesmo visual das reações).</summary>
    public void ToggleEmojiPicker() => Post(new { type = "emojiPicker" });
    /// <summary>v7.68: manda a coleção de figurinhas para a página (open = abre/fecha o painel; error = falha ao criar; created = criou).</summary>
    public void SetStickers(IEnumerable<StickerItem>? list, bool open = false, string? error = null, bool created = false, bool refresh = false) =>
        Post(new { type = "stickers", open, error, created, refresh,
            list = list?.Where(s => System.Text.RegularExpressions.Regex.IsMatch(s.Key ?? "", "^[a-f0-9]{32}$")).Select(s => new { key = s.Key, animated = s.Animated, sound = s.Sound, soundMs = s.SoundMs }).ToList() });
    public void SetEmojis(IEnumerable<EmojiItem> emojis) =>
        Post(new { type = "emojis", list = emojis.Select(e => new { name = e.Name, url = ClientSession.MediaUrl(e.Url) }).ToList() });
    public void SetReplying(long? id) => Post(new { type = "replying", id });
    public void EditLast() => Post(new { type = "editLast" });
    public ViewMessage? Find(long id) => _messages.TryGetValue(id, out var m) ? m : null;

    /// <summary>Limpa a lista para um novo canal (kind = "text"), DM (kind = "dm") ou painel de resultados (kind = "results").</summary>
    public void Reset(string channel, string kind, long lastRead, (int Id, string Name)? dmPeer = null)
    {
        _messages.Clear(); _thread.Clear(); _threadRoot = null;
        var target = kind == "dm" && dmPeer is { } peer ? "@" + peer.Name : kind == "text" && channel.Length > 0 ? "#" + channel : "";
        Post(new { type = "reset", me = new { id = ClientSession.UserId, username = ClientSession.Username, server = ClientSession.ServerUrl }, kind, channel, lastRead,
            dmPeer = dmPeer is { } p ? new { id = p.Id, name = p.Name } : null, canUpload = target.Length > 0, target });
    }

    /// <summary>detached = está mostrando um trecho antigo (pulo para mensagem); focus = mensagem a destacar.</summary>
    public void SetHistory(IEnumerable<ViewMessage> messages, bool hasMore, bool detached = false, long? focus = null) =>
        Post(new { type = "history", messages = messages.Select(Dto).ToList(), hasMore, detached, focus });

    /// <summary>Rola até a mensagem (se estiver carregada) e pisca o fundo.</summary>
    public void FocusMessage(long id) => Post(new { type = "focus", id });
    public bool Has(long id) => _messages.ContainsKey(id);

    /// <summary>v3.3: modo painel — resultados de busca ou mensagens fixadas.</summary>
    public void SetResults(string mode, string title, int total, IEnumerable<(ViewMessage Message, string Channel)> items, int skip, IEnumerable<string>? terms = null, string? empty = null) =>
        Post(new
        {
            type = "results", mode, title, total, skip, pageSize = ApiClient.SearchPage, terms = (terms ?? Array.Empty<string>()).ToList(), empty,
            messages = items.Select(x => { var o = JsonSerializer.SerializeToElement(Dto(x.Message, false), Json); var dict = o.Deserialize<Dictionary<string, object?>>(Json)!; dict["channelName"] = x.Channel; return dict; }).ToList()
        });

    public void ShowResultsLoading(string mode) => Post(new { type = "results", mode, loading = true, messages = Array.Empty<object>() });

    /// <summary>v3.6: fecha a gaveta lateral.</summary>
    public void CloseResults() { _side.Clear(); Post(new { type = "closeSide" }); }
    public void Prepend(IEnumerable<ViewMessage> messages, bool hasMore) => Post(new { type = "prepend", messages = messages.Select(Dto).ToList(), hasMore });
    public void Append(ViewMessage m) => Post(new { type = "append", message = Dto(m) });
    public void SetUsernames(IEnumerable<string> usernames) => Post(new { type = "members", usernames = usernames.ToList() });
    /// <summary>Texto já em HTML simples (nomes em &lt;b&gt;), ou vazio para esconder.</summary>
    public void SetTyping(string html) => Post(new { type = "typing", text = html });
    public void ShowNotice(string title, string text) => Post(new { type = "notice", title, text });
    public void ScrollToBottom() => Post(new { type = "scrollBottom" });

    public static string Html(string s) => System.Net.WebUtility.HtmlEncode(s);
}
