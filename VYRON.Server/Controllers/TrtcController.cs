using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

[Authorize, ApiController, Route("api/trtc")]
public sealed class TrtcController(AppDbContext db, IConfiguration cfg, TrtcUserSigService sig, ServerPermissionService perms, LiveKitService livekit, PlanConfig plans, SecretBox box) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet("channels/{channelId:int}/session")]
    public async Task<IActionResult> VoiceSession(int channelId)
    {
        // v5.6: com versão mínima configurada, apps antigos (que só conhecem esta rota) recebem o aviso para atualizar
        var min = cfg["Clients:MinVersion"] ?? "";
        if (min.Length > 0 && Version.TryParse(min, out var need) && !(Version.TryParse(Request.Headers["X-Vyron-Version"].ToString().Split('+', '-')[0], out var have) && have >= need))
            return StatusCode(426, $"Seu VYRON está desatualizado. Atualize para a versão {min} ou mais nova.");
        var channel = await db.Channels.SingleOrDefaultAsync(c => c.Id == channelId);
        if (channel is null) return NotFound("Canal não encontrado.");
        if (!string.Equals(channel.Type, "Voice", StringComparison.OrdinalIgnoreCase)) return BadRequest("Este não é um canal de voz.");
        if (!await perms.CanAccessChannel(channelId, Uid)) return Forbid();
        var user = await db.Users.FindAsync(Uid); if (user is null) return Unauthorized();
        try
        {
            // Faixa positiva e estável; o mesmo channelId sempre produz a mesma sala TRTC.
            uint roomId = checked((uint)(100000 + channel.Id));
            string trtcUserId = TrtcId(user.Id, user.Username);
            // v5.0: só apps antigos (v4.x) usam esta rota → a sala fica no Tencent para todo mundo se ouvir
            var creds = await TrtcCreds.For(db, box, plans, sig, cfg, channel.ServerId, trtcUserId, roomId, TrtcPrivilege.All);   // v6.0: servidor com Tencent próprio
            if (creds.Strict) return StatusCode(426, TrtcCreds.OldAppMessage);   // v6.1: rota dos apps antigos (sem PrivateMapKey)
            if (creds.Own) TencentServers.Mark(channelId, channel.ServerId);
            else if (livekit.Enabled) await Vyron.Server.Hubs.VoiceModes.PinLegacy(channelId);
            return Ok(new { sdkAppId = creds.AppId, roomId, userId = trtcUserId, userSig = creds.Sig, channelId, channelName = channel.Name });
        }
        catch (Exception ex) { return ApiErrors.Unavailable(this, ex, "trtc:sessao"); }   // v7.40: detalhe só nos relatórios
    }
    [HttpGet("direct/{conversationId:long}/session")]
    public async Task<IActionResult> DirectSession(long conversationId)
    {
        var c = await db.DirectConversations.SingleOrDefaultAsync(x => x.Id == conversationId && (x.User1Id == Uid || x.User2Id == Uid));
        if (c is null) return Forbid();
        var user = await db.Users.FindAsync(Uid); if (user is null) return Unauthorized();
        try
        {
            uint roomId = checked((uint)(500000000 + (conversationId % 400000000)));
            string trtcUserId = TrtcId(user.Id, user.Username);
            // v6.1: com o controle avançado ligado, a chamada leva o PrivateMapKey (só desta sala; na DM tudo liberado, como antes)
            var creds = await TrtcCreds.For(db, box, plans, sig, cfg, null, trtcUserId, roomId, TrtcPrivilege.All);
            if (creds.Strict && !TrtcCreds.ClientKnowsKey(Request)) return StatusCode(426, TrtcCreds.OldAppMessage);
            return Ok(new { sdkAppId = creds.AppId, roomId, userId = trtcUserId, userSig = creds.Sig, channelId = -(int)Math.Min(conversationId, int.MaxValue), channelName = "DM", privateMapKey = creds.Key });
        }
        catch (Exception ex) { return ApiErrors.Unavailable(this, ex, "trtc:sessao"); }   // v7.40: detalhe só nos relatórios
    }

    /// <summary>v3.5: o TRTC só aceita [A-Za-z0-9_-] e até 32 caracteres no userId.</summary>
    internal static string TrtcId(int id, string username)
    {
        var id2 = $"u{id}_{System.Text.RegularExpressions.Regex.Replace(username, "[^A-Za-z0-9_-]", "-")}";
        return id2.Length > 32 ? id2[..32] : id2;
    }
}
