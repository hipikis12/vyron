using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Vyron.Server.Data;
using Vyron.Server.Models;
using Vyron.Server.Services;

namespace Vyron.Server.Tests;

/// <summary>Banco de teste: SQLite (arquivo temporário) ou PostgreSQL (VYRON_TEST_PG), criado pelo mesmo DbSetup do servidor.</summary>
public sealed class TestDb : IAsyncDisposable
{
    public static string? PgBase => Environment.GetEnvironmentVariable("VYRON_TEST_PG") is { Length: > 0 } s ? s : null;
    public static bool IsPg => PgBase != null;
    public const string Secret = "chave-secreta-dos-avisos-de-teste";
    public const string Token = "token-falso-dos-testes-de-unidade-do-vyron";   // não é credencial (só precisa ter mais de 20 letras)

    readonly string? _file, _pgDb;
    public IConfiguration Cfg { get; }

    TestDb(IConfiguration cfg, string? file, string? pgDb) { Cfg = cfg; _file = file; _pgDb = pgDb; }

    public static async Task<TestDb> Create(string? secret = Secret, string? token = Token)
    {
        var values = new Dictionary<string, string?> { ["MercadoPago:AccessToken"] = token, ["MercadoPago:WebhookSecret"] = secret };
        string? file = null, pgDb = null;
        if (PgBase is { } pg)
        {
            pgDb = "vytest_" + Guid.NewGuid().ToString("N")[..16];
            await using (var c = new NpgsqlConnection(pg + ";Database=postgres"))
            {
                await c.OpenAsync();
                await using var cmd = new NpgsqlCommand($"CREATE DATABASE \"{pgDb}\"", c);
                await cmd.ExecuteNonQueryAsync();
            }
            values["Database:Provider"] = "postgres";
            values["ConnectionStrings:Default"] = pg + $";Database={pgDb};Maximum Pool Size=30";
        }
        else
        {
            file = Path.Combine(Path.GetTempPath(), "vyron-test-" + Guid.NewGuid().ToString("N") + ".db");
            values["ConnectionStrings:Default"] = $"Data Source={file};Default Timeout=60";
        }
        var db = new TestDb(new ConfigurationBuilder().AddInMemoryCollection(values).Build(), file, pgDb);
        await using (var ctx = db.Context()) await DbSetup.InitAsync(ctx);
        return db;
    }

    public AppDbContext Context()
    {
        var o = new DbContextOptionsBuilder<AppDbContext>();
        if (_pgDb != null)
        {
            // como o DbSetup.Configure (mesmas novas tentativas), mas sem o DbGate: ele é global do processo e um teste
            // lento abrindo conexão faria todos os outros receberem "banco fora do ar"
            o.UseNpgsql(Cfg.GetConnectionString("Default"), x => x.EnableRetryOnFailure(2, TimeSpan.FromSeconds(1), null));
            o.ReplaceService<Microsoft.EntityFrameworkCore.Infrastructure.IModelCacheKeyFactory, DbSetup.ProviderModelCacheKey>();
        }
        else DbSetup.Configure(o, Cfg);
        return new AppDbContext(o.Options);
    }

    public async Task<(int UserId, Payment Pay)> Seed(decimal amount = 29.90m, int days = 30, int pearls = 0, string plan = "monthly", int? userId = null)
    {
        await using var ctx = Context();
        int uid;
        if (userId is int u) uid = u;
        else
        {
            var user = new User { Username = "t" + Guid.NewGuid().ToString("N")[..12] };
            ctx.Users.Add(user); await ctx.SaveChangesAsync(); uid = user.Id;
        }
        var pay = new Payment { UserId = uid, Plan = plan, Amount = amount, Days = days, Pearls = pearls, ExternalRef = "vy-" + Guid.NewGuid().ToString("N") };
        ctx.Payments.Add(pay); await ctx.SaveChangesAsync();
        return (uid, pay);
    }

    public async Task<User> User(int id) { await using var ctx = Context(); return await ctx.Users.AsNoTracking().FirstAsync(x => x.Id == id); }
    public async Task<Payment> Payment(int id) { await using var ctx = Context(); return await ctx.Payments.AsNoTracking().FirstAsync(x => x.Id == id); }

    public async ValueTask DisposeAsync()
    {
        if (_file != null)
        {
            SqliteConnection.ClearAllPools();
            foreach (var f in new[] { _file, _file + "-wal", _file + "-shm", _file + "-journal" })
                try { File.Delete(f); } catch { }
        }
        if (_pgDb != null && PgBase is { } pg)
        {
            try
            {
                await using var c = new NpgsqlConnection(pg + ";Database=postgres");
                await c.OpenAsync();
                await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_pgDb}\" WITH (FORCE)", c);   // fecha as conexões que sobraram
                await cmd.ExecuteNonQueryAsync();
            }
            catch { }
        }
    }
}

/// <summary>API do Mercado Pago de mentira: responde o que o teste mandar e guarda os pedidos.</summary>
public sealed class FakeMp : HttpMessageHandler, IHttpClientFactory
{
    public Func<HttpRequestMessage, int, Task<HttpResponseMessage>> Respond { get; set; } = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    public ConcurrentQueue<(string Method, string Path, string? IdempotencyKey)> Calls { get; } = new();
    int _n;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var key = request.Headers.TryGetValues("X-Idempotency-Key", out var v) ? v.FirstOrDefault() : null;
        Calls.Enqueue((request.Method.Method, request.RequestUri!.PathAndQuery, key));
        return await Respond(request, Interlocked.Increment(ref _n));
    }

    public HttpClient CreateClient(string name) => new(this, disposeHandler: false) { BaseAddress = new Uri("https://api.mercadopago.com/") };

    public static HttpResponseMessage Json(string json, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    /// <summary>Pagamento como a API devolve (só os campos que o VYRON lê).</summary>
    public static string Payment(long id, string externalRef, string status, decimal amount = 29.90m, string currency = "BRL") =>
        JsonSerializer.Serialize(new { id, external_reference = externalRef, status, transaction_amount = amount, currency_id = currency, payment_method_id = "pix", live_mode = true });
}

public sealed class FakeNotifier : IBillingNotifier
{
    public int Premium, PearlsCount;
    public Task PremiumChanged(int userId) { Interlocked.Increment(ref Premium); return Task.CompletedTask; }
    public Task PearlsChanged(int userId) { Interlocked.Increment(ref PearlsCount); return Task.CompletedTask; }
}

/// <summary>Logger que guarda as linhas (para conferir os avisos).</summary>
public sealed class ListLogger<T> : ILogger<T>
{
    public ConcurrentQueue<(LogLevel Level, string Text)> Lines { get; } = new();
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        => Lines.Enqueue((logLevel, formatter(state, exception)));
}

public static class Mp
{
    public static MercadoPagoPayments Service(TestDb db, AppDbContext ctx, FakeMp api, FakeNotifier? notify = null, ILogger<MercadoPagoPayments>? log = null) =>
        new(ctx, db.Cfg, api, new Pearls(ctx, new PearlConfig(NullLogger<PearlConfig>.Instance)), notify ?? new FakeNotifier(), log ?? NullLogger<MercadoPagoPayments>.Instance);

    /// <summary>Cabeçalho x-signature como o Mercado Pago manda.</summary>
    public static string Sign(string secret, string dataId, string requestId, long ts)
    {
        using var h = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var v1 = Convert.ToHexString(h.ComputeHash(Encoding.UTF8.GetBytes($"id:{dataId.ToLowerInvariant()};request-id:{requestId};ts:{ts};"))).ToLowerInvariant();
        return $"ts={ts},v1={v1}";
    }

    public static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();

    /// <summary>Data perto do esperado (as contas usam "agora", que anda durante o teste).</summary>
    public static void Near(DateTime expectedUtc, DateTime? actual, double toleranceMinutes = 3)
    {
        Xunit.Assert.NotNull(actual);
        var diff = Math.Abs((DateTime.SpecifyKind(actual!.Value, DateTimeKind.Utc) - expectedUtc).TotalMinutes);
        Xunit.Assert.True(diff < toleranceMinutes, $"esperado ~{expectedUtc:O}, veio {actual:O} (diferença {diff:F1} min)");
    }
}
