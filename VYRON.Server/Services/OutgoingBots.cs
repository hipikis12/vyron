using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;

namespace Vyron.Server.Services;

/// <summary>
/// v5.7 — Bots: quando alguém manda no canal uma mensagem que começa com o prefixo do bot (ex.: "!clima"),
/// o servidor envia um POST (JSON) para o endereço do bot. Se o bot responder com {"content":"..."},
/// a resposta aparece no canal na hora; ele também pode responder depois pela URL do webhook.
/// Segurança: só https, sem seguir redirecionamentos, nunca para a rede interna da VPS (127.0.0.1, 10.x, 192.168.x...),
/// assinatura HMAC-SHA256 em X-Vyron-Signature e fila limitada (um bot lento não trava o servidor).
/// </summary>
public sealed class OutgoingBots(IServiceProvider services, ILogger<OutgoingBots> log) : BackgroundService
{
    static readonly ConcurrentDictionary<int, byte> ChannelsWithBots = new();
    readonly Channel<(int ChannelId, long MessageId, int UserId, string Content)> _queue =
        System.Threading.Channels.Channel.CreateBounded<(int, long, int, string)>(new BoundedChannelOptions(500) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    /// <summary>Atualiza o cache "este canal tem bot" (chamado ao criar/editar/excluir webhooks).</summary>
    public static void SetChannel(int channelId, bool hasBots)
    {
        if (hasBots) ChannelsWithBots[channelId] = 0; else ChannelsWithBots.TryRemove(channelId, out _);
    }

    /// <summary>Mensagem nova de uma pessoa no canal: se o canal tem bot, a conferência do prefixo vai para a fila.</summary>
    public void MaybeDispatch(int channelId, long messageId, int userId, string content)
    {
        if (!ChannelsWithBots.ContainsKey(channelId) || string.IsNullOrWhiteSpace(content)) return;
        _queue.Writer.TryWrite((channelId, messageId, userId, content));
    }

    // ── HTTP protegido ─────────────────────────────────────────
    static readonly HttpClient Http = CreateClient();
    /// <summary>v7.35: o mesmo cliente protegido (só IP público, sem redirecionar) para o webhook do sistema das lojas.</summary>
    internal static HttpClient SafeHttp => Http;

    static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(5),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            // resolve o nome e só conecta em IP público (impede o bot de apontar para serviços internos da VPS)
            ConnectCallback = (ctx, ct) => ConnectPublicAsync(ctx.DnsEndPoint.Host, ctx.DnsEndPoint.Port, a => !IsPrivate(a),
                "O endereço do bot aponta para uma rede interna (não permitido).", ct)
        };
        var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("VYRON-Bot/1.0");
        return http;
    }

    /// <summary>
    /// v7.93: conecta num dos endereços PÚBLICOS do nome, IPv4 primeiro, e tenta o próximo se um falhar.
    /// Antes ia só no primeiro endereço que o DNS devolvia — muitas vezes IPv6 — e numa VPS sem saída IPv6 (a 177.153.68.54)
    /// toda conexão falhava: sem prévia de link, sem bots/webhooks de saída.
    /// </summary>
    internal static async ValueTask<Stream> ConnectPublicAsync(string host, int port, Func<IPAddress, bool> allowed, string blockedMessage, CancellationToken ct)
    {
        var addresses = IPAddress.TryParse(host.Trim('[', ']'), out var lit) ? new[] { lit } : await Dns.GetHostAddressesAsync(host, ct);
        var list = addresses.Where(allowed)
            .OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork || a.IsIPv4MappedToIPv6 ? 0 : 1)
            .Take(6).ToList();
        if (list.Count == 0) throw new HttpRequestException(blockedMessage);
        Exception? last = null;
        foreach (var ip in list)
        {
            var socket = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            using var each = CancellationTokenSource.CreateLinkedTokenSource(ct);
            each.CancelAfter(TimeSpan.FromSeconds(list.Count > 1 ? 2.5 : 5));   // um endereço mudo não come o tempo todo
            try { await socket.ConnectAsync(new IPEndPoint(ip, port), each.Token); return new NetworkStream(socket, ownsSocket: true); }
            catch (Exception ex) { socket.Dispose(); last = ex; if (ct.IsCancellationRequested) throw; }
        }
        throw new HttpRequestException($"Não conectou em {host} ({list.Count} endereço(s)).", last);
    }

    public static bool IsPrivate(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return b[0] == 0 || b[0] == 10 || b[0] == 127 || b[0] >= 224
                || (b[0] == 169 && b[1] == 254) || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168)
                || (b[0] == 100 && b[1] >= 64 && b[1] <= 127) || (b[0] == 198 && (b[1] == 18 || b[1] == 19)) || (b[0] == 192 && b[1] == 0 && b[2] == 0);
        }
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = ip.GetAddressBytes();
            if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || ip.Equals(IPAddress.IPv6Any) || (b[0] & 0xFE) == 0xFC) return true;
            // v7.01: IPv6 que carrega um IPv4 dentro (NAT64 64:ff9b::/96, 6to4 2002::/16, "compatível" ::a.b.c.d) vale o IPv4 de dentro;
            // Teredo (2001::/32) e documentação (2001:db8::/32) nunca
            if (b[0] == 0x20 && b[1] == 0x01 && ((b[2] == 0 && b[3] == 0) || (b[2] == 0x0d && b[3] == 0xb8))) return true;
            if (b[0] == 0 && b[1] == 0x64 && b[2] == 0xff && b[3] == 0x9b && b.Skip(4).Take(8).All(x => x == 0)) return IsPrivate(new IPAddress(b[12..16]));
            if (b[0] == 0x20 && b[1] == 0x02) return IsPrivate(new IPAddress(b[2..6]));
            if (b.Take(12).All(x => x == 0)) return true;   // ::a.b.c.d (obsoleto) e ::1
            return false;
        }
        return true;
    }

    /// <summary>Problema no endereço do bot (null = ok). Só https e sem usuário/senha na URL.</summary>
    public static string? UrlProblem(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (url.Length > 500) return "Endereço grande demais.";
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return "O endereço do bot precisa começar com https://";
        if (!string.IsNullOrEmpty(u.UserInfo)) return "Não coloque usuário/senha no endereço do bot.";
        if (u.IsLoopback || u.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return "O bot não pode estar na própria VPS (localhost).";
        if (IPAddress.TryParse(u.Host, out var ip) && IsPrivate(ip)) return "O bot não pode estar numa rede interna.";
        return null;
    }

    public static string Sign(string secret, string body) =>
        "sha256=" + Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body))).ToLowerInvariant();

    // ── fila ───────────────────────────────────────────────────
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var _bg = Vyron.Server.Data.DbSetup.Background();   // v7.40: conexões do banco do grupo das tarefas de fundo
        try
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            foreach (var cid in await db.Webhooks.AsNoTracking().Where(w => w.OutgoingUrl != "").Select(w => w.ChannelId).Distinct().ToListAsync(stop)) SetChannel(cid, true);
        }
        catch (Exception ex) { log.LogWarning("Bots: não consegui carregar os canais com bot: {Error}", ex.Message); }

        while (!stop.IsCancellationRequested)
        {
            (int ChannelId, long MessageId, int UserId, string Content) item;
            try { item = await _queue.Reader.ReadAsync(stop); }
            catch (OperationCanceledException) { break; }
            try { await Handle(item.ChannelId, item.MessageId, item.UserId, item.Content, stop); }
            catch (Exception ex) { log.LogWarning("Bots: falha ao entregar comando do canal {Channel}: {Error}", item.ChannelId, ex.Message); }
        }
    }

    async Task Handle(int channelId, long messageId, int userId, string content, CancellationToken stop)
    {
        using var scope = services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<AppDbContext>();
        var hooks = await db.Webhooks.Where(w => w.ChannelId == channelId && w.OutgoingUrl != "").ToListAsync(stop);
        var text = content.TrimStart();
        foreach (var w in hooks.Where(w => w.CommandPrefix.Length > 0 && text.StartsWith(w.CommandPrefix, StringComparison.OrdinalIgnoreCase)))
        {
            var rest = text[w.CommandPrefix.Length..].Trim();
            var space = rest.IndexOfAny(new[] { ' ', '\n', '\t' });
            var command = (space < 0 ? rest : rest[..space]).ToLowerInvariant();
            var args = space < 0 ? "" : rest[(space + 1)..].Trim();
            var user = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => new { u.Id, u.Username }).FirstOrDefaultAsync(stop);
            var display = await db.UserProfiles.AsNoTracking().Where(p => p.UserId == userId).Select(p => p.DisplayName).FirstOrDefaultAsync(stop);
            var channel = await db.Channels.AsNoTracking().Where(c => c.Id == channelId).Select(c => new { c.Name, c.ServerId }).FirstOrDefaultAsync(stop);
            var body = JsonSerializer.Serialize(new
            {
                type = "command", webhookId = w.Id, serverId = channel?.ServerId ?? 0, channelId, channelName = channel?.Name ?? "", messageId,
                author = new { id = userId, username = user?.Username ?? "", displayName = string.IsNullOrWhiteSpace(display) ? user?.Username ?? "" : display },
                content, command, args, sentAt = DateTime.UtcNow
            });
            using var req = new HttpRequestMessage(HttpMethod.Post, w.OutgoingUrl) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            req.Headers.TryAddWithoutValidation("X-Vyron-Event", "command");
            req.Headers.TryAddWithoutValidation("X-Vyron-Signature", Sign(w.OutgoingSecret, body));
            string reply = "", replyName = "";
            try
            {
                using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, stop);
                if (!resp.IsSuccessStatusCode) { log.LogInformation("Bot {Hook} respondeu HTTP {Code}", w.Id, (int)resp.StatusCode); continue; }
                // resposta imediata opcional: {"content":"...","username":"..."} (até 16 KB)
                var raw = await ReadLimited(resp, 16 * 1024, stop);
                if (raw.TrimStart().StartsWith('{'))
                {
                    using var doc = JsonDocument.Parse(raw);
                    if (doc.RootElement.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String) reply = c.GetString() ?? "";
                    if (doc.RootElement.TryGetProperty("username", out var n) && n.ValueKind == JsonValueKind.String) replyName = n.GetString() ?? "";
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                log.LogInformation("Bot {Hook} não respondeu: {Error}", w.Id, ex.Message);
                continue;
            }
            if (reply.Trim().Length > 0) await sp.GetRequiredService<WebhookPoster>().Post(w, reply, replyName);
        }
    }

    static async Task<string> ReadLimited(HttpResponseMessage resp, int max, CancellationToken ct)
    {
        await using var s = await resp.Content.ReadAsStreamAsync(ct);
        var buf = new byte[max];
        int total = 0, n;
        while (total < max && (n = await s.ReadAsync(buf.AsMemory(total, max - total), ct)) > 0) total += n;
        return Encoding.UTF8.GetString(buf, 0, total);
    }
}
