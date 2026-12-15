using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Models;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>v7.16 — Manda o link "confirme o seu e-mail" (código aleatório de 256 bits; no banco só o hash; vale 48 h).</summary>
public sealed class EmailConfirmations(AppDbContext db, Mailer mail, EmailRules rules, IConfiguration cfg, ILogger<EmailConfirmations> log)
{
    public static readonly TimeSpan Valid = TimeSpan.FromHours(48);
    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    public bool CanSend => mail.Configured && rules.Current.SendConfirmation;

    /// <summary>false = não mandou (sem e-mail, já confirmado, envio desligado ou limite de 3 por hora).</summary>
    public async Task<bool> Send(User u, string publicUrl)
    {
        if (!CanSend || string.IsNullOrEmpty(u.Email) || u.EmailConfirmedAt != null) return false;
        var since = DateTime.UtcNow.AddHours(-1);
        if (await db.EmailTokens.CountAsync(x => x.UserId == u.Id && x.CreatedAt > since) >= 3) return false;
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        db.EmailTokens.Add(new EmailToken { UserId = u.Id, Email = u.Email, TokenHash = Hash(token), ExpiresAt = DateTime.UtcNow + Valid });
        await db.SaveChangesAsync();
        var link = publicUrl.TrimEnd('/') + "/app/#confirmar=" + token;
        var (text, html) = Mailer.Template("Confirme o seu e-mail",
            $"Olá, {u.Username}!\nFalta só confirmar que este e-mail é seu. Assim você consegue recuperar a conta se esquecer a senha. O link vale por 48 horas.",
            "Confirmar e-mail", link,
            "Não criou uma conta no VYRON? É só ignorar este e-mail.");
        mail.SendInBackground(u.Email, "VYRON — confirme o seu e-mail", text, html);
        log.LogInformation("Confirmação de e-mail enviada para a conta {User}", u.Id);
        return true;
    }

    public string PublicUrl(HttpRequest req) => (cfg["App:PublicUrl"] is { Length: > 0 } u ? u : $"{req.Scheme}://{req.Host}").TrimEnd('/');
}

[ApiController]
public sealed class EmailController(AppDbContext db, EmailConfirmations conf, EmailChecker checker, EmailRules rules, Mailer mail, IConfiguration cfg) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    public sealed record ConfirmRequest(string? Token);

    /// <summary>Mandar o link de novo (para o e-mail atual da conta).</summary>
    [Authorize, HttpPost("api/auth/email/resend"), EnableRateLimiting("forgot")]
    public async Task<IActionResult> Resend()
    {
        var u = await db.Users.FindAsync(Uid); if (u == null) return Unauthorized();
        if (string.IsNullOrEmpty(u.Email)) return BadRequest("A sua conta ainda não tem e-mail.");
        if (u.EmailConfirmedAt != null) return Ok(new { message = "O seu e-mail já está confirmado." });
        if (!conf.CanSend) return StatusCode(503, "O envio de e-mail não está disponível agora.");
        if (!await conf.Send(u, conf.PublicUrl(Request))) return StatusCode(429, "Já mandamos alguns links agora há pouco. Confira a caixa de entrada e o spam, ou tente daqui a uma hora.");
        return Ok(new { message = "Mandamos um link para " + Mask(u.Email) + ". Confira a caixa de entrada e o spam." });
    }

    /// <summary>Link do e-mail (/app/#confirmar=...). Funciona com ou sem login (o link já diz qual conta).</summary>
    [AllowAnonymous, HttpPost("api/auth/email/confirm"), EnableRateLimiting("auth")]
    public async Task<IActionResult> Confirm(ConfirmRequest r)
    {
        var token = (r.Token ?? "").Trim();
        if (token.Length is < 20 or > 100) return BadRequest("Link inválido.");
        var h = EmailConfirmations.Hash(token);
        var t = await db.EmailTokens.FirstOrDefaultAsync(x => x.TokenHash == h);
        if (t == null || t.UsedAt != null || t.ExpiresAt < DateTime.UtcNow) return BadRequest("Este link venceu ou já foi usado. Entre no VYRON e peça um novo em Configurações › Minha conta.");
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == t.UserId && !x.Disabled);
        if (u == null || u.Email != t.Email) return BadRequest("Este link é de um e-mail que não está mais na conta. Peça um novo em Configurações › Minha conta.");
        t.UsedAt = DateTime.UtcNow;
        u.EmailConfirmedAt ??= DateTime.UtcNow; u.EmailIssue = "";
        await db.SaveChangesAsync();
        return Ok(new { message = "E-mail confirmado! Obrigado.", username = u.Username });
    }

    public static string Mask(string email)
    {
        var at = email.IndexOf('@'); if (at <= 0) return email;
        var local = email[..at];
        return (local.Length <= 2 ? local[..1] + "•" : local[..2] + new string('•', Math.Min(6, local.Length - 2))) + email[at..];
    }

    // ── painel › 📧 E-mails (Moderação ou Suporte técnico) ──
    async Task<ObjectResult?> AdminDeny() => await AdminGate.Deny(HttpContext, db, cfg, Uid, new[] { StaffRole.Mod, StaffRole.Tech });

    [Authorize, HttpGet("api/admin/emails"), EnableRateLimiting("admin")]
    public async Task<IActionResult> AdminList([FromQuery] string? filter, [FromQuery] string? q, [FromQuery] int skip = 0)
    {
        if (await AdminDeny() is { } d) return d;
        var users = db.Users.AsNoTracking().Where(u => !u.Disabled && !u.Username.StartsWith("excluido_"));
        var week = DateTime.UtcNow.AddDays(-7);
        var stats = new
        {
            total = await users.CountAsync(), withEmail = await users.CountAsync(u => u.Email != null), confirmed = await users.CountAsync(u => u.EmailConfirmedAt != null),
            problems = await users.CountAsync(u => u.EmailIssue != ""), noEmail = await users.CountAsync(u => u.Email == null),
            newWeek = await users.CountAsync(u => u.CreatedAt >= week), newWeekConfirmed = await users.CountAsync(u => u.CreatedAt >= week && u.EmailConfirmedAt != null)
        };
        var list = filter switch
        {
            "unconfirmed" => users.Where(u => u.Email != null && u.EmailConfirmedAt == null),
            "noemail" => users.Where(u => u.Email == null),
            "all" => users,
            _ => users.Where(u => u.EmailIssue != "")
        };
        var s = (q ?? "").Trim().ToLowerInvariant();
        if (s.Length > 0) list = list.Where(u => u.Username.ToLower().Contains(s) || (u.Email != null && u.Email.Contains(s)));
        var count = await list.CountAsync();
        var rows = await list.OrderByDescending(u => u.CreatedAt).Skip(Math.Max(0, skip)).Take(50)
            .Select(u => new { u.Id, u.Username, u.Email, u.CreatedAt, u.LastLoginAt, confirmed = u.EmailConfirmedAt != null, issue = u.EmailIssue }).ToListAsync();
        return Ok(new { stats, count, rows = rows.Select(x => new { x.Id, x.Username, x.Email, x.CreatedAt, x.LastLoginAt, x.confirmed, x.issue, issueLabel = EmailChecker.Labels.GetValueOrDefault(x.issue, "") }),
            settings = rules.Current, mailConfigured = mail.Configured });
    }

    /// <summary>Confere todos os e-mails cadastrados (formato, digitação, descartável, domínio) e marca os com problema.</summary>
    [Authorize, HttpPost("api/admin/emails/scan"), EnableRateLimiting("admin"), TypeFilter(typeof(AdminAuditFilter))]
    public async Task<IActionResult> Scan()
    {
        if (await AdminDeny() is { } d) return d;
        var all = await db.Users.Where(u => u.Email != null && !u.Disabled).ToListAsync();
        // um teste de DNS por domínio (no máximo 8 ao mesmo tempo)
        var domains = all.Select(u => u.Email![(u.Email!.LastIndexOf('@') + 1)..]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        using (var gate = new SemaphoreSlim(8))
            await Task.WhenAll(domains.Select(async dm => { await gate.WaitAsync(); try { await checker.DomainReceivesMail(dm); } finally { gate.Release(); } }));
        int found = 0, cleared = 0;
        foreach (var u in all)
        {
            var issue = SecurityPolicy.EmailProblem(u.Email, out var n) != null ? EmailChecker.Syntax : (await checker.Check(n, forSignup: false)).Issue;
            if (u.EmailConfirmedAt != null && issue == EmailChecker.NoDomain) issue = "";   // já confirmou: o e-mail chegou
            if (issue != u.EmailIssue) { if (issue.Length > 0) found++; else cleared++; u.EmailIssue = issue; }
        }
        await db.SaveChangesAsync();
        return Ok(new { checkedCount = all.Count, domains = domains.Count, problems = all.Count(u => u.EmailIssue != ""), found, cleared });
    }

    [Authorize, HttpPost("api/admin/emails/{id:int}/resend"), EnableRateLimiting("admin"), TypeFilter(typeof(AdminAuditFilter))]
    public async Task<IActionResult> AdminResend(int id)
    {
        if (await AdminDeny() is { } d) return d;
        var u = await db.Users.FindAsync(id); if (u == null) return NotFound("Conta não encontrada.");
        if (!conf.CanSend) return StatusCode(503, "O envio de e-mail não está configurado ou está desligado.");
        return await conf.Send(u, conf.PublicUrl(Request)) ? Ok(new { ok = true }) : Conflict("Não mandamos: a conta não tem e-mail, já confirmou ou recebeu 3 links na última hora.");
    }

    /// <summary>Tirar a marca de problema (a equipe conferiu e o e-mail está certo).</summary>
    [Authorize, HttpPost("api/admin/emails/{id:int}/ok"), EnableRateLimiting("admin"), TypeFilter(typeof(AdminAuditFilter))]
    public async Task<IActionResult> AdminOk(int id)
    {
        if (await AdminDeny() is { } d) return d;
        var n = await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailIssue, ""));
        return n == 0 ? NotFound("Conta não encontrada.") : Ok(new { ok = true });
    }

    [Authorize, HttpPut("api/admin/emails/settings"), EnableRateLimiting("admin"), TypeFilter(typeof(AdminAuditFilter))]
    public async Task<IActionResult> AdminSettings(EmailRules.Values v)
    {
        if (await AdminDeny() is { } d) return d;
        return Ok(rules.Save(v));
    }
}
