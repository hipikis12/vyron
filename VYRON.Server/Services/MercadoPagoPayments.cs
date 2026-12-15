using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Hubs;

namespace Vyron.Server.Services;

/// <summary>Resultado de um aviso do Mercado Pago — o controlador transforma em código HTTP.</summary>
public enum MpWebhookOutcome
{
    /// <summary>Processado (200).</summary>
    Done,
    /// <summary>Ignorado de propósito: outro tipo de aviso, id inválido, pagamento inexistente (404), referência de fora (200).</summary>
    Ignored,
    /// <summary>Assinatura inválida ou chave secreta não configurada (401).</summary>
    Unauthorized,
    /// <summary>Falha temporária (Mercado Pago fora/lento/limitando, sem token): 503 para o Mercado Pago reenviar.</summary>
    RetryLater,
    /// <summary>Erro do nosso lado ao gravar (500 — o Mercado Pago também reenvia).</summary>
    Error,
}

/// <summary>O que um pagamento lido da API fez na conta.</summary>
public enum MpApplyResult
{
    /// <summary>Nada a fazer (referência que não é do VYRON, pagamento desconhecido, mesma situação).</summary>
    NoChange,
    /// <summary>Recusado por segurança: valor/moeda diferente, outra conta, teste com token de produção, id repetido.</summary>
    Rejected,
    /// <summary>Aprovado agora: Premium/pérolas entregues (uma vez só).</summary>
    Granted,
    /// <summary>Aprovado antes — aviso repetido.</summary>
    AlreadyGranted,
    /// <summary>Estorno/chargeback aplicado agora: dias/pérolas retirados (uma vez só).</summary>
    Revoked,
    /// <summary>Situação intermediária gravada (pending, in_process, rejected, cancelled...).</summary>
    StatusUpdated,
    /// <summary>Situação atrasada que não pode rebaixar um pagamento aprovado/estornado — ignorada.</summary>
    Stale,
}

/// <summary>Avisos para quem está com o app aberto (Premium/pérolas mudaram). Separado para os testes.</summary>
public interface IBillingNotifier
{
    Task PremiumChanged(int userId);
    Task PearlsChanged(int userId);
}

public sealed class HubBillingNotifier(IHubContext<ChatHub> hub, Entitlements ents, Pearls pearls) : IBillingNotifier
{
    public async Task PremiumChanged(int userId)
    {
        try { var e = await ents.For(userId); await hub.Clients.User(userId.ToString()).SendAsync("PremiumChanged", e.ToClient()); } catch { }
    }
    public async Task PearlsChanged(int userId)
    {
        try { await hub.Clients.User(userId.ToString()).SendAsync("PearlsChanged", await pearls.Balance(userId)); } catch { }
    }
}

/// <summary>
/// v7.82 — Recebimento do Mercado Pago (Checkout Pro), separado do controlador para poder ser testado.
///  • Aviso (webhook): só com assinatura válida (x-signature, HMAC-SHA256) — sem a chave secreta configurada, recusa (401).
///  • O pagamento é sempre lido de novo na API do Mercado Pago (fonte da verdade). Falha temporária (5xx, 429, tempo
///    esgotado) → 503, para o Mercado Pago reenviar; 404 → ignorado (200).
///  • Aprovação e estorno são trocas atômicas no banco (UPDATE … WHERE Status …): só o pedido que mudou 1 linha entrega
///    ou retira os dias/pérolas, na mesma transação. Os dias usam "comparar e trocar" (PremiumDays).
///  • Uma situação atrasada (pending, in_process, cancelled…) nunca rebaixa um pagamento aprovado; só "refunded" e
///    "charged_back" desfazem a liberação. Um "approved" depois de estornado não libera de novo.
///  • O mesmo pagamento do Mercado Pago (ProviderPaymentId) nunca vale para dois pagamentos do VYRON (índice único).
///  • A preferência é criada com a ExternalRef como X-Idempotency-Key: repetir o pedido não cria uma segunda cobrança.
/// </summary>
public sealed class MercadoPagoPayments(AppDbContext db, IConfiguration cfg, IHttpClientFactory http, Pearls pearls,
    IBillingNotifier notify, ILogger<MercadoPagoPayments> log)
{
    public const string Approved = "approved", Refunded = "refunded", ChargedBack = "charged_back";

    public string Token => (cfg["MercadoPago:AccessToken"] ?? "").Trim();
    public bool Configured => Token.Length > 20;
    public bool TestToken => Token.StartsWith("TEST-", StringComparison.OrdinalIgnoreCase);
    string Secret => (cfg["MercadoPago:WebhookSecret"] ?? "").Trim();

    // ── assinatura dos avisos ───────────────────────────────────

    /// <summary>x-signature: "ts=...,v1=..." — HMAC-SHA256 de "id:{data.id};request-id:{x-request-id};ts:{ts};" com a chave
    /// secreta (Suas integrações › Webhooks › Assinatura secreta). Chave vazia = sempre falso.</summary>
    public static bool VerifySignature(string secret, string? xSignature, string? xRequestId, string dataId)
    {
        if (string.IsNullOrWhiteSpace(secret)) return false;
        string? ts = null, v1 = null;
        foreach (var part in (xSignature ?? "").Split(','))
        {
            var kv = part.Split('=', 2); if (kv.Length != 2) continue;
            var k = kv[0].Trim();
            if (k == "ts") ts = kv[1].Trim(); else if (k == "v1") v1 = kv[1].Trim();
        }
        if (string.IsNullOrEmpty(ts) || string.IsNullOrEmpty(v1) || v1.Length != 64) return false;
        var id = dataId.All(char.IsLetterOrDigit) ? dataId.ToLowerInvariant() : dataId;   // o Mercado Pago usa o id em minúsculas
        var manifest = new StringBuilder();
        if (id.Length > 0) manifest.Append($"id:{id};");
        if (!string.IsNullOrEmpty(xRequestId)) manifest.Append($"request-id:{xRequestId};");
        manifest.Append($"ts:{ts};");
        using var h = new HMACSHA256(Encoding.UTF8.GetBytes(secret.Trim()));
        var calc = Convert.ToHexString(h.ComputeHash(Encoding.UTF8.GetBytes(manifest.ToString()))).ToLowerInvariant();
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(calc), Encoding.ASCII.GetBytes(v1.ToLowerInvariant()));
    }

    static long _noSecretLogTicks;

    void WarnNoSecret()
    {
        // no máximo 1 linha por minuto no log (o Mercado Pago reenvia o mesmo aviso várias vezes)
        var now = DateTime.UtcNow.Ticks; var last = Interlocked.Read(ref _noSecretLogTicks);
        if (now - last < TimeSpan.TicksPerMinute || Interlocked.CompareExchange(ref _noSecretLogTicks, now, last) != last) return;
        log.LogWarning("Aviso do Mercado Pago recusado: a chave secreta dos avisos (MercadoPago__WebhookSecret) não está configurada. " +
                       "Configure em /etc/vyron.env (Mercado Pago › Suas integrações › Webhooks › Assinatura secreta) e reinicie o VYRON. " +
                       "Até lá os pagamentos só são confirmados pelo botão \"Já paguei\".");
        ErrorSink.CaptureMessage("Pagamento", "billing:sem-chave", "Avisos do Mercado Pago recusados: MercadoPago__WebhookSecret não configurada");
    }

    // ── aviso (webhook) ─────────────────────────────────────────

    public async Task<MpWebhookOutcome> HandleWebhook(string type, string dataId, string? xSignature, string? xRequestId, CancellationToken ct = default)
    {
        type = (type ?? "").Trim(); dataId = (dataId ?? "").Trim();
        if (Secret.Length == 0) { WarnNoSecret(); return MpWebhookOutcome.Unauthorized; }
        if (!VerifySignature(Secret, xSignature, xRequestId, dataId))
        {
            log.LogWarning("Aviso do Mercado Pago com assinatura inválida (id {Id})", dataId.Length > 40 ? dataId[..40] : dataId);
            return MpWebhookOutcome.Unauthorized;
        }
        // de propósito: outro tipo de aviso (merchant_order, plano...) e id que não é de pagamento (só números)
        if (type != "payment" || dataId.Length == 0 || dataId.Length > 40 || !dataId.All(char.IsAsciiDigit)) return MpWebhookOutcome.Ignored;
        if (!Configured)
        {
            log.LogWarning("Aviso do Mercado Pago (pagamento {Id}) sem MercadoPago__AccessToken configurado — o Mercado Pago vai reenviar", dataId);
            return MpWebhookOutcome.RetryLater;
        }
        JsonDocument doc;
        try
        {
            using var r = await Send(HttpMethod.Get, "v1/payments/" + dataId, null, ct: ct);
            if (r.StatusCode == System.Net.HttpStatusCode.NotFound) return MpWebhookOutcome.Ignored;   // não existe (ou é de outra conta)
            if (!r.IsSuccessStatusCode)
            {
                log.LogWarning("Mercado Pago respondeu {Status} ao consultar o pagamento {Id} — pedindo para reenviar o aviso", (int)r.StatusCode, dataId);
                return MpWebhookOutcome.RetryLater;   // 5xx, 429, 401/403 (token) — tentar de novo depois
            }
            doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException or IOException)
        {
            log.LogWarning("Mercado Pago não respondeu ao consultar o pagamento {Id} ({Erro}) — pedindo para reenviar o aviso", dataId, ex.GetType().Name);
            return MpWebhookOutcome.RetryLater;
        }
        using (doc)
        {
            try { await Apply(doc.RootElement); }
            catch (Exception ex)
            {
                ErrorSink.Capture(ex, "billing:webhook", "pagamento " + dataId);
                log.LogError(ex, "Erro ao aplicar o pagamento {Id} do Mercado Pago", dataId);
                return MpWebhookOutcome.Error;
            }
        }
        return MpWebhookOutcome.Done;
    }

    // ── conta dona do token ─────────────────────────────────────
    // v7.11: o pagamento tem que ter sido recebido pela conta do VYRON
    static long _collector; static DateTime _collectorAt;
    async Task<long> Collector()
    {
        if (_collector != 0 && DateTime.UtcNow - _collectorAt < TimeSpan.FromHours(6)) return _collector;
        try
        {
            using var r = await Send(HttpMethod.Get, "users/me", null);
            if (!r.IsSuccessStatusCode) return _collector;
            using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
            if (doc.RootElement.TryGetProperty("id", out var id) && id.TryGetInt64(out var v)) { _collector = v; _collectorAt = DateTime.UtcNow; }
        }
        catch { }
        return _collector;
    }

    static string Str(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    static bool IsFinal(string s) => s is Approved or Refunded or ChargedBack;

    // ── aplicar um pagamento lido da API ─────────────────────────

    /// <summary>Aplica um pagamento lido da API do Mercado Pago (sempre a fonte da verdade).</summary>
    public async Task<MpApplyResult> Apply(JsonElement mp)
    {
        var refId = Str(mp, "external_reference");
        if (!refId.StartsWith("vy-", StringComparison.Ordinal) || refId.Length > 64) return MpApplyResult.NoChange;
        var pay = await db.Payments.AsNoTracking().FirstOrDefaultAsync(x => x.ExternalRef == refId);
        if (pay == null) return MpApplyResult.NoChange;
        var status = Str(mp, "status").Trim().ToLowerInvariant();
        if (status.Length == 0 || status.Length > 30 || !status.All(c => char.IsAsciiLetterLower(c) || c == '_')) return MpApplyResult.NoChange;
        var mpId = mp.TryGetProperty("id", out var mi) && mi.ValueKind is JsonValueKind.Number or JsonValueKind.String ? mi.ToString().Trim() : "";
        if (mpId.Length == 0 || mpId.Length > 40) return MpApplyResult.NoChange;
        var amount = mp.TryGetProperty("transaction_amount", out var am) && am.ValueKind == JsonValueKind.Number && am.TryGetDecimal(out var amv) ? amv : -1m;
        var currency = Str(mp, "currency_id");
        var method = Str(mp, "payment_method_id") is { Length: > 0 and <= 60 } m ? m : null;

        // recebido pela conta do VYRON (o token só enxerga pagamentos dela, mas confere de novo) e em produção
        if (mp.TryGetProperty("collector_id", out var col) && col.TryGetInt64(out var colId) && await Collector() is long mine && mine != 0 && colId != mine)
        {
            log.LogWarning("Pagamento {Ref} de outra conta do Mercado Pago ({Col}) — ignorado", refId, colId);
            ErrorSink.CaptureMessage("Pagamento", "billing:conta", $"Pagamento {refId} recebido por outra conta ({colId}) — ignorado");
            return MpApplyResult.Rejected;
        }
        if (!TestToken && mp.TryGetProperty("live_mode", out var lm) && lm.ValueKind == JsonValueKind.False)
        {
            log.LogWarning("Pagamento {Ref} de teste (live_mode=false) com token de produção — ignorado", refId);
            return MpApplyResult.Rejected;
        }

        return status switch
        {
            Approved => await Grant(pay, refId, mpId, amount, currency, method),
            Refunded or ChargedBack when pay.Status == Approved => await Revoke(pay, refId, mpId, status),
            _ => await Track(pay, refId, mpId, status),
        };
    }

    async Task<MpApplyResult> Grant(Vyron.Server.Models.Payment pay, string refId, string mpId, decimal amount, string currency, string? method)
    {
        if (pay.Status == Approved) return MpApplyResult.AlreadyGranted;   // aviso repetido
        if (pay.Status is Refunded or ChargedBack)
        {
            log.LogWarning("Pagamento {Ref} aprovado depois de estornado ({Status}) — não libera de novo", refId, pay.Status);
            ErrorSink.CaptureMessage("Pagamento", "billing:aprovado-depois", $"Pagamento {refId} apareceu aprovado (mp {mpId}) depois de {pay.Status} — conferir no Mercado Pago");
            return MpApplyResult.Stale;
        }
        if (amount < 0 || Math.Abs(amount - pay.Amount) > 0.01m || currency != "BRL")
        {
            log.LogWarning("Pagamento {Ref} com valor/moeda diferente ({Amount} {Cur}, esperado {Exp} BRL) — ignorado", refId, amount, currency, pay.Amount);
            ErrorSink.CaptureMessage("Pagamento", "billing:valor", $"Pagamento {refId} aprovado com valor diferente: {amount} {currency} (esperado {pay.Amount} BRL)");
            return MpApplyResult.Rejected;
        }
        if (await db.Payments.AsNoTracking().AnyAsync(x => x.ProviderPaymentId == mpId && x.Id != pay.Id))
        {
            log.LogWarning("Pagamento {Mp} do Mercado Pago já usado em outro pagamento do VYRON — {Ref} ignorado", mpId, refId);
            ErrorSink.CaptureMessage("Pagamento", "billing:repetido", $"Pagamento {mpId} do Mercado Pago já ligado a outro pagamento — {refId} ignorado");
            return MpApplyResult.Rejected;
        }

        int won = 0; DateTime? until = null;
        try
        {
            // a troca para "approved" e o que ela dá (dias ou pérolas) gravam juntas; só o pedido que mudou 1 linha entrega
            await DbTx.Run(db, async () =>
            {
                won = 0; until = null;   // a estratégia de novas tentativas do PostgreSQL pode rodar de novo
                var now = DateTime.UtcNow;
                won = await db.Payments.Where(x => x.Id == pay.Id && x.Status != Approved && x.Status != Refunded && x.Status != ChargedBack)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, Approved).SetProperty(x => x.ApprovedAt, now)
                        .SetProperty(x => x.ProviderPaymentId, mpId).SetProperty(x => x.Method, method).SetProperty(x => x.UpdatedAt, now));
                if (won != 1) return;
                if (pay.Pearls > 0)   // v7.04: pacote de pérolas
                {
                    if (!await db.PearlEntries.AnyAsync(x => x.Ref == "pay:" + pay.Id && x.Delta > 0))
                        await pearls.Add(pay.UserId, pay.Pearls, $"comprou {pay.Pearls} pérolas", "pay:" + pay.Id);
                    return;
                }
                until = await PremiumDays.Shift(db, pay.UserId, pay.Days, pay.Plan);
            });
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            log.LogWarning("Pagamento {Mp} do Mercado Pago já usado em outro pagamento do VYRON (índice único) — {Ref} ignorado", mpId, refId);
            return MpApplyResult.Rejected;
        }
        if (won != 1) return MpApplyResult.AlreadyGranted;

        if (pay.Pearls > 0)
        {
            log.LogInformation("Pérolas: usuário {Uid} comprou {Pearls} ({Amount} BRL)", pay.UserId, pay.Pearls, pay.Amount);
            await notify.PearlsChanged(pay.UserId);
        }
        else
        {
            log.LogInformation("Premium: usuário {Uid} pagou {Plan} ({Amount} BRL) — vale até {Until}", pay.UserId, pay.Plan, pay.Amount, until);
            await notify.PremiumChanged(pay.UserId);
        }
        return MpApplyResult.Granted;
    }

    async Task<MpApplyResult> Revoke(Vyron.Server.Models.Payment pay, string refId, string mpId, string status)
    {
        // estorno de OUTRA tentativa da mesma compra (ex.: o primeiro cartão) não tira o que a tentativa aprovada deu
        if (!string.IsNullOrEmpty(pay.ProviderPaymentId) && pay.ProviderPaymentId != mpId)
        {
            log.LogWarning("Estorno {Mp} ({Status}) não é do pagamento aprovado {Ok} de {Ref} — ignorado", mpId, status, pay.ProviderPaymentId, refId);
            return MpApplyResult.Stale;
        }
        int won = 0;
        await DbTx.Run(db, async () =>
        {
            won = 0;
            won = await db.Payments.Where(x => x.Id == pay.Id && x.Status == Approved)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, status).SetProperty(x => x.UpdatedAt, DateTime.UtcNow));
            if (won != 1) return;
            if (pay.Pearls > 0)   // tira as pérolas (o saldo pode ficar negativo até ganhar de novo)
            {
                if (!await db.PearlEntries.AnyAsync(x => x.Ref == "pay:" + pay.Id && x.Delta < 0))
                    await pearls.Add(pay.UserId, -pay.Pearls, "estorno de compra de pérolas", "pay:" + pay.Id, allowNegative: true);
                return;
            }
            await PremiumDays.Shift(db, pay.UserId, -pay.Days);
        });
        if (won != 1) return MpApplyResult.NoChange;   // outro aviso já estornou
        if (pay.Pearls > 0)
        {
            ErrorSink.CaptureMessage("Pagamento", "billing:estorno", $"Pagamento {refId} ({status}) — {pay.Pearls} pérolas retiradas do usuário {pay.UserId}");
            await notify.PearlsChanged(pay.UserId);
        }
        else
        {
            ErrorSink.CaptureMessage("Pagamento", "billing:estorno", $"Pagamento {refId} ({status}) — {pay.Days} dias de Premium retirados do usuário {pay.UserId}");
            await notify.PremiumChanged(pay.UserId);
        }
        return MpApplyResult.Revoked;
    }

    /// <summary>Situação intermediária (pending, in_process, rejected, cancelled...) — ou estorno de algo que nunca foi aprovado.
    /// Nunca rebaixa um pagamento aprovado ou estornado (troca atômica: WHERE Status não é final).</summary>
    async Task<MpApplyResult> Track(Vyron.Server.Models.Payment pay, string refId, string mpId, string status)
    {
        if (IsFinal(pay.Status))
        {
            if (status != pay.Status) log.LogInformation("Pagamento {Ref}: situação {New} atrasada ignorada (já está {Old})", refId, status, pay.Status);
            return MpApplyResult.Stale;
        }
        if (pay.Status == status && pay.ProviderPaymentId == mpId) return MpApplyResult.NoChange;
        // o id do Mercado Pago só é gravado se ainda não for de outro pagamento do VYRON (índice único)
        var pid = await db.Payments.AsNoTracking().AnyAsync(x => x.ProviderPaymentId == mpId && x.Id != pay.Id) ? pay.ProviderPaymentId : mpId;
        try
        {
            int n = await db.Payments.Where(x => x.Id == pay.Id && x.Status != Approved && x.Status != Refunded && x.Status != ChargedBack)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, status).SetProperty(x => x.ProviderPaymentId, pid).SetProperty(x => x.UpdatedAt, DateTime.UtcNow));
            return n == 1 ? MpApplyResult.StatusUpdated : MpApplyResult.Stale;
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex)) { return MpApplyResult.NoChange; }
    }

    static bool IsUniqueViolation(DbUpdateException ex)
    {
        var msg = (ex.InnerException?.Message ?? ex.Message);
        return msg.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase) || msg.Contains("23505", StringComparison.Ordinal) || msg.Contains("duplicate key", StringComparison.OrdinalIgnoreCase);
    }

    // ── "Já paguei" ─────────────────────────────────────────────

    /// <summary>Confere na API todas as tentativas de pagamento de uma compra (caso o aviso tenha atrasado).</summary>
    public async Task CheckByReference(string externalRef)
    {
        if (!Configured) return;
        using var r = await Send(HttpMethod.Get, "v1/payments/search?sort=date_created&criteria=asc&external_reference=" + Uri.EscapeDataString(externalRef), null);
        if (!r.IsSuccessStatusCode) return;
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        if (!doc.RootElement.TryGetProperty("results", out var res) || res.ValueKind != JsonValueKind.Array) return;
        foreach (var mp in res.EnumerateArray().Take(20))
            if (Str(mp, "external_reference") == externalRef) await Apply(mp);
    }

    // ── criar a preferência (Checkout Pro) ─────────────────────

    public sealed record PreferenceResult(bool Ok, int Status, string Body);

    /// <summary>Cria a preferência usando a ExternalRef do pagamento como X-Idempotency-Key: se a primeira tentativa falhar no
    /// meio (5xx, 429, tempo esgotado), a segunda usa a MESMA chave e o Mercado Pago devolve a mesma preferência em vez de
    /// criar outra.</summary>
    public async Task<PreferenceResult> CreatePreference(string externalRef, object preference, CancellationToken ct = default)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                using var r = await Send(HttpMethod.Post, "checkout/preferences", preference, idempotencyKey: externalRef, ct: ct);
                var text = await r.Content.ReadAsStringAsync(ct);
                if (r.IsSuccessStatusCode || attempt >= 2 || !Transient(r.StatusCode)) return new PreferenceResult(r.IsSuccessStatusCode, (int)r.StatusCode, text);
            }
            catch (Exception ex) when (attempt < 2 && (ex is HttpRequestException || ex is TaskCanceledException) && !ct.IsCancellationRequested)
            {
                log.LogWarning("Mercado Pago não respondeu ao criar a preferência {Ref} ({Erro}) — tentando de novo com a mesma chave", externalRef, ex.GetType().Name);
            }
            await Task.Delay(TimeSpan.FromMilliseconds(700), ct);
        }
    }

    static bool Transient(System.Net.HttpStatusCode s) => (int)s >= 500 || (int)s == 429 || (int)s == 408;

    /// <summary>Pedido à API do Mercado Pago. Pedidos com corpo levam X-Idempotency-Key (a chave dada, ou uma nova).</summary>
    public async Task<HttpResponseMessage> Send(HttpMethod method, string path, object? body, string? idempotencyKey = null, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(method, path);
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", Token);
        if (body != null)
        {
            req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            req.Headers.TryAddWithoutValidation("X-Idempotency-Key", string.IsNullOrWhiteSpace(idempotencyKey) ? Guid.NewGuid().ToString("N") : idempotencyKey);
        }
        return await http.CreateClient("mercadopago").SendAsync(req, ct);
    }
}
