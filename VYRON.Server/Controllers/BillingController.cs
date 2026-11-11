using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Hubs;
using Vyron.Server.Models;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v6.0 — Premium pelo Mercado Pago (Checkout Pro: PIX, cartão ou boleto).
///  1. O app/web pede /api/billing/checkout → o servidor cria o pagamento no Mercado Pago e devolve o link.
///  2. A pessoa paga no site do Mercado Pago.
///  3. O Mercado Pago avisa /api/billing/mercadopago/webhook → o servidor CONFERE o pagamento direto na API
///     (valor, moeda, referência) e soma 30 ou 365 dias ao Premium. Estorno/chargeback tira os dias.
/// Segredos em /etc/vyron.env: MercadoPago__AccessToken e MercadoPago__WebhookSecret (assinatura dos avisos).
/// </summary>
[ApiController]
public sealed class BillingController(AppDbContext db, IConfiguration cfg, PlanConfig plans, Entitlements ents, IHttpClientFactory http,
    IHubContext<ChatHub> hub, ILogger<BillingController> log, PearlConfig pearlCfg, Pearls pearls) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    string Token => (cfg["MercadoPago:AccessToken"] ?? "").Trim();
    bool Configured => Token.Length > 20;
    // v7.11: o endereço do aviso (notification_url) e da volta vem da configuração quando existe (Billing:PublicUrl ou
    // App:PublicUrl) — não do cabeçalho Host do pedido, que quem chama pode trocar
    string PublicUrl => (cfg["Billing:PublicUrl"] is { Length: > 0 } u ? u : cfg["App:PublicUrl"] is { Length: > 0 } a ? a : $"{Request.Scheme}://{Request.Host}").TrimEnd('/');

    public sealed record CheckoutRequest(string Plan);

    static (decimal Price, int Days, string Title)? Offer(PlanSettings p, string plan) => plan switch
    {
        "monthly" when p.MonthlyEnabled => (p.MonthlyPrice, 30, "VYRON Premium — 1 mês"),
        "annual" when p.AnnualEnabled => (p.AnnualPrice, 365, "VYRON Premium — 1 ano"),
        _ => null
    };

    // ── situação da pessoa ─────────────────────────────────────
    [Authorize, HttpGet("api/billing/me")]
    public async Task<IActionResult> Me()
    {
        var p = plans.Current;
        var e = await ents.For(Uid);
        var pays = await db.Payments.AsNoTracking().Where(x => x.UserId == Uid).OrderByDescending(x => x.Id).Take(10)
            .Select(x => new { x.Id, x.Plan, x.Amount, x.Days, x.Status, x.Method, x.CreatedAt, x.ApprovedAt, admin = x.GrantedByAdmin != null }).ToListAsync();
        return Ok(new
        {
            plansOn = p.PremiumEnabled, purchasable = p.PremiumEnabled && Configured,
            monthly = p.MonthlyEnabled ? new { price = p.MonthlyPrice, days = 30 } : null,
            annual = p.AnnualEnabled ? new { price = p.AnnualPrice, days = 365 } : null,
            free = p.Free, premium = p.Premium, serverTencent = p.ServerTencentEnabled ? p.ServerTencent : null,
            serverTencentRequiresPremium = p.ServerTencentRequiresPremium,
            me = e.ToClient(), payments = pays
        });
    }

    /// <summary>Data no formato que o Mercado Pago aceita: 2026-10-15T21:10:19.000-03:00.</summary>
    static string MpDate(DateTimeOffset t) => t.ToOffset(TimeSpan.FromHours(-3)).ToString("yyyy-MM-dd'T'HH:mm:ss.fff", CultureInfo.InvariantCulture) + "-03:00";

    /// <summary>v7.22: pedido feito de dentro do app Android (Google Play): a regra de pagamentos da Play não deixa vender
    /// itens digitais com outro meio de pagamento dentro do app. O Premium e as pérolas compradas fora valem no app.</summary>
    bool FromPlayApp => Request.Headers.UserAgent.ToString().Contains("VYRON-Android/", StringComparison.Ordinal);
    const string StoreMsg = "Compras não estão disponíveis no app do celular. O que já está na sua conta vale em todos os aparelhos.";

    // ── v7.04: pacote de pérolas ───────────────────────────────
    [Authorize, HttpPost("api/billing/pearls/{packId}"), EnableRateLimiting("upload")]
    public async Task<IActionResult> PearlCheckout(string packId)
    {
        if (FromPlayApp) return StatusCode(403, StoreMsg);   // v7.22: app da Google Play não vende nada com dinheiro
        var c = pearlCfg.Current;
        if (!c.Enabled || !c.ShopEnabled) return BadRequest("A venda de pérolas está desligada no momento.");
        if (!Configured) return StatusCode(503, "Pagamentos ainda não configurados no servidor (falta o token do Mercado Pago).");
        var pack = c.Packs!.FirstOrDefault(x => x.Id == packId);
        if (pack == null) return BadRequest("Pacote indisponível.");
        var user = await db.Users.FindAsync(Uid);
        if (user == null) return Unauthorized();
        // menor de idade não compra (pela data de nascimento da conta)
        if (c.BuyMinAge > 0 && (user.BirthDate is not DateTime bd || bd.Date.AddYears(c.BuyMinAge) > DateTime.UtcNow.Date))
            return StatusCode(403, user.BirthDate == null ? "Para comprar pérolas, informe a sua data de nascimento em Configurações › Minha conta." : $"Comprar pérolas é só para maiores de {c.BuyMinAge} anos. Você continua ganhando pérolas usando o VYRON.");
        return await CreatePreference(user, "pearls-" + pack.Id, pack.Price, 0, $"VYRON — {pack.Pearls} pérolas", pack.Pearls);
    }

    // ── comprar ────────────────────────────────────────────────
    [Authorize, HttpPost("api/billing/checkout"), EnableRateLimiting("upload")]
    public async Task<IActionResult> Checkout([FromBody] CheckoutRequest req)
    {
        if (FromPlayApp) return StatusCode(403, StoreMsg);   // v7.22: app da Google Play não vende nada com dinheiro
        var p = plans.Current;
        if (!p.PremiumEnabled) return BadRequest("Os planos estão desligados no momento.");
        if (!Configured) return StatusCode(503, "Pagamentos ainda não configurados no servidor (falta o token do Mercado Pago).");
        if (Offer(p, req.Plan) is not { } o) return BadRequest("Plano indisponível.");
        var user = await db.Users.FindAsync(Uid);
        if (user == null) return Unauthorized();
        return await CreatePreference(user, req.Plan, o.Price, o.Days, o.Title, 0);
    }

    async Task<IActionResult> CreatePreference(Vyron.Server.Models.User user, string plan, decimal price, int days, string title, int pearlCount)
    {
        // no máximo 5 pagamentos abertos por pessoa (evita lixo)
        var open = await db.Payments.CountAsync(x => x.UserId == Uid && x.Status == "pending" && x.CreatedAt > DateTime.UtcNow.AddDays(-2));
        if (open >= 5) return BadRequest("Você já tem pagamentos em aberto. Termine um deles ou espere alguns minutos.");

        var pay = new Payment { UserId = Uid, Plan = plan, Amount = price, Days = days, Pearls = pearlCount, ExternalRef = "vy-" + Guid.NewGuid().ToString("N") };
        db.Payments.Add(pay);
        await db.SaveChangesAsync();

        var pref = new Dictionary<string, object?>
        {
            ["items"] = new[] { new { id = pearlCount > 0 ? "vyron-" + plan : "vyron-premium-" + plan, title, quantity = 1, unit_price = price, currency_id = "BRL" } },
            ["external_reference"] = pay.ExternalRef,
            ["notification_url"] = PublicUrl + "/api/billing/mercadopago/webhook?source_news=webhooks",
            ["back_urls"] = pearlCount > 0 ? new { success = PublicUrl + "/app/#arsenal-ok", pending = PublicUrl + "/app/#arsenal", failure = PublicUrl + "/app/#arsenal" }
                                           : new { success = PublicUrl + "/app/#premium-ok", pending = PublicUrl + "/app/#premium-pending", failure = PublicUrl + "/app/#premium-fail" },
            ["auto_return"] = "approved",
            ["statement_descriptor"] = "VYRON",
            ["expires"] = true,
            // v6.7.1: o Mercado Pago recusava "+00:00" (error_parsing_date) — datas no horário de Brasília (-03:00), início e fim
            ["expiration_date_from"] = MpDate(DateTimeOffset.UtcNow.AddMinutes(-5)),
            ["expiration_date_to"] = MpDate(DateTimeOffset.UtcNow.AddDays(2)),
            ["metadata"] = new { user_id = Uid, plan, payment_row = pay.Id },
        };
        if (!string.IsNullOrWhiteSpace(user.Email)) pref["payer"] = new { email = user.Email };
        try
        {
            using var r = await Mp(HttpMethod.Post, "checkout/preferences", pref);
            var text = await r.Content.ReadAsStringAsync();
            if (!r.IsSuccessStatusCode)
            {
                log.LogWarning("Mercado Pago recusou a preferência ({Status}): {Body}", (int)r.StatusCode, text.Length > 500 ? text[..500] : text);
                pay.Status = "error"; await db.SaveChangesAsync();
                return StatusCode(502, "O Mercado Pago não aceitou o pedido agora. Tente de novo em instantes.");
            }
            using var doc = JsonDocument.Parse(text);
            pay.PreferenceId = doc.RootElement.GetProperty("id").GetString();
            await db.SaveChangesAsync();
            bool test = Token.StartsWith("TEST-", StringComparison.OrdinalIgnoreCase);
            var url = doc.RootElement.TryGetProperty(test ? "sandbox_init_point" : "init_point", out var u) ? u.GetString() : null;
            if (string.IsNullOrEmpty(url)) return StatusCode(502, "O Mercado Pago não devolveu o link de pagamento.");
            return Ok(new { url, paymentId = pay.Id });
        }
        catch (Exception ex)
        {
            ErrorSink.Capture(ex, "billing:checkout", null, Uid);
            return StatusCode(502, "Não foi possível falar com o Mercado Pago agora.");
        }
    }

    /// <summary>"Já paguei": confere na API do Mercado Pago (caso o aviso automático tenha atrasado).</summary>
    [Authorize, HttpPost("api/billing/payments/{id:int}/check"), EnableRateLimiting("upload")]
    public async Task<IActionResult> Check(int id)
    {
        var pay = await db.Payments.FirstOrDefaultAsync(x => x.Id == id && x.UserId == Uid);
        if (pay == null) return NotFound();
        if (pay.Status is "approved" || !Configured) return Ok(new { status = pay.Status });
        using var r = await Mp(HttpMethod.Get, "v1/payments/search?sort=date_created&criteria=desc&external_reference=" + Uri.EscapeDataString(pay.ExternalRef), null);
        if (r.IsSuccessStatusCode)
        {
            using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
            if (doc.RootElement.TryGetProperty("results", out var res))
                foreach (var mp in res.EnumerateArray()) await Apply(mp);
        }
        var now = await db.Payments.AsNoTracking().Where(x => x.Id == id).Select(x => x.Status).FirstAsync();   // v7.11: lido de novo do banco
        return Ok(new { status = now });
    }

    // ── aviso do Mercado Pago ──────────────────────────────────
    [AllowAnonymous, HttpPost("api/billing/mercadopago/webhook"), EnableRateLimiting("mp"), RequestSizeLimit(64 * 1024)]
    public async Task<IActionResult> Webhook()
    {
        string body;
        using (var sr = new StreamReader(Request.Body)) body = await sr.ReadToEndAsync();
        string type = Request.Query["type"].ToString(), dataId = Request.Query["data.id"].ToString();
        if (type.Length == 0) type = Request.Query["topic"].ToString();
        if (dataId.Length == 0) dataId = Request.Query["id"].ToString();
        try
        {
            if (body.Length > 0)
            {
                using var doc = JsonDocument.Parse(body);
                if (type.Length == 0 && doc.RootElement.TryGetProperty("type", out var t)) type = t.GetString() ?? "";
                if (dataId.Length == 0 && doc.RootElement.TryGetProperty("data", out var d) && d.TryGetProperty("id", out var di)) dataId = di.ValueKind == JsonValueKind.Number ? di.GetRawText() : di.GetString() ?? "";
            }
        }
        catch { }
        if (!ValidSignature(dataId)) { log.LogWarning("Aviso do Mercado Pago com assinatura inválida (id {Id})", dataId); return Unauthorized(); }
        if (type != "payment" || dataId.Length == 0 || dataId.Length > 40 || !dataId.All(char.IsAsciiDigit) || !Configured) return Ok();   // v7.11: id de pagamento é só número
        try
        {
            using var r = await Mp(HttpMethod.Get, "v1/payments/" + Uri.EscapeDataString(dataId), null);
            if (!r.IsSuccessStatusCode) return Ok();   // o Mercado Pago avisa de novo depois
            using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
            await Apply(doc.RootElement);
        }
        catch (Exception ex) { ErrorSink.Capture(ex, "billing:webhook", "pagamento " + dataId); return StatusCode(500); }
        return Ok();
    }

    /// <summary>x-signature: "ts=...,v1=..." — HMAC-SHA256 de "id:{data.id};request-id:{x-request-id};ts:{ts};" com a chave secreta.</summary>
    bool ValidSignature(string dataId)
    {
        var secret = (cfg["MercadoPago:WebhookSecret"] ?? "").Trim();
        if (secret.Length == 0) return true;   // sem chave configurada: o pagamento é conferido na API de qualquer jeito
        var sig = Request.Headers["x-signature"].ToString();
        var reqId = Request.Headers["x-request-id"].ToString();
        string? ts = null, v1 = null;
        foreach (var part in sig.Split(','))
        {
            var kv = part.Split('=', 2); if (kv.Length != 2) continue;
            if (kv[0].Trim() == "ts") ts = kv[1].Trim(); else if (kv[0].Trim() == "v1") v1 = kv[1].Trim();
        }
        if (ts == null || v1 == null) return false;
        var id = dataId.All(char.IsLetterOrDigit) ? dataId.ToLowerInvariant() : dataId;
        var manifest = new StringBuilder();
        if (id.Length > 0) manifest.Append($"id:{id};");
        if (reqId.Length > 0) manifest.Append($"request-id:{reqId};");
        manifest.Append($"ts:{ts};");
        using var h = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var calc = Convert.ToHexString(h.ComputeHash(Encoding.UTF8.GetBytes(manifest.ToString()))).ToLowerInvariant();
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(calc), Encoding.UTF8.GetBytes(v1.ToLowerInvariant()));
    }

    // v7.11: a conta do Mercado Pago dona do token (o pagamento tem que ter sido recebido por ELA)
    static long _collector; static DateTime _collectorAt;
    async Task<long> Collector()
    {
        if (_collector != 0 && DateTime.UtcNow - _collectorAt < TimeSpan.FromHours(6)) return _collector;
        try
        {
            using var r = await Mp(HttpMethod.Get, "users/me", null);
            if (!r.IsSuccessStatusCode) return _collector;
            using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
            if (doc.RootElement.TryGetProperty("id", out var id) && id.TryGetInt64(out var v)) { _collector = v; _collectorAt = DateTime.UtcNow; }
        }
        catch { }
        return _collector;
    }

    /// <summary>Aplica um pagamento lido da API do Mercado Pago (sempre a fonte da verdade).
    /// v7.11: a troca de situação é atômica (UPDATE … WHERE Status &lt;&gt; 'approved'): o aviso do Mercado Pago e o "Já paguei"
    /// chegando juntos (ou dois avisos repetidos ao mesmo tempo) não dão o Premium/as pérolas duas vezes; e confere que o
    /// pagamento foi recebido pela conta do VYRON e em produção.</summary>
    async Task Apply(JsonElement mp)
    {
        var refId = mp.TryGetProperty("external_reference", out var er) ? er.GetString() ?? "" : "";
        if (!refId.StartsWith("vy-")) return;
        var pay = await db.Payments.FirstOrDefaultAsync(x => x.ExternalRef == refId);
        if (pay == null) return;
        var status = mp.TryGetProperty("status", out var st) ? st.GetString() ?? "" : "";
        var mpId = mp.TryGetProperty("id", out var mi) ? mi.GetRawText().Trim('"') : "";
        var amount = mp.TryGetProperty("transaction_amount", out var am) && am.ValueKind == JsonValueKind.Number ? am.GetDecimal() : 0m;
        var currency = mp.TryGetProperty("currency_id", out var cu) ? cu.GetString() ?? "" : "";
        var method = mp.TryGetProperty("payment_method_id", out var pm) ? pm.GetString() : null;
        var user = await db.Users.FindAsync(pay.UserId);
        if (user == null) return;
        // v7.11: recebido pela conta do VYRON (o token só enxerga pagamentos dela, mas confere de novo) e em produção
        if (mp.TryGetProperty("collector_id", out var col) && col.TryGetInt64(out var colId) && await Collector() is long mine && mine != 0 && colId != mine)
        {
            log.LogWarning("Pagamento {Ref} de outra conta do Mercado Pago ({Col}) — ignorado", refId, colId);
            ErrorSink.CaptureMessage("Pagamento", "billing:conta", $"Pagamento {refId} recebido por outra conta ({colId}) — ignorado");
            return;
        }
        bool testToken = Token.StartsWith("TEST-", StringComparison.OrdinalIgnoreCase);
        if (!testToken && mp.TryGetProperty("live_mode", out var lm) && lm.ValueKind == JsonValueKind.False)
        {
            log.LogWarning("Pagamento {Ref} de teste (live_mode=false) com token de produção — ignorado", refId);
            return;
        }
        var now = DateTime.UtcNow;

        if (status == "approved")
        {
            if (pay.Status == "approved") return;   // aviso repetido
            if (Math.Abs(amount - pay.Amount) > 0.01m || currency != "BRL")
            {
                log.LogWarning("Pagamento {Ref} com valor/moeda diferente ({Amount} {Cur}, esperado {Exp} BRL) — ignorado", refId, amount, currency, pay.Amount);
                ErrorSink.CaptureMessage("Pagamento", "billing:valor", $"Pagamento {refId} aprovado com valor diferente: {amount} {currency} (esperado {pay.Amount} BRL)");
                return;
            }
            // v7.11: só UM pedido consegue passar para "approved" (os outros param aqui)
            // v7.40: "aprovado" e o que ele dá (pérolas ou dias de Premium) gravam juntos — antes, uma queda no meio deixava pago sem entregar
            int won = 0;
            var oldUntil = user.PremiumUntil; var oldPlan = user.PremiumPlan;
            await DbTx.Run(db, async () =>
            {
                user.PremiumUntil = oldUntil; user.PremiumPlan = oldPlan;   // se o banco piscar e rodar de novo, não soma os dias duas vezes
                won = await db.Payments.Where(x => x.Id == pay.Id && x.Status != "approved")
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "approved").SetProperty(x => x.ApprovedAt, now).SetProperty(x => x.ProviderPaymentId, mpId)
                        .SetProperty(x => x.Method, method).SetProperty(x => x.UpdatedAt, now));
                if (won == 0) return;
                db.Entry(pay).State = EntityState.Detached;
                if (pay.Pearls > 0)   // v7.04: pacote de pérolas
                {
                    if (!await db.PearlEntries.AnyAsync(x => x.Ref == "pay:" + pay.Id && x.Delta > 0)) await pearls.Add(user.Id, pay.Pearls, $"comprou {pay.Pearls} pérolas", "pay:" + pay.Id);
                    return;
                }
                var start = Entitlements.IsPremium(oldUntil) ? oldUntil!.Value : DateTime.UtcNow;
                user.PremiumUntil = start.AddDays(pay.Days); user.PremiumPlan = pay.Plan;
                await db.SaveChangesAsync();
            });
            if (won == 0) return;
            if (pay.Pearls > 0)
            {
                log.LogInformation("Pérolas: usuário {Uid} comprou {Pearls} ({Amount} BRL)", user.Id, pay.Pearls, pay.Amount);
                try { await hub.Clients.User(user.Id.ToString()).SendAsync("PearlsChanged", await pearls.Balance(user.Id)); } catch { }
                return;
            }
            log.LogInformation("Premium: usuário {Uid} pagou {Plan} ({Amount} BRL) — vale até {Until}", user.Id, pay.Plan, pay.Amount, user.PremiumUntil);
            await Notify(user.Id);
        }
        else if (status is "refunded" or "charged_back" or "cancelled" && pay.Status == "approved")
        {
            // v7.11: o estorno também só é aplicado uma vez
            int won = await db.Payments.Where(x => x.Id == pay.Id && x.Status == "approved")
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, status).SetProperty(x => x.UpdatedAt, now));
            if (won == 0) return;
            db.Entry(pay).State = EntityState.Detached;
            if (pay.Pearls > 0)   // v7.04: estorno de pérolas: tira as pérolas (o saldo pode ficar negativo até ganhar de novo)
            {
                if (!await db.PearlEntries.AnyAsync(x => x.Ref == "pay:" + pay.Id && x.Delta < 0)) await pearls.Add(user.Id, -pay.Pearls, "estorno de compra de pérolas", "pay:" + pay.Id, allowNegative: true);
                ErrorSink.CaptureMessage("Pagamento", "billing:estorno", $"Pagamento {refId} ({status}) — {pay.Pearls} pérolas retiradas do usuário {user.Id}");
                return;
            }
            // estorno de algo que já tinha dado dias: tira os dias
            user.PremiumUntil = (user.PremiumUntil ?? DateTime.UtcNow).AddDays(-pay.Days);
            if (user.PremiumUntil < DateTime.UtcNow) user.PremiumUntil = null;
            await db.SaveChangesAsync();
            ErrorSink.CaptureMessage("Pagamento", "billing:estorno", $"Pagamento {refId} ({status}) — dias de Premium retirados do usuário {user.Id}");
            await Notify(user.Id);
        }
        else if (pay.Status != "approved" && status.Length > 0 && pay.Status != status && status.Length <= 30)
        {   // v7.11: nunca sobrescreve um "approved" que chegou ao mesmo tempo
            var pid = pay.ProviderPaymentId ?? mpId;
            await db.Payments.Where(x => x.Id == pay.Id && x.Status != "approved")
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, status).SetProperty(x => x.ProviderPaymentId, pid).SetProperty(x => x.UpdatedAt, now));
        }
    }

    async Task Notify(int uid)
    {
        try { var e = await ents.For(uid); await hub.Clients.User(uid.ToString()).SendAsync("PremiumChanged", e.ToClient()); } catch { }
    }

    async Task<HttpResponseMessage> Mp(HttpMethod method, string path, object? body)
    {
        var req = new HttpRequestMessage(method, path);
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", Token);
        if (body != null)
        {
            req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            req.Headers.TryAddWithoutValidation("X-Idempotency-Key", Guid.NewGuid().ToString("N"));
        }
        return await http.CreateClient("mercadopago").SendAsync(req);
    }
}
