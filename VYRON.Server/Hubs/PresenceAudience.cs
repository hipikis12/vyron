using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Services;

namespace Vyron.Server.Hubs;

/// <summary>
/// v6.18 — Quem recebe o "online/ausente" e o jogo de alguém: só quem conhece a pessoa — amigos, quem tem DM com ela e
/// membros dos servidores em comum (e os outros aparelhos dela). Antes ia para TODO mundo conectado no site: com muita
/// gente, cada mudança virava milhares de mensagens (e estranhos viam o status e o jogo de qualquer um).
/// Guardado por 60 s por pessoa; só vai para quem está online.
/// </summary>
public static class PresenceAudience
{
    static readonly ConcurrentDictionary<int, (int[] Ids, DateTime At)> Cache = new();

    public static void Forget(int userId) => Cache.TryRemove(userId, out _);
    /// <summary>Mudou quem pode ver (entrou/saiu de servidor, amizade, DM nova): recalcula na próxima vez.</summary>
    public static void ForgetAll(IEnumerable<int> userIds) { foreach (var u in userIds) Cache.TryRemove(u, out _); }

    public static async Task<IReadOnlyList<string>> For(AppDbContext db, int userId)
    {
        if (!Cache.TryGetValue(userId, out var c) || DateTime.UtcNow - c.At > TimeSpan.FromSeconds(60))
        {
            try
            {
                var myServers = db.ServerMembers.AsNoTracking().Where(m => m.UserId == userId).Select(m => m.ServerId);
                var mates = await db.ServerMembers.AsNoTracking().Where(m => myServers.Contains(m.ServerId)).Select(m => m.UserId).Distinct().ToListAsync();
                var friends = await db.Friendships.AsNoTracking().Where(f => (f.RequesterUserId == userId || f.AddresseeUserId == userId) && f.Status == "Accepted")
                    .Select(f => f.RequesterUserId == userId ? f.AddresseeUserId : f.RequesterUserId).ToListAsync();
                var dms = await db.DirectConversations.AsNoTracking().Where(d => d.User1Id == userId || d.User2Id == userId)
                    .Select(d => d.User1Id == userId ? d.User2Id : d.User1Id).ToListAsync();
                var set = new HashSet<int>(mates) { userId };   // a própria pessoa: os outros aparelhos dela atualizam também
                set.UnionWith(friends); set.UnionWith(dms);
                c = (set.ToArray(), DateTime.UtcNow);
                Cache[userId] = c;
            }
            catch (Exception e) when (DbGate.IsDbDown(e))
            {
                DbGate.Saw(e);
                if (c.Ids == null) return new[] { userId.ToString() };   // banco fora e nada guardado: só os aparelhos dela
            }
        }
        return c.Ids.Where(PresenceTracker.IsOnline).Select(i => i.ToString()).ToList();
    }
}
