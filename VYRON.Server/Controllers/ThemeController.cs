using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Hubs;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v6.1 — Visual Premium (cores e fonte do app e da web). O tema fica salvo na conta e vale em todo lugar;
/// sem o plano ele continua guardado, mas não é aplicado (volta quando o Premium voltar).
/// </summary>
[Authorize, ApiController, Route("api/me/theme")]
public sealed class ThemeController(AppDbContext db, Entitlements ents, IHubContext<ChatHub> hub, ILogger<ThemeController> log) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    public async Task<IActionResult> Get()
    {
        var e = await ents.For(Uid);
        var json = await db.Users.AsNoTracking().Where(u => u.Id == Uid).Select(u => u.ThemeJson).FirstOrDefaultAsync();
        var saved = ThemeCatalog.Parse(json);
        return Ok(new
        {
            allowed = e.Themes, plansOn = e.PlansOn,
            theme = saved,                         // o que está salvo (para editar)
            active = e.Themes ? saved : null,      // o que deve ser aplicado agora
            presets = ThemeCatalog.Presets, fonts = ThemeCatalog.Fonts
        });
    }

    [HttpPut, EnableRateLimiting("upload")]
    public async Task<IActionResult> Put([FromBody] UserTheme body)
    {
        var e = await ents.For(Uid);
        if (!e.Themes)
            return StatusCode(402, e.PlansOn ? "O visual personalizado é do Premium. Assine pelo 💎 na barra de servidores." : "O visual personalizado está desligado no momento.");
        var theme = ThemeCatalog.Validate(body, out var error);
        if (theme == null) return BadRequest(error);
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == Uid);
        if (user == null) return Unauthorized();
        user.ThemeJson = ThemeCatalog.Serialize(theme);
        await db.SaveChangesAsync();
        log.LogInformation("Usuário {Uid} trocou o visual ({Preset})", Uid, theme.Preset);
        await hub.Clients.User(Uid.ToString()).SendAsync("ThemeChanged");   // outros PCs e abas da web
        return Ok(new { theme, active = theme });
    }

    [HttpDelete]
    public async Task<IActionResult> Delete()
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == Uid);
        if (user == null) return Unauthorized();
        if (user.ThemeJson != null)
        {
            user.ThemeJson = null;
            await db.SaveChangesAsync();
            await hub.Clients.User(Uid.ToString()).SendAsync("ThemeChanged");
        }
        return NoContent();
    }
}
