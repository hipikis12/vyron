using Vyron.Server.Services;
using Xunit;

namespace Vyron.Server.Tests;

/// <summary>Somar/tirar dias de Premium com vários pedidos ao mesmo tempo.</summary>
public class PremiumDaysTests
{
    [Fact]
    public async Task Vinte_somas_em_paralelo_dao_vinte_vezes_os_dias()
    {
        await using var db = await TestDb.Create();
        var (uid, _) = await db.Seed();
        var gate = new TaskCompletionSource();
        var tasks = Enumerable.Range(0, 20).Select(async _ =>
        {
            await using var ctx = db.Context();
            await gate.Task;
            await DbTxRun(ctx, uid);
        }).ToList();
        gate.SetResult();
        await Task.WhenAll(tasks);
        Mp.Near(DateTime.UtcNow.AddDays(20 * 3), (await db.User(uid)).PremiumUntil);
    }

    static Task DbTxRun(Vyron.Server.Data.AppDbContext ctx, int uid) => DbTx.Run(ctx, async () => { await PremiumDays.Shift(ctx, uid, 3, "cortesia"); });

    [Fact]
    public async Task Tirar_mais_dias_do_que_tem_acaba_o_Premium()
    {
        await using var db = await TestDb.Create();
        var (uid, _) = await db.Seed();
        await using var ctx = db.Context();
        await PremiumDays.Shift(ctx, uid, 10, "monthly");
        Assert.Null(await PremiumDays.Shift(ctx, uid, -30));
        Assert.Null((await db.User(uid)).PremiumUntil);
    }

    [Fact]
    public async Task Cortesia_mantem_o_plano_que_ja_existe()
    {
        await using var db = await TestDb.Create();
        var (uid, _) = await db.Seed();
        await using var ctx = db.Context();
        await PremiumDays.Shift(ctx, uid, 30, "annual");
        await PremiumDays.Shift(ctx, uid, 5, "cortesia", keepPlan: true);
        Assert.Equal("annual", (await db.User(uid)).PremiumPlan);
        Mp.Near(DateTime.UtcNow.AddDays(35), (await db.User(uid)).PremiumUntil);
    }
}
