using System.Security.Claims;
using System.Security.Cryptography;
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

/// <summary>v7.43 — jogos do VYRON: o que a página/app usa (catálogo, passe, sala, autorização de pérolas, confirmar cobrança).</summary>
[Authorize, ApiController, Route("api/games")]
public sealed class GamesController(AppDbContext db, Pearls pearls) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public sealed record TicketRequest(int? ChannelId);
    public sealed record AllowanceRequest(int PerDay);

    [HttpGet]
    public async Task<IActionResult> List()
    {
        var games = GameRegistry.Enabled;
        var ids = games.Select(g => g.Id).ToList();
        var mine = await db.GameAllowances.AsNoTracking().Where(a => a.UserId == Uid && ids.Contains(a.GameId)).ToDictionaryAsync(a => a.GameId, a => a.PerDay);
        return Ok(new
        {
            balance = await pearls.Balance(Uid),
            games = games.Select(g => new
            {
                g.Slug, g.Name, g.Description, g.IconUrl, origin = GameRegistry.OriginOf(g.Url), g.CanRoom, g.CanEarn, g.CanSpend,
                allowance = mine.TryGetValue(g.Id, out var a) ? a : (int?)null, g.DefaultAllowance, g.SpendMaxPerTx
            })
        });
    }

    [HttpPost("{slug}/ticket"), EnableRateLimiting("write")]
    public async Task<IActionResult> Ticket(string slug, TicketRequest r)
    {
        var g = GameRegistry.Enabled.FirstOrDefault(x => x.Slug == slug);
        if (g == null) return NotFound("Jogo não encontrado ou desligado.");
        var origin = GameRegistry.OriginOf(g.Url);
        if (origin == null) return StatusCode(503, "Endereço do jogo inválido no painel.");
        int? room = null;
        if (r.ChannelId is int cid)
        {
            if (!g.CanRoom) return BadRequest("Este jogo não joga junto com a sala.");
            if (!VoiceTracker.UserStillIn(Uid, cid)) return BadRequest("Entre na sala de voz para jogar junto com ela.");
            room = cid;
        }
        var pid = await GameRegistry.PidOf(db, g.Id, Uid);
        var (name, avatar) = await NameOf(Uid);
        var instance = room is int rc ? GameRegistry.RoomInstance(g, rc) : "solo-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        var (spent, _) = await GameRegistry.Today(db, g.Id, Uid);
        var allowance = await db.GameAllowances.AsNoTracking().Where(a => a.GameId == g.Id && a.UserId == Uid).Select(a => (int?)a.PerDay).FirstOrDefaultAsync();
        return Ok(new
        {
            ticket = GameRegistry.Ticket(g, pid, name, avatar, instance, room, origin), url = g.Url, origin, pid, player = name, avatarUrl = avatar, instance,
            room = room != null, game = g.Name, g.CanSpend, g.CanEarn, allowance, g.DefaultAllowance, spentToday = spent, balance = await pearls.Balance(Uid), expiresIn = 300
        });
    }

    /// <summary>Quem está na sala de voz (só para quem está nela) — com o id de cada um NESTE jogo.</summary>
    [HttpGet("{slug}/participants")]
    public async Task<IActionResult> Participants(string slug, [FromQuery] int channelId)
    {
        var g = GameRegistry.Enabled.FirstOrDefault(x => x.Slug == slug);
        if (g == null || !g.CanRoom) return NotFound();
        if (!VoiceTracker.UserStillIn(Uid, channelId)) return StatusCode(403, "Você não está nesta sala.");
        var members = VoiceTracker.All().Where(v => v.ChannelId == channelId).OrderBy(v => v.JoinedAt).Take(50).ToList();
        var list = new List<object>();
        foreach (var m in members) list.Add(new { pid = await GameRegistry.PidOf(db, g.Id, m.UserId), name = m.Name, avatarUrl = m.AvatarUrl, muted = m.Muted, me = m.UserId == Uid });
        return Ok(list);
    }

    [HttpPut("{slug}/allowance"), EnableRateLimiting("write")]
    public async Task<IActionResult> SetAllowance(string slug, AllowanceRequest r)
    {
        var g = GameRegistry.Enabled.FirstOrDefault(x => x.Slug == slug);
        if (g == null) return NotFound();
        var per = Math.Clamp(r.PerDay, 0, 100_000);
        var row = await db.GameAllowances.FirstOrDefaultAsync(a => a.GameId == g.Id && a.UserId == Uid);
        if (row == null) db.GameAllowances.Add(new GameAllowance { GameId = g.Id, UserId = Uid, PerDay = per });
        else { row.PerDay = per; row.UpdatedAt = DateTime.UtcNow; }
        await db.SaveChangesAsync();
        return Ok(new { perDay = per });
    }

    [HttpGet("requests/{code}")]
    public async Task<IActionResult> GetRequest(string code)
    {
        var q = await db.GameSpendRequests.AsNoTracking().FirstOrDefaultAsync(x => x.Code == code && x.UserId == Uid);
        if (q == null) return NotFound("Pedido não encontrado.");
        var g = await db.Games.AsNoTracking().FirstAsync(x => x.Id == q.GameId);
        return Ok(new { q.Code, q.Amount, q.Reason, status = Expired(q) ? "expired" : q.Status, game = g.Name, g.Slug, balance = await pearls.Balance(Uid) });
    }

    [HttpPost("requests/{code}/approve"), EnableRateLimiting("write")]
    public async Task<IActionResult> Approve(string code) => await Decide(code, true);
    [HttpPost("requests/{code}/decline"), EnableRateLimiting("write")]
    public async Task<IActionResult> Decline(string code) => await Decide(code, false);

    async Task<IActionResult> Decide(string code, bool ok)
    {
        var q = await db.GameSpendRequests.FirstOrDefaultAsync(x => x.Code == code && x.UserId == Uid);
        if (q == null) return NotFound("Pedido não encontrado.");
        if (q.Status != "pending") return Ok(new { status = q.Status });
        if (Expired(q)) { q.Status = "expired"; await db.SaveChangesAsync(); return Ok(new { status = "expired" }); }
        var g = await db.Games.AsNoTracking().FirstAsync(x => x.Id == q.GameId);
        if (!ok || !g.Enabled || !g.CanSpend) { q.Status = "declined"; q.DecidedAt = DateTime.UtcNow; await db.SaveChangesAsync(); return Ok(new { status = q.Status }); }
        using (await GameRegistry.Lock(g.Id, Uid))
        {
            var (tx, err) = await GamePearls.Spend(db, pearls, g, Uid, q.Amount, q.Ref, q.Reason);
            q.Status = tx != null ? "approved" : "failed"; q.TxId = tx?.Id; q.DecidedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            if (tx != null) await GamePearls.NotifyBalance(HttpContext, pearls, Uid);
            return Ok(new { status = q.Status, error = err, balance = await pearls.Balance(Uid) });
        }
    }

    static bool Expired(GameSpendRequest q) => q.Status == "pending" && DateTime.UtcNow - q.CreatedAt > TimeSpan.FromMinutes(10);

    async Task<(string Name, string Avatar)> NameOf(int uid)
    {
        var r = await db.Users.AsNoTracking().Where(u => u.Id == uid)
            .Select(u => new { u.Username, P = db.UserProfiles.Where(p => p.UserId == u.Id).Select(p => new { p.DisplayName, p.AvatarUrl }).FirstOrDefault() }).FirstAsync();
        return (string.IsNullOrWhiteSpace(r.P?.DisplayName) ? r.Username : r.P!.DisplayName, r.P?.AvatarUrl ?? "");
    }
}

/// <summary>
/// v7.43 — API do SERVIDOR DO JOGO (sem login de pessoa; vale a chave do jogo "Authorization: Bearer vyg_..."):
/// ver a pessoa, cobrar e dar pérolas, conferir uma cobrança que pediu confirmação. Chamada só de servidor para servidor.
/// </summary>
[ApiController, Route("api/game-server"), AllowAnonymous, EnableRateLimiting("gamesrv")]
public sealed class GameServerController(AppDbContext db, Pearls pearls) : ControllerBase
{
    public sealed record PearlRequest(string? Pid, int Amount, string? Ref, string? Reason);

    async Task<(GameApp? Game, IActionResult? Deny)> Auth()
    {
        var g = await GameRegistry.Authenticate(db, Request);
        return g == null ? (null, ApiErrors.Result(401, "Chave do jogo inválida ou jogo desligado.", "G401")) : (g, null);
    }

    [HttpGet("me")]
    public async Task<IActionResult> Me()
    {
        var (g, deny) = await Auth(); if (g == null) return deny!;
        return Ok(new { g.Slug, g.Name, g.CanRoom, g.CanEarn, g.CanSpend, g.EarnPerUserDay, g.SpendMaxPerTx });
    }

    [HttpGet("players/{pid}")]
    public async Task<IActionResult> Player(string pid)
    {
        var (g, deny) = await Auth(); if (g == null) return deny!;
        if (await GameRegistry.UserOf(db, g.Id, pid) is not int uid) return ApiErrors.Result(404, "Jogador não encontrado neste jogo.", "G404");
        var (spent, earned) = await GameRegistry.Today(db, g.Id, uid);
        var allowance = await db.GameAllowances.AsNoTracking().Where(a => a.GameId == g.Id && a.UserId == uid).Select(a => (int?)a.PerDay).FirstOrDefaultAsync();
        return Ok(new { pid, balance = await pearls.Balance(uid), allowance = allowance ?? 0, spentToday = spent, earnedToday = earned, earnLeftToday = Math.Max(0, g.EarnPerUserDay - earned) });
    }

    /// <summary>Cobrar pérolas. Dentro da autorização da pessoa: desconta na hora. Acima: devolve "needs_approval" + código
    /// (o jogo pede ao VYRON, pelo SDK, para mostrar a confirmação). O mesmo "ref" nunca cobra duas vezes.</summary>
    [HttpPost("spend")]
    public async Task<IActionResult> Spend(PearlRequest r)
    {
        var (g, deny) = await Auth(); if (g == null) return deny!;
        if (!g.CanSpend) return ApiErrors.Result(403, "Este jogo não pode cobrar pérolas (painel).", "G403");
        var (uid, refId, reason, bad) = await Check(g, r); if (bad != null) return bad;
        if (r.Amount > g.SpendMaxPerTx) return ApiErrors.Result(400, $"Cobrança acima do máximo deste jogo ({g.SpendMaxPerTx}).", "G413");
        using (await GameRegistry.Lock(g.Id, uid))
        {
            if (await Done(g, refId) is IActionResult again) return again;
            var pend = await db.GameSpendRequests.AsNoTracking().FirstOrDefaultAsync(x => x.GameId == g.Id && x.Ref == refId);
            if (pend != null) return Ok(new { status = pend.Status == "pending" ? "needs_approval" : pend.Status, request = pend.Code });
            var allowance = await db.GameAllowances.AsNoTracking().Where(a => a.GameId == g.Id && a.UserId == uid).Select(a => a.PerDay).FirstOrDefaultAsync();
            var (spent, _) = await GameRegistry.Today(db, g.Id, uid);
            if (spent + r.Amount <= allowance)
            {
                var (tx, err) = await GamePearls.Spend(db, pearls, g, uid, r.Amount, refId, reason);
                if (tx == null) return ApiErrors.Result(402, err ?? "Não deu para cobrar.", "G402");
                await GamePearls.NotifyBalance(HttpContext, pearls, uid);
                return Ok(new { status = "ok", tx = tx.Id, balance = await pearls.Balance(uid) });
            }
            if (await pearls.Balance(uid) < r.Amount) return ApiErrors.Result(402, "Pérolas insuficientes.", "G402");
            var q = new GameSpendRequest { Code = "r" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant(), GameId = g.Id, UserId = uid, Amount = r.Amount, Ref = refId, Reason = reason };
            db.GameSpendRequests.Add(q); await db.SaveChangesAsync();
            return StatusCode(202, new { status = "needs_approval", request = q.Code });
        }
    }

    /// <summary>Dar pérolas (prêmio). Limite por pessoa por dia definido no painel; o mesmo "ref" nunca paga duas vezes.</summary>
    [HttpPost("earn")]
    public async Task<IActionResult> Earn(PearlRequest r)
    {
        var (g, deny) = await Auth(); if (g == null) return deny!;
        if (!g.CanEarn) return ApiErrors.Result(403, "Este jogo não pode dar pérolas (painel).", "G403");
        var (uid, refId, reason, bad) = await Check(g, r); if (bad != null) return bad;
        using (await GameRegistry.Lock(g.Id, uid))
        {
            if (await Done(g, refId) is IActionResult again) return again;
            var (_, earned) = await GameRegistry.Today(db, g.Id, uid);
            var give = Math.Min(r.Amount, g.EarnPerUserDay - earned);
            if (give <= 0) return Ok(new { status = "limit", given = 0, balance = await pearls.Balance(uid) });
            var tx = await GamePearls.Earn(db, pearls, g, uid, give, refId, reason);
            await GamePearls.NotifyBalance(HttpContext, pearls, uid);
            return Ok(new { status = give < r.Amount ? "partial" : "ok", given = give, tx = tx.Id, balance = await pearls.Balance(uid) });
        }
    }

    [HttpGet("requests/{code}")]
    public async Task<IActionResult> RequestStatus(string code)
    {
        var (g, deny) = await Auth(); if (g == null) return deny!;
        var q = await db.GameSpendRequests.AsNoTracking().FirstOrDefaultAsync(x => x.Code == code && x.GameId == g.Id);
        if (q == null) return ApiErrors.Result(404, "Pedido não encontrado.", "G404");
        var st = q.Status == "pending" && DateTime.UtcNow - q.CreatedAt > TimeSpan.FromMinutes(10) ? "expired" : q.Status;
        return Ok(new { status = st, q.Amount, @ref = q.Ref, tx = q.TxId });
    }

    async Task<(int Uid, string Ref, string Reason, IActionResult? Bad)> Check(GameApp g, PearlRequest r)
    {
        if (r.Amount <= 0 || r.Amount > 100_000) return (0, "", "", ApiErrors.Result(400, "Quantidade inválida.", "G400"));
        var refId = GameRegistry.Clean(r.Ref, 80);
        if (refId.Length < 4) return (0, "", "", ApiErrors.Result(400, "Falta o \"ref\" (código único da operação, 4 a 80 caracteres).", "G400"));
        if (await GameRegistry.UserOf(db, g.Id, GameRegistry.Clean(r.Pid, 40)) is not int uid) return (0, "", "", ApiErrors.Result(404, "Jogador não encontrado neste jogo.", "G404"));
        return (uid, refId, GameRegistry.Clean(r.Reason, 60), null);
    }

    async Task<IActionResult?> Done(GameApp g, string refId)
    {
        var t = await db.GameTxs.AsNoTracking().FirstOrDefaultAsync(x => x.GameId == g.Id && x.Ref == refId);
        return t == null ? null : Ok(new { status = "ok", repeated = true, tx = t.Id, given = t.Kind == "earn" ? t.Amount : 0 });
    }
}

/// <summary>v7.43: pérolas dos jogos — linha do jogo (GameTx) e o saldo/extrato (Pearls) gravados juntos.</summary>
public static class GamePearls
{
    public static async Task<(GameTx? Tx, string? Error)> Spend(AppDbContext db, Pearls pearls, GameApp g, int uid, int amount, string refId, string reason)
    {
        var tx = new GameTx { GameId = g.Id, UserId = uid, Kind = "spend", Amount = amount, Ref = refId, Reason = reason, Day = Pearls.Today };
        try
        {
            var ok = await DbTx.Run(db, async () =>
            {
                db.GameTxs.Add(tx); await db.SaveChangesAsync();
                if (await pearls.Add(uid, -amount, ("🎮 " + g.Name + (reason.Length > 0 ? ": " + reason : "")), "game:" + g.Slug + ":" + refId) == null)
                    throw new InsufficientPearls();
                return true;
            });
            return (ok ? tx : null, null);
        }
        catch (InsufficientPearls) { db.Entry(tx).State = EntityState.Detached; return (null, "Pérolas insuficientes."); }
    }

    public static async Task<GameTx> Earn(AppDbContext db, Pearls pearls, GameApp g, int uid, int amount, string refId, string reason)
    {
        var tx = new GameTx { GameId = g.Id, UserId = uid, Kind = "earn", Amount = amount, Ref = refId, Reason = reason, Day = Pearls.Today };
        await DbTx.Run(db, async () =>
        {
            db.GameTxs.Add(tx); await db.SaveChangesAsync();
            await pearls.Add(uid, amount, ("🎮 " + g.Name + (reason.Length > 0 ? ": " + reason : "")), "game:" + g.Slug + ":" + refId);
        });
        return tx;
    }

    public static async Task NotifyBalance(HttpContext http, Pearls pearls, int uid)
    {
        try { await http.RequestServices.GetRequiredService<IHubContext<ChatHub>>().Clients.User(uid.ToString()).SendAsync("PearlsChanged", await pearls.Balance(uid)); } catch { }
    }

    sealed class InsufficientPearls : Exception { }
}
