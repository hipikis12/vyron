using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Hubs;
using Vyron.Server.Models;

namespace Vyron.Server.Services;

/// <summary>v6.3: aviso geral (faixa no topo da web e do app). Level: info, warn, urgent.</summary>
public sealed record SiteAnnouncement(string Id, string Text, string Level, string? LinkText, string? LinkUrl, DateTime CreatedAt, DateTime? Until, int ByUserId);

/// <summary>v6.3: estado da manutenção + avisos (fica em Data/site-ops.json).</summary>
public sealed record SiteOpsState(bool Maintenance = false, string MaintenanceMessage = "", DateTime? MaintenanceUntil = null, DateTime? MaintenanceSince = null,
    int MaintenanceBy = 0, List<SiteAnnouncement>? Announcements = null);

/// <summary>
/// v6.3 — Manutenção e avisos gerais.
///  • Manutenção ligada: a API e o tempo real respondem 503 para quem não é da equipe (web e app mostram a tela "Em manutenção"
///    e voltam sozinhos quando acabar). A equipe continua usando normalmente para testar. Webhook do Mercado Pago continua recebendo.
///  • Avisos: faixa no topo (informação, atenção ou urgente), com prazo para sumir e link opcional.
/// </summary>
public sealed class SiteOps
{
    static string FilePath => Path.Combine("Data", "site-ops.json");
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    public static readonly string[] Levels = { "info", "warn", "urgent" };
    readonly object _gate = new();
    readonly IHubContext<ChatHub> _hub;
    SiteOpsState _v = new();

    public SiteOps(IHubContext<ChatHub> hub, ILogger<SiteOps> log)
    {
        _hub = hub;
        try { if (File.Exists(FilePath) && JsonSerializer.Deserialize<SiteOpsState>(File.ReadAllText(FilePath), Json) is { } s) _v = s; }
        catch (Exception ex) { log.LogWarning("Manutenção/avisos: arquivo inválido ignorado ({Erro})", ex.Message); }
    }

    public SiteOpsState Current { get { lock (_gate) return _v; } }
    public bool Maintenance => Current.Maintenance;

    void Save(SiteOpsState s)
    {
        lock (_gate)
        {
            Directory.CreateDirectory("Data");
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(s, Json));
            File.Move(tmp, FilePath, overwrite: true);
            _v = s;
        }
    }

    /// <summary>O que web e app precisam saber (público): manutenção e avisos ativos.</summary>
    public object Public()
    {
        var s = Current; var now = DateTime.UtcNow;
        return new
        {
            maintenance = s.Maintenance, message = s.Maintenance ? s.MaintenanceMessage : "", until = s.Maintenance ? s.MaintenanceUntil : null,
            announcements = (s.Announcements ?? new()).Where(a => a.Until == null || a.Until > now).OrderByDescending(a => a.CreatedAt)
                .Select(a => new { a.Id, a.Text, a.Level, a.LinkText, a.LinkUrl, a.CreatedAt, a.Until })
        };
    }

    async Task Broadcast() { try { await _hub.Clients.All.SendAsync("SiteStatus", Public()); } catch { } }

    public async Task SetMaintenance(bool on, string message, DateTime? until, int by)
    {
        var s = Current;
        message = (message ?? "").Trim(); if (message.Length > 500) message = message[..500];
        Save(s with { Maintenance = on, MaintenanceMessage = on ? (message.Length > 0 ? message : "Estamos fazendo uma manutenção para melhorar o VYRON. Volta já!") : "", MaintenanceUntil = on ? until : null,
            MaintenanceSince = on ? (s.Maintenance ? s.MaintenanceSince : DateTime.UtcNow) : null, MaintenanceBy = on ? by : 0 });
        await Broadcast();
        if (on) StaffCache.Clear();
    }

    public async Task<SiteAnnouncement> AddAnnouncement(string text, string level, string? linkText, string? linkUrl, DateTime? until, int by)
    {
        var a = new SiteAnnouncement(Guid.NewGuid().ToString("N")[..12], text, level, linkText, linkUrl, DateTime.UtcNow, until, by);
        var s = Current; var now = DateTime.UtcNow;
        var list = (s.Announcements ?? new()).Where(x => x.Until == null || x.Until > now.AddDays(-30)).ToList();   // limpa os vencidos há muito tempo
        list.Add(a);
        Save(s with { Announcements = list.TakeLast(50).ToList() });
        await Broadcast();
        return a;
    }

    public async Task<bool> RemoveAnnouncement(string id)
    {
        var s = Current; var list = (s.Announcements ?? new()).ToList();
        if (list.RemoveAll(x => x.Id == id) == 0) return false;
        Save(s with { Announcements = list });
        await Broadcast();
        return true;
    }

    // ── quem passa durante a manutenção ──
    static readonly ConcurrentDictionary<int, (bool Staff, DateTime At)> StaffCache = new();

    static readonly string[] OpenPaths =
    {
        "/api/status", "/api/version", "/api/health", "/api/legal", "/api/auth/login", "/api/auth/google", "/api/auth/me", "/api/auth/logout", "/api/auth/session", "/api/admin", "/api/diagnostics",
        "/api/billing/mercadopago/webhook", "/api/wellbeing/resources", "/api/errors"
    };

    /// <summary>Middleware: em manutenção, só a equipe passa pela API e pelo tempo real.</summary>
    public async Task<bool> Blocks(HttpContext c)
    {
        if (!Maintenance) return false;
        var path = c.Request.Path.Value ?? "";
        bool api = path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase), hub = path.StartsWith("/hubs/", StringComparison.OrdinalIgnoreCase);
        if (!api && !hub) return false;
        if (OpenPaths.Any(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase))) return false;
        if (int.TryParse(c.User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid))
        {
            if (StaffCache.TryGetValue(uid, out var e) && DateTime.UtcNow - e.At < TimeSpan.FromMinutes(1)) return !e.Staff;
            var db = c.RequestServices.GetRequiredService<AppDbContext>();
            var cfg = c.RequestServices.GetRequiredService<IConfiguration>();
            bool staff = await SiteAdmins.IsAsync(db, cfg, uid);
            StaffCache[uid] = (staff, DateTime.UtcNow);
            return !staff;
        }
        return true;
    }

    public async Task Write503(HttpContext c)
    {
        var s = Current;
        c.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        c.Response.Headers["Retry-After"] = "60";
        c.Response.Headers["X-Vyron-Maintenance"] = "1";
        c.Response.ContentType = "text/plain; charset=utf-8";
        var when = s.MaintenanceUntil is DateTime u ? " Previsão de volta: " + Local(u) + "." : "";
        await c.Response.WriteAsync("VYRON em manutenção: " + s.MaintenanceMessage + when);
    }

    public static string Local(DateTime utc)
    {
        try { var tz = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo"); return TimeZoneInfo.ConvertTimeFromUtc(utc, tz).ToString("dd/MM 'às' HH:mm") + " (Brasília)"; }
        catch { return utc.ToString("dd/MM HH:mm") + " UTC"; }
    }
}

/// <summary>
/// v6.3 — Mensagens do VYRON: aparecem como um "servidor" VYRON na barra de servidores (web e app), com contador de não lidas.
/// Para todos, para os membros de um servidor, para quem vê um canal ou para uma pessoa. Texto ou cartão de promoção
/// (título, imagem, texto, botão com link). Ninguém responde ali.
/// </summary>
public sealed class VyronInbox(AppDbContext db, IHubContext<ChatHub> hub, ServerPermissionService perms)
{
    public static readonly string[] Targets = { "all", "server", "channel", "user" };

    /// <summary>Mensagens que esta pessoa vê (as 60 mais novas, sem as vencidas).</summary>
    public async Task<List<Broadcast>> For(int userId)
    {
        var now = DateTime.UtcNow;
        var myServers = await db.ServerMembers.AsNoTracking().Where(m => m.UserId == userId).Select(m => m.ServerId).ToListAsync();
        var rows = await db.Broadcasts.AsNoTracking()
            .Where(b => !b.Deleted && (b.ExpiresAt == null || b.ExpiresAt > now) &&
                (b.Target == "all" || (b.Target == "user" && b.UserId == userId) || ((b.Target == "server" || b.Target == "channel") && b.ServerId != null && myServers.Contains(b.ServerId.Value))))
            .OrderByDescending(b => b.Id).Take(80).ToListAsync();
        var outp = new List<Broadcast>();
        foreach (var b in rows)
        {
            if (b.Target == "channel" && (b.ChannelId is not int ch || !await perms.CanAccessChannel(ch, userId))) continue;
            outp.Add(b);
            if (outp.Count >= 60) break;
        }
        return outp;
    }

    public async Task<long> LastRead(int userId) =>
        await db.BroadcastReads.AsNoTracking().Where(r => r.UserId == userId).Select(r => (long?)r.LastReadId).FirstOrDefaultAsync() ?? 0;

    public async Task MarkRead(int userId, long lastId)
    {
        var r = await db.BroadcastReads.FirstOrDefaultAsync(x => x.UserId == userId);
        if (r == null) db.BroadcastReads.Add(new BroadcastRead { UserId = userId, LastReadId = lastId });
        else if (lastId > r.LastReadId) r.LastReadId = lastId;
        await db.SaveChangesAsync();
    }

    public static object Dto(Broadcast b) => new { b.Id, b.CreatedAt, b.Kind, b.Title, b.Body, b.ImageUrl, b.ButtonText, b.ButtonUrl, b.ExpiresAt };

    /// <summary>Avisa quem deve ver (o app/web busca a caixa de novo; o servidor filtra quem vê o quê).</summary>
    public async Task Notify(Broadcast b)
    {
        var payload = new { id = b.Id, title = b.Title, kind = b.Kind };
        try
        {
            switch (b.Target)
            {
                case "all": await hub.Clients.All.SendAsync("VyronInboxChanged", payload); break;
                case "user" when b.UserId is int u: await hub.Clients.User(u.ToString()).SendAsync("VyronInboxChanged", payload); break;
                default:
                    if (b.ServerId is int sid)
                    {
                        var ids = await db.ServerMembers.AsNoTracking().Where(m => m.ServerId == sid).Select(m => m.UserId.ToString()).ToListAsync();
                        await hub.Clients.Users(ids).SendAsync("VyronInboxChanged", payload);
                    }
                    break;
            }
        }
        catch { }
    }
}
