using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;

namespace Vyron.Server.Services;

/// <summary>v3.4: permissões no estilo Discord. Somam as do cargo base (Dono/Admin/Moderador/Membro)
/// com as dos cargos personalizados que a pessoa tem.</summary>
[Flags]
public enum Perm : long
{
    None = 0,
    ManageChannels = 1,      // criar, renomear, excluir e reordenar canais e categorias
    ManageMessages = 2,      // excluir mensagens dos outros e fixar
    KickMembers = 4,
    BanMembers = 8,
    ModerateVoice = 16,      // silenciar/ensurdecer/desconectar na voz
    ManageRoles = 32,        // criar/editar cargos abaixo do seu e dar/tirar cargos
    ManageServer = 64,       // nome e ícone do servidor
    UseTv = 128,             // v6.25: escolher canais/filmes no canal de TV (app para Windows) e transmitir na sala
    All = 255
}

public sealed class ServerPermissionService(AppDbContext db)
{
    public static readonly string[] Roles = ["Owner", "Admin", "Moderator", "Member"];

    public async Task<string?> Role(int serverId, int userId) =>
        (await db.ServerMembers.AsNoTracking().FirstOrDefaultAsync(x => x.ServerId == serverId && x.UserId == userId))?.Role;

    public static bool AtLeast(string? role, string required) => Rank(role) >= Rank(required);
    public static int Rank(string? r) => r?.ToLowerInvariant() switch { "owner" => 4, "admin" => 3, "moderator" => 2, "member" => 1, _ => 0 };

    /// <summary>Permissões que cada cargo base já tem.</summary>
    public static Perm BasePermissions(string? role) => Rank(role) switch
    {
        >= 3 => Perm.All,
        2 => Perm.ManageMessages | Perm.KickMembers | Perm.BanMembers | Perm.ModerateVoice,
        _ => Perm.None
    };

    public sealed record Power(string? Role, int BaseRank, int TopPosition, Perm Permissions);

    /// <summary>Cargo base, posição do cargo personalizado mais alto e permissões efetivas.</summary>
    public async Task<Power> PowerOf(int serverId, int userId)
    {
        var role = await Role(serverId, userId);
        if (role == null) return new Power(null, 0, -1, Perm.None);
        var custom = await db.MemberRoles.AsNoTracking().Where(m => m.ServerId == serverId && m.UserId == userId)
            .Join(db.ServerRoles.AsNoTracking(), m => m.RoleId, r => r.Id, (m, r) => new { r.Position, r.Permissions }).ToListAsync();
        var perms = BasePermissions(role);
        foreach (var c in custom) perms |= (Perm)c.Permissions;
        return new Power(role, Rank(role), custom.Count == 0 ? -1 : custom.Max(c => c.Position), perms & Perm.All);
    }

    public async Task<Perm> Permissions(int serverId, int userId) => (await PowerOf(serverId, userId)).Permissions;
    public async Task<bool> Has(int serverId, int userId, Perm p) => (await Permissions(serverId, userId) & p) == p;

    /// <summary>A pessoa "manda" na outra? Cargo base primeiro; empate → cargo personalizado mais alto. Dono nunca é alvo.</summary>
    public static bool Outranks(Power actor, Power target)
    {
        if (target.BaseRank >= 4) return false;
        if (actor.BaseRank >= 4) return true;
        if (actor.BaseRank != target.BaseRank) return actor.BaseRank > target.BaseRank;
        return actor.TopPosition > target.TopPosition;
    }

    public async Task<bool> Outranks(int serverId, int actorId, int targetId) =>
        actorId != targetId && Outranks(await PowerOf(serverId, actorId), await PowerOf(serverId, targetId));

    public Task<bool> CanManageChannels(int s, int u) => Has(s, u, Perm.ManageChannels);
    public Task<bool> CanManageMembers(int s, int u) => Has(s, u, Perm.KickMembers);
    /// <summary>Trocar o cargo BASE (Admin/Moderador/Membro) continua exigindo Admin.</summary>
    public async Task<bool> CanManageRoles(int s, int u) => AtLeast(await Role(s, u), "Admin");
    // v2.9: como no Discord, qualquer membro pode convidar; convites para canais privados exigem Moderador (ver AdminController.Invite).
    public async Task<bool> CanInvite(int s, int u) => AtLeast(await Role(s, u), "Member");

    public async Task<bool> CanAccessChannel(int channelId, int userId)
    {
        // v6.18: guardado por até 20 s; qualquer mudança de membro/cargo/canal/acesso invalida na hora (PermCache)
        if (PermCache.TryGet(channelId, userId, out var cached)) return cached;
        var version = PermCache.Version;
        var ok = await CanAccessChannelUncached(channelId, userId);
        PermCache.Set(channelId, userId, ok, version);
        return ok;
    }

    async Task<bool> CanAccessChannelUncached(int channelId, int userId)
    {
        var c = await db.Channels.AsNoTracking().FirstOrDefaultAsync(x => x.Id == channelId); if (c == null) return false;
        var role = await Role(c.ServerId, userId); if (role == null) return false;
        if (!c.IsPrivate || AtLeast(role, "Moderator")) return true;
        if (await db.ChannelAccesses.AnyAsync(x => x.ChannelId == channelId && x.UserId == userId)) return true;
        return await Has(c.ServerId, userId, Perm.ManageChannels);
    }

    /// <summary>
    /// v3.8: quem do servidor pode ver o canal (mesma regra do CanAccessChannel, em lote).
    /// Usado para que quem está numa sala de voz PRIVADA não apareça para quem não tem acesso a ela.
    /// </summary>
    /// <summary>v7.40: guardado na memória (HotCache) até mudar membro, cargo, canal ou acesso — a voz chamava isto a cada evento.</summary>
    public Task<List<int>> ChannelAudience(int channelId) => HotCache.Audience(channelId, () => ChannelAudienceFromDb(channelId));

    async Task<List<int>> ChannelAudienceFromDb(int channelId)
    {
        var c = await db.Channels.AsNoTracking().FirstOrDefaultAsync(x => x.Id == channelId);
        if (c == null) return new();
        var members = await db.ServerMembers.AsNoTracking().Where(x => x.ServerId == c.ServerId).Select(x => new { x.UserId, x.Role }).ToListAsync();
        if (!c.IsPrivate) return members.Select(x => x.UserId).ToList();
        var allowed = (await db.ChannelAccesses.AsNoTracking().Where(x => x.ChannelId == channelId).Select(x => x.UserId).ToListAsync()).ToHashSet();
        var managers = (await db.MemberRoles.AsNoTracking().Where(m => m.ServerId == c.ServerId)
            .Join(db.ServerRoles.AsNoTracking(), m => m.RoleId, r => r.Id, (m, r) => new { m.UserId, r.Permissions }).ToListAsync())
            .Where(x => ((Perm)x.Permissions & Perm.ManageChannels) != 0).Select(x => x.UserId).ToHashSet();
        return members.Where(m => AtLeast(m.Role, "Moderator") || allowed.Contains(m.UserId) || managers.Contains(m.UserId)).Select(m => m.UserId).ToList();
    }
}
