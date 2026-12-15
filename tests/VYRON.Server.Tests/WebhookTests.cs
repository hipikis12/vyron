using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Vyron.Server.Controllers;
using Vyron.Server.Services;
using Xunit;

namespace Vyron.Server.Tests;

/// <summary>Aviso (webhook): assinatura, chave vazia e falhas da API do Mercado Pago.</summary>
public class WebhookTests
{
    static string Sig(string id, string req = "req-1") => Mp.Sign(TestDb.Secret, id, req, DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    [Fact]
    public async Task Chave_secreta_vazia_recusa_com_401_e_avisa_no_log()
    {
        await using var db = await TestDb.Create(secret: "");
        var (_, pay) = await db.Seed();
        var api = new FakeMp { Respond = (_, _) => Task.FromResult(FakeMp.Json(FakeMp.Payment(1001, pay.ExternalRef, "approved"))) };
        var log = new ListLogger<MercadoPagoPayments>();
        await using var ctx = db.Context();
        var svc = Mp.Service(db, ctx, api, log: log);

        var r = await svc.HandleWebhook("payment", "1001", Mp.Sign("", "1001", "req-1", 1), "req-1");

        Assert.Equal(MpWebhookOutcome.Unauthorized, r);
        Assert.Equal(401, MercadoPagoWebhookController.StatusFor(r));
        Assert.Empty(api.Calls);   // nem consultou a API
        Assert.Contains(log.Lines, l => l.Level == LogLevel.Warning && l.Text.Contains("MercadoPago__WebhookSecret"));
        Assert.Equal("pending", (await db.Payment(pay.Id)).Status);
    }

    [Fact]
    public async Task Assinatura_invalida_recusa_com_401_sem_consultar_a_API()
    {
        await using var db = await TestDb.Create();
        var api = new FakeMp();
        await using var ctx = db.Context();
        var r = await Mp.Service(db, ctx, api).HandleWebhook("payment", "1001", Mp.Sign("chave-errada", "1001", "req-1", 1), "req-1");
        Assert.Equal(MpWebhookOutcome.Unauthorized, r);
        Assert.Empty(api.Calls);
    }

    [Fact]
    public async Task Assinatura_valida_aplica_o_pagamento()
    {
        await using var db = await TestDb.Create();
        var (uid, pay) = await db.Seed();
        var api = new FakeMp { Respond = (_, _) => Task.FromResult(FakeMp.Json(FakeMp.Payment(1001, pay.ExternalRef, "approved"))) };
        var notify = new FakeNotifier();
        await using var ctx = db.Context();
        var r = await Mp.Service(db, ctx, api, notify).HandleWebhook("payment", "1001", Sig("1001"), "req-1");
        Assert.Equal(MpWebhookOutcome.Done, r);
        Assert.Equal(200, MercadoPagoWebhookController.StatusFor(r));
        Assert.Equal("approved", (await db.Payment(pay.Id)).Status);
        Mp.Near(DateTime.UtcNow.AddDays(30), (await db.User(uid)).PremiumUntil);
        Assert.Equal(1, notify.Premium);
    }

    [Theory]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(503)]
    [InlineData(429)]
    public async Task Falha_da_API_responde_5xx_para_o_Mercado_Pago_reenviar(int apiStatus)
    {
        await using var db = await TestDb.Create();
        var (uid, pay) = await db.Seed();
        var api = new FakeMp { Respond = (_, _) => Task.FromResult(new HttpResponseMessage((HttpStatusCode)apiStatus)) };
        await using var ctx = db.Context();
        var r = await Mp.Service(db, ctx, api).HandleWebhook("payment", "1001", Sig("1001"), "req-1");
        Assert.Equal(MpWebhookOutcome.RetryLater, r);
        Assert.True(MercadoPagoWebhookController.StatusFor(r) >= 500);
        Assert.Equal("pending", (await db.Payment(pay.Id)).Status);
        Assert.Null((await db.User(uid)).PremiumUntil);
    }

    [Fact]
    public async Task Tempo_esgotado_na_API_responde_503()
    {
        await using var db = await TestDb.Create();
        await db.Seed();
        var api = new FakeMp { Respond = (_, _) => throw new TaskCanceledException("timeout") };
        await using var ctx = db.Context();
        var r = await Mp.Service(db, ctx, api).HandleWebhook("payment", "1001", Sig("1001"), "req-1");
        Assert.Equal(MpWebhookOutcome.RetryLater, r);
        Assert.Equal(503, MercadoPagoWebhookController.StatusFor(r));
    }

    [Fact]
    public async Task Pagamento_inexistente_404_e_ignorado_com_200()
    {
        await using var db = await TestDb.Create();
        var api = new FakeMp { Respond = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)) };
        await using var ctx = db.Context();
        var r = await Mp.Service(db, ctx, api).HandleWebhook("payment", "1001", Sig("1001"), "req-1");
        Assert.Equal(MpWebhookOutcome.Ignored, r);
        Assert.Equal(200, MercadoPagoWebhookController.StatusFor(r));
    }

    [Theory]
    [InlineData("merchant_order", "1001")]
    [InlineData("payment", "abc")]   // id de pagamento é só número
    public async Task Aviso_de_outro_tipo_e_ignorado_sem_consultar_a_API(string type, string id)
    {
        await using var db = await TestDb.Create();
        var api = new FakeMp();
        await using var ctx = db.Context();
        var r = await Mp.Service(db, ctx, api).HandleWebhook(type, id, Sig(id), "req-1");
        Assert.Equal(MpWebhookOutcome.Ignored, r);
        Assert.Empty(api.Calls);
    }

    [Fact]
    public async Task Referencia_de_fora_do_VYRON_e_ignorada()
    {
        await using var db = await TestDb.Create();
        var api = new FakeMp { Respond = (_, _) => Task.FromResult(FakeMp.Json(FakeMp.Payment(1001, "loja-123", "approved"))) };
        await using var ctx = db.Context();
        var svc = Mp.Service(db, ctx, api);
        Assert.Equal(MpWebhookOutcome.Done, await svc.HandleWebhook("payment", "1001", Sig("1001"), "req-1"));
        Assert.Equal(MpApplyResult.NoChange, await svc.Apply(Mp.Parse(FakeMp.Payment(1001, "loja-123", "approved"))));
    }

    [Fact]
    public async Task Sem_token_configurado_pede_para_reenviar()
    {
        await using var db = await TestDb.Create(token: "");
        var api = new FakeMp();
        await using var ctx = db.Context();
        var r = await Mp.Service(db, ctx, api).HandleWebhook("payment", "1001", Sig("1001"), "req-1");
        Assert.Equal(MpWebhookOutcome.RetryLater, r);
        Assert.Empty(api.Calls);
    }

    [Fact]
    public async Task Controlador_responde_503_quando_a_API_falha()
    {
        await using var db = await TestDb.Create();
        await db.Seed();
        var api = new FakeMp { Respond = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)) };
        await using var ctx = db.Context();
        var controller = new MercadoPagoWebhookController(Mp.Service(db, ctx, api));
        var http = new DefaultHttpContext();
        http.Request.Method = "POST";
        http.Request.QueryString = new QueryString("?type=payment&data.id=1001");
        http.Request.Headers["x-signature"] = Sig("1001", "req-9");
        http.Request.Headers["x-request-id"] = "req-9";
        http.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes("{\"type\":\"payment\",\"data\":{\"id\":\"1001\"}}"));
        controller.ControllerContext = new ControllerContext { HttpContext = http };

        var res = Assert.IsType<StatusCodeResult>(await controller.Webhook());
        Assert.Equal(503, res.StatusCode);
    }

    [Fact]
    public async Task Controlador_le_o_id_do_corpo_quando_nao_vem_na_URL()
    {
        await using var db = await TestDb.Create();
        var (_, pay) = await db.Seed();
        var api = new FakeMp { Respond = (_, _) => Task.FromResult(FakeMp.Json(FakeMp.Payment(2002, pay.ExternalRef, "approved"))) };
        await using var ctx = db.Context();
        var controller = new MercadoPagoWebhookController(Mp.Service(db, ctx, api));
        var http = new DefaultHttpContext();
        http.Request.Method = "POST";
        http.Request.Headers["x-signature"] = Sig("2002", "req-3");
        http.Request.Headers["x-request-id"] = "req-3";
        http.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes("{\"type\":\"payment\",\"data\":{\"id\":\"2002\"}}"));
        controller.ControllerContext = new ControllerContext { HttpContext = http };

        var res = Assert.IsType<StatusCodeResult>(await controller.Webhook());
        Assert.Equal(200, res.StatusCode);
        Assert.Equal("approved", (await db.Payment(pay.Id)).Status);
    }
}
