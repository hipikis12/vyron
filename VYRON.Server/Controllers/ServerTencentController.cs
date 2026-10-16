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
/// v6.0 — Servidor com o Tencent (TRTC) do próprio dono: as salas de voz desse servidor rodam 100% no Tencent,
/// com o SDKAppID e a chave do dono (ele paga os minutos). Funciona em todos os apps (o servidor entrega o passe
/// já assinado com a chave do dono); a configuração fica só na versão web (Configurações do servidor → Tencent próprio).
/// A chave secreta é guardada cifrada e nunca volta para nenhum app.
/// </summary>
[Authorize, ApiController, Route("api/servers/{serverId:int}/tencent")]
public sealed class ServerTencentController(AppDbContext db, PlanConfig plans, SecretBox box, AuditLog audit, IHubContext<ChatHub> hub,
    ServerPermissionService perms, LiveKitService livekit) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    public sealed record TencentRequest(bool Enabled, long? AppId, string? SecretKey, bool? Strict = null);   // v6.1: Strict = controle avançado de permissões ligado no console

    bool FromWeb => Request.Headers["X-Vyron-Version"].ToString().EndsWith("-web", StringComparison.OrdinalIgnoreCase);

    [HttpGet]
    public async Task<IActionResult> Get(int serverId)
    {
        var s = await db.Servers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == serverId);
        if (s == null) return NotFound();
        if (s.OwnerUserId != Uid) return StatusCode(403, "Só o dono do servidor.");
        var p = plans.Current;
        var until = await db.Users.AsNoTracking().Where(u => u.Id == Uid).Select(u => u.PremiumUntil).FirstOrDefaultAsync();
        double month = 0;
        try
        {
            var prefix = DateTime.UtcNow.ToString("yyyy-MM"); var scope = $"server:{serverId}";
            month = (await db.TrtcUsageDays.AsNoTracking().Where(x => x.Scope == scope && x.Day.StartsWith(prefix)).ToListAsync()).Sum(x => x.AudioMinutes + x.VideoMinutes);
        }
        catch { }
        return Ok(new
        {
            featureOn = p.ServerTencentEnabled, requiresPremium = p.ServerTencentRequiresPremium, ownerPremium = Entitlements.IsPremium(until),
            enabled = s.TencentEnabled, appId = s.TencentAppId, hasKey = !string.IsNullOrEmpty(s.TencentKeyEnc), updatedAt = s.TencentUpdatedAt,
            monthMinutes = Math.Round(month), tier = p.ServerTencent, strict = s.TencentStrict
        });
    }

    [HttpPut, EnableRateLimiting("upload")]
    public async Task<IActionResult> Put(int serverId, [FromBody] TencentRequest req)
    {
        if (!FromWeb) return BadRequest("Configure o Tencent próprio pela versão web (Configurações do servidor).");
        var s = await db.Servers.FirstOrDefaultAsync(x => x.Id == serverId);
        if (s == null) return NotFound();
        if (s.OwnerUserId != Uid) return StatusCode(403, "Só o dono do servidor.");
        var p = plans.Current;
        if (!p.ServerTencentEnabled) return BadRequest("Servidores com Tencent próprio estão desligados no momento.");
        if (p.ServerTencentRequiresPremium && req.Enabled)
        {
            var until = await db.Users.AsNoTracking().Where(u => u.Id == Uid).Select(u => u.PremiumUntil).FirstOrDefaultAsync();
            if (!Entitlements.IsPremium(until)) return StatusCode(402, "Usar o Tencent próprio no servidor é do Premium. Assine pelo 💎 na barra de servidores.");
        }
        if (req.AppId is long a && (a < 1_000_000 || a > uint.MaxValue)) return BadRequest("SDKAppID inválido (é o número do aplicativo no console do TRTC).");
        var key = (req.SecretKey ?? "").Trim();
        if (key.Length > 0 && (key.Length < 16 || key.Length > 128 || key.Any(char.IsWhiteSpace))) return BadRequest("Chave secreta (SDKSecretKey) inválida.");
        if (req.AppId != null) s.TencentAppId = req.AppId;
        if (key.Length > 0) s.TencentKeyEnc = box.Protect(key);
        if (req.Enabled && (s.TencentAppId == null || string.IsNullOrEmpty(s.TencentKeyEnc))) return BadRequest("Informe o SDKAppID e a chave secreta antes de ligar.");
        bool was = s.TencentEnabled, wasStrict = s.TencentStrict;
        s.TencentEnabled = req.Enabled; s.TencentUpdatedAt = DateTime.UtcNow;
        if (req.Strict is bool st) s.TencentStrict = st;
        await db.SaveChangesAsync();
        await audit.Add(serverId, Uid, req.Enabled ? "Ligou o Tencent próprio" : "Desligou o Tencent próprio", null,
            $"SDKAppID {s.TencentAppId}" + (s.TencentStrict ? " • permissões protegidas" : ""));
        // v6.1: ligou/desligou as permissões protegidas com gente na sala → todos entram de novo (com ou sem o PrivateMapKey)
        await Apply(serverId, was, s.TencentEnabled, s.TencentEnabled && wasStrict != s.TencentStrict);
        return Ok(new { enabled = s.TencentEnabled, appId = s.TencentAppId, hasKey = !string.IsNullOrEmpty(s.TencentKeyEnc), strict = s.TencentStrict });
    }

    [HttpDelete]
    public async Task<IActionResult> Delete(int serverId)
    {
        var s = await db.Servers.FirstOrDefaultAsync(x => x.Id == serverId);
        if (s == null) return NotFound();
        if (s.OwnerUserId != Uid) return StatusCode(403, "Só o dono do servidor.");
        bool was = s.TencentEnabled;
        s.TencentEnabled = false; s.TencentAppId = null; s.TencentKeyEnc = null; s.TencentStrict = false; s.TencentUpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await audit.Add(serverId, Uid, "Removeu o Tencent próprio");
        await Apply(serverId, was, false);
        return NoContent();
    }

    /// <summary>Salas com gente agora trocam de servidor de voz (os apps reconectam sozinhos).</summary>
    async Task Apply(int serverId, bool was, bool now, bool reconnect = false)
    {
        await TencentServers.Refresh(db, plans.Current.ServerTencentEnabled);
        if (was == now && !reconnect) return;
        var channels = await db.Channels.AsNoTracking().Where(c => c.ServerId == serverId && c.Type == "Voice").Select(c => c.Id).ToListAsync();
        foreach (var ch in channels)
        {
            if (VoiceTracker.ChannelCount(ch) == 0) continue;
            var audience = (await perms.ChannelAudience(ch)).Select(x => x.ToString()).ToList();
            if (!now) VoiceModes.ScheduleBackToAudio(ch, 5);
            // apps antigos trocam pelo aviso de modo; os 6.0+ entram de novo mesmo no mesmo modo (outro app TRTC)
            await hub.Clients.Users(audience).SendAsync("VoiceModeChanged", ch, VoiceModes.Get(ch, livekit.Enabled));
            await hub.Clients.Users(audience).SendAsync("VoiceRefresh", ch);
        }
    }
}
