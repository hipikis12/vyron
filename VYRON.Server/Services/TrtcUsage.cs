using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Hubs;
using Vyron.Server.Models;

namespace Vyron.Server.Services;

/// <summary>
/// v6.0 — Minutos usados no Tencent.
///  • Contagem própria, em tempo real: a cada minuto soma 1 minuto por pessoa em sala no Tencent
///    (com câmera/tela ligada na sala conta como minuto de vídeo). Separado por "vyron" (o Tencent do VYRON)
///    e "server:{id}" (servidores com Tencent próprio — quem paga é o dono). Fica na tabela TrtcUsageDays.
///  • Números oficiais da Tencent (DescribeTrtcUsage), quando TencentApi__SecretId/SecretKey estão em /etc/vyron.env.
///  • Limite do mês (painel → Planos): passou → o vídeo deixa de usar o Tencent do VYRON (fica no servidor próprio).
/// </summary>
public sealed class TrtcUsage(IServiceProvider services, IConfiguration cfg, PlanConfig plans, LiveKitService livekit, IHttpClientFactory http, ILogger<TrtcUsage> log) : BackgroundService
{
    double _monthVyron; DateTime _monthAt = DateTime.MinValue; string? _capWarnedMonth;

    static string Day(DateTime d) => d.ToString("yyyy-MM-dd");
    static string MonthPrefix(DateTime d) => d.ToString("yyyy-MM");

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var _bg = Vyron.Server.Data.DbSetup.Background();   // v7.40: conexões do banco do grupo das tarefas de fundo
        while (!stop.IsCancellationRequested)
        {
            try { await Task.Delay(TimeSpan.FromMinutes(1), stop); } catch (TaskCanceledException) { break; }
            try { await Tick(); } catch (Exception ex) { log.LogWarning("Minutos do Tencent: {Error}", ex.Message); }
        }
    }

    async Task Tick()
    {
        var add = new Dictionary<string, (double Audio, double Video)>();
        foreach (var (ch, users, video) in VoiceTracker.Channels())
        {
            if (users <= 0 || VoiceModes.Get(ch, livekit.Enabled) != VoiceModes.Video) continue;
            var scope = TencentServers.ServerOf(ch) is int sid ? $"server:{sid}" : "vyron";
            (double Audio, double Video) cur = add.TryGetValue(scope, out var c) ? c : (0d, 0d);
            add[scope] = video ? (cur.Audio, cur.Video + users) : (cur.Audio + users, cur.Video);
        }
        if (add.Count == 0) return;
        using var scopeSvc = services.CreateScope();
        var db = scopeSvc.ServiceProvider.GetRequiredService<AppDbContext>();
        var day = Day(DateTime.UtcNow);
        foreach (var (scope, m) in add)
        {
            var row = await db.TrtcUsageDays.FirstOrDefaultAsync(x => x.Day == day && x.Scope == scope);
            if (row == null) { row = new TrtcUsageDay { Day = day, Scope = scope }; db.TrtcUsageDays.Add(row); }
            row.AudioMinutes += m.Audio; row.VideoMinutes += m.Video;
        }
        await db.SaveChangesAsync();
        _monthAt = DateTime.MinValue;   // recalcula o total do mês
        var p = plans.Current;
        if (p.TencentMonthlyCapMinutes > 0 && await MonthMinutesVyron() >= p.TencentMonthlyCapMinutes && _capWarnedMonth != MonthPrefix(DateTime.UtcNow))
        {
            _capWarnedMonth = MonthPrefix(DateTime.UtcNow);
            ErrorSink.CaptureMessage("Capacidade", "tencent:limite", $"O Tencent do VYRON passou do limite do mês ({p.TencentMonthlyCapMinutes:N0} min)" + (p.TencentCapBlocksVideo ? " — câmera e tela não usam mais o Tencent do VYRON até virar o mês" : ""));
        }
    }

    /// <summary>Minutos (áudio + vídeo) no Tencent do VYRON neste mês (contagem própria).</summary>
    public async Task<double> MonthMinutesVyron()
    {
        if (DateTime.UtcNow - _monthAt < TimeSpan.FromSeconds(60)) return _monthVyron;
        using var s = services.CreateScope();
        var db = s.ServiceProvider.GetRequiredService<AppDbContext>();
        var prefix = MonthPrefix(DateTime.UtcNow);
        var rows = await db.TrtcUsageDays.AsNoTracking().Where(x => x.Scope == "vyron" && x.Day.StartsWith(prefix)).ToListAsync();
        _monthVyron = rows.Sum(x => x.AudioMinutes + x.VideoMinutes); _monthAt = DateTime.UtcNow;
        return _monthVyron;
    }

    /// <summary>O limite do mês foi atingido e segura o vídeo no Tencent do VYRON?</summary>
    public async Task<bool> CapBlocksVideo()
    {
        var p = plans.Current;
        return p.TencentMonthlyCapMinutes > 0 && p.TencentCapBlocksVideo && await MonthMinutesVyron() >= p.TencentMonthlyCapMinutes;
    }

    // ── números oficiais (API da Tencent Cloud) ────────────────
    public bool OfficialConfigured => (cfg["TencentApi:SecretId"] ?? "").Length > 10 && (cfg["TencentApi:SecretKey"] ?? "").Length > 10;
    readonly Dictionary<string, (DateTime At, object Data)> _cache = new();

    /// <summary>DescribeTrtcUsage do mês (até hoje), em cache por 30 min. null = não configurado.</summary>
    public async Task<object?> OfficialMonth(bool refresh = false)
    {
        if (!OfficialConfigured) return null;
        var now = DateTime.UtcNow;
        var start = new DateTime(now.Year, now.Month, 1);
        var key = MonthPrefix(now);
        lock (_cache) { if (!refresh && _cache.TryGetValue(key, out var c) && now - c.At < TimeSpan.FromMinutes(30)) return c.Data; }
        var body = JsonSerializer.Serialize(new { StartTime = start.ToString("yyyy-MM-dd"), EndTime = now.ToString("yyyy-MM-dd"), SdkAppId = cfg.GetValue<long>("TRTC:SdkAppId") });
        using var doc = await CallTencent("DescribeTrtcUsage", body);
        var resp = doc.RootElement.GetProperty("Response");
        if (resp.TryGetProperty("Error", out var err))
            return new { ok = false, error = (err.TryGetProperty("Code", out var code) ? code.GetString() : "") + ": " + (err.TryGetProperty("Message", out var msg) ? msg.GetString() : "") };
        var keys = resp.GetProperty("UsageKey").EnumerateArray().Select(x => x.GetString() ?? "").ToArray();
        var totals = new double[keys.Length];
        var days = new SortedDictionary<string, double[]>();
        foreach (var row in resp.GetProperty("UsageList").EnumerateArray())
        {
            var t = row.GetProperty("TimeKey").GetString() ?? "";
            var dayKey = t.Length >= 10 ? t[..10] : t;
            var vals = row.GetProperty("UsageValue").EnumerateArray().Select(v => v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0).ToArray();
            if (!days.TryGetValue(dayKey, out var acc)) days[dayKey] = acc = new double[keys.Length];
            for (int i = 0; i < keys.Length && i < vals.Length; i++) { acc[i] += vals[i]; totals[i] += vals[i]; }
        }
        var p = plans.Current;
        double price(string k) => k.ToLowerInvariant() switch { "audio" => p.PriceAudio, "sd" => p.PriceSD, "hd" => p.PriceHD, _ => p.PriceFHD };
        double cost = 0; for (int i = 0; i < keys.Length; i++) cost += totals[i] / 1000.0 * price(keys[i]);
        object data = new
        {
            ok = true, from = start.ToString("yyyy-MM-dd"), to = now.ToString("yyyy-MM-dd"), keys, totals = totals.Select(x => Math.Round(x, 1)).ToArray(),
            days = days.Select(d => new { day = d.Key, values = d.Value.Select(x => Math.Round(x, 1)).ToArray() }).ToList(),
            estimatedCost = Math.Round(cost, 2), currency = p.PriceCurrency, fetchedAt = now
        };
        lock (_cache) _cache[key] = (now, data);
        return data;
    }

    /// <summary>Chamada à API 3.0 da Tencent Cloud com assinatura TC3-HMAC-SHA256.</summary>
    async Task<JsonDocument> CallTencent(string action, string payload)
    {
        var host = cfg["TencentApi:Host"] ?? "trtc.intl.tencentcloudapi.com";
        var region = cfg["TencentApi:Region"] ?? "ap-singapore";
        var secretId = cfg["TencentApi:SecretId"]!.Trim(); var secretKey = cfg["TencentApi:SecretKey"]!.Trim();
        const string service = "trtc", version = "2019-07-22", ct = "application/json; charset=utf-8";
        var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var date = DateTimeOffset.FromUnixTimeSeconds(ts).UtcDateTime.ToString("yyyy-MM-dd");
        static string Hex(byte[] b) => Convert.ToHexString(b).ToLowerInvariant();
        static byte[] Hmac(byte[] key, string msg) { using var h = new HMACSHA256(key); return h.ComputeHash(Encoding.UTF8.GetBytes(msg)); }
        var canonical = $"POST\n/\n\ncontent-type:{ct}\nhost:{host}\nx-tc-action:{action.ToLowerInvariant()}\n\ncontent-type;host;x-tc-action\n{Hex(SHA256.HashData(Encoding.UTF8.GetBytes(payload)))}";
        var scope = $"{date}/{service}/tc3_request";
        var toSign = $"TC3-HMAC-SHA256\n{ts}\n{scope}\n{Hex(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))}";
        var kDate = Hmac(Encoding.UTF8.GetBytes("TC3" + secretKey), date);
        var kService = Hmac(kDate, service);
        var kSigning = Hmac(kService, "tc3_request");
        var signature = Hex(Hmac(kSigning, toSign));
        using var req = new HttpRequestMessage(HttpMethod.Post, $"https://{host}/") { Content = new StringContent(payload, Encoding.UTF8) };
        req.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(ct);
        req.Headers.TryAddWithoutValidation("Authorization", $"TC3-HMAC-SHA256 Credential={secretId}/{scope}, SignedHeaders=content-type;host;x-tc-action, Signature={signature}");
        req.Headers.TryAddWithoutValidation("X-TC-Action", action);
        req.Headers.TryAddWithoutValidation("X-TC-Timestamp", ts.ToString());
        req.Headers.TryAddWithoutValidation("X-TC-Version", version);
        req.Headers.TryAddWithoutValidation("X-TC-Region", region);
        using var r = await http.CreateClient("tencentapi").SendAsync(req);
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync());
    }

    /// <summary>Contagem própria por dia (últimos N dias) para o painel.</summary>
    public async Task<object> OwnCount(int daysBack = 31)
    {
        using var s = services.CreateScope();
        var db = s.ServiceProvider.GetRequiredService<AppDbContext>();
        var since = Day(DateTime.UtcNow.AddDays(-daysBack + 1));
        var rows = await db.TrtcUsageDays.AsNoTracking().Where(x => string.Compare(x.Day, since) >= 0).ToListAsync();
        var prefix = MonthPrefix(DateTime.UtcNow);
        var vy = rows.Where(r => r.Scope == "vyron").OrderBy(r => r.Day).Select(r => new { day = r.Day, audio = Math.Round(r.AudioMinutes), video = Math.Round(r.VideoMinutes) }).ToList();
        var servers = rows.Where(r => r.Scope.StartsWith("server:") && r.Day.StartsWith(prefix)).GroupBy(r => r.Scope)
            .Select(g => new { serverId = int.TryParse(g.Key[7..], out var id) ? id : 0, minutes = Math.Round(g.Sum(x => x.AudioMinutes + x.VideoMinutes)) }).ToList();
        var month = rows.Where(r => r.Scope == "vyron" && r.Day.StartsWith(prefix)).ToList();
        return new
        {
            today = vy.FirstOrDefault(x => x.day == Day(DateTime.UtcNow)),
            monthAudio = Math.Round(month.Sum(x => x.AudioMinutes)), monthVideo = Math.Round(month.Sum(x => x.VideoMinutes)),
            days = vy, servers
        };
    }
}
