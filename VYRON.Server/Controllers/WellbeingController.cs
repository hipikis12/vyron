using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Dtos;
using Vyron.Server.Hubs;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v6.3 passo 4 — Acolhimento: contatos de apoio (públicos) e o botão "Estou preocupado com essa pessoa",
/// que manda um recado gentil para a pessoa sem dizer quem pediu. Não é denúncia e não pune ninguém.
/// </summary>
[ApiController, Route("api/wellbeing")]
public sealed class WellbeingController(AppDbContext db, IHubContext<ChatHub> hub, ILogger<WellbeingController> log) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet("resources"), AllowAnonymous, DisableRateLimiting]
    public IActionResult Resources() => Ok(SupportCare.Resources.Select(r => new { name = r.Name, phone = r.Phone, url = r.Url, detail = r.Detail }));

    [HttpPost("concern"), Authorize, EnableRateLimiting("report")]
    public async Task<IActionResult> Concern(ConcernRequest r)
    {
        if (r.UserId == Uid) return BadRequest("Esse botão é para outra pessoa. Se você não estiver bem, ligue 188 (CVV, grátis, 24 h) — tem gente pronta para te ouvir.");
        var target = await db.Users.AsNoTracking().Where(u => u.Id == r.UserId && !u.Disabled).Select(u => new { u.Id, u.Username }).FirstOrDefaultAsync();
        if (target == null) return NotFound("Pessoa não encontrada.");
        // só quem convive com a pessoa: um servidor em comum ou uma conversa direta (evita usar o botão para incomodar desconhecidos)
        var mine = db.ServerMembers.Where(m => m.UserId == Uid).Select(m => m.ServerId);
        bool shared = await db.ServerMembers.AnyAsync(m => m.UserId == r.UserId && mine.Contains(m.ServerId))
            || await db.DirectConversations.AnyAsync(c => (c.User1Id == Uid && c.User2Id == r.UserId) || (c.User2Id == Uid && c.User1Id == r.UserId));
        if (!shared) return BadRequest("Você só pode usar isso com pessoas de um servidor em comum ou de uma conversa sua.");
        // mesma pessoa pedindo de novo em 24 h, ou a pessoa já recebeu um recado há pouco: responde igual (não revela nada)
        if (SupportCare.ConcernAllowed(Uid, r.UserId)) await SupportCare.Notice(hub, db, r.UserId, "concern");
        log.LogInformation("Apoio: pedido de cuidado para {Target}", r.UserId);
        return Ok(new
        {
            message = $"Pronto. Mandamos um recado de apoio para {target.Username}, sem dizer quem pediu. Uma mensagem sua também pode fazer diferença. " +
                      "Se achar que a pessoa corre perigo agora, ligue 192 (SAMU) ou 190."
        });
    }
}
