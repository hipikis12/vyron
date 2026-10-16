using Microsoft.AspNetCore.SignalR;
using Vyron.Server.Controllers;
using Vyron.Server.Data;
using Vyron.Server.Hubs;
using Vyron.Server.Models;

namespace Vyron.Server.Services;

/// <summary>
/// v5.7 — Publica no canal uma mensagem vinda de um webhook (aviso de outro sistema) ou da resposta de um bot.
/// A mensagem fica com UserId = 0 e o nome do bot; ela NÃO dispara outros bots (evita bot respondendo bot sem fim).
/// </summary>
public sealed class WebhookPoster(AppDbContext db, IHubContext<ChatHub> hub, IServiceProvider sp, ILogger<WebhookPoster> log)
{
    public const int MaxContent = 4000;

    public static string CleanName(string? name, string fallback)
    {
        var n = new string((name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (n.Length == 0) n = (fallback ?? "").Trim();
        if (n.Length == 0) n = "Bot";
        return n.Length > 40 ? n[..40] : n;
    }

    public async Task<ChatController.MessageDto?> Post(Webhook w, string content, string? username)
    {
        var text = (content ?? "").Replace("\0", "").Trim();
        if (text.Length == 0) return null;
        if (text.Length > MaxContent) text = text[..(MaxContent - 1)] + "…";
        var m = new Message
        {
            ChannelId = w.ChannelId, UserId = 0, Type = "Text", Content = text,
            WebhookId = w.Id, BotName = CleanName(username, w.Name)
        };
        db.Messages.Add(m);
        var tracked = db.Webhooks.Local.FirstOrDefault(x => x.Id == w.Id) ?? db.Webhooks.Attach(w).Entity;
        tracked.LastUsedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();

        // reaproveita o mesmo formato e os mesmos avisos (não lidas, @menções) das mensagens normais
        var chat = ActivatorUtilities.CreateInstance<ChatController>(sp);
        var dto = await chat.Dto(m);
        await hub.Clients.Group($"channel:{w.ChannelId}").SendAsync("MessageCreated", dto);
        try { await chat.NotifyActivity(w.ChannelId, m); }
        catch (Exception ex) { log.LogInformation("Webhook {Hook}: aviso de atividade falhou: {Error}", w.Id, ex.Message); }
        return dto;
    }
}
