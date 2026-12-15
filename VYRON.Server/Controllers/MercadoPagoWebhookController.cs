using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v7.82 — Aviso do Mercado Pago (mesma rota de antes: POST /api/billing/mercadopago/webhook).
/// Códigos de resposta (o Mercado Pago reenvia o aviso quando não recebe 200/201):
///  • 401 — assinatura inválida ou chave secreta (MercadoPago__WebhookSecret) não configurada;
///  • 503 — falha temporária ao consultar o pagamento no Mercado Pago (5xx, 429, tempo esgotado) ou sem token: reenviar;
///  • 500 — erro nosso ao gravar: reenviar;
///  • 200 — processado, ou ignorado de propósito (outro tipo de aviso, referência de fora, pagamento inexistente).
/// </summary>
[ApiController]
public sealed class MercadoPagoWebhookController(MercadoPagoPayments mp) : ControllerBase
{
    [AllowAnonymous, HttpPost("api/billing/mercadopago/webhook"), EnableRateLimiting("mp"), RequestSizeLimit(64 * 1024)]
    public async Task<IActionResult> Webhook()
    {
        string body;
        using (var sr = new StreamReader(Request.Body)) body = await sr.ReadToEndAsync(HttpContext.RequestAborted);
        string type = Request.Query["type"].ToString(), dataId = Request.Query["data.id"].ToString();
        if (type.Length == 0) type = Request.Query["topic"].ToString();
        if (dataId.Length == 0) dataId = Request.Query["id"].ToString();
        try
        {
            if (body.Length > 0)
            {
                using var doc = JsonDocument.Parse(body);
                if (type.Length == 0 && doc.RootElement.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String) type = t.GetString() ?? "";
                if (dataId.Length == 0 && doc.RootElement.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object && d.TryGetProperty("id", out var di))
                    dataId = di.ValueKind == JsonValueKind.Number ? di.GetRawText() : di.ValueKind == JsonValueKind.String ? di.GetString() ?? "" : "";
            }
        }
        catch (JsonException) { }
        var outcome = await mp.HandleWebhook(type, dataId, Request.Headers["x-signature"].ToString(), Request.Headers["x-request-id"].ToString(), HttpContext.RequestAborted);
        return StatusCode(StatusFor(outcome));
    }

    /// <summary>Código HTTP de cada resultado (usado também pelos testes).</summary>
    public static int StatusFor(MpWebhookOutcome o) => o switch
    {
        MpWebhookOutcome.Unauthorized => StatusCodes.Status401Unauthorized,
        MpWebhookOutcome.RetryLater => StatusCodes.Status503ServiceUnavailable,
        MpWebhookOutcome.Error => StatusCodes.Status500InternalServerError,
        _ => StatusCodes.Status200OK,
    };
}
