using System.Security.Claims;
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
/// v7.16 — Steam fases 2, 3 e 4: "quem joga o quê" no servidor, ranking do servidor por temporada e desafios da semana.
/// Só membros do servidor veem; só entra quem conectou a Steam (e, no ranking, quem não saiu dos rankings).
/// </summary>
[Authorize, ApiController]
public sealed class SteamPlayController(AppDbContext db, SteamService steam, SteamConfig conf, Pearls pearls, IHubContext<ChatHub> hub) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    async Task<bool> Member(int sid) => await db.ServerMembers.AnyAsync(m => m.ServerId == sid && m.UserId == Uid);

    async Task<Dictionary<int, (string Name, string Avatar, string Status)>> People(IEnumerable<int> ids)
    {
        var list = ids.Distinct().ToList();
        var us = await db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).Select(u => new { u.Id, u.Username }).ToListAsync();
        var ps = await db.UserProfiles.AsNoTracking().Where(p => list.Contains(p.UserId)).ToDictionaryAsync(p => p.UserId);
        return us.ToDictionary(u => u.Id, u => (ps.TryGetValue(u.Id, out var p) && !string.IsNullOrWhiteSpace(p.DisplayName) ? p.DisplayName : u.Username,
            ps.TryGetValue(u.Id, out p) ? p.AvatarUrl : "", PresenceTracker.Visible(u.Id, ps.TryGetValue(u.Id, out p) ? p.Status : "Online")));
    }

    /// <summary>O que está ligado neste servidor (para a tela "🎮 Jogos").</summary>
    [HttpGet("api/servers/{id:int}/steam")]
    public async Task<IActionResult> Info(int id)
    {
        if (!steam.Active) return Ok(new { enabled = false });
        if (!await Member(id)) return NotFound("Servidor não encontrado.");
        var c = conf.Current;
        var s = await db.Servers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (s == null) return NotFound("Servidor não encontrado.");
        var role = await db.ServerMembers.AsNoTracking().Where(m => m.ServerId == id && m.UserId == Uid).Select(m => m.Role).FirstOrDefaultAsync();
        var link = await db.SteamLinks.AsNoTracking().FirstOrDefaultAsync(l => l.UserId == Uid);
        var season = SteamPlay.SeasonKey(DateTime.UtcNow);
        return Ok(new
        {
            enabled = true, serverName = s.Name, finder = c.Finder, ranking = c.Ranking && !s.SteamRankingOff, rankingOff = s.SteamRankingOff, rankingSite = c.Ranking, challenges = c.Challenges,
            canManage = s.OwnerUserId == Uid || role is "Owner" or "Admin",
            linked = link != null, inRanking = link != null && (link.Prefs & SteamService.POptOutRanking) == 0,
            season = new { key = season, label = SteamPlay.SeasonLabel(season), endsAt = SteamPlay.SeasonEnd(season) },
            prizes = new[] { c.Prize1, c.Prize2, c.Prize3 }, minPlayers = c.RankingMinPlayers
        });
    }

    /// <summary>Fase 2: os jogos das pessoas do servidor (mais gente primeiro) e quem está jogando agora.</summary>
    [HttpGet("api/servers/{id:int}/steam/games")]
    public async Task<IActionResult> Games(int id)
    {
        if (!steam.Active || !conf.Current.Finder) return Conflict("“Quem joga o quê” está desligado.");
        if (!await Member(id)) return NotFound("Servidor não encontrado.");
        var links = await db.SteamLinks.AsNoTracking()
            .Where(l => (l.Prefs & SteamService.PCard) != 0 && (l.Prefs & (SteamService.PGames | SteamService.PNow)) != 0 && db.ServerMembers.Any(m => m.ServerId == id && m.UserId == l.UserId))
            .Take(2000).ToListAsync();
        var who = await People(links.Select(l => l.UserId));
        var games = new Dictionary<int, (string Name, List<object> Players, int Playing)>();
        foreach (var l in links)
        {
            bool showGames = (l.Prefs & SteamService.PGames) != 0, showNow = (l.Prefs & SteamService.PNow) != 0, hours = (l.Prefs & SteamService.PHours) != 0;
            List<SteamService.GameRow> rows; try { rows = JsonSerializer.Deserialize<List<SteamService.GameRow>>(l.GamesJson) ?? new(); } catch { rows = new(); }
            if (!showGames) rows.Clear();
            int now = showNow && l.NowPlaying.Length > 0 ? l.NowAppId : 0;
            if (now > 0 && !rows.Any(r => r.AppId == now)) rows.Insert(0, new SteamService.GameRow(now, l.NowPlaying, 0, 0, 0, 0));
            if (!who.TryGetValue(l.UserId, out var p)) continue;
            foreach (var g in rows)
            {
                if (!games.TryGetValue(g.AppId, out var e)) { e = (g.Name, new List<object>(), 0); }
                bool playing = g.AppId == now;
                e.Players.Add(new { userId = l.UserId, name = p.Name, avatarUrl = p.Avatar, status = p.Status, playing, recent = g.Min2w > 0, hours = hours && g.Min > 0 ? (int?)(g.Min / 60) : null });
                games[g.AppId] = (e.Name, e.Players, e.Playing + (playing ? 1 : 0));
            }
        }
        var list = games.Select(kv => new { appId = kv.Key, name = kv.Value.Name, count = kv.Value.Players.Count, playing = kv.Value.Playing, players = kv.Value.Players })
            .OrderByDescending(g => g.playing).ThenByDescending(g => g.count).ThenBy(g => g.name).Take(60).ToList();
        return Ok(new { linked = links.Count, games = list });
    }

    /// <summary>Fase 3: ranking do servidor (temporada atual ou "anterior"). tab: geral | conquistas | app:ID</summary>
    [HttpGet("api/servers/{id:int}/steam/ranking")]
    public async Task<IActionResult> Ranking(int id, [FromQuery] string? tab, [FromQuery] string? season)
    {
        if (!steam.Active || !conf.Current.Ranking) return Conflict("O ranking está desligado.");
        if (!await Member(id)) return NotFound("Servidor não encontrado.");
        var srv = await db.Servers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id);
        if (srv == null) return NotFound("Servidor não encontrado.");
        if (srv.SteamRankingOff) return Conflict("O dono desligou o ranking neste servidor.");
        var cur = SteamPlay.SeasonKey(DateTime.UtcNow);
        var key = season == "anterior" ? SteamPlay.SeasonKey(SteamPlay.SeasonStart(cur).AddDays(-1)) : cur;
        tab = tab is "conquistas" || (tab ?? "").StartsWith("app:") ? tab! : "geral";
        var rows = await SteamPlay.Standings(db, id, key, tab);
        var who = await People(rows.Take(50).Select(r => r.UserId).Append(Uid));
        int myPos = rows.FindIndex(r => r.UserId == Uid);
        // abas por jogo: os 4 jogos com mais gente do servidor jogando na temporada
        var ids = await SteamPlay.RankedLinks(db, id).Select(l => l.UserId).ToListAsync();
        var stats = await db.SteamStats.AsNoTracking().Where(s => s.Period == key && ids.Contains(s.UserId)).ToListAsync();
        var appCount = stats.SelectMany(s => SteamPlay.GameMinutes(s).Where(kv => kv.Value >= 60).Select(kv => kv.Key)).GroupBy(x => x).OrderByDescending(g => g.Count()).Take(4).Select(g => g.Key).ToList();
        var names = new Dictionary<int, string>();
        foreach (var l in await db.SteamLinks.AsNoTracking().Where(l => ids.Contains(l.UserId)).Select(l => l.GamesJson).ToListAsync())
            try { foreach (var g in JsonSerializer.Deserialize<List<SteamService.GameRow>>(l) ?? new()) names.TryAdd(g.AppId, g.Name); } catch { }
        var awards = await db.SteamAwards.AsNoTracking().Where(a => a.ServerId == id).OrderByDescending(a => a.Season).ThenBy(a => a.Place).Take(3).ToListAsync();
        var aw = await People(awards.Select(a => a.UserId));
        object View(SteamPlay.Row r, int pos) => new
        {
            pos = pos + 1, userId = r.UserId, name = who.TryGetValue(r.UserId, out var p) ? p.Name : "?", avatarUrl = who.TryGetValue(r.UserId, out p) ? p.Avatar : "",
            points = r.Points, hours = (int)(r.Minutes / 60), achPoints = r.AchPoints, achCount = r.AchCount, me = r.UserId == Uid
        };
        var c = conf.Current;
        return Ok(new
        {
            season = new { key, label = SteamPlay.SeasonLabel(key), endsAt = SteamPlay.SeasonEnd(key), current = key == cur },
            tab, participants = rows.Count, minPlayers = c.RankingMinPlayers, prizes = new[] { c.Prize1, c.Prize2, c.Prize3 },
            tabs = new[] { new { id = "geral", name = "⚡ Geral" }, new { id = "conquistas", name = "🎯 Conquistas" } }
                .Concat(appCount.Select(a => new { id = "app:" + a, name = names.GetValueOrDefault(a, "Jogo " + a) })),
            rows = rows.Take(50).Select((r, i) => View(r, i)),
            me = myPos >= 50 ? View(rows[myPos], myPos) : null,
            ahead = myPos > 0 ? rows[myPos - 1].Points - rows[myPos].Points + 1 : 0,
            lastWinners = awards.Select(a => new { a.Season, label = SteamPlay.MonthName(a.Season), a.Place, a.UserId, name = aw.TryGetValue(a.UserId, out var p) ? p.Name : "?", a.Points, a.Pearls })
        });
    }

    public sealed record RankingSwitch(bool Off);

    /// <summary>O dono (ou admin do servidor) liga/desliga o ranking deste servidor.</summary>
    [HttpPut("api/servers/{id:int}/steam/ranking"), EnableRateLimiting("write")]
    public async Task<IActionResult> SetRanking(int id, RankingSwitch r)
    {
        var s = await db.Servers.FirstOrDefaultAsync(x => x.Id == id);
        if (s == null || !await Member(id)) return NotFound("Servidor não encontrado.");
        var role = await db.ServerMembers.AsNoTracking().Where(m => m.ServerId == id && m.UserId == Uid).Select(m => m.Role).FirstOrDefaultAsync();
        if (s.OwnerUserId != Uid && role is not ("Owner" or "Admin")) return StatusCode(403, "Só o dono ou um admin do servidor.");
        s.SteamRankingOff = r.Off;
        await db.SaveChangesAsync();
        return Ok(new { off = s.SteamRankingOff });
    }

    // ── fase 4: desafios da semana ──
    [HttpGet("api/steam/challenges")]
    public async Task<IActionResult> Challenges()
    {
        var c = conf.Current;
        if (!steam.Active || !c.Challenges) return Ok(new { enabled = false });
        var link = await db.SteamLinks.AsNoTracking().FirstOrDefaultAsync(l => l.UserId == Uid);
        var week = SteamPlay.WeekKey(DateTime.UtcNow);
        var list = SteamPlay.OfWeek(week);
        var prog = await SteamPlay.Progress(db, Uid, week, list);
        var st = await db.SteamStats.AsNoTracking().FirstOrDefaultAsync(s => s.UserId == Uid && s.Period == week);
        var claimed = (st?.Claimed ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var earned = await db.PearlEntries.AsNoTracking().Where(e => e.UserId == Uid && e.Ref.StartsWith("steamch:" + week + ":")).SumAsync(e => (int?)e.Delta) ?? 0;
        return Ok(new
        {
            enabled = true, linked = link != null, week, endsAt = SteamPlay.WeekStart(week).AddDays(7), cap = c.ChallengeWeeklyCap, earned,
            updatedAt = st?.LastAt,
            items = list.Select(x => new { x.Id, x.Title, reward = x.Reward, goal = x.Goal, unit = x.Unit, progress = prog[x.Id], done = prog[x.Id] >= x.Goal, claimed = claimed.Contains(x.Id) })
        });
    }

    /// <summary>Resgatar as pérolas de um desafio cumprido (confere de novo com uma leitura nova da Steam, se a última tiver mais de 15 min).</summary>
    [HttpPost("api/steam/challenges/{cid}/claim"), EnableRateLimiting("steam")]
    public async Task<IActionResult> Claim(string cid)
    {
        var c = conf.Current;
        if (!steam.Active || !c.Challenges) return Conflict("Os desafios estão desligados.");
        var week = SteamPlay.WeekKey(DateTime.UtcNow);
        var ch = SteamPlay.OfWeek(week).FirstOrDefault(x => x.Id == cid);
        if (ch == null) return NotFound("Esse desafio não é desta semana.");
        var link = await db.SteamLinks.FirstOrDefaultAsync(l => l.UserId == Uid);
        if (link == null) return BadRequest("Conecte a Steam primeiro (Configurações › 🎮 Steam).");
        if (link.RefreshedAt == null || DateTime.UtcNow - link.RefreshedAt > TimeSpan.FromMinutes(15)) { await steam.RefreshFull(link, db); await db.SaveChangesAsync(); }
        var prog = await SteamPlay.Progress(db, Uid, week, new[] { ch });
        if (prog[ch.Id] < ch.Goal) return Conflict("Ainda não deu: " + ch.Title.ToLowerInvariant() + ". A Steam pode levar alguns minutos para mostrar o que você jogou.");
        var st = await db.SteamStats.FirstOrDefaultAsync(s => s.UserId == Uid && s.Period == week);
        if (st == null) return Conflict("Ainda não temos os seus dados desta semana.");
        var claimed = st.Claimed.Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var refId = "steamch:" + week + ":" + ch.Id;
        if (claimed.Contains(ch.Id) || await db.PearlEntries.AnyAsync(e => e.UserId == Uid && e.Ref == refId)) return Conflict("Você já resgatou esse desafio.");
        var earned = await db.PearlEntries.Where(e => e.UserId == Uid && e.Ref.StartsWith("steamch:" + week + ":")).SumAsync(e => (int?)e.Delta) ?? 0;
        int give = Math.Min(ch.Reward, Math.Max(0, c.ChallengeWeeklyCap - earned));
        claimed.Add(ch.Id); st.Claimed = string.Join(",", claimed);
        await db.SaveChangesAsync();
        if (give <= 0) return Ok(new { pearls = 0, message = "Desafio cumprido! Você já pegou o máximo de pérolas desta semana." });
        var bal = await pearls.Add(Uid, give, "desafio Steam: " + ch.Id, refId);
        if (bal != null) { try { await hub.Clients.User(Uid.ToString()).SendAsync("PearlsChanged", bal.Value); } catch { } }
        return Ok(new { pearls = give, balance = bal, message = "+" + give + " pérolas! 🫧" });
    }
}
