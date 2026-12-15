using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text.Json;

namespace Vyron;

/// <summary>
/// v6.13 — Conexão à prova de rede ruim (como o navegador faz):
///  • DNS: usa o do Windows; se ele falhar ou demorar (v6.19: mais de 400 ms), pergunta também aos DNS seguros
///    (Cloudflare 1.1.1.1 e Google 8.8.8.8, por HTTPS e pelo IP) e fica com a primeira resposta.
///  • IPv4 e IPv6 ao mesmo tempo ("Happy Eyeballs"): tenta o primeiro endereço e, se em 250 ms não conectar, já tenta
///    o próximo (do outro tipo) em paralelo; fica com o que conectar primeiro. IPv6 quebrado não trava mais o app.
/// Todas as conexões do app com o servidor (API, tempo real, anexos, relatórios) passam por aqui.
/// O navegador embutido (salas de voz) recebe os endereços achados pelo DNS seguro quando o do Windows falha.
/// </summary>
internal static class NetFix
{
    static readonly ConcurrentDictionary<string, (IPAddress[] Addrs, DateTime At, bool ViaDoh)> Cache = new(StringComparer.OrdinalIgnoreCase);
    static readonly HttpClient Doh = new(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(4) }) { Timeout = TimeSpan.FromSeconds(5) };

    /// <summary>Hosts que só resolveram pelo DNS seguro (o DNS do Windows falhou) → regras para o navegador embutido.</summary>
    public static IEnumerable<(string Host, IPAddress Addr)> DohOnlyHosts =>
        Cache.Where(kv => kv.Value.ViaDoh && kv.Value.Addrs.Length > 0)
             .Select(kv => (kv.Key, kv.Value.Addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? kv.Value.Addrs[0]));

    // ── clientes HTTP ───────────────────────────────────────────
    public static SocketsHttpHandler Handler(bool decompress = true) => new()
    {
        ConnectCallback = ConnectAsync,
        ConnectTimeout = TimeSpan.FromSeconds(15),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),   // troca de rede (Wi-Fi → cabo) pega endereços novos
        AutomaticDecompression = decompress ? DecompressionMethods.All : DecompressionMethods.None,
    };

    // v7.40: um só "motor" de conexões para o app inteiro (por tipo: com/sem compactação). Antes cada tela e cada envio de arquivo
    // criava o seu — conexão nova (TCP + HTTPS) a cada upload/download e várias conexões paradas com o mesmo servidor.
    // O HttpClient de cada tela continua com o próprio tempo limite; só as conexões são compartilhadas (e nunca fechadas pelo "using").
    static readonly Lazy<SocketsHttpHandler> SharedPlain = new(() => Handler(true)), SharedRaw = new(() => Handler(false));
    public static HttpClient Client(TimeSpan timeout, bool decompress = true) =>
        new(decompress ? SharedPlain.Value : SharedRaw.Value, disposeHandler: false) { Timeout = timeout };

    /// <summary>WebSocket do tempo real (SignalR) pela mesma conexão resistente.</summary>
    public static async ValueTask<WebSocket> OpenWebSocket(Uri uri, IDictionary<string, string> headers, Func<Task<string?>>? token, CancellationToken ct)
    {
        var ws = new ClientWebSocket();
        foreach (var h in headers) ws.Options.SetRequestHeader(h.Key, h.Value);
        if (token != null && await token() is { Length: > 0 } t) ws.Options.SetRequestHeader("Authorization", "Bearer " + t);
        try { await ws.ConnectAsync(uri, new HttpMessageInvoker(Handler(false)), ct); return ws; }
        catch { ws.Dispose(); throw; }
    }

    /// <summary>Tempo real (SignalR): negociação e WebSocket pela conexão resistente.</summary>
    public static void UseFor(Microsoft.AspNetCore.Http.Connections.Client.HttpConnectionOptions o)
    {
        o.HttpMessageHandlerFactory = _ => Handler(false);
        o.WebSocketFactory = async (ctx, ct) => await OpenWebSocket(ctx.Uri, ctx.Options.Headers, ctx.Options.AccessTokenProvider, ct);
    }

    static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext ctx, CancellationToken ct)
    {
        var addrs = await Resolve(ctx.DnsEndPoint.Host, ct);
        var socket = await Connect(addrs, ctx.DnsEndPoint.Port, ct);
        return new NetworkStream(socket, ownsSocket: true);
    }

    // ── DNS ─────────────────────────────────────────────────────
    /// <summary>DNS seguros de reserva (por HTTPS, direto pelo IP). Perguntamos aos dois juntos e fica o que responder primeiro.</summary>
    public static readonly (string Name, string Template)[] DohServers =
    {
        ("Cloudflare (1.1.1.1)", "https://1.1.1.1/dns-query?name={0}&type={1}"),
        ("Google (8.8.8.8)", "https://8.8.8.8/resolve?name={0}&type={1}"),
    };

    /// <summary>
    /// v6.19 — corrida de DNS: pergunta ao DNS do Windows; se ele não responder em 400 ms, pergunta também aos DNS seguros
    /// e fica com o primeiro que trouxer o endereço. DNS da operadora lento não atrasa mais a entrada nas salas.
    /// </summary>
    public static async Task<IPAddress[]> Resolve(string host, CancellationToken ct = default)
    {
        if (IPAddress.TryParse(host, out var ip)) return new[] { ip };
        if (Cache.TryGetValue(host, out var c) && DateTime.UtcNow - c.At < TimeSpan.FromMinutes(5) && c.Addrs.Length > 0) return c.Addrs;
        var sysTask = SystemDns(host, TimeSpan.FromSeconds(4), ct);
        if (await Task.WhenAny(sysTask, Task.Delay(400, ct)) == sysTask && sysTask.Result.Length > 0)
        {
            Cache[host] = (sysTask.Result, DateTime.UtcNow, false); return sysTask.Result;
        }
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var dohTask = SecureDns(host, stop.Token);
        var pending = new List<Task<IPAddress[]>> { sysTask, dohTask };
        while (pending.Count > 0)
        {
            var t = await Task.WhenAny(pending);
            pending.Remove(t);
            var r = await t;
            if (r.Length == 0) continue;
            bool viaDoh = t == dohTask;
            if (!viaDoh) stop.Cancel();
            Cache[host] = (r, DateTime.UtcNow, viaDoh);
            if (viaDoh) Log(sysTask.IsCompleted ? $"DNS do Windows falhou para {host}: usando o DNS seguro" : $"DNS do Windows lento para {host}: usando o DNS seguro");
            return r;
        }
        if (c.Addrs is { Length: > 0 }) return c.Addrs;   // sem DNS nenhum agora: o último endereço conhecido
        throw new HttpRequestException($"Não foi possível achar o endereço de {host} (o DNS do Windows e o DNS seguro falharam).", null, HttpStatusCode.ServiceUnavailable);
    }

    public static async Task<IPAddress[]> SystemDns(string host, TimeSpan timeout, CancellationToken ct = default)
    {
        try
        {
            using var t = CancellationTokenSource.CreateLinkedTokenSource(ct); t.CancelAfter(timeout);
            var r = await Dns.GetHostAddressesAsync(host, t.Token);
            // resposta "boba" de DNS de operadora/bloqueio (0.0.0.0, 127.x) não vale
            return r.Where(a => !IPAddress.IsLoopback(a) && !a.Equals(IPAddress.Any) && !a.Equals(IPAddress.IPv6Any)).ToArray();
        }
        catch { return Array.Empty<IPAddress>(); }
    }

    /// <summary>DNS por HTTPS direto pelo IP (Cloudflare e Google ao mesmo tempo; vale o primeiro). Pede IPv4 e IPv6 juntos.</summary>
    public static async Task<IPAddress[]> SecureDns(string host, CancellationToken ct = default)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var tasks = DohServers.Select(s => SecureDnsOne(s.Template, host, stop.Token)).ToList();
        while (tasks.Count > 0)
        {
            var t = await Task.WhenAny(tasks);
            tasks.Remove(t);
            var r = await t;
            if (r.Length > 0) { stop.Cancel(); return r; }
        }
        return Array.Empty<IPAddress>();
    }

    static async Task<IPAddress[]> SecureDnsOne(string template, string host, CancellationToken ct)
    {
        var a = Query(template, host, "A", ct); var aaaa = Query(template, host, "AAAA", ct);
        return (await a).Concat(await aaaa).ToArray();
    }

    // ── medição (Testar conexão) ───────────────────────────────
    /// <summary>Quanto o DNS do Windows demora para responder (com ou sem endereço). -1 = não respondeu.</summary>
    public static async Task<long> TimeSystemDns(string host, TimeSpan timeout)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var t = new CancellationTokenSource(timeout);
            await Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork, t.Token);
            return sw.ElapsedMilliseconds;
        }
        catch (SocketException) { return sw.ElapsedMilliseconds; }   // "não existe" também é resposta
        catch { return -1; }
    }

    /// <summary>Quanto um DNS seguro demora para responder (com ou sem endereço). -1 = não respondeu.</summary>
    public static async Task<long> TimeSecureDns(string template, string host, TimeSpan timeout)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var t = new CancellationTokenSource(timeout);
            using var req = new HttpRequestMessage(HttpMethod.Get, string.Format(template, Uri.EscapeDataString(host), "A"));
            req.Headers.Accept.ParseAdd("application/dns-json");
            using var r = await Doh.SendAsync(req, t.Token);
            if (!r.IsSuccessStatusCode) return -1;
            using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(t.Token));
            return doc.RootElement.TryGetProperty("Status", out _) ? sw.ElapsedMilliseconds : -1;
        }
        catch { return -1; }
    }

    static async Task<IPAddress[]> Query(string template, string host, string type, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, string.Format(template, Uri.EscapeDataString(host), type));
            req.Headers.Accept.ParseAdd("application/dns-json");
            using var r = await Doh.SendAsync(req, ct);
            if (!r.IsSuccessStatusCode) return Array.Empty<IPAddress>();
            using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
            if (!doc.RootElement.TryGetProperty("Answer", out var ans) || ans.ValueKind != JsonValueKind.Array) return Array.Empty<IPAddress>();
            int want = type == "A" ? 1 : 28;
            return ans.EnumerateArray()
                .Where(x => x.TryGetProperty("type", out var t) && t.GetInt32() == want && x.TryGetProperty("data", out _))
                .Select(x => IPAddress.TryParse(x.GetProperty("data").GetString(), out var ip) ? ip : null)
                .Where(ip => ip != null).Select(ip => ip!).ToArray();
        }
        catch { return Array.Empty<IPAddress>(); }
    }

    // ── IPv4 e IPv6 ao mesmo tempo ─────────────────────────────
    public static async Task<Socket> Connect(IPAddress[] addrs, int port, CancellationToken ct)
    {
        // intercala os tipos (IPv6, IPv4, IPv6...) — se um tipo estiver quebrado, o outro entra em 250 ms
        var v6 = new Queue<IPAddress>(addrs.Where(a => a.AddressFamily == AddressFamily.InterNetworkV6));
        var v4 = new Queue<IPAddress>(addrs.Where(a => a.AddressFamily == AddressFamily.InterNetwork));
        var order = new List<IPAddress>();
        bool six = v6.Count > 0;
        while (v6.Count > 0 || v4.Count > 0)
        {
            if (six && v6.Count > 0) order.Add(v6.Dequeue()); else if (v4.Count > 0) order.Add(v4.Dequeue()); else order.Add(v6.Dequeue());
            six = !six;
        }
        if (order.Count == 0) throw new SocketException((int)SocketError.HostNotFound);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var running = new List<Task<Socket>>();
        Exception? last = null;
        int next = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (next < order.Count) running.Add(ConnectOne(order[next++], port, cts.Token));
            if (running.Count == 0) throw last ?? new SocketException((int)SocketError.HostUnreachable);
            var waits = new List<Task>(running);
            Task? delay = next < order.Count ? Task.Delay(250, cts.Token) : null;
            if (delay != null) waits.Add(delay);
            var done = await Task.WhenAny(waits);
            if (done == delay) continue;   // 250 ms sem resposta: começa o próximo endereço em paralelo
            var t = (Task<Socket>)done;
            running.Remove(t);
            if (t.Status == TaskStatus.RanToCompletion)
            {
                cts.Cancel();
                foreach (var other in running) _ = other.ContinueWith(o => { if (o.Status == TaskStatus.RanToCompletion) o.Result.Dispose(); }, TaskScheduler.Default);
                return t.Result;
            }
            last = t.Exception?.InnerException ?? last;
            if (running.Count == 0 && next >= order.Count) throw last ?? new SocketException((int)SocketError.HostUnreachable);
        }
    }

    static async Task<Socket> ConnectOne(IPAddress ip, int port, CancellationToken ct)
    {
        var s = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try { await s.ConnectAsync(new IPEndPoint(ip, port), ct); return s; }
        catch { s.Dispose(); throw; }
    }

    /// <summary>Ao abrir o app: já descobre o endereço do servidor (e do servidor de voz) — se o DNS do Windows falhar,
    /// o navegador embutido nasce sabendo o endereço certo.</summary>
    public static void Warmup(params string[] urls)
    {
        foreach (var u in urls)
            if (Uri.TryCreate(u, UriKind.Absolute, out var uri))
                _ = Task.Run(async () => { try { await Resolve(uri.Host); } catch { } });
    }

    /// <summary>Espera um pouco (no máximo <paramref name="max"/>) a descoberta de endereços começada no Warmup.</summary>
    public static async Task WaitWarm(TimeSpan max, params string[] hosts)
    {
        var until = DateTime.UtcNow + max;
        while (DateTime.UtcNow < until && hosts.Any(h => !Cache.ContainsKey(h))) await Task.Delay(100);
    }

    static void Log(string msg) { try { ErrorReporter.Crumb("rede", msg); } catch { } }
}
