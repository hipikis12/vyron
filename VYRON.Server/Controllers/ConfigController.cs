using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>v5.10 — Limites e opções que os apps precisam saber antes de enviar (definidos no painel de administração).</summary>
[Authorize, ApiController]
public sealed class ConfigController(SiteConfig site, UsageMonitor usage, Entitlements ents, IConfiguration cfg, SteamService steam) : ControllerBase
{
    /// <summary>v6.2: quem cuida dos dados (LGPD) — os Termos e a tela de cadastro mostram. Público.</summary>
    [AllowAnonymous, HttpGet("api/legal")]
    public IActionResult Legal() => Ok(new
    {
        controller = (cfg["Legal:Controller"] ?? "").Trim(), contactEmail = (cfg["Legal:ContactEmail"] ?? "").Trim(), dpoName = (cfg["Legal:DpoName"] ?? "").Trim(),
        termsVersion = cfg["Legal:TermsVersion"] ?? "", minAge = Math.Clamp(cfg.GetValue<int?>("Security:MinAge") ?? 13, 0, 21),
        requireBirthDate = cfg.GetValue<bool?>("Security:RequireBirthDate") ?? true
    });

    [HttpGet("api/config")]
    public async Task<IActionResult> Get()
    {
        var v = site.Current;
        // v6.0: limite de envio do plano da pessoa (sem passar do teto do painel)
        int uid = int.Parse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value);
        int maxUp = (int)(await ents.MaxUploadBytes(uid) / 1048576);
        return Ok(new { MaxUploadMB = maxUp, v.MaxImageMB, v.MaxEmojiKB, v.VoiceBackend, VideoOnOwnServer = site.VideoOnOwnServer, VideoNow = usage.VideoAllowedOnOwnServer,
            DirectUploadMB = R2Store.Instance is { DirectMin: > 0 } d2 ? (int)Math.Max(1, d2.DirectMin / 1048576) : 0, Feedback = FeedbackSettings.Public(), Steam = steam.Active, NativeVoice = Features.AndroidNativeVoiceOn });   // v7.52: voz nativa do app Android (painel)   // v7.15: Steam ligada no painel   // v6.18: canal "fale com o VYRON" em todos os servidores
    }
}
