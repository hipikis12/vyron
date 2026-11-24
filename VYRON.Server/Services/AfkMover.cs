using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Hubs;

namespace Vyron.Server.Services;

/// <summary>
/// v5.2 — Sala "Ausente": a cada 30 s, quem está numa sala de voz silenciado (microfone ou fone) há mais tempo que o
/// configurado no servidor é mandado para a sala Ausente do servidor. O app da pessoa recebe "VoiceMoveTo" e troca de sala.
/// </summary>
public sealed class AfkMover(IServiceProvider services, ILogger<AfkMover> log) : BackgroundService
{
    readonly Dictionary<string, DateTime> _sent = new();   // não repete o pedido para a mesma conexão por 1 min

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var _bg = Vyron.Server.Data.DbSetup.Background();   // v7.40: conexões do banco do grupo das tarefas de fundo
        while (!stop.IsCancellationRequested)
        {
            try { await Tick(); } catch (Exception ex) { log.LogWarning("Ausente: {Error}", DbGate.Describe(ex)); }
            try { await Task.Delay(TimeSpan.FromSeconds(30), stop); } catch (TaskCanceledException) { break; }
        }
    }

    async Task Tick()
    {
        var muted = VoiceTracker.Muted();
        var now = DateTime.UtcNow;
        foreach (var k in _sent.Where(x => now - x.Value > TimeSpan.FromMinutes(1)).Select(x => x.Key).ToList()) _sent.Remove(k);
        if (muted.Count == 0) return;

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var perms = scope.ServiceProvider.GetRequiredService<ServerPermissionService>();
        var hub = scope.ServiceProvider.GetRequiredService<IHubContext<ChatHub>>();
        var serverIds = muted.Select(m => m.Member.ServerId).Distinct().ToList();
        var servers = await db.Servers.AsNoTracking().Where(s => serverIds.Contains(s.Id) && s.AfkChannelId != null && s.AfkTimeoutMinutes > 0)
            .Select(s => new { s.Id, s.AfkChannelId, s.AfkTimeoutMinutes }).ToListAsync();
        foreach (var srv in servers)
        {
            var afk = await db.Channels.AsNoTracking().FirstOrDefaultAsync(c => c.Id == srv.AfkChannelId && c.ServerId == srv.Id && c.Type == "Voice");
            if (afk == null) continue;
            // quem está transmitindo ou com câmera não é "ausente", mesmo com o microfone desligado
            foreach (var (conn, m, since) in muted.Where(x => x.Member.ServerId == srv.Id && x.Member.ChannelId != afk.Id && !x.Member.Video && !x.Member.Streaming))
            {
                if (now - since < TimeSpan.FromMinutes(srv.AfkTimeoutMinutes) || _sent.ContainsKey(conn)) continue;
                if (!await perms.CanAccessChannel(afk.Id, m.UserId)) continue;
                _sent[conn] = now;
                await hub.Clients.Client(conn).SendAsync("VoiceMoveTo", srv.Id, afk.Id, afk.Name, "");
            }
        }
    }
}
