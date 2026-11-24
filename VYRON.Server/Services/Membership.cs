using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Hubs;

namespace Vyron.Server.Services;

/// <summary>
/// v5.6.1 — O que acontece quando alguém perde o acesso (expulso, banido, saiu do servidor, tirado de um canal privado)
/// e quando canais/servidores são excluídos.
/// Antes: quem era expulso continuava RECEBENDO as mensagens novas dos canais que estavam abertos (até reconectar) e
/// continuava na sala de voz; canais e servidores excluídos deixavam mensagens e arquivos esquecidos no disco.
/// </summary>
public sealed class Membership(AppDbContext db, IHubContext<ChatHub> hub, LiveKitService livekit, IConfiguration cfg, ILogger<Membership> log, ServerEvents events)
{
    /// <summary>
    /// Tira a pessoa do tempo real dos canais (todos do servidor, ou só os informados) e da sala de voz neles.
    /// notifyRemoved = avisa o app dela que o servidor sumiu da lista (expulsão/banimento).
    /// </summary>
    public async Task Detach(int serverId, int userId, IReadOnlyCollection<int>? onlyChannels = null, bool notifyRemoved = false, string by = "um moderador")
    {
        if (onlyChannels == null) PublicServer.MarkLeft(serverId, userId);   // v7.30: saiu/expulso do servidor geral não volta sozinho
        try
        {
            var channels = onlyChannels ?? await db.Channels.AsNoTracking().Where(c => c.ServerId == serverId).Select(c => c.Id).ToListAsync();
            // saiu do servidor (expulso, banido ou por conta própria): voltar por convite não devolve os canais privados
            if (onlyChannels == null) { var all = channels.ToList(); await db.ChannelAccesses.Where(a => a.UserId == userId && all.Contains(a.ChannelId)).ExecuteDeleteAsync(); }
            PermCache.Bump();   // v6.18: perdeu acesso → nada guardado vale mais
            foreach (var conn in ChatHub.ConnectionIds(userId))
                foreach (var cid in channels)
                    await hub.Groups.RemoveFromGroupAsync(conn, $"channel:{cid}");
            await KickFromVoice(serverId, channels, userId, by);
            if (notifyRemoved) await hub.Clients.User(userId.ToString()).SendAsync("ServerDeleted", serverId);
        }
        catch (Exception ex) { log.LogWarning("Tirar acesso de {User} no servidor {Server}: {Error}", userId, serverId, ex.Message); }
    }

    /// <summary>Tira da sala de voz quem está nos canais informados (só um usuário, ou todos quando userId = null).</summary>
    public async Task KickFromVoice(int serverId, IReadOnlyCollection<int> channels, int? userId, string by = "um moderador")
    {
        var targets = VoiceTracker.InServer(serverId).Where(m => channels.Contains(m.ChannelId) && (userId == null || m.UserId == userId)).ToList();
        foreach (var m in targets)
        {
            foreach (var (conn, member) in VoiceTracker.ConnectionsOf(m.UserId).Where(x => x.Member.ChannelId == m.ChannelId).ToList())
            {
                try { await hub.Clients.Client(conn).SendAsync("VoiceKicked", member.ChannelId, by); } catch { }
                await VoiceRooms.LeaveAsync(conn);
            }
            if (livekit.Enabled)
            {
                var username = await db.Users.AsNoTracking().Where(u => u.Id == m.UserId).Select(u => u.Username).FirstOrDefaultAsync() ?? "";
                try { await livekit.Remove(m.ChannelId, Controllers.TrtcController.TrtcId(m.UserId, username)); } catch { }
            }
        }
    }

    /// <summary>
    /// v5.8: exclui o servidor inteiro (usado pelo dono e pelo painel de administração): avisa os membros, tira da voz,
    /// apaga canais, cargos, convites, banimentos, membros, emojis (com os arquivos) e o conteúdo dos canais.
    /// </summary>
    public async Task DeleteServer(Models.ChatServer s, string by)
    {
        int serverId = s.Id;
        await events.Send(serverId, "ServerDeleted", serverId);   // avisa antes de apagar os membros
        var channelIds = await db.Channels.Where(c => c.ServerId == serverId).Select(c => c.Id).ToListAsync();
        await KickFromVoice(serverId, channelIds, null, by);
        db.ChannelAccesses.RemoveRange(db.ChannelAccesses.Where(a => channelIds.Contains(a.ChannelId)));
        db.ChannelReadStates.RemoveRange(db.ChannelReadStates.Where(a => channelIds.Contains(a.ChannelId)));
        db.Channels.RemoveRange(db.Channels.Where(c => c.ServerId == serverId));
        db.ChannelCategories.RemoveRange(db.ChannelCategories.Where(c => c.ServerId == serverId));
        db.MemberRoles.RemoveRange(db.MemberRoles.Where(m => m.ServerId == serverId));
        db.ServerRoles.RemoveRange(db.ServerRoles.Where(m => m.ServerId == serverId));
        db.ServerInvites.RemoveRange(db.ServerInvites.Where(m => m.ServerId == serverId));
        db.ServerBans.RemoveRange(db.ServerBans.Where(m => m.ServerId == serverId));
        db.ServerMembers.RemoveRange(db.ServerMembers.Where(m => m.ServerId == serverId));
        var emojiUrls = await db.ServerEmojis.Where(e => e.ServerId == serverId).Select(e => e.Url).ToListAsync();   // v5.7
        db.ServerEmojis.RemoveRange(db.ServerEmojis.Where(e => e.ServerId == serverId));
        db.AuditEntries.RemoveRange(db.AuditEntries.Where(e => e.ServerId == serverId));
        db.Servers.Remove(s);
        await db.SaveChangesAsync();
        Controllers.EmojiController.DeleteFiles(cfg, emojiUrls);
        PublicServer.Forget(serverId);   // v7.30: o servidor geral foi encerrado
        await DeleteChannelContent(channelIds);   // mensagens e arquivos do servidor também vão embora
    }

    /// <summary>Apaga mensagens, anexos (inclusive os arquivos), reações, leituras, acessos e convites dos canais.</summary>
    public async Task DeleteChannelContent(IReadOnlyCollection<int> channelIds)
    {
        if (channelIds.Count == 0) return;
        var ids = channelIds.ToList();
        var msgIds = db.Messages.Where(m => ids.Contains(m.ChannelId)).Select(m => m.Id);
        var stored = await db.Attachments.Where(a => a.Scope == "c" && msgIds.Contains(a.MessageId)).Select(a => a.StoredName).ToListAsync();
        await db.MessageReactions.Where(r => r.Scope == "c" && msgIds.Contains(r.MessageId)).ExecuteDeleteAsync();
        await db.Attachments.Where(a => a.Scope == "c" && msgIds.Contains(a.MessageId)).ExecuteDeleteAsync();
        await db.Messages.Where(m => ids.Contains(m.ChannelId)).ExecuteDeleteAsync();
        await db.ChannelReadStates.Where(r => ids.Contains(r.ChannelId)).ExecuteDeleteAsync();
        await db.ChannelAccesses.Where(a => ids.Contains(a.ChannelId)).ExecuteDeleteAsync();
        PermCache.Bump();   // v6.18
        await db.ServerInvites.Where(i => i.ChannelId != null && ids.Contains(i.ChannelId.Value)).ExecuteDeleteAsync();
        await db.Webhooks.Where(w => ids.Contains(w.ChannelId)).ExecuteDeleteAsync();
        await db.TvConfigs.Where(t => ids.Contains(t.ChannelId)).ExecuteDeleteAsync();   // v6.23   // v5.7: integrações do canal
        foreach (var id in ids) OutgoingBots.SetChannel(id, false);
        DeleteFiles(stored);
    }

    /// <summary>Apaga os arquivos do disco (depois que o banco já não aponta mais para eles).</summary>
    public void DeleteFiles(IEnumerable<string> storedNames)
    {
        var root = Path.GetFullPath(cfg["Storage:Root"] ?? "Uploads");
        foreach (var name in storedNames)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Contains('/') || name.Contains('\\') || name.Contains("..")) continue;
            try { File.Delete(Path.Combine(root, name)); } catch { }
            R2Store.QueueDelete(name);   // v7.57
        }
    }
}
