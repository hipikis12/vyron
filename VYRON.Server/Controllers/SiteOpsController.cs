using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Models;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>v6.3 — Estado do site (manutenção e avisos, público) e a caixa de mensagens do VYRON de cada pessoa.</summary>
[ApiController]
public sealed class SiteStatusController(SiteOps ops, VyronInbox inbox) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [AllowAnonymous, HttpGet("api/status"), DisableRateLimiting]
    public IActionResult Status() { Response.Headers.CacheControl = "no-store"; return Ok(ops.Public()); }

    /// <summary>v7.66: versão da página no servidor (ex.: "7660"). A página aberta há horas compara com a dela e se atualiza sozinha.</summary>
    [AllowAnonymous, HttpGet("api/version"), DisableRateLimiting]
    public IActionResult Version()
    {
        Response.Headers.CacheControl = "no-store";
        var v = typeof(SiteOpsController).Assembly.GetName().Version;
        return Ok(new { web = v == null ? "" : $"{v.Major}{v.Minor}{Math.Max(0, v.Build)}" });
    }

    [Authorize, HttpGet("api/vyron/inbox")]
    public async Task<IActionResult> Inbox()
    {
        var items = await inbox.For(Uid);
        var last = await inbox.LastRead(Uid);
        return Ok(new { items = items.Select(VyronInbox.Dto), unread = items.Count(b => b.Id > last), lastRead = last });
    }

    public sealed record ReadRequest(long LastId);

    [Authorize, HttpPost("api/vyron/inbox/read")]
    public async Task<IActionResult> Read(ReadRequest r) { await inbox.MarkRead(Uid, Math.Max(0, r.LastId)); return NoContent(); }
}

/// <summary>
/// v6.3 — Painel /admin: manutenção (suporte técnico), avisos gerais (planos/promoções ou suporte técnico)
/// e mensagens do VYRON para os usuários (planos e promoções).
/// </summary>
[Authorize, ApiController, Route("api/admin"), EnableRateLimiting("admin"), TypeFilter(typeof(AdminAuditFilter))]
public sealed class AdminOpsController(AppDbContext db, IConfiguration cfg, SiteOps ops, VyronInbox inbox) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    Task<ObjectResult?> Gate(params string[] areas) => AdminGate.Deny(HttpContext, db, cfg, Uid, areas);

    // ── manutenção ─────────────────────────────────────────────
    public sealed record MaintenanceRequest(bool On, string? Message, int? Minutes);

    // ── v7.39: chamadas (em andamento e as últimas 300, com o motivo do fim) ──
    [HttpGet("calls")]
    public async Task<IActionResult> Calls([FromServices] CallCenter calls)
    {
        if (await Gate(StaffRole.Tech) is { } deny) return deny;
        return Ok(calls.Admin());
    }

    [HttpGet("maintenance")]
    public async Task<IActionResult> Maintenance()
    {
        if (await Gate(StaffRole.Tech) is { } deny) return deny;
        var s = ops.Current;
        var by = s.MaintenanceBy > 0 ? await db.Users.AsNoTracking().Where(u => u.Id == s.MaintenanceBy).Select(u => u.Username).FirstOrDefaultAsync() : null;
        return Ok(new { on = s.Maintenance, message = s.MaintenanceMessage, until = s.MaintenanceUntil, since = s.MaintenanceSince, by });
    }

    [HttpPut("maintenance")]
    public async Task<IActionResult> SetMaintenance(MaintenanceRequest r)
    {
        if (await Gate(StaffRole.Tech) is { } deny) return deny;
        DateTime? until = r.Minutes is int m && m > 0 ? DateTime.UtcNow.AddMinutes(Math.Min(m, 60 * 24 * 7)) : null;
        await ops.SetMaintenance(r.On, r.Message ?? "", until, Uid);
        return Ok(new { on = r.On, until });
    }

    // ── avisos (faixa no topo) ─────────────────────────────────
    public sealed record AnnouncementRequest(string Text, string Level = "info", string? LinkText = null, string? LinkUrl = null, int? Hours = null);

    [HttpGet("announcements")]
    public async Task<IActionResult> Announcements()
    {
        if (await Gate(StaffRole.Sales, StaffRole.Tech) is { } deny) return deny;
        var now = DateTime.UtcNow;
        return Ok((ops.Current.Announcements ?? new()).OrderByDescending(a => a.CreatedAt).Select(a => new { a.Id, a.Text, a.Level, a.LinkText, a.LinkUrl, a.CreatedAt, a.Until, active = a.Until == null || a.Until > now }));
    }

    [HttpPost("announcements")]
    public async Task<IActionResult> AddAnnouncement(AnnouncementRequest r)
    {
        if (await Gate(StaffRole.Sales, StaffRole.Tech) is { } deny) return deny;
        var text = (r.Text ?? "").Trim();
        if (text.Length is < 3 or > 300) return BadRequest("O aviso precisa ter de 3 a 300 caracteres.");
        if (!SiteOps.Levels.Contains(r.Level)) return BadRequest("Tipo de aviso inválido.");
        var url = (r.LinkUrl ?? "").Trim();
        if (url.Length > 0 && LinkProblem(url) is string lp) return BadRequest(lp);
        var linkText = Clip((r.LinkText ?? "").Trim(), 40);
        if (linkText.Length == 0) linkText = "Saiba mais";
        var a = await ops.AddAnnouncement(text, r.Level, url.Length > 0 ? linkText : null, url.Length > 0 ? url : null,
            r.Hours is int h && h > 0 ? DateTime.UtcNow.AddHours(Math.Min(h, 24 * 90)) : null, Uid);
        return Ok(a);
    }

    [HttpDelete("announcements/{id}")]
    public async Task<IActionResult> RemoveAnnouncement(string id)
    {
        if (await Gate(StaffRole.Sales, StaffRole.Tech) is { } deny) return deny;
        return await ops.RemoveAnnouncement(id) ? NoContent() : NotFound();
    }

    // ── mensagens do VYRON ─────────────────────────────────────
    public sealed record BroadcastRequest(string Target, int? ServerId, int? ChannelId, string? User, string Kind, string Title, string? Body,
        string? ImageUrl, string? ButtonText, string? ButtonUrl, int? Days);

    [HttpGet("broadcasts")]
    public async Task<IActionResult> Broadcasts()
    {
        if (await Gate(StaffRole.Sales) is { } deny) return deny;
        var rows = await db.Broadcasts.AsNoTracking().Where(b => !b.Deleted).OrderByDescending(b => b.Id).Take(100).ToListAsync();
        var sids = rows.Where(b => b.ServerId != null).Select(b => b.ServerId!.Value).Distinct().ToList();
        var servers = await db.Servers.AsNoTracking().Where(s => sids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name);
        var cids = rows.Where(b => b.ChannelId != null).Select(b => b.ChannelId!.Value).Distinct().ToList();
        var channels = await db.Channels.AsNoTracking().Where(c => cids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name);
        var uids = rows.SelectMany(b => new[] { b.ByUserId, b.UserId ?? 0 }).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => uids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);
        var reads = await db.BroadcastReads.AsNoTracking().Select(r => r.LastReadId).ToListAsync();
        var now = DateTime.UtcNow;
        return Ok(rows.Select(b => new
        {
            b.Id, b.CreatedAt, b.Target, b.Kind, b.Title, b.Body, b.ImageUrl, b.ButtonText, b.ButtonUrl, b.ExpiresAt, active = b.ExpiresAt == null || b.ExpiresAt > now,
            to = b.Target switch
            {
                "all" => "Todos", "server" => "Servidor: " + servers.GetValueOrDefault(b.ServerId ?? 0, "#" + b.ServerId),
                "channel" => "Canal: #" + channels.GetValueOrDefault(b.ChannelId ?? 0, b.ChannelId?.ToString() ?? "") + " (" + servers.GetValueOrDefault(b.ServerId ?? 0, "") + ")",
                _ => "Pessoa: @" + users.GetValueOrDefault(b.UserId ?? 0, "#" + b.UserId)
            },
            by = users.GetValueOrDefault(b.ByUserId, ""), seen = reads.Count(x => x >= b.Id)
        }));
    }

    [HttpPost("broadcasts")]
    public async Task<IActionResult> Send(BroadcastRequest r)
    {
        if (await Gate(StaffRole.Sales) is { } deny) return deny;
        if (!VyronInbox.Targets.Contains(r.Target)) return BadRequest("Escolha para quem enviar.");
        var title = (r.Title ?? "").Trim(); var body = (r.Body ?? "").Trim();
        if (title.Length is < 2 or > 120) return BadRequest("O título precisa ter de 2 a 120 caracteres.");
        if (body.Length > 2000) return BadRequest("O texto pode ter no máximo 2000 caracteres.");
        var kind = r.Kind == "promo" ? "promo" : "text";
        var b = new Broadcast { ByUserId = Uid, Target = r.Target, Kind = kind, Title = title, Body = body, ExpiresAt = r.Days is int d && d > 0 ? DateTime.UtcNow.AddDays(Math.Min(d, 365)) : null };
        switch (r.Target)
        {
            case "server":
                if (r.ServerId is not int sid || !await db.Servers.AnyAsync(s => s.Id == sid)) return BadRequest("Servidor não encontrado.");
                b.ServerId = sid; break;
            case "channel":
                var ch = r.ChannelId is int cid ? await db.Channels.AsNoTracking().FirstOrDefaultAsync(c => c.Id == cid) : null;
                if (ch == null) return BadRequest("Canal não encontrado.");
                b.ChannelId = ch.Id; b.ServerId = ch.ServerId; break;
            case "user":
                var who = (r.User ?? "").Trim().TrimStart('@').ToLower();
                var u = int.TryParse(who, out var uidn) ? await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == uidn) : await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Username.ToLower() == who);
                if (u == null || u.Disabled) return BadRequest("Pessoa não encontrada.");
                b.UserId = u.Id; break;
        }
        var img = (r.ImageUrl ?? "").Trim(); var btnUrl = (r.ButtonUrl ?? "").Trim();
        if (img.Length > 0)   // imagem só do próprio VYRON (enviada pelo painel): nada de rastrear quem abre por um site de fora
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(img, "^/media/promos/[a-f0-9]{32}\\.(png|jpg|gif|webp)$")) return BadRequest("Imagem: envie a imagem pelo botão do painel.");
            b.ImageUrl = img;
        }
        if (btnUrl.Length > 0)
        {
            if (LinkProblem(btnUrl) is string bp) return BadRequest("Botão: " + bp);
            var bt = Clip((r.ButtonText ?? "").Trim(), 40);
            b.ButtonUrl = btnUrl; b.ButtonText = bt.Length > 0 ? bt : "Ver mais";
        }
        db.Broadcasts.Add(b); await db.SaveChangesAsync();
        await inbox.Notify(b);
        return Ok(new { b.Id });
    }

    [HttpDelete("broadcasts/{id:long}")]
    public async Task<IActionResult> Remove(long id)
    {
        if (await Gate(StaffRole.Sales) is { } deny) return deny;
        var b = await db.Broadcasts.FirstOrDefaultAsync(x => x.Id == id); if (b == null) return NotFound();
        b.Deleted = true; await db.SaveChangesAsync();
        await inbox.Notify(b);
        return NoContent();
    }

    /// <summary>Links e imagens: https (ou caminho do próprio VYRON, começando com "/"). Nada de javascript:, data: ou http sem s.</summary>
    static string? LinkProblem(string url)
    {
        if (url.Length > 500) return "link longo demais.";
        if (url.StartsWith('/') && !url.StartsWith("//")) return null;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return "use um link https:// (ou um caminho do VYRON começando com /).";
        return null;
    }

    static string Clip(string s, int max) => s.Length > max ? s[..max] : s;
}
