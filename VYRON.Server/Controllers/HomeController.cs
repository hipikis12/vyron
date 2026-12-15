using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Hubs;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v6.97 — Tela de Início: "o que aconteceu" nos seus servidores.
///  • GET /api/home/feed → { messages, voice }
///    messages: a última mensagem de cada canal de texto que VOCÊ pode ver (até 20 canais, últimos 14 dias), com quem
///              mandou, um trecho curto e se ainda não foi lida; nada de quem você bloqueou.
///    voice:    salas de voz com gente agora (só as que você pode ver), com até 5 pessoas.
/// Mesma regra de acesso do /api/unread e do /api/servers/{id}/voice (canal privado só para quem tem acesso).
/// </summary>
[Authorize, ApiController, Route("api/home")]
public sealed class HomeController(AppDbContext db, ServerPermissionService perms) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    static string Preview(string type, string content) => type switch
    {
        "Image" => "📷 imagem", "Video" => "🎬 vídeo", "File" => "📎 " + Cut(content, 60), "Voice" => "🎤 mensagem de áudio", "Pin" => "fixou uma mensagem",
        _ => Cut(content.Replace('\n', ' '), 140)
    };
    static string Cut(string s, int max) => s.Length > max ? s[..max] + "…" : s;

    [HttpGet("feed")]
    public async Task<IActionResult> Feed()
    {
        var since = DateTime.UtcNow.AddDays(-14);
        var now = DateTime.UtcNow;
        var mems = await db.ServerMembers.AsNoTracking().Where(x => x.UserId == Uid).ToListAsync();
        var serverIds = mems.Select(m => m.ServerId).ToList();
        var servers = await db.Servers.AsNoTracking().Where(s => serverIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => new { s.Name, s.IconUrl });
        var textCh = new Dictionary<int, (int ServerId, string Name)>();
        var voiceCh = new Dictionary<int, (int ServerId, string Name)>();
        foreach (var ms in mems)
        {
            var elevated = ServerPermissionService.AtLeast(ms.Role, "Moderator") || await perms.Has(ms.ServerId, Uid, Perm.ManageChannels);
            var chans = await db.Channels.AsNoTracking()
                .Where(c => c.ServerId == ms.ServerId && (!c.IsPrivate || elevated || db.ChannelAccesses.Any(a => a.ChannelId == c.Id && a.UserId == Uid)))
                .Select(c => new { c.Id, c.Name, c.Type }).ToListAsync();
            foreach (var c in chans)
            {
                if (c.Type == "Voice") voiceCh[c.Id] = (ms.ServerId, c.Name);
                else if (c.Type == "Text") textCh[c.Id] = (ms.ServerId, c.Name);
            }
        }

        // última mensagem de cada canal (só as de cima, não as de dentro de tópicos)
        var ids = textCh.Keys.ToList();
        var blocked = await db.UserBlocks.AsNoTracking().Where(b => b.BlockerUserId == Uid).Select(b => b.BlockedUserId).ToListAsync();
        var lastIds = await db.Messages.AsNoTracking()
            .Where(m => ids.Contains(m.ChannelId) && m.ThreadId == null && m.CreatedAt >= since && (m.ExpiresAt == null || m.ExpiresAt > now) && !blocked.Contains(m.UserId))
            .GroupBy(m => m.ChannelId).Select(g => g.Max(m => m.Id)).ToListAsync();
        var lasts = await db.Messages.AsNoTracking().Where(m => lastIds.Contains(m.Id)).OrderByDescending(m => m.Id).Take(20).ToListAsync();
        var uids = lasts.Select(m => m.UserId).Where(u => u > 0).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => uids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);
        var profs = await db.UserProfiles.AsNoTracking().Where(p => uids.Contains(p.UserId)).ToDictionaryAsync(p => p.UserId, p => new { p.DisplayName, p.AvatarUrl });
        var hookIds = lasts.Where(m => m.WebhookId != null).Select(m => m.WebhookId!.Value).Distinct().ToList();
        var hooks = await db.Webhooks.AsNoTracking().Where(w => hookIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Name);
        var chIds = lasts.Select(m => m.ChannelId).ToList();
        var reads = await db.ChannelReadStates.AsNoTracking().Where(r => r.UserId == Uid && chIds.Contains(r.ChannelId)).ToDictionaryAsync(r => r.ChannelId, r => r.LastReadMessageId);

        var messages = lasts.Select(m =>
        {
            var (sid, cname) = textCh[m.ChannelId];
            servers.TryGetValue(sid, out var s);
            profs.TryGetValue(m.UserId, out var p);
            var name = m.WebhookId is int h && hooks.TryGetValue(h, out var hn) ? hn
                : !string.IsNullOrWhiteSpace(p?.DisplayName) ? p!.DisplayName : users.GetValueOrDefault(m.UserId, "alguém");
            return new
            {
                ServerId = sid, ServerName = s?.Name ?? "", ServerIcon = s?.IconUrl ?? "", ChannelId = m.ChannelId, ChannelName = cname,
                MessageId = m.Id, UserId = m.UserId, DisplayName = name, AvatarUrl = m.WebhookId == null ? p?.AvatarUrl ?? "" : "",
                Preview = Preview(m.Type, m.Content), At = m.CreatedAt, Mine = m.UserId == Uid,
                Unread = m.UserId != Uid && m.Id > reads.GetValueOrDefault(m.ChannelId, long.MaxValue)
            };
        }).ToList();

        // salas de voz com gente agora
        var voice = serverIds.SelectMany(VoiceTracker.InServer)
            .Where(v => voiceCh.ContainsKey(v.ChannelId))
            .GroupBy(v => v.ChannelId)
            .Select(g =>
            {
                var (sid, cname) = voiceCh[g.Key];
                servers.TryGetValue(sid, out var s);
                var people = g.GroupBy(v => v.UserId).Select(x => x.Last()).ToList();
                return new
                {
                    ServerId = sid, ServerName = s?.Name ?? "", ServerIcon = s?.IconUrl ?? "", ChannelId = g.Key, ChannelName = cname,
                    Count = people.Count, Video = people.Any(x => x.Video || x.Streaming),
                    People = people.Take(5).Select(x => new { x.UserId, x.Name, x.AvatarUrl })
                };
            })
            .OrderByDescending(x => x.Count).Take(10).ToList();

        return Ok(new { messages, voice });
    }
}
