using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Hubs;
using Vyron.Server.Models;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v6.4 — "Esqueci a senha" por e-mail.
///  • Pedir: sempre responde a mesma coisa (não revela se o e-mail tem conta). Link com código aleatório de 256 bits;
///    no banco fica só o hash (SHA-256). Vale 30 minutos e uma vez só. No máximo 3 pedidos por conta por hora.
///  • Trocar: senha nova com as mesmas regras do cadastro; derruba todas as sessões, desfaz bloqueios de tentativas
///    e manda um e-mail avisando que a senha mudou.
/// </summary>
[ApiController, Route("api/auth"), AllowAnonymous]
public sealed class PasswordResetController(AppDbContext db, Mailer mail, IConfiguration cfg, IHubContext<ChatHub> hub, ILogger<PasswordResetController> log) : ControllerBase
{
    public sealed record ForgotRequest(string? Email);
    public sealed record ResetRequest(string? Token, string? Password);
    static readonly TimeSpan Valid = TimeSpan.FromMinutes(30);
    const string Same = "Se esse e-mail estiver cadastrado, enviamos um link para criar uma senha nova. Confira a caixa de entrada e o spam (vale por 30 minutos).";

    static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    string PublicUrl => (cfg["App:PublicUrl"] is { Length: > 0 } u ? u : $"{Request.Scheme}://{Request.Host}").TrimEnd('/');

    [HttpGet("forgot/available"), DisableRateLimiting]
    public IActionResult Available() => Ok(new { available = mail.Configured });

    [HttpPost("forgot"), EnableRateLimiting("forgot")]
    public async Task<IActionResult> Forgot(ForgotRequest r)
    {
        if (!mail.Configured) return StatusCode(503, "O envio de e-mail ainda não está configurado neste servidor. Peça para a administração gerar uma senha temporária.");
        if (SecurityPolicy.EmailProblem(r.Email, out var email) is string) return Ok(new { message = Same });   // mesmo texto: não ajuda a descobrir contas
        var u = await db.Users.FirstOrDefaultAsync(x => x.Email == email && !x.Disabled);
        if (u != null)
        {
            var since = DateTime.UtcNow.AddHours(-1);
            if (await db.PasswordResets.CountAsync(x => x.UserId == u.Id && x.CreatedAt > since) < 3)
            {
                var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
                db.PasswordResets.Add(new PasswordReset { UserId = u.Id, TokenHash = Hash(token), ExpiresAt = DateTime.UtcNow + Valid, IpPrefix = Sessions.IpPrefix(HttpContext.Connection.RemoteIpAddress) });
                await db.SaveChangesAsync();
                var link = PublicUrl + "/app/#reset=" + token;
                var (text, html) = Mailer.Template("Criar uma senha nova",
                    $"Olá, {u.Username}!\nRecebemos um pedido para trocar a senha da sua conta do VYRON. O link vale por 30 minutos e funciona uma vez só.",
                    "Criar senha nova", link,
                    "Não foi você? É só ignorar este e-mail: a sua senha continua a mesma. Nunca peça nem passe este link para ninguém.");
                mail.SendInBackground(u.Email!, "VYRON — criar uma senha nova", text, html);
                log.LogInformation("Esqueci a senha: link enviado para a conta {User}", u.Id);
            }
            else log.LogWarning("Esqueci a senha: limite de pedidos da conta {User}", u.Id);
        }
        return Ok(new { message = Same });
    }

    [HttpPost("reset"), EnableRateLimiting("forgot")]
    public async Task<IActionResult> Reset(ResetRequest r)
    {
        var token = (r.Token ?? "").Trim();
        if (token.Length is < 20 or > 100) return BadRequest("Link inválido. Peça um novo em \"Esqueci a senha\".");
        var h = Hash(token);
        var pr = await db.PasswordResets.FirstOrDefaultAsync(x => x.TokenHash == h);
        if (pr == null || pr.UsedAt != null || pr.ExpiresAt < DateTime.UtcNow) return BadRequest("Este link venceu ou já foi usado. Peça um novo em \"Esqueci a senha\".");
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == pr.UserId && !x.Disabled);
        if (u == null) return BadRequest("Este link venceu ou já foi usado.");
        if (SecurityPolicy.PasswordProblem(r.Password, u.Username) is string pw) return BadRequest(pw);
        u.PasswordHash = BCrypt.Net.BCrypt.HashPassword(r.Password, SecurityPolicy.BcryptWorkFactor);
        u.PasswordChangedAt = DateTime.UtcNow; u.TokenVersion++; u.FailedLogins = 0; u.LockoutUntil = null;
        pr.UsedAt = DateTime.UtcNow;
        // os outros links ainda abertos dessa conta deixam de valer
        foreach (var other in await db.PasswordResets.Where(x => x.UserId == u.Id && x.UsedAt == null && x.Id != pr.Id).ToListAsync()) other.UsedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await Sessions.RevokeAll(db, u.Id);
        SecurityPolicy.Forget(u.Id);
        try { await hub.Clients.Group($"user:{u.Id}").SendAsync("SessionRevoked"); } catch { }
        ChatHub.AbortUser(u.Id);
        log.LogInformation("Esqueci a senha: senha trocada na conta {User}", u.Id);
        if (!string.IsNullOrEmpty(u.Email))
        {
            var (text, html) = Mailer.Template("Sua senha foi alterada",
                $"Olá, {u.Username}! A senha da sua conta do VYRON acabou de ser trocada pelo link de \"esqueci a senha\". Todos os aparelhos foram desconectados.",
                null, null, "Não foi você? Peça um link novo em \"Esqueci a senha\" agora mesmo e avise a administração do VYRON.");
            mail.SendInBackground(u.Email, "VYRON — sua senha foi alterada", text, html);
        }
        return Ok(new { message = "Senha nova criada! Entre com ela." });
    }
}
