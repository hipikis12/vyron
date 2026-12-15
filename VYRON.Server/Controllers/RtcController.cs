using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Vyron.Server.Controllers;

/// <summary>
/// v4.1 — Servidores ICE para as chamadas de DM em P2P (WebRTC).
///  • STUN: descobre o endereço público de cada um (gratuito, não passa áudio).
///  • TURN (coturn na própria VPS): só é usado quando a conexão direta não fecha (CGNAT, firewall);
///    aí o áudio passa pela VPS. As credenciais são temporárias (REST API do coturn: use-auth-secret),
///    então não existe senha fixa dentro do app.
/// Configuração (em /etc/vyron.env): Rtc__TurnSecret, Rtc__TurnUrls__0, Rtc__TurnUrls__1 ...
/// v6.5: Rtc__PremiumTurnUrls__N — TURN das VPS de voz "só Premium": vão primeiro na lista de quem é Premium
/// (mesmo segredo; o Grátis usa só os TURN comuns).
/// </summary>
[Authorize, ApiController, Route("api/rtc")]
public sealed class RtcController(IConfiguration cfg, Vyron.Server.Services.Entitlements ents) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet("ice")]
    public async Task<IActionResult> Ice()
    {
        var vip = cfg.GetSection("Rtc:PremiumTurnUrls").Get<string[]>() ?? Array.Empty<string>();
        bool premium = vip.Length > 0 && (await ents.For(Uid)).Premium;
        var ttlHours = Math.Clamp(cfg.GetValue<int?>("Rtc:TurnTtlHours") ?? 12, 1, 48);
        var (servers, relay) = Servers(cfg, Uid.ToString(), premium, ttlHours);
        return Ok(new { iceServers = servers, relayAvailable = relay });
    }

    /// <summary>STUN + TURN com credencial temporária (v6.30: também usado pela câmera do celular no Estúdio).</summary>
    internal static (List<object> Servers, bool Relay) Servers(IConfiguration cfg, string userTag, bool premium, int ttlHours)
    {
        var servers = new List<object>();
        var stun = cfg.GetSection("Rtc:StunUrls").Get<string[]>() ?? Array.Empty<string>();
        if (stun.Length == 0) stun = new[] { "stun:stun.l.google.com:19302", "stun:stun1.l.google.com:19302" };
        servers.Add(new { urls = stun });

        var turn = cfg.GetSection("Rtc:TurnUrls").Get<string[]>() ?? Array.Empty<string>();
        var vip = cfg.GetSection("Rtc:PremiumTurnUrls").Get<string[]>() ?? Array.Empty<string>();
        if (premium && vip.Length > 0) turn = vip.Concat(turn).Distinct().ToArray();
        var secret = cfg["Rtc:TurnSecret"];
        bool relay = turn.Length > 0 && !string.IsNullOrWhiteSpace(secret);
        if (relay)
        {
            var expires = DateTimeOffset.UtcNow.AddHours(ttlHours).ToUnixTimeSeconds();
            var username = $"{expires}:{userTag}";
            using var hmac = new HMACSHA1(Encoding.UTF8.GetBytes(secret!));
            var credential = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(username)));
            servers.Add(new { urls = turn, username, credential });
        }
        return (servers, relay);
    }
}
