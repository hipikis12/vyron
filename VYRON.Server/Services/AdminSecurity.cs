using System.Collections.Concurrent;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Models;

namespace Vyron.Server.Services;

/// <summary>
/// v6.2 — Proteção do painel /admin:
///  • Ser administrador não basta: o painel abre "bloqueado" e pede a senha de novo (e o código do app autenticador,
///    se a verificação em duas etapas estiver ligada). Desbloqueado vale 30 min sem uso, só naquela sessão (aparelho).
///  • 5 tentativas erradas bloqueiam o desbloqueio por 15 min (além do limite por IP).
///  • Opcional: só alguns IPs/redes podem usar o painel (Security:AdminAllowedIps, ex.: ["189.40.0.0/16"]).
///  • Tudo que muda algo pelo painel fica registrado (quem, o quê, quando, rede).
/// </summary>
public static class AdminGate
{
    public static readonly TimeSpan UnlockFor = TimeSpan.FromMinutes(30);
    public const int MaxFails = 5;
    public static readonly TimeSpan FailLockout = TimeSpan.FromMinutes(15);

    public static bool RequireUnlock(IConfiguration cfg) => cfg.GetValue<bool?>("Security:AdminRequireUnlock") ?? true;

    /// <summary>null = pode; senão a resposta de recusa (403 sem ser admin / IP fora da lista; 428 painel bloqueado).</summary>
    /// <param name="areas">v6.3: funções que podem (qualquer uma). Vazio = qualquer pessoa da equipe.</param>
    public static async Task<ObjectResult?> Deny(HttpContext http, AppDbContext db, IConfiguration cfg, int uid, params string[] areas)
    {
        var roles = await SiteAdmins.RolesAsync(db, cfg, uid);
        if (roles.Count == 0) return new ObjectResult("Só a equipe do VYRON.") { StatusCode = 403 };
        if (areas.Length > 0 && !areas.Any(roles.Contains)) return new ObjectResult("A sua função na equipe não dá acesso a isto.") { StatusCode = 403 };
        if (!IpAllowed(cfg, http.Connection.RemoteIpAddress)) return new ObjectResult("O painel não pode ser usado desta rede (lista de IPs permitidos).") { StatusCode = 403 };
        if (!RequireUnlock(cfg)) return null;
        var sid = Sessions.Sid(http.User);
        if (sid == null) return new ObjectResult("Entre de novo para usar o painel (sessão antiga).") { StatusCode = 428 };
        var until = await db.UserSessions.AsNoTracking().Where(x => x.Id == sid && x.RevokedAt == null).Select(x => x.AdminUntil).FirstOrDefaultAsync();
        if (until == null || until <= DateTime.UtcNow) return new ObjectResult("Painel bloqueado: confirme a sua senha para continuar.") { StatusCode = 428 };
        // em uso: renova os 30 min (grava no máximo a cada 5 min)
        if (until.Value - DateTime.UtcNow < UnlockFor - TimeSpan.FromMinutes(5)) await Sessions.SetAdminUntil(db, sid, DateTime.UtcNow + UnlockFor);
        return null;
    }

    public static bool IpAllowed(IConfiguration cfg, IPAddress? ip)
    {
        var list = cfg.GetSection("Security:AdminAllowedIps").Get<string[]>() ?? Array.Empty<string>();
        if (list.Length == 0) return true;
        if (ip == null) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        return list.Any(c => InCidr(ip, c.Trim()));
    }

    static bool InCidr(IPAddress ip, string cidr)
    {
        var parts = cidr.Split('/');
        if (!IPAddress.TryParse(parts[0], out var net)) return false;
        if (net.IsIPv4MappedToIPv6) net = net.MapToIPv4();
        if (net.AddressFamily != ip.AddressFamily) return false;
        var a = ip.GetAddressBytes(); var b = net.GetAddressBytes();
        int bits = parts.Length > 1 && int.TryParse(parts[1], out var n) ? n : a.Length * 8;
        for (int i = 0; i < a.Length && bits > 0; i++, bits -= 8)
        {
            int mask = bits >= 8 ? 0xFF : (0xFF << (8 - bits)) & 0xFF;
            if ((a[i] & mask) != (b[i] & mask)) return false;
        }
        return true;
    }

    public static async Task Audit(AppDbContext db, HttpContext http, int adminId, string action, string detail = "")
    {
        db.AdminAudit.Add(new AdminAuditEntry
        {
            AdminUserId = adminId, Action = action.Length > 120 ? action[..120] : action, Detail = detail.Length > 400 ? detail[..400] : detail,
            IpPrefix = Sessions.IpPrefix(http.Connection.RemoteIpAddress)
        });
        try { await db.SaveChangesAsync(); } catch { }
    }
}

/// <summary>v6.2: grava no registro do admin toda ação do painel que muda algo (POST/PUT/PATCH/DELETE que deu certo).</summary>
public sealed class AdminAuditFilter(AppDbContext db) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext ctx, ActionExecutionDelegate next)
    {
        var done = await next();
        var http = ctx.HttpContext;
        if (HttpMethods.IsGet(http.Request.Method) || done.Exception != null) return;
        int status = done.Result is IStatusCodeActionResult r ? r.StatusCode ?? 200 : 200;
        if (status >= 400) return;
        if (!int.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid)) return;
        var args = string.Join(", ", ctx.ActionArguments.Where(a => a.Value is int or long or string or bool).Select(a => $"{a.Key}={a.Value}"));
        await AdminGate.Audit(db, http, uid, $"{http.Request.Method} {http.Request.Path}", args);
    }
}

/// <summary>v6.2: códigos de 6 dígitos do app autenticador (TOTP, RFC 6238 — Google Authenticator, Microsoft Authenticator, Authy...).</summary>
public static class Totp
{
    const string B32 = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    static readonly ConcurrentDictionary<int, long> LastStep = new();   // o mesmo código não vale duas vezes

    public static string NewSecret() => Base32(RandomNumberGenerator.GetBytes(20));

    public static string Base32(byte[] data)
    {
        var sb = new StringBuilder(); int buffer = 0, bits = 0;
        foreach (var b in data) { buffer = (buffer << 8) | b; bits += 8; while (bits >= 5) { sb.Append(B32[(buffer >> (bits - 5)) & 31]); bits -= 5; } }
        if (bits > 0) sb.Append(B32[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    static byte[] FromBase32(string s)
    {
        s = s.Trim().TrimEnd('=').Replace(" ", "").ToUpperInvariant();
        var bytes = new List<byte>(); int buffer = 0, bits = 0;
        foreach (var ch in s) { int v = B32.IndexOf(ch); if (v < 0) throw new FormatException(); buffer = (buffer << 5) | v; bits += 5; if (bits >= 8) { bytes.Add((byte)(buffer >> (bits - 8))); bits -= 8; } }
        return bytes.ToArray();
    }

    public static string Code(string secret, long step)
    {
        var msg = BitConverter.GetBytes(step); if (BitConverter.IsLittleEndian) Array.Reverse(msg);
        using var h = new HMACSHA1(FromBase32(secret));
        var hash = h.ComputeHash(msg);
        int o = hash[^1] & 0x0F;
        int bin = ((hash[o] & 0x7F) << 24) | (hash[o + 1] << 16) | (hash[o + 2] << 8) | hash[o + 3];
        return (bin % 1_000_000).ToString("D6");
    }

    /// <summary>Confere o código (aceita 30 s antes/depois por diferença de relógio) e não aceita repetir o último.</summary>
    public static bool Verify(int userId, string secret, string? code)
    {
        code = new string((code ?? "").Where(char.IsDigit).ToArray());
        if (code.Length != 6) return false;
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;
        for (long s = now - 1; s <= now + 1; s++)
        {
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(secret, s)), Encoding.ASCII.GetBytes(code))) continue;
            if (LastStep.TryGetValue(userId, out var last) && s <= last) return false;
            LastStep[userId] = s;
            return true;
        }
        return false;
    }

    public static string Uri(string issuer, string account, string secret) =>
        $"otpauth://totp/{System.Uri.EscapeDataString(issuer)}:{System.Uri.EscapeDataString(account)}?secret={secret}&issuer={System.Uri.EscapeDataString(issuer)}&digits=6&period=30";
}
