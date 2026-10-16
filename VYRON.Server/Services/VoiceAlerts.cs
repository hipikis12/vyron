using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Hubs;

namespace Vyron.Server.Services;

/// <summary>
/// v6.22 — "Alguém entrou numa sala de voz do servidor". O dono liga por servidor (todas as salas ou só algumas); cada
/// pessoa escolhe como quer: open (só quando a sala abre — a primeira pessoa entrou), all (toda entrada), friends (só
/// amigos) ou off. O padrão é "open".
/// Sem spam: a mesma sala avisa "abriu" no máximo uma vez a cada 10 min, e a mesma pessoa entrando de novo na mesma sala
/// também (entrou e saiu rápido não gera outro aviso). Ninguém recebe aviso de si mesmo, da sala em que já está, de sala
/// que não pode ver, nem com "Não perturbe".
/// Vai em tempo real para o app e a web abertos ("VoiceAlert") e por push para celulares e navegadores fechados.
/// </summary>
public sealed class VoiceAlerts(IServiceProvider services, IHubContext<ChatHub> hub, PushSender push, ILogger<VoiceAlerts> log)
{
    public static readonly string[] Modes = ["open", "all", "friends", "off"];
    static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(10);
    readonly ConcurrentDictionary<string, DateTime> _last = new();

    bool Cool(string key)
    {
        var now = DateTime.UtcNow;
        if (_last.TryGetValue(key, out var t) && now - t < Cooldown) return false;
        _last[key] = now;
        if (_last.Count > 5000) foreach (var k in _last.Where(x => now - x.Value > Cooldown).Select(x => x.Key).ToList()) _last.TryRemove(k, out _);
        return true;
    }

    /// <summary>Salas escolhidas pelo dono ("" = todas).</summary>
    public static HashSet<int> ParseChannels(string? csv) =>
        (csv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => int.TryParse(x, out var i) ? i : 0).Where(i => i > 0).ToHashSet();

    /// <summary>Chamado depois que alguém entrou numa sala (em segundo plano: quem entrou não espera).</summary>
    public void OnJoin(int serverId, int channelId, int userId, string userName, string avatarUrl, bool wasEmpty) =>
        _ = Task.Run(async () => { try { await Run(serverId, channelId, userId, userName, avatarUrl, wasEmpty); } catch (Exception ex) { log.LogWarning("Aviso de sala: {Error}", ex.Message); } });

    async Task Run(int serverId, int channelId, int userId, string userName, string avatarUrl, bool wasEmpty)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var srv = await db.Servers.AsNoTracking().Where(s => s.Id == serverId).Select(s => new { s.Name, s.IconUrl, s.VoiceAlerts, s.VoiceAlertChannels, s.AfkChannelId }).FirstOrDefaultAsync();
        if (srv == null || !srv.VoiceAlerts || srv.AfkChannelId == channelId) return;
        var only = ParseChannels(srv.VoiceAlertChannels);
        if (only.Count > 0 && !only.Contains(channelId)) return;
        bool fireOpen = wasEmpty && Cool($"o:{channelId}");
        bool fireAll = Cool($"a:{channelId}:{userId}");
        if (!fireOpen && !fireAll) return;

        var perms = scope.ServiceProvider.GetRequiredService<ServerPermissionService>();
        var audience = (await perms.ChannelAudience(channelId)).Where(u => u != userId).ToHashSet();
        foreach (var v in VoiceTracker.All()) if (v.ChannelId == channelId) audience.Remove(v.UserId);   // já está na sala
        if (audience.Count == 0) return;
        var ids = audience.ToList();
        var prefs = await db.VoiceAlertPrefs.AsNoTracking().Where(p => p.ServerId == serverId && ids.Contains(p.UserId)).ToDictionaryAsync(p => p.UserId, p => p.Mode);
        var busy = (await db.UserProfiles.AsNoTracking().Where(p => ids.Contains(p.UserId) && p.Status == "Busy").Select(p => p.UserId).ToListAsync()).ToHashSet();
        HashSet<int>? friends = null;
        var to = new List<int>();
        foreach (var u in ids)
        {
            if (busy.Contains(u)) continue;
            var mode = prefs.GetValueOrDefault(u, "open");
            bool send = mode switch { "open" => fireOpen, "all" => true, "friends" => true, _ => false };
            if (send && mode == "friends")
            {
                friends ??= (await db.Friendships.AsNoTracking().Where(f => f.Status == "Accepted" && (f.RequesterUserId == userId || f.AddresseeUserId == userId))
                    .Select(f => f.RequesterUserId == userId ? f.AddresseeUserId : f.RequesterUserId).ToListAsync()).ToHashSet();
                send = friends.Contains(u);
            }
            if (send) to.Add(u);
        }
        if (to.Count == 0) return;
        var channelName = await db.Channels.AsNoTracking().Where(c => c.Id == channelId).Select(c => c.Name).FirstOrDefaultAsync() ?? "";
        var ev = new
        {
            serverId, serverName = srv.Name, serverIcon = srv.IconUrl, channelId, channelName, userId, userName, avatarUrl, first = wasEmpty,
            title = wasEmpty ? $"🔊 {userName} começou a conversar" : $"🔊 {userName} entrou na sala",
            body = $"{channelName} • {srv.Name}"
        };
        await hub.Clients.Users(to.Select(x => x.ToString()).ToList()).SendAsync("VoiceAlert", ev);
        push.Send(to, new { kind = "voice", ev.title, ev.body, ev.serverId, ev.channelId, url = $"/app/?voice={serverId}:{channelId}" }, $"voice-{channelId}");
    }
}
