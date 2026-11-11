using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Models;

namespace Vyron.Server.Services;

/// <summary>
/// v6.2 — Sessões de login. Cada entrada (app ou navegador) vira uma linha em UserSessions e o token leva o Id dela ("sid").
///  • A pessoa vê onde está conectada e encerra uma sessão só (Configurações › Minha conta › Sessões).
///  • A versão web não guarda o token no navegador: ele fica num cookie HttpOnly (__Host-vyron), Secure e SameSite=Strict —
///    um script injetado não consegue lê-lo. Pedidos que mudam algo precisam do cabeçalho X-Vyron-Version (anti-CSRF).
///  • O painel admin fica "desbloqueado" por sessão (senha + código), não pela conta inteira.
///  • Guardamos só a parte da rede do IP (/24 ou /48) e um resumo do aparelho — o suficiente para reconhecer, sem rastrear (LGPD).
/// </summary>
public static class Sessions
{
    public const string CookieName = "__Host-vyron";
    public const string DevCookieName = "vyron_dev";   // http sem TLS (testes locais): __Host- exige Secure
    public const string CookieAuthItem = "vy.cookieAuth";
    public const string Claim = "vsid";

    /// <summary>Id da sessão do usuário logado (null = token antigo, de antes da v6.2).</summary>
    public static string? Sid(System.Security.Claims.ClaimsPrincipal user) => user.FindFirst(Claim)?.Value;

    static readonly ConcurrentDictionary<string, (bool Active, int UserId, DateTime Loaded, DateTime? AdminUntil)> Cache = new();
    static readonly ConcurrentDictionary<string, DateTime> Touched = new();

    public static string NewId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    public static bool IsWeb(HttpRequest r) => r.Headers["X-Vyron-Version"].ToString().EndsWith("-web", StringComparison.OrdinalIgnoreCase);

    /// <summary>Cria a sessão e devolve o Id (vai no token).</summary>
    public static async Task<UserSession> Create(AppDbContext db, int userId, HttpContext http, TimeSpan lifetime)
    {
        var s = new UserSession
        {
            Id = NewId(), UserId = userId, ExpiresAt = DateTime.UtcNow + lifetime,
            Client = ClientOf(http.Request), Device = DeviceOf(http.Request), IpPrefix = IpPrefix(http.Connection.RemoteIpAddress)
        };
        db.UserSessions.Add(s);
        // Marco Civil (art. 15): IP completo, porta e horário da entrada, guardados 6 meses e separados do resto
        var ip = http.Connection.RemoteIpAddress; if (ip != null && ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        db.AccessLog.Add(new AccessLogEntry { UserId = userId, Ip = ip?.ToString() ?? "", Port = http.Connection.RemotePort, Event = http.Request.Path.Value?.EndsWith("/register") == true ? "cadastro" : "login" });
        await db.SaveChangesAsync();
        return s;
    }

    /// <summary>A sessão do token ainda vale? (cache de 30 s; marca "visto por último" no máximo a cada 5 min)</summary>
    public static async Task<bool> IsActive(AppDbContext db, string sid, int userId)
    {
        bool cached = Cache.TryGetValue(sid, out var c);
        if (!cached || DateTime.UtcNow - c.Loaded > TimeSpan.FromSeconds(30))
        {
            try
            {
                var row = await db.UserSessions.AsNoTracking().Where(x => x.Id == sid).Select(x => new { x.UserId, x.RevokedAt, x.ExpiresAt, x.AdminUntil }).FirstOrDefaultAsync();
                c = (row != null && row.RevokedAt == null && row.ExpiresAt > DateTime.UtcNow, row?.UserId ?? 0, DateTime.UtcNow, row?.AdminUntil);
                Cache[sid] = c;
            }
            catch (Exception e) when (DbGate.IsDbDown(e))
            {
                DbGate.Saw(e);   // v6.17: banco piscou — a sessão continua valendo (a última situação conhecida, ou o token assinado)
                return !cached || (c.Active && c.UserId == userId);
            }
        }
        if (!c.Active || c.UserId != userId) return false;
        if (!Touched.TryGetValue(sid, out var t) || DateTime.UtcNow - t > TimeSpan.FromMinutes(5))
        {
            Touched[sid] = DateTime.UtcNow;
            try { await db.UserSessions.Where(x => x.Id == sid).ExecuteUpdateAsync(u => u.SetProperty(x => x.LastSeenAt, DateTime.UtcNow)); } catch { }
        }
        return true;
    }

    public static void Forget(string sid) { Cache.TryRemove(sid, out _); }
    public static void ForgetUser(int userId) { foreach (var k in Cache.Where(x => x.Value.UserId == userId).Select(x => x.Key).ToList()) Cache.TryRemove(k, out _); }

    public static async Task Revoke(AppDbContext db, string sid)
    {
        await db.UserSessions.Where(x => x.Id == sid && x.RevokedAt == null).ExecuteUpdateAsync(u => u.SetProperty(x => x.RevokedAt, DateTime.UtcNow).SetProperty(x => x.AdminUntil, (DateTime?)null));
        Forget(sid);
        if (!string.IsNullOrEmpty(sid)) await db.PushSubs.Where(p => p.SessionId == sid).ExecuteDeleteAsync();   // v6.82: o app desta sessão para de receber avisos
    }

    public static async Task RevokeAll(AppDbContext db, int userId, string? exceptSid = null)
    {
        await db.UserSessions.Where(x => x.UserId == userId && x.RevokedAt == null && x.Id != (exceptSid ?? ""))
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.RevokedAt, DateTime.UtcNow).SetProperty(x => x.AdminUntil, (DateTime?)null));
        ForgetUser(userId);
        var keep = exceptSid ?? "";
        await db.PushSubs.Where(p => p.UserId == userId && p.SessionId != "" && p.SessionId != keep).ExecuteDeleteAsync();   // v6.82
    }

    // ── cookie da versão web ───────────────────────────────────
    public static void SetCookie(HttpContext http, string token, bool remember, DateTime expires)
    {
        bool secure = http.Request.IsHttps;
        http.Response.Cookies.Append(secure ? CookieName : DevCookieName, token, new CookieOptions
        {
            HttpOnly = true, Secure = secure, SameSite = SameSiteMode.Strict, Path = "/", IsEssential = true,
            Expires = remember ? new DateTimeOffset(expires, TimeSpan.Zero) : null   // sem "manter conectado": some ao fechar o navegador
        });
    }

    public static void ClearCookie(HttpContext http)
    {
        http.Response.Cookies.Delete(CookieName, new CookieOptions { Path = "/", Secure = true, SameSite = SameSiteMode.Strict, HttpOnly = true });
        http.Response.Cookies.Delete(DevCookieName, new CookieOptions { Path = "/", SameSite = SameSiteMode.Strict, HttpOnly = true });
    }

    public static string? ReadCookie(HttpRequest r) =>
        r.Cookies.TryGetValue(CookieName, out var a) && a.Length > 0 ? a : r.Cookies.TryGetValue(DevCookieName, out var b) && b.Length > 0 ? b : null;

    /// <summary>O pedido veio do próprio site? (Origin ausente = não é navegador em outro site)</summary>
    public static bool SameOrigin(HttpRequest r)
    {
        var origin = r.Headers.Origin.ToString();
        if (string.IsNullOrEmpty(origin)) return r.Headers["Sec-Fetch-Site"].ToString() is "" or "same-origin" or "none";
        return Uri.TryCreate(origin, UriKind.Absolute, out var o) && string.Equals(o.Authority, r.Host.Value, StringComparison.OrdinalIgnoreCase);
    }

    // ── descrição do aparelho (sem guardar o User-Agent inteiro) ──
    public static string ClientOf(HttpRequest r)
    {
        var v = r.Headers["X-Vyron-Version"].ToString();
        if (v.EndsWith("-web", StringComparison.OrdinalIgnoreCase)) return "web";
        return v.Length > 0 && v.Length <= 20 ? "app " + v : "app";
    }

    public static string DeviceOf(HttpRequest r)
    {
        var ua = r.Headers.UserAgent.ToString();
        if (!IsWeb(r)) return "VYRON para Windows";
        string browser = ua.Contains("Edg/") ? "Edge" : ua.Contains("OPR/") ? "Opera" : ua.Contains("Firefox/") ? "Firefox" : ua.Contains("Chrome/") ? "Chrome" : ua.Contains("Safari/") ? "Safari" : "Navegador";
        string os = ua.Contains("Windows") ? "Windows" : ua.Contains("Android") ? "Android" : ua.Contains("iPhone") || ua.Contains("iPad") ? "iOS" : ua.Contains("Mac OS") ? "macOS" : ua.Contains("Linux") ? "Linux" : "";
        return os.Length > 0 ? $"{browser} no {os}" : browser;
    }

    /// <summary>Só a parte da rede: 189.40.12.0/24 ou 2804:14c:65::/48.</summary>
    public static string IpPrefix(IPAddress? ip)
    {
        if (ip == null) return "";
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        var b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork) return $"{b[0]}.{b[1]}.{b[2]}.0/24";
        return $"{(b[0] << 8 | b[1]):x}:{(b[2] << 8 | b[3]):x}:{(b[4] << 8 | b[5]):x}::/48";
    }

    // ── painel admin desbloqueado (por sessão) ─────────────────
    public static async Task<bool> AdminUnlocked(AppDbContext db, string? sid)
    {
        if (string.IsNullOrEmpty(sid)) return false;
        var until = await db.UserSessions.AsNoTracking().Where(x => x.Id == sid && x.RevokedAt == null).Select(x => x.AdminUntil).FirstOrDefaultAsync();
        return until != null && until > DateTime.UtcNow;
    }

    public static async Task SetAdminUntil(AppDbContext db, string sid, DateTime? until) =>
        await db.UserSessions.Where(x => x.Id == sid).ExecuteUpdateAsync(u => u.SetProperty(x => x.AdminUntil, until));
}

/// <summary>v6.2: apaga sessões vencidas/encerradas há mais de 30 dias e o registro do admin com mais de 1 ano (guardar só o necessário).</summary>
public sealed class SessionJanitor(IServiceScopeFactory scopes, ILogger<SessionJanitor> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var _bg = Vyron.Server.Data.DbSetup.Background();   // v7.40: conexões do banco do grupo das tarefas de fundo
        await Task.Delay(TimeSpan.FromMinutes(2), stop);
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var s = scopes.CreateScope();
                var db = s.ServiceProvider.GetRequiredService<AppDbContext>();
                var cut = DateTime.UtcNow.AddDays(-30);
                int n = await db.UserSessions.Where(x => x.ExpiresAt < cut || (x.RevokedAt != null && x.RevokedAt < cut)).ExecuteDeleteAsync(stop);
                await db.AdminAudit.Where(x => x.At < DateTime.UtcNow.AddYears(-1)).ExecuteDeleteAsync(stop);
                await db.AccessLog.Where(x => x.At < DateTime.UtcNow.AddMonths(-6).AddDays(-7)).ExecuteDeleteAsync(stop);
                // v6.3: histórico de moderação — infrações vencidas e punições terminadas há mais de 1 ano
                var year = DateTime.UtcNow.AddYears(-1);
                await db.Infractions.Where(x => x.ExpiresAt < year).ExecuteDeleteAsync(stop);
                await db.Sanctions.Where(x => x.Until < year).ExecuteDeleteAsync(stop);
                await db.PasswordResets.Where(x => x.CreatedAt < DateTime.UtcNow.AddDays(-7)).ExecuteDeleteAsync(stop);   // v6.4: links de "esqueci a senha"   // 6 meses (Marco Civil) + 1 semana de folga
                // v7.40: registro dos servidores (auditoria) com mais de 1 ano, links de confirmar e-mail vencidos e menções com mais de 4 meses
                await db.AuditEntries.Where(x => x.CreatedAt < year).ExecuteDeleteAsync(stop);
                await db.EmailTokens.Where(x => x.ExpiresAt < DateTime.UtcNow.AddDays(-7)).ExecuteDeleteAsync(stop);
                await db.MessageMentions.Where(x => x.At < DateTime.UtcNow.AddDays(-120)).ExecuteDeleteAsync(stop);
                if (n > 0) log.LogInformation("Sessões antigas apagadas: {N}", n);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning("Limpeza de sessões falhou: {Erro}", ex.Message); }
            await Task.Delay(TimeSpan.FromHours(6), stop);
        }
    }
}
