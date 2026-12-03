using System.Net;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Models;
using Vyron.Server.Services;
using Xunit;

namespace Vyron.Server.Tests;

/// <summary>Aplicar pagamentos: uma entrega só (mesmo em paralelo), valor/moeda, estorno uma vez só e situações atrasadas.</summary>
public class ApplyTests
{
    const int Parallel = 8;

    /// <summary>Roda o mesmo pagamento em N pedidos ao mesmo tempo, cada um com a própria conexão (como avisos repetidos + "Já paguei").</summary>
    static async Task<MpApplyResult[]> ApplyInParallel(TestDb db, string json, int n = Parallel, FakeNotifier? notify = null)
    {
        var gate = new TaskCompletionSource();
        var tasks = Enumerable.Range(0, n).Select(async _ =>
        {
            await using var ctx = db.Context();
            var svc = Mp.Service(db, ctx, new FakeMp(), notify);
            await gate.Task;
            return await svc.Apply(Mp.Parse(json));
        }).ToList();
        gate.SetResult();
        return await Task.WhenAll(tasks);
    }

    static async Task<MpApplyResult> ApplyOnce(TestDb db, string json, FakeNotifier? notify = null)
    {
        await using var ctx = db.Context();
        return await Mp.Service(db, ctx, new FakeMp(), notify).Apply(Mp.Parse(json));
    }

    [Fact]
    public async Task Mesmo_pagamento_aprovado_em_paralelo_soma_os_dias_uma_vez_so()
    {
        await using var db = await TestDb.Create();
        var (uid, pay) = await db.Seed(days: 30);
        var notify = new FakeNotifier();

        var results = await ApplyInParallel(db, FakeMp.Payment(5001, pay.ExternalRef, "approved"), notify: notify);

        Assert.Equal(1, results.Count(r => r == MpApplyResult.Granted));
        Assert.All(results, r => Assert.Contains(r, new[] { MpApplyResult.Granted, MpApplyResult.AlreadyGranted }));
        var p = await db.Payment(pay.Id);
        Assert.Equal("approved", p.Status);
        Assert.Equal("5001", p.ProviderPaymentId);
        Assert.Equal("pix", p.Method);
        Mp.Near(DateTime.UtcNow.AddDays(30), (await db.User(uid)).PremiumUntil);
        Assert.Equal("monthly", (await db.User(uid)).PremiumPlan);
        Assert.Equal(1, notify.Premium);
    }

    [Fact]
    public async Task Aviso_repetido_depois_nao_soma_de_novo()
    {
        await using var db = await TestDb.Create();
        var (uid, pay) = await db.Seed(days: 30);
        var json = FakeMp.Payment(5002, pay.ExternalRef, "approved");
        Assert.Equal(MpApplyResult.Granted, await ApplyOnce(db, json));
        Assert.Equal(MpApplyResult.AlreadyGranted, await ApplyOnce(db, json));
        Mp.Near(DateTime.UtcNow.AddDays(30), (await db.User(uid)).PremiumUntil);
    }

    [Fact]
    public async Task Dois_pagamentos_diferentes_da_mesma_pessoa_em_paralelo_somam_os_dois()
    {
        // antes: os dois liam a mesma data e o segundo apagava os dias do primeiro
        await using var db = await TestDb.Create();
        var (uid, a) = await db.Seed(days: 30);
        var (_, b) = await db.Seed(days: 365, amount: 199.90m, plan: "annual", userId: uid);
        var gate = new TaskCompletionSource();
        async Task<MpApplyResult> Run(string json) { await using var ctx = db.Context(); var s = Mp.Service(db, ctx, new FakeMp()); await gate.Task; return await s.Apply(Mp.Parse(json)); }
        var t1 = Run(FakeMp.Payment(6001, a.ExternalRef, "approved"));
        var t2 = Run(FakeMp.Payment(6002, b.ExternalRef, "approved", 199.90m));
        gate.SetResult();
        Assert.Equal(new[] { MpApplyResult.Granted, MpApplyResult.Granted }, await Task.WhenAll(t1, t2));
        Mp.Near(DateTime.UtcNow.AddDays(395), (await db.User(uid)).PremiumUntil);
    }

    [Theory]
    [InlineData(19.90, "BRL")]   // valor menor
    [InlineData(29.95, "BRL")]   // diferença acima de 1 centavo
    [InlineData(29.90, "USD")]   // outra moeda
    [InlineData(29.90, "")]      // sem moeda
    public async Task Valor_ou_moeda_diferente_e_ignorado(double amount, string currency)
    {
        await using var db = await TestDb.Create();
        var (uid, pay) = await db.Seed(amount: 29.90m);
        var r = await ApplyOnce(db, FakeMp.Payment(5003, pay.ExternalRef, "approved", (decimal)amount, currency));
        Assert.Equal(MpApplyResult.Rejected, r);
        Assert.Equal("pending", (await db.Payment(pay.Id)).Status);
        Assert.Null((await db.User(uid)).PremiumUntil);
    }

    [Fact]
    public async Task Estorno_em_paralelo_tira_os_dias_uma_vez_so()
    {
        await using var db = await TestDb.Create();
        var (uid, pay) = await db.Seed(days: 30);
        // a pessoa já tinha 30 dias de outra compra
        await using (var ctx = db.Context()) await PremiumDays.Shift(ctx, uid, 30, "monthly");
        Assert.Equal(MpApplyResult.Granted, await ApplyOnce(db, FakeMp.Payment(5004, pay.ExternalRef, "approved")));
        Mp.Near(DateTime.UtcNow.AddDays(60), (await db.User(uid)).PremiumUntil);

        var notify = new FakeNotifier();
        var results = await ApplyInParallel(db, FakeMp.Payment(5004, pay.ExternalRef, "refunded"), notify: notify);

        Assert.Equal(1, results.Count(r => r == MpApplyResult.Revoked));
        Assert.Equal("refunded", (await db.Payment(pay.Id)).Status);
        Mp.Near(DateTime.UtcNow.AddDays(30), (await db.User(uid)).PremiumUntil);   // só os 30 desta compra saíram
        Assert.Equal(1, notify.Premium);
    }

    [Fact]
    public async Task Chargeback_tira_os_dias_e_o_Premium_acaba_se_era_so_essa_compra()
    {
        await using var db = await TestDb.Create();
        var (uid, pay) = await db.Seed(days: 30);
        await ApplyOnce(db, FakeMp.Payment(5005, pay.ExternalRef, "approved"));
        Assert.Equal(MpApplyResult.Revoked, await ApplyOnce(db, FakeMp.Payment(5005, pay.ExternalRef, "charged_back")));
        Assert.Null((await db.User(uid)).PremiumUntil);
        Assert.Equal("charged_back", (await db.Payment(pay.Id)).Status);
    }

    [Theory]
    [InlineData("cancelled")]
    [InlineData("pending")]
    [InlineData("in_process")]
    [InlineData("rejected")]
    [InlineData("authorized")]
    public async Task Situacao_atrasada_nao_rebaixa_pagamento_aprovado(string late)
    {
        await using var db = await TestDb.Create();
        var (uid, pay) = await db.Seed(days: 30);
        await ApplyOnce(db, FakeMp.Payment(5006, pay.ExternalRef, "approved"));
        var before = (await db.User(uid)).PremiumUntil;

        var results = await ApplyInParallel(db, FakeMp.Payment(5006, pay.ExternalRef, late), n: 4);

        Assert.All(results, r => Assert.Equal(MpApplyResult.Stale, r));
        Assert.Equal("approved", (await db.Payment(pay.Id)).Status);
        Assert.Equal(before, (await db.User(uid)).PremiumUntil);
    }

    [Fact]
    public async Task Estorno_de_outra_tentativa_nao_tira_os_dias_da_aprovada()
    {
        await using var db = await TestDb.Create();
        var (uid, pay) = await db.Seed(days: 30);
        await ApplyOnce(db, FakeMp.Payment(7001, pay.ExternalRef, "approved"));
        Assert.Equal(MpApplyResult.Stale, await ApplyOnce(db, FakeMp.Payment(7000, pay.ExternalRef, "refunded")));
        Assert.Equal("approved", (await db.Payment(pay.Id)).Status);
        Mp.Near(DateTime.UtcNow.AddDays(30), (await db.User(uid)).PremiumUntil);
    }

    [Fact]
    public async Task Aprovado_depois_de_estornado_nao_libera_de_novo()
    {
        await using var db = await TestDb.Create();
        var (uid, pay) = await db.Seed(days: 30);
        await ApplyOnce(db, FakeMp.Payment(7002, pay.ExternalRef, "approved"));
        await ApplyOnce(db, FakeMp.Payment(7002, pay.ExternalRef, "refunded"));
        Assert.Equal(MpApplyResult.Stale, await ApplyOnce(db, FakeMp.Payment(7002, pay.ExternalRef, "approved")));
        Assert.Equal("refunded", (await db.Payment(pay.Id)).Status);
        Assert.Null((await db.User(uid)).PremiumUntil);
    }

    [Fact]
    public async Task Tentativa_recusada_e_depois_outra_aprovada_libera()
    {
        // a mesma compra pode ter várias tentativas (cartão recusado, depois PIX aprovado)
        await using var db = await TestDb.Create();
        var (uid, pay) = await db.Seed(days: 30);
        Assert.Equal(MpApplyResult.StatusUpdated, await ApplyOnce(db, FakeMp.Payment(8001, pay.ExternalRef, "rejected")));
        Assert.Equal(MpApplyResult.Granted, await ApplyOnce(db, FakeMp.Payment(8002, pay.ExternalRef, "approved")));
        Assert.Equal(MpApplyResult.Stale, await ApplyOnce(db, FakeMp.Payment(8001, pay.ExternalRef, "cancelled")));
        var p = await db.Payment(pay.Id);
        Assert.Equal("approved", p.Status);
        Assert.Equal("8002", p.ProviderPaymentId);
        Mp.Near(DateTime.UtcNow.AddDays(30), (await db.User(uid)).PremiumUntil);
    }

    [Fact]
    public async Task O_mesmo_id_do_Mercado_Pago_nao_vale_para_dois_pagamentos()
    {
        await using var db = await TestDb.Create();
        var (uid, a) = await db.Seed(days: 30);
        var (_, b) = await db.Seed(days: 30, userId: uid);
        Assert.Equal(MpApplyResult.Granted, await ApplyOnce(db, FakeMp.Payment(9001, a.ExternalRef, "approved")));
        // um pagamento do Mercado Pago com o mesmo id não pode aprovar a outra compra
        Assert.Equal(MpApplyResult.Rejected, await ApplyOnce(db, FakeMp.Payment(9001, b.ExternalRef, "approved")));
        Assert.Equal("pending", (await db.Payment(b.Id)).Status);
        Mp.Near(DateTime.UtcNow.AddDays(30), (await db.User(uid)).PremiumUntil);
    }

    [Fact]
    public async Task Indice_unico_impede_o_mesmo_ProviderPaymentId_em_duas_linhas()
    {
        await using var db = await TestDb.Create();
        var (uid, a) = await db.Seed();
        await using var ctx = db.Context();
        await ctx.Payments.Where(x => x.Id == a.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.ProviderPaymentId, "123"));
        ctx.Payments.Add(new Payment { UserId = uid, ExternalRef = "vy-" + Guid.NewGuid().ToString("N"), ProviderPaymentId = "123" });
        await Assert.ThrowsAsync<DbUpdateException>(() => ctx.SaveChangesAsync());
        ctx.ChangeTracker.Clear();
        // nulos podem repetir (pagamentos ainda sem id)
        ctx.Payments.Add(new Payment { UserId = uid, ExternalRef = "vy-" + Guid.NewGuid().ToString("N") });
        ctx.Payments.Add(new Payment { UserId = uid, ExternalRef = "vy-" + Guid.NewGuid().ToString("N") });
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task Pacote_de_perolas_em_paralelo_entra_uma_vez_e_o_estorno_sai_uma_vez()
    {
        await using var db = await TestDb.Create();
        var (uid, pay) = await db.Seed(amount: 9.90m, days: 0, pearls: 1200, plan: "pearls-p1200");
        var granted = await ApplyInParallel(db, FakeMp.Payment(9101, pay.ExternalRef, "approved", 9.90m));
        Assert.Equal(1, granted.Count(r => r == MpApplyResult.Granted));
        await using (var ctx = db.Context())
        {
            Assert.Equal(1200, await ctx.UserProfiles.Where(p => p.UserId == uid).Select(p => p.Pearls).FirstAsync());
            Assert.Null((await ctx.Users.AsNoTracking().FirstAsync(u => u.Id == uid)).PremiumUntil);   // pérolas não dão Premium
        }
        var revoked = await ApplyInParallel(db, FakeMp.Payment(9101, pay.ExternalRef, "refunded", 9.90m));
        Assert.Equal(1, revoked.Count(r => r == MpApplyResult.Revoked));
        await using (var ctx = db.Context())
            Assert.Equal(0, await ctx.UserProfiles.Where(p => p.UserId == uid).Select(p => p.Pearls).FirstAsync());
    }

    [Fact]
    public async Task Pagamento_de_teste_com_token_de_producao_e_ignorado()
    {
        await using var db = await TestDb.Create();
        var (uid, pay) = await db.Seed();
        var json = FakeMp.Payment(9201, pay.ExternalRef, "approved").Replace("\"live_mode\":true", "\"live_mode\":false");
        Assert.Equal(MpApplyResult.Rejected, await ApplyOnce(db, json));
        Assert.Null((await db.User(uid)).PremiumUntil);
    }
}
