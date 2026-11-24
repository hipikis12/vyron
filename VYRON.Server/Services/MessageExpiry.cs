using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Hubs;

namespace Vyron.Server.Services;

/// <summary>
/// v5.5 — Mensagens temporárias: a cada 30 s apaga as que venceram (texto, anexos e reações) e avisa quem está
/// com o canal/conversa aberto, do mesmo jeito que "excluir mensagem".
/// </summary>
public sealed class MessageExpiry(IServiceProvider services, ILogger<MessageExpiry> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var _bg = Vyron.Server.Data.DbSetup.Background();   // v7.40: conexões do banco do grupo das tarefas de fundo
        // v5.6.1: uma vez ao iniciar — mensagens e arquivos de canais/servidores excluídos em versões antigas (ficavam no disco)
        try { await Task.Delay(TimeSpan.FromSeconds(20), stop); await CleanOrphans(); }
        catch (TaskCanceledException) { return; }
        catch (Exception ex) { log.LogWarning("Limpeza de mensagens órfãs: {Error}", DbGate.Describe(ex)); }
        var lastRetention = DateTime.MinValue;
        while (!stop.IsCancellationRequested)
        {
            if (DateTime.UtcNow - lastRetention > TimeSpan.FromMinutes(10))   // v6.22: prazo dos arquivos de cada servidor
            {
                lastRetention = DateTime.UtcNow;
                try { using var sc = services.CreateScope(); var n = await FileRules.SweepRetention(sc.ServiceProvider.GetRequiredService<AppDbContext>()); if (n > 0) log.LogInformation("Prazo dos arquivos: {Count} arquivo(s) vão sumir", n); }
                catch (Exception ex) { log.LogWarning("Prazo dos arquivos: {Error}", DbGate.Describe(ex)); }
            }
            try { await Sweep(); } catch (Exception ex) { log.LogWarning("Mensagens temporárias: {Error}", DbGate.Describe(ex)); }
            try { await Task.Delay(TimeSpan.FromSeconds(30), stop); } catch (TaskCanceledException) { break; }
        }
    }

    async Task CleanOrphans()
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var gone = await db.Messages.AsNoTracking().Where(m => !db.Channels.Any(c => c.Id == m.ChannelId)).Select(m => m.ChannelId).Distinct().ToListAsync();
        if (gone.Count == 0) return;
        await scope.ServiceProvider.GetRequiredService<Membership>().DeleteChannelContent(gone);
        log.LogInformation("Limpeza: conteúdo de {Count} canais excluídos foi apagado", gone.Count);
    }

    static async Task<bool> TrySave(AppDbContext db)
    {
        try { await db.SaveChangesAsync(); return true; }
        catch (DbUpdateConcurrencyException) { db.ChangeTracker.Clear(); return false; }
    }

    async Task Sweep()
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var extras = scope.ServiceProvider.GetRequiredService<MessageExtras>();
        var hub = scope.ServiceProvider.GetRequiredService<IHubContext<ChatHub>>();
        var now = DateTime.UtcNow;

        var channel = await db.Messages.Where(m => m.ExpiresAt != null && m.ExpiresAt <= now).OrderBy(m => m.Id).Take(500).ToListAsync();
        if (channel.Count > 0)
        {
            // v5.7: a mensagem que abriu um tópico venceu → as respostas do tópico vão junto
            var roots = channel.Where(m => m.ThreadId == null).Select(m => m.Id).ToList();
            var known = channel.Select(m => m.Id).ToHashSet();
            if (roots.Count > 0)
                channel.AddRange((await db.Messages.Where(m => m.ThreadId != null && roots.Contains(m.ThreadId.Value)).ToListAsync()).Where(m => !known.Contains(m.Id)));
            var ids = channel.Select(m => m.Id).ToList();
            var files = await db.Attachments.Where(a => a.Scope == "c" && ids.Contains(a.MessageId)).ToListAsync();
            db.Attachments.RemoveRange(files);
            db.MessageReactions.RemoveRange(db.MessageReactions.Where(x => x.Scope == "c" && ids.Contains(x.MessageId)));
            db.VoiceListens.RemoveRange(db.VoiceListens.Where(x => x.Scope == "c" && ids.Contains(x.MessageId)));   // v6.21
            var fileIds = files.Select(f => f.Id).ToList(); db.FileDownloads.RemoveRange(db.FileDownloads.Where(x => fileIds.Contains(x.AttachmentId)));   // v6.22
            db.Messages.RemoveRange(channel);
            if (!await TrySave(db)) return;   // alguém excluiu/editou ao mesmo tempo: tenta de novo na próxima volta
            foreach (var f in files) extras.DeleteStored(f.StoredName);   // arquivos só depois de apagar do banco
            foreach (var m in channel)
            {
                await hub.Clients.Group($"channel:{m.ChannelId}").SendAsync("MessageDeleted", m.ChannelId, m.Id);
                if (m.PinnedAt != null) await hub.Clients.Group($"channel:{m.ChannelId}").SendAsync("PinsChanged", m.ChannelId);
            }
            // v5.7: respostas de tópico que venceram (com o tópico ainda existindo) → atualiza o "N respostas"
            var deleted = ids.ToHashSet();
            foreach (var g in channel.Where(m => m.ThreadId is long t && !deleted.Contains(t)).GroupBy(m => (m.ChannelId, Root: m.ThreadId!.Value)))
            {
                var rest = await db.Messages.AsNoTracking().Where(m => m.ThreadId == g.Key.Root).Select(m => m.CreatedAt).ToListAsync();
                await hub.Clients.Group($"channel:{g.Key.ChannelId}").SendAsync("ThreadUpdated", g.Key.ChannelId, g.Key.Root, rest.Count, rest.Count > 0 ? rest.Max() : (DateTime?)null);
            }
        }

        var direct = await db.DirectMessages.Where(m => m.ExpiresAt != null && m.ExpiresAt <= now).OrderBy(m => m.Id).Take(500).ToListAsync();
        if (direct.Count > 0)
        {
            var ids = direct.Select(m => m.Id).ToList();
            var files = await db.Attachments.Where(a => a.Scope == "d" && ids.Contains(a.MessageId)).ToListAsync();
            db.Attachments.RemoveRange(files);
            db.MessageReactions.RemoveRange(db.MessageReactions.Where(x => x.Scope == "d" && ids.Contains(x.MessageId)));
            db.VoiceListens.RemoveRange(db.VoiceListens.Where(x => x.Scope == "d" && ids.Contains(x.MessageId)));   // v6.21
            var fileIds = files.Select(f => f.Id).ToList(); db.FileDownloads.RemoveRange(db.FileDownloads.Where(x => fileIds.Contains(x.AttachmentId)));   // v6.22
            db.DirectMessages.RemoveRange(direct);
            if (!await TrySave(db)) return;
            foreach (var f in files) extras.DeleteStored(f.StoredName);
            foreach (var m in direct)
            {
                await hub.Clients.Group($"dm:{m.ConversationId}").SendAsync("DirectMessageDeleted", m.ConversationId, m.Id);
                if (m.PinnedAt != null) await hub.Clients.Group($"dm:{m.ConversationId}").SendAsync("DirectPinsChanged", m.ConversationId);
            }
        }
    }
}
