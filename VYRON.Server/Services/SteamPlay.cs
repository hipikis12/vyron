using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Hubs;
using Vyron.Server.Models;

namespace Vyron.Server.Services;

/// <summary>
/// v7.16 — Steam fases 3 e 4: temporada do mês (ranking de cada servidor) e semana (desafios).
/// Pontos: 1 por hora jogada na temporada (contando no máximo 6 h por dia) + conquistas desbloqueadas na temporada
/// (comum 10 · rara 40 · muito rara 120, pela % de jogadores no mundo). Tudo vem da leitura que já é feita para o cartão.
/// </summary>
public static class SteamPlay
{
    public const int MaxMinutesPerDay = 360;
    static readonly TimeSpan Brt = TimeSpan.FromHours(-3);   // horário de Brasília (sem horário de verão)
    static readonly CultureInfo Br = new("pt-BR");

    public static DateTime NowBrt => DateTime.UtcNow + Brt;
    public static string SeasonKey(DateTime utc) { var b = utc + Brt; return b.ToString("yyyy-MM", CultureInfo.InvariantCulture); }
    public static string WeekKey(DateTime utc) { var b = utc + Brt; return ISOWeek.GetYear(b) + "-W" + ISOWeek.GetWeekOfYear(b).ToString("00"); }
    public static DateTime SeasonStart(string key) => DateTime.ParseExact(key + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal) - Brt;
    public static DateTime SeasonEnd(string key) => SeasonStart(key).AddMonths(1);
    public static DateTime WeekStart(string key) { var p = key.Split("-W"); return DateTime.SpecifyKind(ISOWeek.ToDateTime(int.Parse(p[0]), int.Parse(p[1]), DayOfWeek.Monday), DateTimeKind.Utc) - Brt; }
    public static string SeasonLabel(string key) { var d = SeasonStart(key) + Brt; var m = d.ToString("MMMM", Br); return char.ToUpper(m[0]) + m[1..] + " de " + d.Year; }
    public static string MonthName(string key) { var m = (SeasonStart(key) + Brt).ToString("MMMM", Br); return char.ToUpper(m[0]) + m[1..]; }

    // ── mapa compacto "appid:min;appid:min" ──
    public static Dictionary<int, long> ParseMap(string s)
    {
        var d = new Dictionary<int, long>();
        foreach (var part in (s ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var i = part.IndexOf(':');
            if (i > 0 && int.TryParse(part.AsSpan(0, i), out var k) && long.TryParse(part.AsSpan(i + 1), out var v)) d[k] = v;
        }
        return d;
    }
    public static string MapString(IEnumerable<KeyValuePair<int, long>> m)
    {
        var sb = new StringBuilder();
        foreach (var (k, v) in m) if (v > 0) sb.Append(k).Append(':').Append(v).Append(';');
        return sb.ToString();
    }
    public static int AchPointsFor(double percent) => percent < 5 ? 120 : percent < 20 ? 40 : 10;

    /// <summary>Atualiza a temporada e a semana de quem acabou de ser lido (sem salvar — quem chamou salva).</summary>
    public static async Task Track(AppDbContext db, SteamLink l, List<SteamService.GameRow> games, List<SteamService.Unlock> unlocks)
    {
        var now = DateTime.UtcNow;
        var curAll = new Dictionary<int, long>();
        foreach (var g in games) if (g.Min > 0) curAll[g.AppId] = g.Min;
        foreach (var (period, start) in new[] { (SeasonKey(now), SeasonStart(SeasonKey(now))), (WeekKey(now), WeekStart(WeekKey(now))) })
        {
            var cur = new Dictionary<int, long>(curAll);
            var st = db.SteamStats.Local.FirstOrDefault(x => x.UserId == l.UserId && x.Period == period) ?? await db.SteamStats.FirstOrDefaultAsync(x => x.UserId == l.UserId && x.Period == period);
            if (st == null)
            {   // primeira leitura no período: o que já estava jogado antes não conta
                st = new SteamStat { UserId = l.UserId, Period = period, StartAt = start, BaseJson = MapString(cur), LastJson = MapString(cur), LastAt = now };
                db.SteamStats.Add(st);
            }
            else
            {
                var last = ParseMap(st.LastJson);
                long delta = 0;
                foreach (var (app, min) in cur) delta += Math.Max(0, min - last.GetValueOrDefault(app));
                int days = Math.Max(1, (int)Math.Ceiling((now - st.LastAt).TotalDays));
                st.PlayMinutes += Math.Min(delta, (long)MaxMinutesPerDay * days);
                // jogos novos entram na base com 0 (o tempo deles conta); jogos que sumiram (privado/removido) ficam como estavam
                foreach (var (app, min) in last) if (!cur.ContainsKey(app)) cur[app] = min;
                st.LastJson = MapString(cur); st.LastAt = now;
            }
            // conquistas desbloqueadas a partir do começo do período (e depois de conectar a Steam)
            var have = new HashSet<string>((st.AchJson ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split('=')[0]));
            var sb = new StringBuilder(st.AchJson ?? "");
            foreach (var u in unlocks)
            {
                if (u.At < start || u.At < l.LinkedAt.AddDays(-1)) continue;
                var key = u.AppId + ":" + u.Api.Replace(";", "").Replace("=", "");
                if (!have.Add(key) || sb.Length > 30000) continue;
                int pts = AchPointsFor(u.Percent);
                sb.Append(key).Append('=').Append(pts).Append(';');
                st.AchPoints += pts; st.AchCount++; if (u.Percent < 20) st.RareCount++;
            }
            st.AchJson = sb.ToString();
        }
    }

    /// <summary>Minutos de cada jogo no período (o total de cada jogo também respeita as 6 h por dia).</summary>
    public static Dictionary<int, long> GameMinutes(SteamStat st)
    {
        var b = ParseMap(st.BaseJson); var l = ParseMap(st.LastJson);
        long cap = (long)MaxMinutesPerDay * Math.Max(1, (int)Math.Ceiling((st.LastAt - st.StartAt).TotalDays));
        return l.Select(kv => (kv.Key, d: Math.Min(cap, kv.Value - b.GetValueOrDefault(kv.Key)))).Where(x => x.d > 0).ToDictionary(x => x.Key, x => x.d);
    }

    public static int Points(SteamStat st) => (int)(st.PlayMinutes / 60) + st.AchPoints;

    /// <summary>Quem do servidor está no ranking: conectou a Steam e não saiu dos rankings.</summary>
    public static IQueryable<SteamLink> RankedLinks(AppDbContext db, int serverId) =>
        db.SteamLinks.AsNoTracking().Where(l => (l.Prefs & SteamService.POptOutRanking) == 0 && db.ServerMembers.Any(m => m.ServerId == serverId && m.UserId == l.UserId));

    public sealed record Row(int UserId, int Points, long Minutes, int AchPoints, int AchCount);

    /// <summary>Classificação do servidor numa temporada. tab: geral | conquistas | app:ID (horas naquele jogo).</summary>
    public static async Task<List<Row>> Standings(AppDbContext db, int serverId, string season, string tab)
    {
        var ids = await RankedLinks(db, serverId).Select(l => l.UserId).ToListAsync();
        var stats = await db.SteamStats.AsNoTracking().Where(s => s.Period == season && ids.Contains(s.UserId)).ToListAsync();
        int app = tab.StartsWith("app:") && int.TryParse(tab[4..], out var a) ? a : 0;
        var rows = stats.Select(s =>
        {
            if (app > 0) { var m = GameMinutes(s).GetValueOrDefault(app); return new Row(s.UserId, (int)(m / 60), m, 0, 0); }
            return new Row(s.UserId, tab == "conquistas" ? s.AchPoints : Points(s), s.PlayMinutes, s.AchPoints, s.AchCount);
        });
        return rows.Where(r => app > 0 ? r.Minutes > 0 : r.Points > 0).OrderByDescending(r => r.Points).ThenByDescending(r => r.Minutes).ThenBy(r => r.UserId).ToList();
    }

    // ── desafios da semana ──
    public sealed record Challenge(string Id, string Title, int Reward, int Goal, string Unit);
    public static readonly Challenge[] Pool =
    {
        new("conquistas5", "Desbloqueie 5 conquistas", 80, 5, ""),
        new("rara1", "Desbloqueie 1 conquista rara (menos de 20% dos jogadores têm)", 100, 1, ""),
        new("novo", "Experimente um jogo novo: 1 h num jogo que você ainda não tinha jogado", 100, 60, "min"),
        new("amigo", "Jogue o mesmo jogo que um amigo do VYRON nesta semana (30 min cada)", 120, 1, ""),
        new("servidor", "Jogue um jogo que outra pessoa dos seus servidores também jogou nesta semana", 100, 1, ""),
        new("horas3", "Jogue 3 horas na semana", 60, 180, "min"),
    };

    /// <summary>Os 3 desafios da semana (os mesmos para todo mundo, trocam toda segunda).</summary>
    public static Challenge[] OfWeek(string week)
    {
        int seed = week.Aggregate(17, (h, c) => unchecked(h * 31 + c));
        var rnd = new Random(seed);
        return Pool.OrderBy(_ => rnd.Next()).Take(3).ToArray();
    }

    /// <summary>Progresso (0..Goal) de cada desafio da semana.</summary>
    public static async Task<Dictionary<string, int>> Progress(AppDbContext db, int uid, string week, Challenge[] list)
    {
        var res = list.ToDictionary(c => c.Id, _ => 0);
        var st = await db.SteamStats.AsNoTracking().FirstOrDefaultAsync(s => s.UserId == uid && s.Period == week);
        if (st == null) return res;
        var mine = GameMinutes(st);
        foreach (var c in list)
        {
            switch (c.Id)
            {
                case "conquistas5": res[c.Id] = Math.Min(c.Goal, st.AchCount); break;
                case "rara1": res[c.Id] = Math.Min(c.Goal, st.RareCount); break;
                case "horas3": res[c.Id] = (int)Math.Min(c.Goal, st.PlayMinutes); break;
                case "novo":
                    var b = ParseMap(st.BaseJson);
                    res[c.Id] = (int)Math.Min(c.Goal, mine.Where(kv => b.GetValueOrDefault(kv.Key) == 0).Select(kv => kv.Value).DefaultIfEmpty(0).Max());
                    break;
                case "amigo":
                case "servidor":
                    var my = mine.Where(kv => kv.Value >= 30).Select(kv => kv.Key).ToHashSet();
                    if (my.Count == 0) break;
                    List<int> others;
                    if (c.Id == "amigo")
                        others = await db.Friendships.AsNoTracking().Where(f => f.Status == "Accepted" && (f.RequesterUserId == uid || f.AddresseeUserId == uid))
                            .Select(f => f.RequesterUserId == uid ? f.AddresseeUserId : f.RequesterUserId).Take(500).ToListAsync();
                    else
                    {
                        var mySrv = db.ServerMembers.Where(m => m.UserId == uid).Select(m => m.ServerId);
                        others = await db.ServerMembers.AsNoTracking().Where(m => mySrv.Contains(m.ServerId) && m.UserId != uid).Select(m => m.UserId).Distinct().Take(2000).ToListAsync();
                    }
                    var os = await db.SteamStats.AsNoTracking().Where(s => s.Period == week && others.Contains(s.UserId)).ToListAsync();
                    if (os.Any(o => GameMinutes(o).Any(kv => kv.Value >= 30 && my.Contains(kv.Key)))) res[c.Id] = 1;
                    break;
            }
        }
        return res;
    }

    /// <summary>
    /// Fecha a temporada que terminou: em cada servidor com o ranking ligado e pelo menos RankingMinPlayers pontuando,
    /// grava o pódio (1º, 2º, 3º) e dá as pérolas (cada pessoa ganha prêmio de no máximo 1 servidor por temporada — o melhor lugar).
    /// </summary>
    public static async Task CloseSeason(IServiceProvider sp, string season, ILogger log)
    {
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var cfg = scope.ServiceProvider.GetRequiredService<SteamConfig>().Current;
        var pearls = scope.ServiceProvider.GetRequiredService<Pearls>();
        var hub = scope.ServiceProvider.GetRequiredService<IHubContext<ChatHub>>();
        if (await db.SteamAwards.AnyAsync(a => a.Season == season)) return;   // já fechada
        var servers = await db.Servers.AsNoTracking().Where(s => !s.SteamRankingOff).Select(s => s.Id).ToListAsync();
        var podiums = new List<(int Server, int Place, Row Row)>();
        foreach (var sid in servers)
        {
            var rows = await Standings(db, sid, season, "geral");
            if (rows.Count < cfg.RankingMinPlayers) continue;
            for (int i = 0; i < 3 && i < rows.Count; i++) podiums.Add((sid, i + 1, rows[i]));
        }
        // prêmio: o melhor lugar de cada pessoa (empate: mais pontos)
        var best = podiums.GroupBy(p => p.Row.UserId).ToDictionary(g => g.Key, g => g.OrderBy(p => p.Place).ThenByDescending(p => p.Row.Points).First());
        int[] prize = { 0, cfg.Prize1, cfg.Prize2, cfg.Prize3 };
        foreach (var p in podiums)
        {
            bool pays = best[p.Row.UserId] == p && prize[p.Place] > 0;
            db.SteamAwards.Add(new SteamAward { ServerId = p.Server, Season = season, UserId = p.Row.UserId, Place = p.Place, Points = p.Row.Points, Pearls = pays ? prize[p.Place] : 0 });
        }
        await db.SaveChangesAsync();
        foreach (var (uid, p) in best)
        {
            if (prize[p.Place] <= 0) continue;
            var bal = await pearls.Add(uid, prize[p.Place], "ranking Steam " + MonthName(season) + " (" + p.Place + "º)", "steamrank:" + season + ":" + uid);
            if (bal != null) { try { await hub.Clients.User(uid.ToString()).SendAsync("PearlsChanged", bal.Value); } catch { } }
        }
        log.LogInformation("Steam: temporada {Season} fechada — {N} pódios em {S} servidores", season, podiums.Count, podiums.Select(p => p.Server).Distinct().Count());
    }
}

/// <summary>
/// v7.16 — Em segundo plano: lê de novo (dentro do limite de pedidos do dia) quem está nos rankings ou nos desafios e
/// fecha a temporada do mês que acabou. Só trabalha com a Steam ligada no painel.
/// </summary>
public sealed class SteamWorker(IServiceProvider sp, SteamService steam, SteamConfig conf, IConfiguration cfg, ILogger<SteamWorker> log) : BackgroundService
{
    static string SeasonFile => Path.Combine("Data", "steam-season.txt");

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var _bg = Vyron.Server.Data.DbSetup.Background();   // v7.40: conexões do banco do grupo das tarefas de fundo
        // só o teste automático muda o intervalo (Steam__TestWorkerSeconds); em produção: 40 s para começar e depois a cada 5 min
        int test = Math.Clamp(cfg.GetValue<int?>("Steam:TestWorkerSeconds") ?? 0, 0, 300);
        var every = test > 0 ? TimeSpan.FromSeconds(Math.Max(3, test)) : TimeSpan.FromMinutes(5);
        try { await Task.Delay(test > 0 ? every : TimeSpan.FromSeconds(40), stop); } catch (OperationCanceledException) { return; }
        while (!stop.IsCancellationRequested)
        {
            try { if (steam.Active) await Tick(stop); }
            catch (Exception ex) when (!stop.IsCancellationRequested) { log.LogWarning("Steam (segundo plano): {Erro}", ex.Message); }
            try { await Task.Delay(every, stop); } catch (OperationCanceledException) { break; }
        }
    }

    async Task Tick(CancellationToken stop)
    {
        var c = conf.Current;
        // temporada que acabou
        var now = SteamPlay.SeasonKey(DateTime.UtcNow);
        string? last = null; try { if (File.Exists(SeasonFile)) last = File.ReadAllText(SeasonFile).Trim(); } catch { }
        if (last != now)
        {
            if (c.Ranking && !string.IsNullOrEmpty(last) && System.Text.RegularExpressions.Regex.IsMatch(last, @"^\d{4}-\d{2}$")) await SteamPlay.CloseSeason(sp, last, log);
            Directory.CreateDirectory("Data"); File.WriteAllText(SeasonFile, now);
        }
        if (!c.Ranking && !c.Challenges) return;
        // até 20 pessoas por vez (as leituras mais antigas primeiro), no máximo 1 vez a cada RefreshHours
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var before = DateTime.UtcNow.AddHours(-c.RefreshHours);
        var due = await db.SteamLinks.Where(l => l.RefreshedAt == null || l.RefreshedAt < before).OrderBy(l => l.RefreshedAt).Take(20).ToListAsync(stop);
        foreach (var l in due)
        {
            if (stop.IsCancellationRequested || steam.CallsToday > c.DailyCallCap * 0.8) break;   // deixa 20% para quem abre perfis
            await steam.RefreshFull(l, db);
            await db.SaveChangesAsync(stop);
        }
    }
}
