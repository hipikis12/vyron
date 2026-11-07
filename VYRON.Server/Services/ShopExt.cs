using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Vyron.Server.Models;

namespace Vyron.Server.Services;

/// <summary>
/// v7.35 — Webhook do próprio sistema da loja: as chaves do Mercado Pago ficam SÓ com a loja (n8n, Make, Cloudflare Worker, site próprio).
///  1. "Pagar com Pix" → o VYRON manda para o endereço da loja (POST, JSON, assinado):
///       {"event":"vyron.charge","reference":"vyron-<servidor>-<ticket>","serverId","ticketId","ticketNumber","amountCents","amount":"19.90",
///        "description","callbackUrl","timestamp","nonce"}
///     A loja cria o Pix na conta dela e responde {"pixCode":"000201...","qrBase64":"(opcional, PNG em base64)"}.
///  2. Pagamento aprovado → o sistema da loja chama o callbackUrl (POST, JSON, assinado):
///       {"reference":"vyron-<servidor>-<ticket>","amountCents":1990,"timestamp":<segundos UTC>,"nonce":"<único>"}
///  Assinatura nos dois sentidos: cabeçalho X-Vyron-Signature = "sha256=" + HMAC-SHA256(segredo, timestamp + "." + corpo) e
///  X-Vyron-Timestamp = segundos UTC. O VYRON recusa: assinatura errada, hora com mais de 5 min de diferença, nonce repetido,
///  ticket de outra loja, ticket sem Pix pedido, valor diferente. Segredo por loja (cifrado no VYRON; dá para gerar outro).
/// </summary>
public static class ShopExt
{
    public static string NewSecret() => "vys_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

    public static string Sign(string secret, string timestamp, string body) =>
        "sha256=" + Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(timestamp + "." + body))).ToLowerInvariant();

    public static bool SameSig(string a, string b) =>
        a.Length == b.Length && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(a), Encoding.ASCII.GetBytes(b));

    public static string Reference(int serverId, int ticketId) => "vyron-" + serverId + "-" + ticketId;

    public static int? TicketOf(string? reference, int serverId)
    {
        var p = (reference ?? "").Split('-');
        return p.Length == 3 && p[0] == "vyron" && p[1] == serverId.ToString() && int.TryParse(p[2], out var t) ? t : null;
    }

    // nonces vistos nos últimos 10 min (anti-repetição)
    static readonly ConcurrentDictionary<string, DateTime> Seen = new();
    public static bool FreshNonce(int serverId, string nonce)
    {
        var now = DateTime.UtcNow;
        if (Seen.Count > 5000) foreach (var (k, v) in Seen) if (now - v > TimeSpan.FromMinutes(10)) Seen.TryRemove(k, out _);
        return nonce.Length is >= 8 and <= 100 && Seen.TryAdd(serverId + ":" + nonce, now);
    }

    public static bool TimeOk(string? ts) =>
        long.TryParse(ts, out var s) && Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - s) <= 300;

    /// <summary>Pede o Pix ao sistema da loja. null = não respondeu direito.</summary>
    public static async Task<(string Code, string QrBase64)?> Charge(string url, string secret, ShopTicket t, string shopName, string callbackUrl)
    {
        try
        {
            var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
            var body = JsonSerializer.Serialize(new
            {
                @event = "vyron.charge", reference = Reference(t.ServerId, t.Id), serverId = t.ServerId, ticketId = t.Id, ticketNumber = t.Number,
                amountCents = t.AmountCents, amount = (t.AmountCents / 100m).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                description = (shopName + " — " + t.ProductName).Length > 120 ? (shopName + " — " + t.ProductName)[..120] : shopName + " — " + t.ProductName,
                callbackUrl, timestamp = long.Parse(ts), nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant()
            });
            using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            req.Headers.TryAddWithoutValidation("X-Vyron-Timestamp", ts);
            req.Headers.TryAddWithoutValidation("X-Vyron-Signature", Sign(secret, ts, body));
            req.Headers.TryAddWithoutValidation("X-Vyron-Event", "vyron.charge");
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            using var res = await OutgoingBots.SafeHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            if (!res.IsSuccessStatusCode || res.Content.Headers.ContentLength > 400_000) return null;
            var text = await res.Content.ReadAsStringAsync(cts.Token);
            if (text.Length > 400_000) return null;
            using var doc = JsonDocument.Parse(text);
            var r = doc.RootElement;
            var code = r.TryGetProperty("pixCode", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() ?? "" : "";
            if (!code.StartsWith("000201") || code.Length > 600 || code.Any(ch => ch < 32 || ch > 126)) return null;   // BR Code de verdade
            var qr = r.TryGetProperty("qrBase64", out var q) && q.ValueKind == JsonValueKind.String ? q.GetString() ?? "" : "";
            if (qr.StartsWith("data:image/png;base64,")) qr = qr["data:image/png;base64,".Length..];
            try { var bytes = Convert.FromBase64String(qr); if (bytes.Length < 8 || bytes[0] != 0x89 || bytes[1] != 0x50) qr = ""; } catch { qr = ""; }   // só PNG
            return (code, qr);
        }
        catch { return null; }
    }
}
