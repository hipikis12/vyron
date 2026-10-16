using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Models;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>v6.22 — Inscrever o navegador/celular nas notificações push (avisos de sala de voz com o VYRON fechado).</summary>
[Authorize, ApiController, Route("api/push")]
public sealed class PushController(AppDbContext db, PushSender push) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public sealed record SubKeys(string? P256dh, string? Auth);
    public sealed record SubRequest(string? Endpoint, SubKeys? Keys);
    public sealed record EndpointRequest(string? Endpoint);

    /// <summary>Chave pública VAPID (o navegador precisa dela para se inscrever).</summary>
    [HttpGet("key")] public IActionResult Key() => Ok(new { publicKey = push.PublicKey });

    [HttpPost("subscribe"), EnableRateLimiting("write")]
    public async Task<IActionResult> Subscribe(SubRequest r)
    {
        var ep = (r.Endpoint ?? "").Trim();
        if (!WebPushCrypto.AllowedEndpoint(ep)) return BadRequest("Este navegador usa um serviço de notificações desconhecido.");
        var p = (r.Keys?.P256dh ?? "").Trim(); var a = (r.Keys?.Auth ?? "").Trim();
        try { if (WebPushCrypto.FromB64Url(p).Length != 65 || WebPushCrypto.FromB64Url(a).Length < 16) throw new FormatException(); }
        catch { return BadRequest("Inscrição inválida."); }
        if (await db.PushSubs.CountAsync(s => s.UserId == Uid) >= 10 && !await db.PushSubs.AnyAsync(s => s.Endpoint == ep))
        {
            // mais de 10 aparelhos: sai o mais antigo
            var old = await db.PushSubs.Where(s => s.UserId == Uid).OrderBy(s => s.LastOkAt ?? s.CreatedAt).FirstAsync();
            db.PushSubs.Remove(old);
        }
        var cur = await db.PushSubs.FirstOrDefaultAsync(s => s.Endpoint == ep);
        if (cur == null) db.PushSubs.Add(new PushSub { UserId = Uid, Endpoint = ep, P256dh = p, Auth = a, Agent = Agent() });
        else { cur.UserId = Uid; cur.P256dh = p; cur.Auth = a; cur.Agent = Agent(); }   // mesmo navegador, outra conta: passa para quem entrou agora
        await db.SaveChangesAsync();
        return Ok(new { ok = true });
    }

    [HttpDelete("subscribe")]
    public async Task<IActionResult> Unsubscribe(EndpointRequest r)
    {
        var ep = (r.Endpoint ?? "").Trim();
        await db.PushSubs.Where(s => s.UserId == Uid && s.Endpoint == ep).ExecuteDeleteAsync();
        return NoContent();
    }

    /// <summary>Manda um aviso de teste para os aparelhos da pessoa.</summary>
    [HttpPost("test"), EnableRateLimiting("write")]
    public async Task<IActionResult> Test()
    {
        if (!await db.PushSubs.AnyAsync(s => s.UserId == Uid)) return BadRequest("Nenhum aparelho com notificações ligadas.");
        push.Send([Uid], new { kind = "test", title = "VYRON", body = "As notificações estão funcionando. 🔔" }, "test");
        return Ok(new { ok = true });
    }

    string Agent() { var ua = Request.Headers.UserAgent.ToString(); return ua.Length > 200 ? ua[..200] : ua; }
}
