using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Hubs;

namespace Vyron.Server.Services;

/// <summary>v3.4: avisa todos os membros de um servidor (canais, cargos, nome/ícone mudaram).</summary>
public sealed class ServerEvents(AppDbContext db, IHubContext<ChatHub> hub)
{
    public async Task Send(int serverId, string method, params object?[] args)
    {
        var users = (await db.ServerMembers.AsNoTracking().Where(x => x.ServerId == serverId).Select(x => x.UserId).ToListAsync())
            .Select(x => x.ToString()).ToList();
        if (users.Count > 0) await hub.Clients.Users(users).SendCoreAsync(method, args);
    }

    public Task ChannelsChanged(int serverId) => Send(serverId, "ChannelsChanged", serverId);
    public Task RolesChanged(int serverId) => Send(serverId, "RolesChanged", serverId);
    public Task ServerUpdated(int serverId) => Send(serverId, "ServerUpdated", serverId);
}
