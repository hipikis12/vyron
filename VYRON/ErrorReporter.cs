using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Vyron;

/// <summary>
/// v5.6 — Captura de erros do app.
/// • Pega qualquer erro não tratado (janela, tarefas em segundo plano, async void) — o app não fecha mais por causa deles.
/// • Grava um log por dia em %LocalAppData%\VYRON\logs (guarda 7 dias).
/// • Guarda o "rastro" das últimas ações (entrou na sala, trocou de modo, caiu a conexão...) e manda junto com cada erro.
/// • Envia para o servidor VYRON (/api/diagnostics/errors) de tempos em tempos; o que não deu para enviar fica para depois
///   (inclusive depois de um travamento). Nada de conteúdo de mensagens vai junto.
/// </summary>
internal static class ErrorReporter
{
    [System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
    sealed class Entry
    {
        public string Source { get; set; } = "app";
        public string Kind { get; set; } = "";
        public string Area { get; set; } = "";
        public string Message { get; set; } = "";
        public string Stack { get; set; } = "";
        public string Context { get; set; } = "";
        public string Crumbs { get; set; } = "";
        public string Version { get; set; } = "";
        public string Os { get; set; } = "";
        public string Session { get; set; } = "";
        public int Count { get; set; } = 1;
        public string Fingerprint { get; set; } = "";
        public DateTime At { get; set; } = DateTime.UtcNow;
    }

    static readonly object Gate = new();
    static readonly LinkedList<string> Crumbs = new();
    static readonly List<Entry> Queue = new();
    static readonly Dictionary<string, DateTime> LastQueued = new();   // impressão digital → quando foi para a fila
    static readonly HttpClient Http = NetFix.Client(TimeSpan.FromSeconds(10));
    static System.Threading.Timer? _timer;
    static int _sending;
    static DateTime _lastDialog = DateTime.MinValue;
    static bool _installed;
    public static readonly string SessionId = Guid.NewGuid().ToString("N")[..12];
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>O que o app está fazendo agora (ex.: "voz: livekit sala 12; tela: 1080p30"). Definido pela janela principal.</summary>
    public static Func<string>? State { get; set; }

    public static string LogDir => Path.Combine(AppPaths.LocalAppData, "VYRON", "logs");
    static string PendingFile => Path.Combine(LogDir, "pendentes.json");
    static string TodayLog => Path.Combine(LogDir, $"vyron-{DateTime.Now:yyyy-MM-dd}.log");

    static string _version = "";
    static string Version => _version.Length > 0 ? _version : (_version = SafeVersion());
    static string SafeVersion() { try { return AppUpdater.CurrentVersion; } catch { return Application.ProductVersion.Split('+')[0]; } }

    // ── instalação ─────────────────────────────────────────────
    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        try { Directory.CreateDirectory(LogDir); } catch { }
        // erros na janela (inclusive de métodos async void) não fecham mais o app
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => OnUiException(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            // outra thread: o .NET vai fechar o app de qualquer jeito — registra e tenta enviar rapidinho
            Capture("crash", "fatal", e.ExceptionObject as Exception, e.ExceptionObject?.ToString());
            try { Task.Run(SendPendingAsync).Wait(TimeSpan.FromSeconds(3)); } catch { }
        };
        TaskScheduler.UnobservedTaskException += (_, e) => { Capture("tarefa", "segundo plano", e.Exception.Flatten().InnerException ?? e.Exception); e.SetObserved(); };
        LoadPending();
        CleanOldLogs();
        Crumb("app", $"iniciado v{Version} • {Environment.OSVersion.VersionString} • sessão {SessionId}");
        _timer = new System.Threading.Timer(_ => _ = SendPendingAsync(), null, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30));
    }

    /// <summary>Fechando o app: grava e tenta mandar o que falta (rápido).</summary>
    public static void Shutdown()
    {
        Crumb("app", "fechando");
        try { _timer?.Dispose(); } catch { }
        try { Task.Run(SendPendingAsync).Wait(TimeSpan.FromSeconds(2)); } catch { }
        SavePending();
    }

    static void OnUiException(Exception ex)
    {
        Capture("erro", "janela", ex);
        // avisa no máximo uma vez a cada 2 minutos (um erro repetido não pode virar uma janela atrás da outra)
        if ((DateTime.UtcNow - _lastDialog).TotalMinutes < 2) return;
        _lastDialog = DateTime.UtcNow;
        try
        {
            var owner = Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.Visible && f.TopLevel);
            ModernDialog.ShowError(owner, "Algo deu errado",
                "O VYRON encontrou um erro, mas continua funcionando. Ele foi registrado e enviado para ser corrigido.\n\n" +
                "Se algo parou de responder, saia e entre de novo na sala ou reinicie o app.\n\nDetalhe: " + Clip(ex.Message, 300));
        }
        catch { }
    }

    // ── rastro (o que aconteceu antes do erro) ─────────────────
    /// <summary>Anota uma ação no rastro e no log do dia (sem enviar nada).</summary>
    public static void Crumb(string area, string text)
    {
        var line = $"[{DateTime.Now:HH:mm:ss.fff}] {area}: {Clip(text, 400)}";
        lock (Gate)
        {
            Crumbs.AddLast(line);
            while (Crumbs.Count > 60) Crumbs.RemoveFirst();
        }
        WriteLog(line);
    }

    static string CrumbText() { lock (Gate) return string.Join("\n", Crumbs); }

    // ── captura ────────────────────────────────────────────────
    /// <summary>Um erro com exceção.</summary>
    public static void Capture(string kind, string area, Exception? ex, string? fallback = null)
    {
        if (ex is OperationCanceledException) return;   // cancelamento não é erro
        var root = ex is AggregateException ag ? ag.Flatten().InnerException ?? ex : ex;
        Add(new Entry
        {
            Kind = root?.GetType().Name ?? kind, Area = area,
            Message = root?.Message ?? fallback ?? "erro desconhecido",
            Stack = SafeText(root) ?? fallback ?? "",
        }, kind);
    }

    /// <summary>v7.83: ex.ToString() pode quebrar ao montar a pilha (nome de tipo que o .NET não consegue ler de volta, ex.:
    /// método async de uma classe ofuscada). Aí manda o tipo, a mensagem e a pilha "crua" — sem perder o relato.</summary>
    static string? SafeText(Exception? ex)
    {
        if (ex == null) return null;
        try { return ex.ToString(); }
        catch (Exception inner)
        {
            string? raw = null;
            try { raw = new System.Diagnostics.StackTrace(ex, false).GetFrames()?.Select(f => { var m = f.GetMethod(); return "   em " + (m?.DeclaringType?.Name ?? "?") + "." + (m?.Name ?? "?"); }) is { } fr ? string.Join("\n", fr) : null; } catch { }
            return $"{ex.GetType().FullName}: {ex.Message}\n{raw ?? "(pilha indisponível: " + inner.GetType().Name + ")"}" + (ex.InnerException != null ? "\n---> " + SafeText(ex.InnerException) : "");
        }
    }

    /// <summary>Um problema sem exceção (ex.: "o Tencent recusou a entrada na sala: -100018").</summary>
    public static void Report(string area, string message, string? detail = null, string kind = "problema") =>
        Add(new Entry { Kind = kind, Area = area, Message = message, Stack = detail ?? "" }, kind);

    /// <summary>Erro de JavaScript numa página (sala de voz, chamada, chat, som das telas).</summary>
    public static void FromPage(string page, JsonNode d)
    {
        var msg = (string?)d["message"] ?? "";
        var where = $"{(string?)d["file"] ?? page}:{(int?)d["line"] ?? 0}:{(int?)d["col"] ?? 0}";
        Add(new Entry
        {
            Source = "page", Kind = (string?)d["kind"] ?? "js", Area = page,
            Message = Clip(msg, 1000), Stack = Clip(((string?)d["stack"] ?? "") + "\n@ " + where, 6000)
        }, "página");
    }

    static void Add(Entry r, string label)
    {
        try
        {
            r.Version = Version; r.Os = Environment.OSVersion.VersionString; r.Session = SessionId;
            try { r.Context = Clip(State?.Invoke() ?? "", 1500); } catch { }
            r.Crumbs = CrumbText();
            r.Fingerprint = Fingerprint(r);
            WriteLog($"[{DateTime.Now:HH:mm:ss.fff}] ### {label.ToUpperInvariant()} em {r.Area}: {r.Kind}: {r.Message}\n{Clip(r.Stack, 4000)}\n    contexto: {r.Context}");
            Crumb("erro", $"{r.Area}: {Clip(r.Message, 160)}");
            lock (Gate)
            {
                // o mesmo erro várias vezes seguidas vira um só, com contador
                var same = Queue.FirstOrDefault(q => q.Fingerprint == r.Fingerprint);
                if (same != null) { same.Count++; same.Context = r.Context; same.Crumbs = r.Crumbs; return; }
                if (LastQueued.TryGetValue(r.Fingerprint, out var when) && (DateTime.UtcNow - when).TotalMinutes < 10)
                    return;   // já foi enviado há pouco: fica só no log local
                LastQueued[r.Fingerprint] = DateTime.UtcNow;
                Queue.Add(r);
                while (Queue.Count > 50) Queue.RemoveAt(0);
            }
            SavePending();
        }
        catch { /* registrar um erro nunca pode gerar outro */ }
    }

    static string Fingerprint(Entry r)
    {
        static string norm(string s) => System.Text.RegularExpressions.Regex.Replace(s ?? "", @"\d+", "#");
        var top = string.Join("\n", r.Stack.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("at ") || l.StartsWith("@")).Take(3));
        var raw = $"{r.Source}|{r.Kind}|{r.Area}|{norm(Clip(r.Message, 300))}|{norm(top)}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..16];
    }

    // ── envio ──────────────────────────────────────────────────
    public static async Task<bool> SendPendingAsync()
    {
        if (!AppSettings.Current.SendErrorReports) return false;
        if (Interlocked.Exchange(ref _sending, 1) == 1) return false;
        try
        {
            List<Entry> batch;
            lock (Gate) batch = Queue.Take(20).ToList();
            if (batch.Count == 0) return true;
            if (!await Post(batch)) return false;
            lock (Gate) foreach (var r in batch) Queue.Remove(r);
            SavePending();
            return true;
        }
        catch { return false; }
        finally { Interlocked.Exchange(ref _sending, 0); }
    }

    static async Task<bool> Post(List<Entry> batch)
    {
        var url = ClientSession.ServerUrl.TrimEnd('/') + "/api/diagnostics/errors";
        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(new { reports = batch.Select(r => new { r.Source, r.Kind, r.Area, r.Message, r.Stack, r.Context, r.Crumbs, r.Version, r.Os, r.Session, r.Count }) }, options: Json)
        };
        if (!string.IsNullOrWhiteSpace(ClientSession.Token)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ClientSession.Token);
        req.Headers.TryAddWithoutValidation("X-Vyron-Version", Version);
        try
        {
            using var r = await Http.SendAsync(req);
            // 404 = servidor antigo sem a rota; 413/400 = relatório ruim: descarta para não tentar para sempre
            return r.IsSuccessStatusCode || (int)r.StatusCode is 404 or 400 or 413;
        }
        catch { return false; }
    }

    /// <summary>"Enviar relatório agora" (Configurações › Diagnóstico): manda o rastro e o fim do log de hoje, com um comentário.</summary>
    public static async Task<bool> SendManualAsync(string note)
    {
        string tail = "";
        try
        {
            if (File.Exists(TodayLog))
            {
                using var fs = new FileStream(TodayLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (fs.Length > 24000) fs.Seek(-24000, SeekOrigin.End);
                using var sr = new StreamReader(fs, Encoding.UTF8);
                tail = await sr.ReadToEndAsync();
            }
        }
        catch { }
        var r = new Entry
        {
            Source = "manual", Kind = "relatório", Area = "enviado pelo usuário",
            Message = string.IsNullOrWhiteSpace(note) ? "Relatório enviado pelo usuário" : Clip(note, 1000),
            Stack = tail, Version = Version, Os = Environment.OSVersion.VersionString, Session = SessionId, Crumbs = CrumbText()
        };
        try { r.Context = Clip(State?.Invoke() ?? "", 1500); } catch { }
        Crumb("diagnóstico", "relatório manual enviado");
        return await Post(new List<Entry> { r });
    }

    // ── painel do administrador ────────────────────────────────
    static HttpRequestMessage AdminRequest(HttpMethod m, string path)
    {
        var req = new HttpRequestMessage(m, ClientSession.ServerUrl.TrimEnd('/') + path);
        if (!string.IsNullOrWhiteSpace(ClientSession.Token)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ClientSession.Token);
        return req;
    }

    /// <summary>GET de uma rota do diagnóstico (só administradores). Lança com a mensagem do servidor se recusar.</summary>
    public static async Task<JsonNode?> AdminGet(string path)
    {
        using var req = AdminRequest(HttpMethod.Get, path);
        using var r = await Http.SendAsync(req);
        var body = await r.Content.ReadAsStringAsync();
        if (!r.IsSuccessStatusCode) throw new Exception(body.Length > 0 && !body.TrimStart().StartsWith("{") ? body.Trim().Trim('"') : $"HTTP {(int)r.StatusCode}");
        return JsonNode.Parse(body);
    }

    public static async Task AdminDelete(string path)
    {
        using var req = AdminRequest(HttpMethod.Delete, path);
        using var r = await Http.SendAsync(req);
        if (!r.IsSuccessStatusCode) throw new Exception((await r.Content.ReadAsStringAsync()).Trim().Trim('"'));
    }

    // ── arquivos ───────────────────────────────────────────────
    static readonly object FileGate = new();
    static void WriteLog(string line)
    {
        try
        {
            lock (FileGate)
            {
                var f = new FileInfo(TodayLog);
                if (f.Exists && f.Length > 8 * 1024 * 1024) return;   // no máximo 8 MB por dia
                File.AppendAllText(TodayLog, line + Environment.NewLine, Encoding.UTF8);
            }
        }
        catch { }
    }

    static void SavePending()
    {
        try
        {
            string json;
            lock (Gate) json = JsonSerializer.Serialize(Queue, Json);
            lock (FileGate)
            {
                var tmp = PendingFile + ".tmp";
                File.WriteAllText(tmp, json, Encoding.UTF8);
                File.Move(tmp, PendingFile, true);
            }
        }
        catch { }
    }

    static void LoadPending()
    {
        try
        {
            if (!File.Exists(PendingFile)) return;
            var list = JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(PendingFile, Encoding.UTF8), Json) ?? new();
            lock (Gate) foreach (var r in list.Where(r => (DateTime.UtcNow - r.At).TotalDays < 7).TakeLast(50)) Queue.Add(r);
        }
        catch { }
    }

    static void CleanOldLogs()
    {
        try
        {
            foreach (var f in Directory.GetFiles(LogDir, "vyron-*.log"))
                if ((DateTime.Now - File.GetLastWriteTime(f)).TotalDays > 7) File.Delete(f);
        }
        catch { }
    }

    static string Clip(string? s, int max) => string.IsNullOrEmpty(s) ? "" : s.Length <= max ? s : s[..max] + "…";
}
