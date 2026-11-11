using Vyron.Server.Hubs;

namespace Vyron.Server.Services;

/// <summary>
/// v5.3 — Guarda das salas do servidor de mídia (LiveKit). A cada 30 s confere quem está conectado em cada sala
/// de voz ("ch12") e na sala do som das telas ("ch12-tela") e tira quem não está mais naquela sala de voz no VYRON
/// (saiu, foi desconectado, perdeu o acesso...). Assim um app modificado não consegue continuar ouvindo escondido.
/// Quem acabou de entrar tem 30 s de tolerância (o aviso de entrada pode chegar depois da conexão de áudio).
/// </summary>
public sealed class VoiceRoomGuard(LiveKitService livekit, Microsoft.AspNetCore.SignalR.IHubContext<ChatHub> hub, ILogger<VoiceRoomGuard> log) : BackgroundService
{
    static readonly TimeSpan Grace = TimeSpan.FromSeconds(45);   // v5.6: 30 → 45 s (internet lenta demora mais para avisar a entrada)
    readonly Dictionary<(string Room, string Identity), int> _strikes = new();   // precisa faltar em 2 conferências seguidas

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var _bg = Vyron.Server.Data.DbSetup.Background();   // v7.40: conexões do banco do grupo das tarefas de fundo
        // servidor acabou de iniciar: espera os apps reconectarem e avisarem em que sala estão
        try { await Task.Delay(TimeSpan.FromMinutes(2), stop); } catch (TaskCanceledException) { return; }
        while (!stop.IsCancellationRequested)
        {
            try { if (livekit.Enabled) await Sweep(); }
            catch (Exception ex) { log.LogWarning("Guarda das salas: {Error}", ex.Message); }
            try { await Task.Delay(TimeSpan.FromSeconds(30), stop); } catch (TaskCanceledException) { break; }
        }
    }

    async Task Sweep()
    {
        var now = DateTimeOffset.UtcNow;
        var seen = new HashSet<(string, string)>();
        foreach (var (node, room, _) in await livekit.ListRoomsOn())
        {
            if (LiveKitService.ChannelOf(room) is not int channelId) continue;
            // v6.5: sala aberta numa VPS que não é a dela (ex.: voltou do ar depois que a sala mudou): quem está lá sai e reconecta na certa
            bool wrongNode = livekit.NodeOfChannel(channelId) is { } home && home != node;
            foreach (var (identity, joinedAt) in await livekit.ListParticipants(node, room))
            {
                if (now - joinedAt < Grace) continue;
                var uid = UserIdOf(identity);
                if (!wrongNode)
                {
                    if (uid != null && VoiceTracker.UserStillIn(uid.Value, channelId)) continue;
                    // v5.9.2: app antigo que não avisou a sala ao reconectar — está conectado e tem acesso: volta para a lista em vez de sair
                    if (uid != null && !room.EndsWith("-tela", StringComparison.Ordinal) && await VoiceSeats.TryReseat(uid.Value, channelId)) continue;
                }
                var key = (node.Name + "/" + room, identity); seen.Add(key);
                _strikes[key] = _strikes.TryGetValue(key, out var n) ? n + 1 : 1;
                if (wrongNode && _strikes[key] < 4)
                {
                    // primeiro pede para o app reconectar sozinho (sem parecer que foi expulso)
                    if (uid != null && VoiceTracker.UserStillIn(uid.Value, channelId))
                    {
                        var conns = ChatHub.ConnectionIds(uid.Value);
                        if (conns.Count > 0) await Microsoft.AspNetCore.SignalR.ClientProxyExtensions.SendAsync(hub.Clients.Clients(conns), "VoiceRefresh", channelId);
                    }
                    continue;
                }
                if (_strikes[key] < 2) continue;
                _strikes.Remove(key);
                log.LogInformation("Guarda das salas: tirando {Identity} de {Room} em {Node} ({Why})", identity, room, node.Name, wrongNode ? "VPS errada" : "não está na sala de voz");
                await livekit.RemoveFrom(node, room, identity);
            }
        }
        foreach (var k in _strikes.Keys.Where(k => !seen.Contains(k)).ToList()) _strikes.Remove(k);
    }

    /// <summary>"u12_ana" → 12.</summary>
    static int? UserIdOf(string identity)
    {
        var i = identity.IndexOf('_');
        return identity.StartsWith('u') && i > 1 && int.TryParse(identity[1..i], out var id) ? id : null;
    }
}
