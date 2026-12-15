using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Models;

namespace Vyron.Server.Services;

/// <summary>
/// v7.33 — Lojas, fase 3: o Pix é da PRÓPRIA loja (o dinheiro vai direto para ela; o VYRON não recebe nem guarda nada).
///  • Chave Pix da loja → o ticket mostra o "copia e cola" com o valor (padrão BR Code do Banco Central); a equipe confirma.
///  • Mercado Pago da loja (Access Token dela, cifrado) → Pix com QR Code e confirmação automática (o VYRON consulta o
///    pagamento a cada 30 s); aprovado = vendido + entrega automática.
/// </summary>
public static class ShopPay
{
    // ── BR Code (Pix "copia e cola") ───────────────────────────
    static string F(string id, string v) => id + v.Length.ToString("00") + v;

    static string Ascii(string s, int max)
    {
        var n = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in n)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (c < 128 && (char.IsLetterOrDigit(c) || c == ' ' || c == '.' || c == '-')) sb.Append(char.ToUpperInvariant(c));
        }
        var r = sb.ToString().Trim();
        return r.Length > max ? r[..max] : r;
    }

    static string Crc16(string payload)
    {
        ushort crc = 0xFFFF;
        foreach (var b in Encoding.ASCII.GetBytes(payload))
        {
            crc ^= (ushort)(b << 8);
            for (int i = 0; i < 8; i++) crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
        }
        return crc.ToString("X4");
    }

    /// <summary>Pix estático com valor e identificador (txid só letras/números, até 25).</summary>
    public static string BrCode(string key, string name, string city, int cents, string txid)
    {
        var acc = F("00", "br.gov.bcb.pix") + F("01", key.Trim());
        var tx = new string(txid.Where(char.IsLetterOrDigit).Take(25).ToArray()); if (tx.Length == 0) tx = "***";
        var p = F("00", "01") + F("26", acc) + F("52", "0000") + F("53", "986")
              + (cents > 0 ? F("54", (cents / 100m).ToString("0.00", CultureInfo.InvariantCulture)) : "")
              + F("58", "BR") + F("59", Ascii(name, 25) is { Length: > 0 } n ? n : "LOJA") + F("60", Ascii(city, 15) is { Length: > 0 } c ? c : "BRASIL")
              + F("62", F("05", tx)) + "6304";
        return p + Crc16(p);
    }

    /// <summary>Chave Pix aceitável: e-mail, telefone (+55...), CPF/CNPJ (só dígitos) ou chave aleatória (UUID).</summary>
    public static string? KeyProblem(string key)
    {
        key = key.Trim();
        if (key.Length == 0) return null;
        if (key.Length > 77) return "Chave Pix longa demais.";
        if (key.Contains('@') && key.Length >= 6) return null;
        if (key.StartsWith("+55") && key.Length is >= 13 and <= 14 && key[1..].All(char.IsDigit)) return null;
        var d = ShopTrust.Digits(key);
        if (d.Length == key.Length && (ShopTrust.ValidCpf(d) || ShopTrust.ValidCnpj(d))) return null;
        if (Guid.TryParse(key, out _)) return null;
        return "Chave Pix inválida. Use e-mail, telefone (+55DDDNÚMERO), CPF/CNPJ (só números) ou a chave aleatória.";
    }

    // ── Mercado Pago da loja ───────────────────────────────────
    static HttpRequestMessage Req(HttpMethod m, string path, string token)
    {
        var r = new HttpRequestMessage(m, path);
        r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return r;
    }

    public static async Task<bool> MpTokenOk(IHttpClientFactory f, string token)
    {
        try { using var r = await f.CreateClient("mercadopago").SendAsync(Req(HttpMethod.Get, "users/me", token)); return r.IsSuccessStatusCode; }
        catch { return false; }
    }

    public sealed record MpPix(long Id, string Code, string QrBase64);

    /// <summary>v7.35: token do "Conectar com Mercado Pago" (do VYRON para esta loja; vence e é renovado).</summary>
    public sealed record MpTok(string Access, string Refresh, DateTime ExpiresAt, long UserId);

    /// <summary>v7.35: troca o código da autorização (ou o refresh_token) pelo token (POST /oauth/token).</summary>
    public static async Task<MpTok?> MpOAuth(IHttpClientFactory f, Dictionary<string, string> form)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "oauth/token") { Content = new FormUrlEncodedContent(form) };
            using var r = await f.CreateClient("mercadopago").SendAsync(req);
            if (!r.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
            var root = doc.RootElement;
            var access = root.GetProperty("access_token").GetString() ?? "";
            var refresh = root.TryGetProperty("refresh_token", out var rt) ? rt.GetString() ?? "" : "";
            var secs = root.TryGetProperty("expires_in", out var ex) && ex.TryGetInt64(out var e) ? e : 15552000;
            var uid = root.TryGetProperty("user_id", out var u) && u.TryGetInt64(out var ui) ? ui : 0;
            return access.Length < 20 ? null : new MpTok(access, refresh, DateTime.UtcNow.AddSeconds(secs), uid);
        }
        catch { return null; }
    }

    /// <summary>Cria um pagamento Pix na conta da loja. O e-mail do comprador NÃO é enviado (vai um endereço técnico do ticket).</summary>
    public static async Task<MpPix?> MpCreate(IHttpClientFactory f, string token, int cents, string description, string externalRef, string payerEmail)
    {
        try
        {
            var body = JsonSerializer.Serialize(new
            {
                transaction_amount = Math.Round(cents / 100m, 2), description, payment_method_id = "pix", external_reference = externalRef,
                payer = new { email = payerEmail }, date_of_expiration = DateTime.UtcNow.AddHours(24).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'")
            });
            var req = Req(HttpMethod.Post, "v1/payments", token);
            req.Headers.Add("X-Idempotency-Key", Guid.NewGuid().ToString("N"));
            req.Content = new StringContent(body, Encoding.UTF8, "application/json");
            using var r = await f.CreateClient("mercadopago").SendAsync(req);
            if (!r.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
            var root = doc.RootElement;
            var td = root.GetProperty("point_of_interaction").GetProperty("transaction_data");
            return new MpPix(root.GetProperty("id").GetInt64(), td.GetProperty("qr_code").GetString() ?? "", td.TryGetProperty("qr_code_base64", out var q) ? q.GetString() ?? "" : "");
        }
        catch { return null; }
    }

    public static async Task<string?> MpStatus(IHttpClientFactory f, string token, long id)
    {
        try
        {
            using var r = await f.CreateClient("mercadopago").SendAsync(Req(HttpMethod.Get, "v1/payments/" + id, token));
            if (!r.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
            return doc.RootElement.GetProperty("status").GetString();
        }
        catch { return null; }
    }

    // ── entrega ────────────────────────────────────────────────
    /// <summary>Linhas que ainda restam no modo "uma por venda" (para o painel da loja).</summary>
    public static int Remaining(SecretBox box, ShopProduct p) =>
        p.DeliveryMode == "each" ? (box.Unprotect(p.DeliveryEnc) ?? "").Split('\n').Count(l => l.Trim().Length > 0) : 0;
}

/// <summary>v7.33: confere os Pix do Mercado Pago das lojas a cada 30 s (pagamento aprovado → vendido + entrega automática).</summary>
public sealed class ShopPayWatch(IServiceProvider services, ILogger<ShopPayWatch> log) : BackgroundService
{
    int _tick;

    async Task RenewTokens(IServiceProvider sp, CancellationToken stop)
    {
        var cfg = sp.GetRequiredService<IConfiguration>();
        string id = (cfg["MercadoPago:ShopClientId"] ?? "").Trim(), secret = (cfg["MercadoPago:ShopClientSecret"] ?? "").Trim();
        if (id.Length < 3 || secret.Length < 8) return;
        var db = sp.GetRequiredService<AppDbContext>();
        var box = sp.GetRequiredService<SecretBox>();
        var http = sp.GetRequiredService<IHttpClientFactory>();
        var soon = DateTime.UtcNow.AddDays(15);
        foreach (var s in await db.ShopSettings.Where(x => x.MpMode == "oauth" && x.MpRefreshEnc != null && x.MpExpiresAt < soon).Take(50).ToListAsync(stop))
        {
            if (box.Unprotect(s.MpRefreshEnc) is not string rt || rt.Length == 0) continue;
            var tok = await ShopPay.MpOAuth(http, new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["client_id"] = id, ["client_secret"] = secret, ["refresh_token"] = rt });
            if (tok == null)
            {
                if (s.MpExpiresAt < DateTime.UtcNow) { s.MpTokenEnc = null; s.MpRefreshEnc = null; s.MpMode = ""; log.LogWarning("Loja {Server}: o Mercado Pago não renovou a conexão (venceu ou foi revogada)", s.ServerId); }
                continue;
            }
            s.MpTokenEnc = box.Protect(tok.Access); if (tok.Refresh.Length > 0) s.MpRefreshEnc = box.Protect(tok.Refresh); s.MpExpiresAt = tok.ExpiresAt;
        }
        await db.SaveChangesAsync(stop);
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var _bg = Vyron.Server.Data.DbSetup.Background();   // v7.40: conexões do banco do grupo das tarefas de fundo
        try { await Task.Delay(TimeSpan.FromSeconds(40), stop); } catch (TaskCanceledException) { return; }
        while (!stop.IsCancellationRequested)
        {
            bool idle = false;
            try
            {
                using var scope = services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                // v7.35: renova os tokens do "Conectar com Mercado Pago" antes de vencer (a cada ~10 min confere; renova faltando 15 dias)
                if (++_tick % 20 == 1) await RenewTokens(scope.ServiceProvider, stop);
                var cut = DateTime.UtcNow.AddHours(-24);
                var pend = await db.ShopTickets.AsNoTracking().Where(t => t.MpPaymentId != null && t.PaidAt == null && t.Status == "open" && t.PixAt > cut).Take(200).ToListAsync(stop);
                idle = pend.Count == 0;
                if (pend.Count > 0)
                {
                    var box = scope.ServiceProvider.GetRequiredService<SecretBox>();
                    var http = scope.ServiceProvider.GetRequiredService<IHttpClientFactory>();
                    var sids = pend.Select(t => t.ServerId).Distinct().ToList();
                    var tokens = await db.ShopSettings.AsNoTracking().Where(s => sids.Contains(s.ServerId)).ToDictionaryAsync(s => s.ServerId, s => box.Unprotect(s.MpTokenEnc), stop);
                    foreach (var t in pend)
                    {
                        if (tokens.GetValueOrDefault(t.ServerId) is not string tk || t.MpPaymentId is not long pid) continue;
                        if (await ShopPay.MpStatus(http, tk, pid) != "approved") continue;
                        var shop = ActivatorUtilities.CreateInstance<Controllers.ShopController>(scope.ServiceProvider);
                        await shop.ConfirmPaid(t.Id);
                        log.LogInformation("Loja {Server}: Pix do ticket {Ticket} aprovado", t.ServerId, t.Number);
                    }
                }
            }
            catch (Exception ex) { log.LogWarning("Pix das lojas: {Error}", DbGate.Describe(ex)); }
            // v7.40: sem Pix esperando, confere a cada 1 min (antes: a cada 30 s, sempre)
            try { await Task.Delay(TimeSpan.FromSeconds(idle ? 60 : 30), stop); } catch (TaskCanceledException) { break; }
        }
    }
}
