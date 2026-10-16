// VYRON v5.6 — teste de carga e de "internet ruim" do servidor (tempo real + API das salas de voz).
// Cria N "robôs" (contas de teste) que entram numa sala de voz, mudam o microfone, forçam a troca de modo
// (só áudio ↔ vídeo), derrubam a conexão de propósito (como internet caindo) e mandam mensagens.
// Mede o tempo de cada operação (p50/p95/máx) e confere se o servidor se comportou como esperado.
//
// Uso (na pasta tools/VYRON.LoadTest, com o .NET 8 SDK):
//   dotnet run -c Release -- --server https://vps71979.publiccloud.com.br --channel 12 --bots 20 --invite ABC123 --register
// Veja o README.md desta pasta para todas as opções.
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

namespace Vyron.LoadTest;

sealed class Options
{
    public string Server = "";
    public int Bots = 10;
    public int VoiceChannel;
    public int TextChannel;
    public string Prefix = "vyronbot";
    public string Password = "Teste-Carga-2026!";
    public string Invite = "";
    public bool Register;
    public int Minutes = 1;
    public string Scenario = "tudo";
    public string AdminUser = "", AdminPass = "";

    public static Options? Parse(string[] args)
    {
        var o = new Options();
        for (int i = 0; i < args.Length; i++)
        {
            string next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"falta o valor de {args[i]}");
            switch (args[i])
            {
                case "--server": o.Server = next().TrimEnd('/'); break;
                case "--bots": o.Bots = Math.Clamp(int.Parse(next()), 1, 500); break;
                case "--channel": o.VoiceChannel = int.Parse(next()); break;
                case "--text-channel": o.TextChannel = int.Parse(next()); break;
                case "--prefix": o.Prefix = next(); break;
                case "--password": o.Password = next(); break;
                case "--invite": o.Invite = next(); break;
                case "--register": o.Register = true; break;
                case "--minutes": o.Minutes = Math.Clamp(int.Parse(next()), 1, 120); break;
                case "--scenario": o.Scenario = next(); break;
                case "--admin-user": o.AdminUser = next(); break;
                case "--admin-pass": o.AdminPass = next(); break;
                case "-h": case "--help": return null;
                default: throw new ArgumentException("opção desconhecida: " + args[i]);
            }
        }
        if (o.Server.Length == 0 || o.VoiceChannel <= 0) return null;
        return o;
    }
}

/// <summary>Tempos e erros por operação.</summary>
sealed class Stats
{
    readonly ConcurrentDictionary<string, ConcurrentBag<double>> _ok = new();
    readonly ConcurrentDictionary<string, int> _fail = new();
    readonly ConcurrentQueue<string> _errors = new();
    public readonly ConcurrentQueue<string> Checks = new();

    public void Ok(string op, double ms) => _ok.GetOrAdd(op, _ => new()).Add(ms);
    public void Fail(string op, Exception ex)
    {
        _fail.AddOrUpdate(op, 1, (_, n) => n + 1);
        if (_errors.Count < 200) _errors.Enqueue($"{op}: {ex.GetType().Name}: {ex.Message}");
    }
    public async Task<T?> Time<T>(string op, Func<Task<T>> f)
    {
        var sw = Stopwatch.StartNew();
        try { var r = await f(); Ok(op, sw.Elapsed.TotalMilliseconds); return r; }
        catch (Exception ex) { Fail(op, ex); return default; }
    }
    public async Task<bool> Time(string op, Func<Task> f)
    {
        var sw = Stopwatch.StartNew();
        try { await f(); Ok(op, sw.Elapsed.TotalMilliseconds); return true; }
        catch (Exception ex) { Fail(op, ex); return false; }
    }
    public void Check(bool ok, string text) => Checks.Enqueue((ok ? "[OK]    " : "[FALHOU] ") + text);

    public void Print()
    {
        Console.WriteLine();
        Console.WriteLine($"{"operação",-34}{"ok",7}{"erros",7}{"p50 ms",10}{"p95 ms",10}{"máx ms",10}");
        foreach (var op in _ok.Keys.Union(_fail.Keys).OrderBy(x => x))
        {
            var v = _ok.TryGetValue(op, out var bag) ? bag.OrderBy(x => x).ToArray() : Array.Empty<double>();
            _fail.TryGetValue(op, out var f);
            double p(double q) => v.Length == 0 ? 0 : v[Math.Min(v.Length - 1, (int)Math.Ceiling(q * v.Length) - 1)];
            Console.WriteLine($"{op,-34}{v.Length,7}{f,7}{p(.5),10:0}{p(.95),10:0}{(v.Length == 0 ? 0 : v[^1]),10:0}");
        }
        if (!Checks.IsEmpty) { Console.WriteLine(); Console.WriteLine("Conferências:"); foreach (var c in Checks) Console.WriteLine("  " + c); }
        if (!_errors.IsEmpty) { Console.WriteLine(); Console.WriteLine("Erros (até 200):"); foreach (var e in _errors.Take(60)) Console.WriteLine("  " + e); }
    }
}

/// <summary>Uma conta de teste com a sua conexão de tempo real.</summary>
sealed class Bot
{
    public int Index; public string Username = ""; public string Token = ""; public int UserId;
    public HubConnection? Hub;
    public ClientWebSocket? Socket;   // para derrubar a conexão "na marra" (como internet caindo)
    public readonly ConcurrentQueue<(DateTime At, int UserId, bool Joined)> VoiceEvents = new();
    public readonly ConcurrentQueue<(DateTime At, string Mode)> ModeEvents = new();
    public readonly ConcurrentDictionary<string, DateTime> MessagesSeen = new();
}

static class Program
{
    static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    static HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    static async Task<int> Main(string[] args)
    {
        Options? o;
        try { o = Options.Parse(args); } catch (Exception ex) { Console.WriteLine(ex.Message); o = null; }
        if (o == null)
        {
            Console.WriteLine("Uso: VYRON.LoadTest --server URL --channel ID_SALA_DE_VOZ [--bots 10] [--invite CODIGO] [--register]");
            Console.WriteLine("      [--text-channel ID] [--minutes 1] [--scenario tudo|entrar|voz|modo|quedas|mensagens]");
            Console.WriteLine("      [--prefix vyronbot] [--password SENHA] [--admin-user USUARIO --admin-pass SENHA]");
            return 1;
        }
        var stats = new Stats();
        Console.WriteLine($"VYRON — teste de carga em {o.Server}: {o.Bots} robôs, sala de voz {o.VoiceChannel}, cenário \"{o.Scenario}\"");

        var bots = await Login(o, stats);
        if (bots.Count == 0) { Console.WriteLine("Nenhum robô conseguiu entrar. Use --register (cadastro aberto) ou crie as contas antes."); stats.Print(); return 2; }
        Console.WriteLine($"{bots.Count} robôs com sessão.");

        if (o.Invite.Length > 0)
            await Parallel.ForEachAsync(bots, new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (b, _) =>
                await stats.Time("convite (entrar no servidor)", () => Post(o, b, "/api/invites/join", new { code = o.Invite }, okConflict: true)));

        await Phase("conectando o tempo real e entrando na sala", () => Parallel.ForEachAsync(bots, new ParallelOptions { MaxDegreeOfParallelism = 25 }, async (b, _) =>
        {
            if (await stats.Time("tempo real: conectar", () => Connect(o, b)))
                await stats.Time("hub: VoiceJoin", () => b.Hub!.InvokeAsync("VoiceJoin", o.VoiceChannel));
        }));

        bool all = o.Scenario == "tudo";
        if (all || o.Scenario == "voz") await VoiceChurn(o, bots, stats);
        if (all || o.Scenario == "modo") await ModeSwitch(o, bots, stats);
        if (all || o.Scenario == "quedas") await Drops(o, bots, stats);
        if ((all || o.Scenario == "mensagens") && o.TextChannel > 0) await Messages(o, bots, stats);

        await Phase("saindo", () => Parallel.ForEachAsync(bots, async (b, _) =>
        {
            if (b.Hub == null) return;
            try { await b.Hub.InvokeAsync("VoiceLeave"); } catch { }
            try { await b.Hub.DisposeAsync(); } catch { }
        }));

        if (o.AdminUser.Length > 0) await PrintServerStatus(o);
        stats.Print();
        return 0;
    }

    static async Task Phase(string name, Func<Task> run)
    {
        Console.Write($"• {name}... ");
        var sw = Stopwatch.StartNew();
        await run();
        Console.WriteLine($"{sw.Elapsed.TotalSeconds:0.0}s");
    }

    // ── contas ─────────────────────────────────────────────────
    static async Task<List<Bot>> Login(Options o, Stats stats)
    {
        var cacheFile = Path.Combine(AppContext.BaseDirectory, $"tokens-{new Uri(o.Server).Host}-{o.Prefix}.json");
        Dictionary<string, (string Token, int Id)> cache = new();
        try { if (File.Exists(cacheFile)) cache = JsonSerializer.Deserialize<Dictionary<string, CachedToken>>(File.ReadAllText(cacheFile))!.ToDictionary(x => x.Key, x => (x.Value.Token, x.Value.Id)); } catch { }
        var bots = new List<Bot>();
        for (int i = 0; i < o.Bots; i++)
        {
            var name = $"{o.Prefix}{i + 1:00}";
            var b = new Bot { Index = i, Username = name };
            if (cache.TryGetValue(name, out var c) && await TokenWorks(o, c.Token)) { b.Token = c.Token; b.UserId = c.Id; bots.Add(b); continue; }
            var auth = await Auth(o, stats, name, "login");
            if (auth == null && o.Register) auth = await Auth(o, stats, name, "register");
            if (auth == null) continue;
            b.Token = auth.Value.Token; b.UserId = auth.Value.Id; bots.Add(b);
            cache[name] = (b.Token, b.UserId);
        }
        try { File.WriteAllText(cacheFile, JsonSerializer.Serialize(cache.ToDictionary(x => x.Key, x => new CachedToken(x.Value.Token, x.Value.Id)))); } catch { }
        return bots;
    }

    sealed record CachedToken(string Token, int Id);

    static async Task<bool> TokenWorks(Options o, string token)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, o.Server + "/api/social/me");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var r = await Http.SendAsync(req);
            return r.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    /// <summary>Login/cadastro respeitando o limite do servidor (10 por minuto por IP): espera e tenta de novo.</summary>
    static async Task<(string Token, int Id)?> Auth(Options o, Stats stats, string user, string kind)
    {
        for (int attempt = 0; attempt < 8; attempt++)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                using var r = await Http.PostAsJsonAsync($"{o.Server}/api/auth/{kind}", new { username = user, password = o.Password, remember = true });
                if (r.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    var wait = r.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(15);
                    Console.WriteLine($"  limite de login do servidor: esperando {wait.TotalSeconds:0}s ({user})");
                    await Task.Delay(wait + TimeSpan.FromSeconds(1));
                    continue;
                }
                if (!r.IsSuccessStatusCode) return null;
                var a = await r.Content.ReadFromJsonAsync<JsonElement>(Web);
                stats.Ok("conta: " + kind, sw.Elapsed.TotalMilliseconds);
                return (a.GetProperty("token").GetString()!, a.GetProperty("userId").GetInt32());
            }
            catch (Exception ex) { stats.Fail("conta: " + kind, ex); await Task.Delay(2000); }
        }
        return null;
    }

    static async Task Post(Options o, Bot b, string path, object body, bool okConflict = false)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, o.Server + path) { Content = JsonContent.Create(body) };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", b.Token);
        req.Headers.TryAddWithoutValidation("X-Vyron-Version", "5.6.0");
        using var r = await Http.SendAsync(req);
        if (r.IsSuccessStatusCode || (okConflict && (int)r.StatusCode is 400 or 409)) return;
        throw new HttpRequestException($"HTTP {(int)r.StatusCode}: {Trim(await r.Content.ReadAsStringAsync())}");
    }

    static async Task<string> Get(Options o, Bot b, string path)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, o.Server + path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", b.Token);
        req.Headers.TryAddWithoutValidation("X-Vyron-Version", "5.6.0");
        using var r = await Http.SendAsync(req);
        var body = await r.Content.ReadAsStringAsync();
        if (!r.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)r.StatusCode}: {Trim(body)}");
        return body;
    }

    static string Trim(string s) => s.Length > 160 ? s[..160] + "…" : s;

    // ── tempo real ─────────────────────────────────────────────
    static async Task Connect(Options o, Bot b)
    {
        var hub = new HubConnectionBuilder()
            .WithUrl(o.Server + "/hubs/chat", opt =>
            {
                opt.Transports = HttpTransportType.WebSockets;
                opt.SkipNegotiation = true;
                // conexão própria: dá para derrubar "na marra" (Abort), como a internet caindo — sem avisar o servidor
                opt.WebSocketFactory = async (ctx, ct) =>
                {
                    var ws = new ClientWebSocket();
                    ws.Options.SetRequestHeader("Authorization", "Bearer " + b.Token);
                    await ws.ConnectAsync(ctx.Uri, ct);
                    b.Socket = ws;
                    return ws;
                };
            })
            .Build();
        hub.On<JsonElement, bool>("VoiceStateChanged", (m, joined) =>
        {
            if (m.TryGetProperty("userId", out var u)) b.VoiceEvents.Enqueue((DateTime.UtcNow, u.GetInt32(), joined));
        });
        hub.On<int, string>("VoiceModeChanged", (ch, mode) => { if (ch == o.VoiceChannel) b.ModeEvents.Enqueue((DateTime.UtcNow, mode)); });
        hub.On<JsonElement>("MessageCreated", m =>
        {
            if (m.TryGetProperty("content", out var c) && c.GetString() is string s && s.StartsWith("carga#")) b.MessagesSeen.TryAdd(s, DateTime.UtcNow);
        });
        await hub.StartAsync();
        b.Hub = hub;
    }

    // ── cenários ───────────────────────────────────────────────
    /// <summary>Todo mundo mexendo no microfone e pedindo o "como entrar na sala" (o que o app faz ao trocar de modo).</summary>
    static Task VoiceChurn(Options o, List<Bot> bots, Stats stats) => Phase($"cenário voz ({o.Minutes} min: microfone e entrada na sala)", async () =>
    {
        var until = DateTime.UtcNow.AddMinutes(o.Minutes);
        await Parallel.ForEachAsync(bots, new ParallelOptions { MaxDegreeOfParallelism = bots.Count }, async (b, _) =>
        {
            var rnd = new Random(b.Index * 7919);
            while (DateTime.UtcNow < until && b.Hub != null)
            {
                await Task.Delay(rnd.Next(3000, 9000));
                await stats.Time("hub: VoiceUpdate", () => b.Hub.InvokeAsync("VoiceUpdate", rnd.Next(2) == 0, false, false, false));
                if (rnd.Next(4) == 0) await stats.Time("api: entrar na sala (connect)", () => Get(o, b, $"/api/voice/channels/{o.VoiceChannel}/connect"));
            }
        });
    });

    /// <summary>Um robô "liga a câmera": a sala vai para o modo vídeo; desliga: em ~20 s volta para só áudio. Mede o aviso e a corrida de reconexão.</summary>
    static Task ModeSwitch(Options o, List<Bot> bots, Stats stats) => Phase("cenário troca de modo (só áudio ↔ vídeo)", async () =>
    {
        var cam = bots[0];
        if (cam.Hub == null) return;
        foreach (var b in bots) b.ModeEvents.Clear();
        var t0 = DateTime.UtcNow;
        await stats.Time("hub: VoiceRequestVideo", () => cam.Hub.InvokeAsync("VoiceRequestVideo", o.VoiceChannel));
        await stats.Time("hub: VoiceUpdate (câmera)", () => cam.Hub.InvokeAsync("VoiceUpdate", false, false, true, false));
        await Task.Delay(3000);
        int gotVideo = bots.Count(b => b.ModeEvents.Any(e => e.Mode == "trtc"));
        foreach (var b in bots) foreach (var e in b.ModeEvents.Where(e => e.Mode == "trtc").Take(1)) stats.Ok("aviso de troca → vídeo", (e.At - t0).TotalMilliseconds);
        stats.Check(gotVideo >= bots.Count(b => b.Hub != null) - 1, $"aviso \"modo vídeo\" chegou para {gotVideo}/{bots.Count} robôs");
        // corrida: todos reconectam ao mesmo tempo (como os apps fazem)
        await Parallel.ForEachAsync(bots, new ParallelOptions { MaxDegreeOfParallelism = bots.Count }, async (b, _) =>
        {
            var body = await stats.Time("api: connect (corrida → vídeo)", () => Get(o, b, $"/api/voice/channels/{o.VoiceChannel}/connect"));
            if (body != null && !body.Contains("\"trtc\"")) stats.Fail("modo errado após troca", new Exception("esperava trtc"));
        });
        await Task.Delay(5000);
        var t1 = DateTime.UtcNow;
        await stats.Time("hub: VoiceUpdate (desliga câmera)", () => cam.Hub.InvokeAsync("VoiceUpdate", false, false, false, false));
        Console.Write("(esperando a sala voltar para só áudio, até 45 s) ");
        for (int i = 0; i < 45 && !bots.Any(b => b.ModeEvents.Any(e => e.Mode == "livekit" && e.At > t1)); i++) await Task.Delay(1000);
        var back = bots.SelectMany(b => b.ModeEvents.Where(e => e.Mode == "livekit" && e.At > t1)).Select(e => (e.At - t1).TotalSeconds).DefaultIfEmpty(-1).Min();
        stats.Check(back is > 15 and < 40, back < 0 ? "a sala NÃO voltou para só áudio em 45 s (LiveKit desligado no servidor? sala presa por app antigo ou rede?)" : $"a sala voltou para só áudio em {back:0.0}s (esperado ~20 s)");
        if (back >= 0)
            await Parallel.ForEachAsync(bots, new ParallelOptions { MaxDegreeOfParallelism = bots.Count }, async (b, _) =>
                await stats.Time("api: connect (corrida → áudio)", () => Get(o, b, $"/api/voice/channels/{o.VoiceChannel}/connect")));
    });

    /// <summary>Internet caindo: derruba a conexão de 30% dos robôs sem avisar. Ninguém deve "sair da sala" se voltar em até 20 s.</summary>
    static Task Drops(Options o, List<Bot> bots, Stats stats) => Phase("cenário quedas de internet", async () =>
    {
        var alive = bots.Where(b => b.Hub != null && b.Socket != null).ToList();
        if (alive.Count < 3) { stats.Check(false, "poucos robôs conectados para o teste de quedas"); return; }
        var watcher = alive[0];
        var victims = alive.Skip(1).Where((_, i) => i % 3 == 0).ToList();
        var t0 = DateTime.UtcNow;
        foreach (var v in victims) { try { v.Socket!.Abort(); } catch { } }
        await Task.Delay(5000);   // "internet volta" depois de 5 s: nova conexão + VoiceJoin (o app faz isso sozinho)
        await Parallel.ForEachAsync(victims, async (v, _) =>
        {
            try { await v.Hub!.DisposeAsync(); } catch { }
            v.Hub = null;
            if (await stats.Time("reconectar depois da queda", () => Connect(o, v)))
                await stats.Time("hub: VoiceJoin (volta)", () => v.Hub!.InvokeAsync("VoiceJoin", o.VoiceChannel));
        });
        await Task.Delay(TimeSpan.FromSeconds(25));   // passa da tolerância de 20 s do servidor
        var victimIds = victims.Select(v => v.UserId).ToHashSet();
        int falseLeaves = watcher.VoiceEvents.Count(e => e.At > t0 && !e.Joined && victimIds.Contains(e.UserId));
        stats.Check(falseLeaves == 0, $"quedas de 5 s: {falseLeaves} \"saiu da sala\" falsos vistos pelos outros (esperado 0; v5.5 dava {victims.Count})");

        // e quem cai e NÃO volta tem que sair depois de ~20 s
        var gone = victims.Last();
        var t1 = DateTime.UtcNow;
        try { gone.Socket!.Abort(); } catch { }
        DateTime? leftAt = null;
        for (int i = 0; i < 40 && leftAt == null; i++)
        {
            await Task.Delay(1000);
            leftAt = watcher.VoiceEvents.Where(e => e.At > t1 && !e.Joined && e.UserId == gone.UserId).Select(e => (DateTime?)e.At).FirstOrDefault();
        }
        stats.Check(leftAt != null && (leftAt.Value - t1).TotalSeconds is > 15 and < 40,
            leftAt == null ? "quem caiu e não voltou NÃO saiu da sala em 40 s" : $"quem caiu e não voltou saiu da sala em {(leftAt.Value - t1).TotalSeconds:0.0}s (esperado ~20 s + detecção da queda)");
        try { await gone.Hub!.DisposeAsync(); } catch { }
        gone.Hub = null;
    });

    /// <summary>Mensagens: cada robô manda algumas; mede quanto tempo leva para chegar nos outros.</summary>
    static Task Messages(Options o, List<Bot> bots, Stats stats) => Phase("cenário mensagens", async () =>
    {
        var live = bots.Where(b => b.Hub != null).ToList();
        await Parallel.ForEachAsync(live, async (b, _) => await stats.Time("hub: JoinChannel", () => b.Hub!.InvokeAsync("JoinChannel", o.TextChannel)));
        var listener = live[0];
        var sent = new ConcurrentDictionary<string, DateTime>();
        await Parallel.ForEachAsync(live.Skip(1), async (b, _) =>
        {
            for (int i = 0; i < 5; i++)
            {
                var text = $"carga#{b.Index}-{i}-{Guid.NewGuid():N}"[..24];
                sent[text] = DateTime.UtcNow;
                await stats.Time("api: enviar mensagem", () => Post(o, b, $"/api/channels/{o.TextChannel}/messages", new { content = text, type = "Text" }));
                await Task.Delay(700);   // abaixo do limite de 20 a cada 10 s
            }
        });
        await Task.Delay(3000);
        foreach (var (text, at) in sent)
            if (listener.MessagesSeen.TryGetValue(text, out var seen)) stats.Ok("mensagem chegou nos outros", (seen - at).TotalMilliseconds);
        stats.Check(listener.MessagesSeen.Count >= sent.Count * 0.98, $"{listener.MessagesSeen.Count}/{sent.Count} mensagens chegaram");
    });

    static async Task PrintServerStatus(Options o)
    {
        var admin = await Auth(o, new Stats(), o.AdminUser, "login");
        if (admin == null) { Console.WriteLine("(não consegui entrar com a conta de administrador)"); return; }
        try
        {
            var b = new Bot { Token = admin.Value.Token };
            var status = await Get(o, b, "/api/diagnostics/status");
            Console.WriteLine();
            Console.WriteLine("Estado do servidor:");
            Console.WriteLine(JsonSerializer.Serialize(JsonDocument.Parse(status).RootElement, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        }
        catch (Exception ex) { Console.WriteLine("(estado do servidor: " + ex.Message + ")"); }
    }
}
