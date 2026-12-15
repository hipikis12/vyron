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
///  3. O Mercado Pago avisa /api/billing/mercadopago/webhook (MercadoPagoWebhookController) → o servidor CONFERE o pagamento
///     direto na API (valor, moeda, referência) e soma 30 ou 365 dias ao Premium. Estorno/chargeback tira os dias.
/// v7.82: a conferência, a entrega e o estorno ficam em Services/MercadoPagoPayments.cs (testados em tests/VYRON.Server.Tests).
/// Segredos em /etc/vyron.env: MercadoPago__AccessToken e MercadoPago__WebhookSecret (assinatura dos avisos — obrigatória).
/// </summary>
[ApiController]
public sealed class BillingController(AppDbContext db, IConfiguration cfg, PlanConfig plans, Entitlements ents,
    ILogger<BillingController> log, PearlConfig pearlCfg, MercadoPagoPayments mp) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    bool Configured => mp.Configured;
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
            // v7.82: a ExternalRef do pagamento é a chave de repetição (X-Idempotency-Key) — tentar de novo não cria outra cobrança
            var res = await mp.CreatePreference(pay.ExternalRef, pref, HttpContext.RequestAborted);
            var text = res.Body;
            if (!res.Ok)
            {
                log.LogWarning("Mercado Pago recusou a preferência ({Status}): {Body}", res.Status, text.Length > 500 ? text[..500] : text);
                pay.Status = "error"; await db.SaveChangesAsync();
                return StatusCode(502, "O Mercado Pago não aceitou o pedido agora. Tente de novo em instantes.");
            }
            using var doc = JsonDocument.Parse(text);
            pay.PreferenceId = doc.RootElement.GetProperty("id").GetString();
            await db.SaveChangesAsync();
            bool test = mp.TestToken;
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
        try { await mp.CheckByReference(pay.ExternalRef); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        { log.LogWarning("\"Já paguei\": Mercado Pago não respondeu ({Erro})", ex.GetType().Name); }
        var now = await db.Payments.AsNoTracking().Where(x => x.Id == id).Select(x => x.Status).FirstAsync();   // v7.11: lido de novo do banco
        return Ok(new { status = now });
    }
}
