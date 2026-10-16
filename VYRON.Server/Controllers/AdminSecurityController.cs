using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Dtos;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v6.2 — Desbloqueio do painel admin (senha + código), verificação em duas etapas do administrador e registro do painel.
/// Estas rotas funcionam com o painel bloqueado (é por elas que ele é desbloqueado); o resto de /api/admin exige o desbloqueio.
/// </summary>
[Authorize, ApiController, Route("api/admin"), EnableRateLimiting("admin")]
public sealed class AdminSecurityController(AppDbContext db, IConfiguration cfg, SecretBox box, ILogger<AdminSecurityController> log) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    string? Sid => Sessions.Sid(User);

    [HttpGet("lock")]
    public async Task<IActionResult> Status()
    {
        if (!await SiteAdmins.IsAsync(db, cfg, Uid)) return StatusCode(403, "Só administradores do site.");
        var u = await db.Users.AsNoTracking().Where(x => x.Id == Uid).Select(x => new { x.TotpEnabled, x.AdminLockoutUntil }).FirstAsync();
        DateTime? until = Sid == null ? null : await db.UserSessions.AsNoTracking().Where(x => x.Id == Sid && x.RevokedAt == null).Select(x => x.AdminUntil).FirstOrDefaultAsync();
        bool unlocked = !AdminGate.RequireUnlock(cfg) || (until != null && until > DateTime.UtcNow);
        return Ok(new
        {
            unlocked, until, requireUnlock = AdminGate.RequireUnlock(cfg), totpEnabled = u.TotpEnabled, legacySession = Sid == null,
            ipAllowed = AdminGate.IpAllowed(cfg, HttpContext.Connection.RemoteIpAddress), minutes = (int)AdminGate.UnlockFor.TotalMinutes,
            lockedOutUntil = u.AdminLockoutUntil > DateTime.UtcNow ? u.AdminLockoutUntil : null,
            roles = await SiteAdmins.RolesAsync(db, cfg, Uid)   // v6.3: o painel mostra só as áreas da função
        });
    }

    [HttpPost("unlock"), EnableRateLimiting("unlock")]
    public async Task<IActionResult> Unlock(AdminUnlockRequest r)
    {
        if (!await SiteAdmins.IsAsync(db, cfg, Uid)) return StatusCode(403, "Só administradores do site.");
        if (!AdminGate.IpAllowed(cfg, HttpContext.Connection.RemoteIpAddress)) return StatusCode(403, "O painel não pode ser usado desta rede.");
        if (Sid is not string sid) return StatusCode(428, "Saia e entre de novo para usar o painel (sessão antiga, de antes da versão 6.2).");
        var u = await db.Users.FirstAsync(x => x.Id == Uid);
        if (u.AdminLockoutUntil is DateTime lo && lo > DateTime.UtcNow)
            return StatusCode(429, $"Muitas tentativas erradas. Tente de novo depois das {lo.ToLocalTime():HH:mm}.");
        bool ok = BCrypt.Net.BCrypt.Verify(r.Password ?? "", u.PasswordHash);
        if (ok && u.TotpEnabled)
        {
            var secret = box.Unprotect(u.TotpSecretEnc);
            if (string.IsNullOrEmpty(r.Code)) return StatusCode(401, "Digite o código de 6 dígitos do app autenticador.");
            ok = secret != null && Totp.Verify(u.Id, secret, r.Code);
        }
        if (!ok)
        {
            u.FailedAdminUnlocks++;
            if (u.FailedAdminUnlocks >= AdminGate.MaxFails) { u.AdminLockoutUntil = DateTime.UtcNow + AdminGate.FailLockout; u.FailedAdminUnlocks = 0; log.LogWarning("Painel admin: desbloqueio bloqueado por tentativas (usuário {Uid})", u.Id); }
            await db.SaveChangesAsync();
            await AdminGate.Audit(db, HttpContext, u.Id, "Desbloqueio recusado", "senha ou código errado");
            return StatusCode(401, u.TotpEnabled ? "Senha ou código incorretos." : "Senha incorreta.");
        }
        u.FailedAdminUnlocks = 0; u.AdminLockoutUntil = null;
        await db.SaveChangesAsync();
        var until = DateTime.UtcNow + AdminGate.UnlockFor;
        await Sessions.SetAdminUntil(db, sid, until);
        await AdminGate.Audit(db, HttpContext, u.Id, "Painel desbloqueado", u.TotpEnabled ? "senha + código" : "senha");
        return Ok(new { unlocked = true, until });
    }

    [HttpPost("lock")]
    public async Task<IActionResult> Lock()
    {
        if (Sid is string sid) await Sessions.SetAdminUntil(db, sid, null);
        return NoContent();
    }

    // ── verificação em duas etapas do administrador ────────────
    async Task<ObjectResult?> Gate(params string[] areas) => await AdminGate.Deny(HttpContext, db, cfg, Uid, areas);

    /// <summary>Gera a chave nova (ainda desligada até confirmar um código).</summary>
    [HttpPost("2fa/setup")]
    public async Task<IActionResult> Setup()
    {
        if (await Gate() is { } deny) return deny;
        var u = await db.Users.FirstAsync(x => x.Id == Uid);
        if (u.TotpEnabled) return BadRequest("A verificação em duas etapas já está ligada.");
        var secret = Totp.NewSecret();
        u.TotpSecretEnc = box.Protect(secret);
        await db.SaveChangesAsync();
        return Ok(new { secret, uri = Totp.Uri("VYRON", u.Username, secret) });
    }

    [HttpPost("2fa/enable")]
    public async Task<IActionResult> Enable(TotpCodeRequest r)
    {
        if (await Gate() is { } deny) return deny;
        var u = await db.Users.FirstAsync(x => x.Id == Uid);
        var secret = box.Unprotect(u.TotpSecretEnc);
        if (secret == null) return BadRequest("Gere a chave primeiro.");
        if (!Totp.Verify(u.Id, secret, r.Code)) return BadRequest("Código incorreto. Confira se o relógio do celular está certo.");
        u.TotpEnabled = true; await db.SaveChangesAsync();
        await AdminGate.Audit(db, HttpContext, u.Id, "Ligou a verificação em duas etapas");
        return Ok(new { totpEnabled = true });
    }

    [HttpPost("2fa/disable")]
    public async Task<IActionResult> Disable(TotpCodeRequest r)
    {
        if (await Gate() is { } deny) return deny;
        var u = await db.Users.FirstAsync(x => x.Id == Uid);
        var secret = box.Unprotect(u.TotpSecretEnc);
        if (!u.TotpEnabled || secret == null) return BadRequest("A verificação em duas etapas não está ligada.");
        if (!Totp.Verify(u.Id, secret, r.Code)) return BadRequest("Código incorreto.");
        u.TotpEnabled = false; u.TotpSecretEnc = null; await db.SaveChangesAsync();
        await AdminGate.Audit(db, HttpContext, u.Id, "Desligou a verificação em duas etapas");
        return Ok(new { totpEnabled = false });
    }

    /// <summary>Registro do painel (últimas 300 ações).</summary>
    [HttpGet("audit")]
    public async Task<IActionResult> AuditLog()
    {
        if (await Gate(StaffRole.Owner) is { } deny) return deny;   // v6.3: só o dono
        var rows = await db.AdminAudit.AsNoTracking().OrderByDescending(x => x.Id).Take(300).ToListAsync();
        var ids = rows.Select(x => x.AdminUserId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);
        return Ok(rows.Select(x => new { x.Id, x.At, x.AdminUserId, Admin = names.TryGetValue(x.AdminUserId, out var n) ? n : "#" + x.AdminUserId, x.Action, x.Detail, x.IpPrefix }));
    }
}
