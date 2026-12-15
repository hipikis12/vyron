using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Services;

namespace Vyron.Server.Hubs;

/// <summary>
/// v5.6 — Saída das salas de voz, agora com tolerância para internet ruim.
/// Antes: a conexão do tempo real de alguém caía por 1 segundo → a pessoa "saía" da sala para todos (som de saída,
/// telas assistidas zeradas, sala podendo voltar para só áudio) e "entrava" de novo ao reconectar — em loop com internet instável.
/// Agora: queda de conexão (não um "sair" de verdade) espera 20 s. Se a pessoa voltar nesse tempo, ninguém percebe.
/// </summary>
public static class VoiceRooms
{
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(20);
    static IServiceProvider? _services;
    static readonly ConcurrentDictionary<string, int> Pending = new();   // conexão caída → userId (esperando voltar)

    public static void Init(IServiceProvider services) => _services = services;
    public static int PendingLeaves => Pending.Count;
    /// <summary>v6.18: conexão que caiu e está esperando voltar.</summary>
    public static bool IsPending(string connectionId) => Pending.ContainsKey(connectionId);

    /// <summary>A conexão caiu sem a pessoa pedir para sair: só tira da sala se não voltar em 20 s.</summary>
    public static void ScheduleLeave(string connectionId)
    {
        var m = VoiceTracker.Get(connectionId);
        if (m == null) return;
        Pending[connectionId] = m.UserId;
        _ = Task.Run(async () =>
        {
            try
            {
                // v7.37: a lista mostra a pessoa apagada enquanto espera ela voltar (some só se não voltar em 20 s)
                if (!VoiceTracker.ConnectionsOf(m.UserId).Any(x => x.ConnectionId != connectionId && x.Member.ChannelId == m.ChannelId && !x.Member.Dropping))
                {
                    var dropping = m with { Dropping = true };
                    VoiceTracker.Set(connectionId, dropping);
                    await Announce(dropping, true);
                }
                await Task.Delay(Grace);
                if (Pending.TryRemove(connectionId, out _)) await LeaveAsync(connectionId);
            }
            catch (Exception ex) { ErrorSink.Capture(ex, "voz:saida-atrasada"); }
        });
    }

    /// <summary>A pessoa voltou (nova conexão entrou numa sala): as conexões antigas dela que estavam esperando saem agora.</summary>
    public static async Task DropPendingOf(int userId, string exceptConnection)
    {
        foreach (var (conn, uid) in Pending.ToArray())
        {
            if (uid != userId || conn == exceptConnection) continue;
            if (Pending.TryRemove(conn, out _)) await LeaveAsync(conn);
        }
    }

    /// <summary>v7.37: avisa quem enxerga a sala sobre a pessoa (ex.: caindo, esperando voltar).</summary>
    static async Task Announce(VoiceMember m, bool joined)
    {
        if (_services == null) return;
        using var scope = _services.CreateScope();
        var hub = scope.ServiceProvider.GetRequiredService<IHubContext<ChatHub>>();
        var perms = scope.ServiceProvider.GetRequiredService<ServerPermissionService>();
        var audience = HotCache.OnlineOnly(await perms.ChannelAudience(m.ChannelId));
        await hub.Clients.Users(audience).SendAsync("VoiceStateChanged", m, joined);
    }

    /// <summary>Tira a conexão da sala de voz e avisa todo mundo (se a pessoa não estiver mais na sala por outra conexão).</summary>
    public static async Task LeaveAsync(string connectionId)
    {
        Pending.TryRemove(connectionId, out _);
        var old = VoiceTracker.Remove(connectionId);
        if (old == null || _services == null) return;
        bool gone = !VoiceTracker.UserStillIn(old.UserId, old.ChannelId);
        try
        {
            if (gone)
            {
                using var scope = _services.CreateScope();
                var sp = scope.ServiceProvider;
                var hub = sp.GetRequiredService<IHubContext<ChatHub>>();
                var perms = sp.GetRequiredService<ServerPermissionService>();
                var livekit = sp.GetRequiredService<LiveKitService>();
                var db = sp.GetRequiredService<AppDbContext>();
                var audience = HotCache.OnlineOnly(await perms.ChannelAudience(old.ChannelId));
                await hub.Clients.Users(audience).SendAsync("VoiceStateChanged", old, false);
                if (livekit.Enabled)
                {
                    var username = await db.Users.AsNoTracking().Where(x => x.Id == old.UserId).Select(x => x.Username).FirstOrDefaultAsync() ?? "";
                    await livekit.RemoveFromScreenRoom(old.ChannelId, Controllers.TrtcController.TrtcId(old.UserId, username));   // v5.2: saiu da sala = sai do som das telas
                    // v7.75: a tela nativa dele (ajudante do app, "….tela") sai junto — antes podia continuar na sala e os outros seguiam "vendo" a tela
                    await livekit.RemoveFrom(LiveKitService.RoomName(old.ChannelId), Controllers.TrtcController.TrtcId(old.UserId, username) + LiveKitService.NativeScreenSuffix);
                }
                // v5.4: quem saiu não assiste mais nada, e a tela dele (se transmitia) some
                async Task viewers(int sharer)
                {
                    var conns = VoiceTracker.ConnectionsIn(old.ChannelId);
                    if (conns.Count > 0) await hub.Clients.Clients(conns).SendAsync("ScreenViewers", old.ChannelId, sharer, ScreenWatchers.Names(old.ChannelId, sharer));
                }
                foreach (var sharer in ScreenWatchers.RemoveWatcher(old.ChannelId, old.UserId)) await viewers(sharer);
                if (ScreenWatchers.ClearSharer(old.ChannelId, old.UserId)) await viewers(old.UserId);
                VoiceModes.UnpinUser(old.ChannelId, old.UserId);   // v5.6: se a sala estava no Tencent por causa da rede dele, pode voltar
            }
        }
        catch (Exception ex) { ErrorSink.Capture(ex, "voz:sair", $"sala {old.ChannelId}", old.UserId); }
        finally
        {
            // v5.0: sala vazia volta ao modo só áudio; se ainda tem gente, confere se dá para voltar
            if (VoiceTracker.ChannelCount(old.ChannelId) == 0) VoiceModes.Reset(old.ChannelId); else VoiceModes.ScheduleBackToAudio(old.ChannelId);
        }
    }
}
