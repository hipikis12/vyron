using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v6.78 — Encontrar pessoas para pedir amizade.
/// • Busca sem diferenciar maiúsculas, com ou sem "@", pelo nome de usuário (qualquer pessoa) e pelo nome de exibição
///   (só de quem tem algo em comum com você: amigo, servidor ou amigo em comum — ninguém vira "catálogo" pelo nome).
/// • Mais parecido primeiro; empate → mais amigos e servidores em comum.
/// • Cada resultado diz a relação (amigo, pedido enviado, pedido recebido) e se dá para mandar pedido.
/// • Quem bloqueou você (ou você bloqueou) não aparece. O status (online) só aparece para amigos.
/// • Sugestões: gente dos seus servidores e amigos dos seus amigos.
/// </summary>
[Authorize, ApiController, Route("api/social")]
public sealed class FriendFinderController(AppDbContext db) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    sealed record Rel(string Relationship, long? RequestId);

    async Task<Dictionary<int, Rel>> Relations(ICollection<int> ids)
    {
        var uid = Uid; var idl = ids.ToList();
        var rows = await db.Friendships.AsNoTracking().Where(x => x.Status != "Rejected" &&
                ((x.RequesterUserId == uid && idl.Contains(x.AddresseeUserId)) || (x.AddresseeUserId == uid && idl.Contains(x.RequesterUserId))))
            .ToListAsync();
        var res = new Dictionary<int, Rel>();
        foreach (var f in rows)
        {
            var other = f.RequesterUserId == uid ? f.AddresseeUserId : f.RequesterUserId;
            res[other] = f.Status == "Accepted" ? new Rel("Friend", null) : f.RequesterUserId == uid ? new Rel("Outgoing", null) : new Rel("Incoming", f.Id);
        }
        return res;
    }

    /// <summary>Monta a resposta para uma lista de pessoas (na ordem dada).</summary>
    async Task<List<object>> Describe(List<int> order, Dictionary<int, int> mutualServers, Dictionary<int, int> mutualFriends, Dictionary<int, string>? match = null)
    {
        var users = await db.Users.AsNoTracking().Where(x => order.Contains(x.Id)).Select(x => new { x.Id, x.Username }).ToDictionaryAsync(x => x.Id, x => x.Username);
        var ps = await db.UserProfiles.AsNoTracking().Where(x => order.Contains(x.UserId)).ToDictionaryAsync(x => x.UserId);
        var rel = await Relations(order);
        var list = new List<object>();
        foreach (var id in order)
        {
            if (!users.TryGetValue(id, out var name)) continue;
            ps.TryGetValue(id, out var p);
            var r = rel.GetValueOrDefault(id) ?? new Rel("None", null);
            int ms = mutualServers.GetValueOrDefault(id), mf = mutualFriends.GetValueOrDefault(id);
            string? reason = r.Relationship == "None" ? FriendGraph.RequestBlockedReason(p?.FriendRequests ?? "", ms > 0 || mf > 0) : null;
            list.Add(new
            {
                Id = id, Username = name,
                DisplayName = string.IsNullOrWhiteSpace(p?.DisplayName) ? name : p!.DisplayName,
                Status = r.Relationship == "Friend" ? Hubs.PresenceTracker.Visible(id, p?.Status) : "Offline",
                AvatarUrl = p?.AvatarUrl ?? "",
                r.Relationship, r.RequestId,
                MutualServers = ms, MutualFriends = mf,
                CanRequest = r.Relationship == "None" && reason == null,
                Reason = reason ?? "",
                Match = match?.GetValueOrDefault(id) ?? ""
            });
        }
        return list;
    }

    [HttpGet("users/search"), EnableRateLimiting("usersearch")]
    public async Task<IActionResult> Search([FromQuery] string? q)
    {
        q = FriendGraph.CleanQuery(q);
        if (q.Length < 2) return Ok(Array.Empty<object>());
        var uid = Uid; var ql = q.ToLower();
        var blocked = await FriendGraph.BlockedEither(db, uid);
        var friends = await FriendGraph.FriendIds(db, uid);

        // pelo nome de usuário: qualquer pessoa
        var byUser = await db.Users.AsNoTracking().Where(x => x.Id != uid && !x.Disabled && x.Username.ToLower().Contains(ql))
            .OrderBy(x => x.Username.Length).Take(80).Select(x => x.Id).ToListAsync();
        // pelo nome de exibição: só vale para quem tem algo em comum (conferido abaixo)
        var byName = await db.UserProfiles.AsNoTracking().Where(x => x.UserId != uid && x.DisplayName.ToLower().Contains(ql))
            .Join(db.Users.Where(u => !u.Disabled), p => p.UserId, u => u.Id, (p, u) => p.UserId).Take(300).ToListAsync();

        var ids = byUser.Concat(byName).Where(x => !blocked.Contains(x)).Distinct().ToList();
        if (ids.Count == 0) return Ok(Array.Empty<object>());
        var ms = await FriendGraph.MutualServers(db, uid, ids);
        var mf = await FriendGraph.MutualFriends(db, friends, ids);
        var rel = await Relations(ids);
        var byUserSet = byUser.ToHashSet();
        ids = ids.Where(id => byUserSet.Contains(id) || friends.Contains(id) || rel.ContainsKey(id) || ms.ContainsKey(id) || mf.ContainsKey(id)).ToList();

        var names = await db.Users.AsNoTracking().Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, x.Username }).ToDictionaryAsync(x => x.Id, x => x.Username);
        var shows = await db.UserProfiles.AsNoTracking().Where(x => ids.Contains(x.UserId)).Select(x => new { x.UserId, x.DisplayName }).ToDictionaryAsync(x => x.UserId, x => x.DisplayName);
        var match = new Dictionary<int, string>();
        var ranked = ids.Where(names.ContainsKey).Select(id =>
        {
            var rank = FriendGraph.MatchRank(q, names[id], shows.GetValueOrDefault(id) ?? "");
            if (rank == 9) rank = byUserSet.Contains(id) ? 4 : 5;   // o banco achou (acentos/maiúsculas fora do ASCII)
            match[id] = rank is 0 or 2 or 4 ? "username" : "name";
            return new { id, rank, known = friends.Contains(id) || rel.ContainsKey(id) ? 1 : 0, mf = mf.GetValueOrDefault(id), ms = ms.GetValueOrDefault(id), len = names[id].Length };
        }).OrderBy(x => x.rank).ThenByDescending(x => x.known).ThenByDescending(x => x.mf).ThenByDescending(x => x.ms).ThenBy(x => x.len).ThenBy(x => x.id)
          .Take(25).Select(x => x.id).ToList();
        return Ok(await Describe(ranked, ms, mf, match));
    }

    /// <summary>"Pessoas que você talvez conheça": dos seus servidores e amigos dos seus amigos (sem amigos, pedidos e bloqueios).</summary>
    [HttpGet("users/suggestions"), EnableRateLimiting("usersearch")]
    public async Task<IActionResult> Suggestions()
    {
        var uid = Uid;
        var friends = await FriendGraph.FriendIds(db, uid);
        var blocked = await FriendGraph.BlockedEither(db, uid);
        var pending = (await db.Friendships.AsNoTracking().Where(x => x.Status == "Pending" && (x.RequesterUserId == uid || x.AddresseeUserId == uid))
            .Select(x => x.RequesterUserId == uid ? x.AddresseeUserId : x.RequesterUserId).ToListAsync()).ToHashSet();

        var mine = db.ServerMembers.Where(x => x.UserId == uid).Select(x => x.ServerId);
        var ms = await db.ServerMembers.AsNoTracking().Where(x => x.UserId != uid && mine.Contains(x.ServerId))
            .GroupBy(x => x.UserId).Select(g => new { g.Key, C = g.Count() }).OrderByDescending(x => x.C).Take(400)
            .ToDictionaryAsync(x => x.Key, x => x.C);
        var mf = new Dictionary<int, int>();
        if (friends.Count > 0)
        {
            var fl = friends.ToList();
            var rows = await db.Friendships.AsNoTracking().Where(x => x.Status == "Accepted" && (fl.Contains(x.RequesterUserId) || fl.Contains(x.AddresseeUserId)))
                .Select(x => new { x.RequesterUserId, x.AddresseeUserId }).Take(20000).ToListAsync();
            foreach (var r in rows)
            {
                if (friends.Contains(r.RequesterUserId) && r.AddresseeUserId != uid) mf[r.AddresseeUserId] = mf.GetValueOrDefault(r.AddresseeUserId) + 1;
                if (friends.Contains(r.AddresseeUserId) && r.RequesterUserId != uid) mf[r.RequesterUserId] = mf.GetValueOrDefault(r.RequesterUserId) + 1;
            }
        }
        var cand = ms.Keys.Concat(mf.Keys).Distinct()
            .Where(id => id != uid && !friends.Contains(id) && !blocked.Contains(id) && !pending.Contains(id)).ToList();
        if (cand.Count == 0) return Ok(Array.Empty<object>());
        // quem não aceita pedidos ou está desativado não entra
        var closed = (await db.UserProfiles.AsNoTracking().Where(x => cand.Contains(x.UserId) && x.FriendRequests == "none").Select(x => x.UserId).ToListAsync()).ToHashSet();
        var active = (await db.Users.AsNoTracking().Where(x => cand.Contains(x.Id) && !x.Disabled).Select(x => x.Id).ToListAsync()).ToHashSet();
        var top = cand.Where(id => active.Contains(id) && !closed.Contains(id))
            .OrderByDescending(id => mf.GetValueOrDefault(id) * 3 + ms.GetValueOrDefault(id)).ThenBy(id => id).Take(12).ToList();
        // os números exatos de servidores em comum dos escolhidos (o Take(400) acima pode ter cortado amigos de amigos)
        var exactMs = await FriendGraph.MutualServers(db, uid, top);
        return Ok(await Describe(top, exactMs, mf));
    }

    public sealed record PrivacyDto(string FriendRequests);

    [HttpGet("me/privacy")]
    public async Task<IActionResult> GetPrivacy()
    {
        var p = await db.UserProfiles.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == Uid);
        return Ok(new PrivacyDto(FriendGraph.RequestPolicy(p?.FriendRequests)));
    }

    [HttpPut("me/privacy")]
    public async Task<IActionResult> SetPrivacy(PrivacyDto r)
    {
        var v = (r.FriendRequests ?? "").Trim().ToLowerInvariant();
        if (v is not ("all" or "mutual" or "none")) return BadRequest("Escolha all, mutual ou none.");
        var u = await db.Users.FindAsync(Uid);
        if (u == null) return Unauthorized();
        var p = await db.UserProfiles.SingleOrDefaultAsync(x => x.UserId == Uid);
        if (p == null) { p = new Models.UserProfile { UserId = Uid, DisplayName = u.Username }; db.UserProfiles.Add(p); }
        p.FriendRequests = v; p.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Ok(new PrivacyDto(v));
    }
}
