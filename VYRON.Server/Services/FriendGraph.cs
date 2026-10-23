using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;

namespace Vyron.Server.Services;

/// <summary>
/// v6.78 — Quem tem o quê em comum com quem (amigos, servidores, pedidos, bloqueios) e quem pode mandar pedido de amizade.
/// Usado pela busca de pessoas, pelas sugestões e pelo envio do pedido.
/// FriendRequests no perfil: "all" (padrão, também quando vazio), "mutual" (só quem tem amigo ou servidor em comum) ou "none".
/// </summary>
public static class FriendGraph
{
    public static string RequestPolicy(string? v) => v is "mutual" or "none" ? v : "all";

    public static async Task<HashSet<int>> FriendIds(AppDbContext db, int uid) =>
        (await db.Friendships.AsNoTracking().Where(x => x.Status == "Accepted" && (x.RequesterUserId == uid || x.AddresseeUserId == uid))
            .Select(x => x.RequesterUserId == uid ? x.AddresseeUserId : x.RequesterUserId).ToListAsync()).ToHashSet();

    /// <summary>Bloqueios nos dois sentidos (quem eu bloqueei e quem me bloqueou).</summary>
    public static async Task<HashSet<int>> BlockedEither(AppDbContext db, int uid) =>
        (await db.UserBlocks.AsNoTracking().Where(x => x.BlockerUserId == uid || x.BlockedUserId == uid)
            .Select(x => x.BlockerUserId == uid ? x.BlockedUserId : x.BlockerUserId).ToListAsync()).ToHashSet();

    /// <summary>Quantos servidores cada pessoa da lista divide comigo.</summary>
    public static async Task<Dictionary<int, int>> MutualServers(AppDbContext db, int uid, ICollection<int> ids)
    {
        if (ids.Count == 0) return new();
        var idl = ids.ToList();
        var mine = db.ServerMembers.Where(x => x.UserId == uid).Select(x => x.ServerId);
        return await db.ServerMembers.AsNoTracking().Where(x => idl.Contains(x.UserId) && mine.Contains(x.ServerId))
            .GroupBy(x => x.UserId).Select(g => new { g.Key, C = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.C);
    }

    /// <summary>Quantos amigos cada pessoa da lista tem em comum comigo.</summary>
    public static async Task<Dictionary<int, int>> MutualFriends(AppDbContext db, ICollection<int> myFriends, ICollection<int> ids)
    {
        var res = new Dictionary<int, int>();
        if (ids.Count == 0 || myFriends.Count == 0) return res;
        var idl = ids.ToList(); var mfl = myFriends.ToList();
        var rows = await db.Friendships.AsNoTracking().Where(x => x.Status == "Accepted" &&
                ((idl.Contains(x.RequesterUserId) && mfl.Contains(x.AddresseeUserId)) || (idl.Contains(x.AddresseeUserId) && mfl.Contains(x.RequesterUserId))))
            .Select(x => new { x.RequesterUserId, x.AddresseeUserId }).Take(20000).ToListAsync();
        foreach (var r in rows)
        {
            var who = ids.Contains(r.RequesterUserId) && myFriends.Contains(r.AddresseeUserId) ? r.RequesterUserId : r.AddresseeUserId;
            res[who] = res.GetValueOrDefault(who) + 1;
        }
        return res;
    }

    /// <summary>a e b têm um servidor ou um amigo em comum?</summary>
    public static async Task<bool> HaveCommon(AppDbContext db, int a, int b)
    {
        var aServers = db.ServerMembers.Where(x => x.UserId == a).Select(x => x.ServerId);
        if (await db.ServerMembers.AnyAsync(x => x.UserId == b && aServers.Contains(x.ServerId))) return true;
        var fa = await FriendIds(db, a);
        if (fa.Count == 0) return false;
        var fb = await FriendIds(db, b);
        return fa.Overlaps(fb);
    }

    /// <summary>Por que não dá para mandar pedido (null = dá). common = vocês têm algo em comum.</summary>
    public static string? RequestBlockedReason(string policy, bool common) => RequestPolicy(policy) switch
    {
        "none" => "Essa pessoa não está aceitando pedidos de amizade.",
        "mutual" when !common => "Essa pessoa só aceita pedidos de quem tem amigos ou servidores em comum.",
        _ => null
    };

    /// <summary>
    /// Ordem da busca (menor = antes): 0 nome de usuário igual, 1 nome de exibição igual, 2 usuário começa com,
    /// 3 nome começa com (ou uma palavra do nome), 4 usuário contém, 5 nome contém, 9 não bate.
    /// </summary>
    public static int MatchRank(string q, string username, string display)
    {
        q = q.ToLowerInvariant(); var u = (username ?? "").ToLowerInvariant(); var d = (display ?? "").ToLowerInvariant();
        if (u == q) return 0;
        if (d.Length > 0 && d == q) return 1;
        if (u.StartsWith(q, StringComparison.Ordinal)) return 2;
        if (d.Length > 0 && (d.StartsWith(q, StringComparison.Ordinal) || d.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(w => w.StartsWith(q, StringComparison.Ordinal)))) return 3;
        if (u.Contains(q, StringComparison.Ordinal)) return 4;
        if (d.Contains(q, StringComparison.Ordinal)) return 5;
        return 9;
    }

    /// <summary>Limpa o texto da busca: tira espaços, o "@" do começo e limita o tamanho.</summary>
    public static string CleanQuery(string? q)
    {
        q = (q ?? "").Trim();
        while (q.StartsWith('@')) q = q[1..].TrimStart();
        if (q.Length > 40) q = q[..40];
        return q;
    }
}
