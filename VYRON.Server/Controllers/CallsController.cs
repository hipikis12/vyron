using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v7.42: a central de chamadas sem o tempo real aberto — o app Android com o app fechado (aviso de chamada na tela
/// bloqueada) confirma "tocando no celular" e recusa direto daqui; o navegador recusa pelo aviso do Web Push.
/// "Testar chamada" faz o seu celular tocar como uma ligação de verdade.
/// </summary>
[Authorize, ApiController, Route("api/calls"), EnableRateLimiting("write")]
public sealed class CallsController(CallCenter calls, AppDbContext db) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    public sealed record DeviceRequest(string? Device);
    static readonly ConcurrentDictionary<int, DateTime> LastTest = new();

    static string Dev(DeviceRequest? r) => r?.Device is "android" or "web" or "pc" ? r.Device : "android";
    static bool ValidId(string id) => id.Length is >= 8 and <= 32 && id.All(Uri.IsHexDigit);

    [HttpPost("{callId}/ringing")]
    public async Task<IActionResult> Ringing(string callId, DeviceRequest? r)
    {
        if (!ValidId(callId)) return BadRequest();
        await calls.Ringing(Uid, "rest:" + Dev(r), callId, Dev(r));
        return Ok();
    }

    [HttpPost("{callId}/decline")]
    public async Task<IActionResult> Decline(string callId, DeviceRequest? r)
    {
        if (!ValidId(callId)) return BadRequest();
        await calls.Decline(Uid, "rest:" + Dev(r), callId, Dev(r));
        return Ok();
    }

    /// <summary>O seu celular toca em alguns segundos (dá tempo de bloquear a tela). Uma vez a cada 30 s.</summary>
    [HttpPost("test")]
    public async Task<IActionResult> Test([FromQuery] int delay = 8)
    {
        var now = DateTime.UtcNow;
        if (LastTest.TryGetValue(Uid, out var last) && (now - last).TotalSeconds < 30) return StatusCode(429, "Espere alguns segundos para testar de novo.");
        bool app = await db.PushSubs.AsNoTracking().AnyAsync(x => x.UserId == Uid && x.Endpoint.StartsWith(PushSender.AppPrefix));
        if (!app) return Ok(new { sent = false, reason = "Este celular ainda não está recebendo avisos do VYRON. Ligue os avisos em Configurações › Notificações e som." });
        LastTest[Uid] = now;
        if (LastTest.Count > 50000) LastTest.Clear();
        calls.TestCall(Uid, "", delay);
        return Ok(new { sent = true, delay = Math.Clamp(delay, 0, 30) });
    }
}
