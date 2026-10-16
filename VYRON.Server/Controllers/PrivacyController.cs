using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v6.3 — "Ocultar meu IP nas chamadas de DM" agora é do plano e fica salvo na conta (vale no app e na web, e o servidor confere).
/// Sem o plano: responde 402 com o aviso — o app/web mostram a explicação e o botão do Premium antes de ligar.
/// </summary>
[Authorize, ApiController, Route("api/me/privacy")]
public sealed class PrivacyController(AppDbContext db, Entitlements ents, IConfiguration cfg) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public sealed record PrivacyRequest(bool HideIp);

    [HttpGet]
    public async Task<IActionResult> Get()
    {
        var e = await ents.For(Uid);
        var on = await db.Users.AsNoTracking().Where(u => u.Id == Uid).Select(u => u.HideIp).FirstOrDefaultAsync();
        return Ok(new { hideIp = on && e.HideIp, allowed = e.HideIp, plansOn = e.PlansOn, relayAvailable = IpGuard.TurnConfigured(cfg) });
    }

    [HttpPut]
    public async Task<IActionResult> Put(PrivacyRequest r)
    {
        var e = await ents.For(Uid);
        if (r.HideIp && !e.HideIp)
            return StatusCode(402, "Ocultar o seu IP em todas as chamadas de DM é um recurso do plano Premium. Com quem não é seu amigo, o seu IP já fica oculto de graça.");
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == Uid); if (u == null) return Unauthorized();
        u.HideIp = r.HideIp; await db.SaveChangesAsync();
        IpGuard.Forget(Uid);
        return Ok(new { hideIp = u.HideIp, allowed = e.HideIp, relayAvailable = IpGuard.TurnConfigured(cfg) });
    }
}
