using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Models;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v7.15 — Steam (fase 1): conectar (entrar pela Steam), escolher o que aparece no perfil, atualizar e desconectar
/// (apaga tudo). Painel: ligar/desligar (função "Suporte técnico").
/// </summary>
[Authorize, ApiController]
public sealed class SteamController(AppDbContext db, SteamService steam, SteamConfig conf, IConfiguration cfg) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    string PublicUrl => (cfg["App:PublicUrl"] is { Length: > 0 } a ? a : $"{Request.Scheme}://{Request.Host}").TrimEnd('/');
    string ReturnTo(string nonce) => PublicUrl + "/api/steam/callback?n=" + nonce;

    public sealed record PrefsRequest(bool Card, bool Games, bool Achievements, bool NowPlaying, bool Hours, bool Ranking = true);   // v7.16: Ranking = participar dos rankings dos servidores

    static object Prefs(int p) => new { card = (p & SteamService.PCard) != 0, games = (p & SteamService.PGames) != 0, achievements = (p & SteamService.PAch) != 0, nowPlaying = (p & SteamService.PNow) != 0, hours = (p & SteamService.PHours) != 0, ranking = (p & SteamService.POptOutRanking) == 0 };

    [HttpGet("api/steam/me")]
    public async Task<IActionResult> Me()
    {
        if (!steam.Active) return Ok(new { enabled = false });
        var l = await db.SteamLinks.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == Uid);
        return Ok(new
        {
            enabled = true, linked = l != null,
            prefs = Prefs(l?.Prefs ?? SteamService.DefaultPrefs),
            card = steam.Card(l, self: true), problem = l?.LastError ?? "", linkedAt = l?.LinkedAt, refreshedAt = l?.RefreshedAt
        });
    }

    /// <summary>Começa o "Entrar com a Steam": devolve o endereço da Steam (a página ou o app abre).</summary>
    [HttpPost("api/steam/start"), EnableRateLimiting("steam")]
    public IActionResult Start()
    {
        if (!steam.Active) return Conflict("A integração com a Steam está desligada.");
        var n = steam.NewNonce(Uid);
        return Ok(new { url = steam.LoginUrl(ReturnTo(n), PublicUrl + "/") });
    }

    /// <summary>Volta da Steam (no navegador). Confere a resposta com a Steam e liga a conta de quem começou.</summary>
    [AllowAnonymous, HttpGet("api/steam/callback"), EnableRateLimiting("steam")]
    public async Task<IActionResult> Callback([FromQuery] string? n)
    {
        IActionResult Done(string r) => Redirect("/app/steam/?r=" + r);
        if (!steam.Active) return Done("off");
        var nonce = (n ?? "").Trim();
        var uid = steam.TakeNonce(nonce);
        if (uid == null) return Done("expirou");
        if (Request.Query["openid.mode"] == "cancel") return Done("cancelou");
        var sid = await steam.VerifyAsync(Request.Query, ReturnTo(nonce));
        if (sid == null) return Done("invalido");
        if (!await db.Users.AnyAsync(u => u.Id == uid && !u.Disabled)) return Done("invalido");
        if (await db.SteamLinks.AnyAsync(x => x.SteamId == sid && x.UserId != uid)) return Done("em-uso");
        var l = await db.SteamLinks.FirstOrDefaultAsync(x => x.UserId == uid);
        if (l == null) { l = new SteamLink { UserId = uid.Value, Prefs = SteamService.DefaultPrefs }; db.SteamLinks.Add(l); }
        else if (l.SteamId != sid) { l.GamesJson = "[]"; l.RareJson = ""; l.RefreshedAt = null; l.LinkedAt = DateTime.UtcNow; }
        l.SteamId = sid;
        try { await steam.RefreshFull(l, db); } catch { }
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { return Done("em-uso"); }   // a mesma conta da Steam ligada ao mesmo tempo em outra conta
        return Done(l.IsPublic && l.LastError.Length == 0 ? "ok" : "privado");
    }

    [HttpPut("api/steam/prefs"), EnableRateLimiting("write")]
    public async Task<IActionResult> SavePrefs(PrefsRequest r)
    {
        var l = await db.SteamLinks.FirstOrDefaultAsync(x => x.UserId == Uid);
        if (l == null) return NotFound("Conecte a Steam primeiro.");
        l.Prefs = (r.Card ? SteamService.PCard : 0) | (r.Games ? SteamService.PGames : 0) | (r.Achievements ? SteamService.PAch : 0) | (r.NowPlaying ? SteamService.PNow : 0) | (r.Hours ? SteamService.PHours : 0) | (r.Ranking ? 0 : SteamService.POptOutRanking);
        await db.SaveChangesAsync();
        return Ok(new { prefs = Prefs(l.Prefs) });
    }

    /// <summary>Ler de novo agora (no máximo a cada 10 minutos).</summary>
    [HttpPost("api/steam/refresh"), EnableRateLimiting("steam")]
    public async Task<IActionResult> Refresh()
    {
        if (!steam.Active) return Conflict("A integração com a Steam está desligada.");
        var l = await db.SteamLinks.FirstOrDefaultAsync(x => x.UserId == Uid);
        if (l == null) return NotFound("Conecte a Steam primeiro.");
        if (l.RefreshedAt is DateTime at && DateTime.UtcNow - at < TimeSpan.FromMinutes(10))
            return StatusCode(429, "Atualizado há pouco. Tente de novo em alguns minutos.");
        await steam.RefreshFull(l, db);
        await db.SaveChangesAsync();
        return Ok(new { card = steam.Card(l, self: true), problem = l.LastError, refreshedAt = l.RefreshedAt });
    }

    /// <summary>Desconectar: apaga do VYRON tudo o que veio da Steam.</summary>
    [HttpDelete("api/steam"), EnableRateLimiting("write")]
    public async Task<IActionResult> Disconnect()
    {
        await db.SteamLinks.Where(x => x.UserId == Uid).ExecuteDeleteAsync();
        await db.SteamStats.Where(x => x.UserId == Uid).ExecuteDeleteAsync();   // v7.16: horas e conquistas da temporada/semana
        return Ok(new { ok = true });
    }

    // ── painel ──
    async Task<ObjectResult?> AdminDeny() => await AdminGate.Deny(HttpContext, db, cfg, Uid, new[] { StaffRole.Tech });

    [HttpGet("api/admin/steam"), EnableRateLimiting("admin")]
    public async Task<IActionResult> AdminGet()
    {
        if (await AdminDeny() is { } d) return d;
        var day = DateTime.UtcNow.AddDays(-1);
        return Ok(new
        {
            settings = conf.Current, hasKey = steam.HasKey, active = steam.Active,
            linked = await db.SteamLinks.CountAsync(), updated24h = await db.SteamLinks.CountAsync(x => x.RefreshedAt >= day),
            privateProfiles = await db.SteamLinks.CountAsync(x => !x.IsPublic), callsToday = steam.CallsToday, lastError = steam.LastError,
            publicUrl = cfg["App:PublicUrl"] ?? ""
        });
    }

    [HttpPut("api/admin/steam"), EnableRateLimiting("admin"), TypeFilter(typeof(AdminAuditFilter))]
    public async Task<IActionResult> AdminSave(SteamConfig.Values v)
    {
        if (await AdminDeny() is { } d) return d;
        return Ok(new { settings = conf.Save(v), active = steam.Active, hasKey = steam.HasKey });
    }
}
