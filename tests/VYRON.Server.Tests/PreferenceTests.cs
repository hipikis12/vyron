using System.Net;
using Xunit;

namespace Vyron.Server.Tests;

/// <summary>Criação da preferência (Checkout Pro): chave de repetição = ExternalRef.</summary>
public class PreferenceTests
{
    [Fact]
    public async Task Preferencia_usa_a_ExternalRef_como_chave_e_repete_com_a_mesma_chave()
    {
        await using var db = await TestDb.Create();
        var api = new FakeMp
        {
            Respond = (_, n) => Task.FromResult(n == 1 ? new HttpResponseMessage(HttpStatusCode.BadGateway)
                                                       : FakeMp.Json("{\"id\":\"pref-1\",\"init_point\":\"https://mp/x\"}", HttpStatusCode.Created))
        };
        await using var ctx = db.Context();
        var r = await Mp.Service(db, ctx, api).CreatePreference("vy-abc123", new { items = Array.Empty<object>() });

        Assert.True(r.Ok);
        Assert.Equal(2, api.Calls.Count);
        Assert.All(api.Calls, c => Assert.Equal("vy-abc123", c.IdempotencyKey));
        Assert.All(api.Calls, c => Assert.Equal("/checkout/preferences", c.Path));
    }

    [Fact]
    public async Task Erro_definitivo_nao_repete()
    {
        await using var db = await TestDb.Create();
        var api = new FakeMp { Respond = (_, _) => Task.FromResult(FakeMp.Json("{\"message\":\"invalid\"}", HttpStatusCode.BadRequest)) };
        await using var ctx = db.Context();
        var r = await Mp.Service(db, ctx, api).CreatePreference("vy-def456", new { });
        Assert.False(r.Ok);
        Assert.Equal(400, r.Status);
        Assert.Single(api.Calls);
    }

    [Fact]
    public async Task Duas_compras_diferentes_tem_chaves_diferentes()
    {
        await using var db = await TestDb.Create();
        var api = new FakeMp { Respond = (_, _) => Task.FromResult(FakeMp.Json("{\"id\":\"p\"}", HttpStatusCode.Created)) };
        await using var ctx = db.Context();
        var svc = Mp.Service(db, ctx, api);
        await svc.CreatePreference("vy-1", new { });
        await svc.CreatePreference("vy-2", new { });
        Assert.Equal(new[] { "vy-1", "vy-2" }, api.Calls.Select(c => c.IdempotencyKey).ToArray());
    }
}
