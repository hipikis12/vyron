using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Hubs;
using Vyron.Server.Models;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v6.18 — "💬 fale-com-o-vyron": canal fixo no topo de todos os servidores onde cada pessoa manda perguntas, reclamações e
/// opiniões para a equipe do VYRON. É uma conversa particular (pessoa ↔ equipe): os outros membros não veem nada.
/// A equipe responde pelo painel /admin › Opiniões e a resposta volta no mesmo canal (e avisa no app e na web).
/// </summary>
public static class FeedbackSettings
{
    public sealed record Values(bool Enabled = true, string Name = "fale-com-o-vyron", string Intro = "");
    static string FilePath => Path.Combine("Data", "feedback-settings.json");
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    static Values? _v;
    static readonly object Gate = new();

    public static Values Current
    {
        get
        {
            lock (Gate)
            {
                if (_v != null) return _v;
                try { _v = File.Exists(FilePath) ? JsonSerializer.Deserialize<Values>(File.ReadAllText(FilePath), Json) : null; } catch { _v = null; }
                return _v ??= new Values();
            }
        }
    }

    public static Values Save(Values v)
    {
        var name = new string((v.Name ?? "").Trim().ToLowerInvariant().Replace(' ', '-').Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').Take(40).ToArray());
        var clean = new Values(v.Enabled, name.Length >= 2 ? name : "fale-com-o-vyron", (v.Intro ?? "").Trim() is var i && i.Length > 400 ? i[..400] : (v.Intro ?? "").Trim());
        lock (Gate)
        {
            Directory.CreateDirectory("Data");
            File.WriteAllText(FilePath, JsonSerializer.Serialize(clean, Json));
            _v = clean;
        }
        return clean;
    }

    public static object Public() { var v = Current; return new { enabled = v.Enabled, name = v.Name, intro = v.Intro }; }

    public static readonly string[] Kinds = { "pergunta", "reclamacao", "opiniao" };
    public static string Label(string k) => k switch { "pergunta" => "Pergunta", "reclamacao" => "Reclamação", _ => "Opinião" };
}

[Authorize, ApiController]
public sealed class FeedbackController(AppDbContext db, IHubContext<ChatHub> hub) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public sealed record SendRequest(string? Kind, string? Text, int? ServerId);

    static string CleanText(string? s, int max)
    {
        var t = new string((s ?? "").Where(c => c == '\n' || c == '\t' || !char.IsControl(c)).ToArray()).Replace("\r", "").Trim();
        return t.Length > max ? t[..max] : t;
    }

    static object Dto(FeedbackMessage m, IReadOnlyDictionary<int, string> staffNames) => new
    {
        m.Id, m.FromStaff, m.Kind, kindLabel = FeedbackSettings.Label(m.Kind), m.Text, m.CreatedAt,
        staffName = m.FromStaff ? (m.StaffUserId is int s && staffNames.TryGetValue(s, out var n) ? n : "Equipe VYRON") : null
    };

    /// <summary>Nome mostrado nas respostas: o nome de exibição de quem respondeu, com "(equipe VYRON)".</summary>
    internal static async Task<Dictionary<int, string>> StaffNames(AppDbContext db, IEnumerable<int> ids)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return new();
        var users = await db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).Select(u => new { u.Id, u.Username }).ToListAsync();
        var profs = await db.UserProfiles.AsNoTracking().Where(p => list.Contains(p.UserId)).Select(p => new { p.UserId, p.DisplayName }).ToDictionaryAsync(p => p.UserId, p => p.DisplayName);
        return users.ToDictionary(u => u.Id, u => (profs.TryGetValue(u.Id, out var d) && !string.IsNullOrWhiteSpace(d) ? d : u.Username) + " (equipe VYRON)");
    }

    internal static async Task<int> UnreadFor(AppDbContext db, int userId)
    {
        var t = await db.FeedbackThreads.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId);
        if (t == null) return 0;
        return await db.FeedbackMessages.AsNoTracking().CountAsync(m => m.UserId == userId && m.FromStaff && m.Id > t.UserReadId);
    }

    /// <summary>A conversa da pessoa com a equipe (as últimas 200 mensagens). Abrir marca as respostas como lidas.</summary>
    [HttpGet("api/feedback")]
    public async Task<IActionResult> Mine()
    {
        var cfg = FeedbackSettings.Current;
        var rows = await db.FeedbackMessages.AsNoTracking().Where(m => m.UserId == Uid).OrderByDescending(m => m.Id).Take(200).ToListAsync();
        rows.Reverse();
        var names = await StaffNames(db, rows.Where(r => r.StaffUserId != null).Select(r => r.StaffUserId!.Value));
        var t = await db.FeedbackThreads.FirstOrDefaultAsync(x => x.UserId == Uid);
        if (t != null && rows.Count > 0 && rows[^1].Id > t.UserReadId) { t.UserReadId = rows[^1].Id; await db.SaveChangesAsync(); }
        return Ok(new { enabled = cfg.Enabled, name = cfg.Name, intro = cfg.Intro, status = t?.Status, messages = rows.Select(r => Dto(r, names)) });
    }

    [HttpGet("api/feedback/unread")]
    public async Task<IActionResult> Unread() => Ok(new { unread = await UnreadFor(db, Uid) });

    [HttpPost("api/feedback"), EnableRateLimiting("feedback")]
    public async Task<IActionResult> Send(SendRequest r)
    {
        if (!FeedbackSettings.Current.Enabled) return BadRequest("O canal de opiniões está desligado no momento.");
        var kind = FeedbackSettings.Kinds.Contains(r.Kind ?? "") ? r.Kind! : "opiniao";
        var text = CleanText(r.Text, 2000);
        if (text.Length < 3) return BadRequest("Escreva um pouco mais (pelo menos 3 letras).");
        // quem está silenciado ou suspenso também pode escrever aqui (é o caminho para falar com a equipe, inclusive para contestar)
        int? sid = r.ServerId is int s && await db.ServerMembers.AnyAsync(m => m.ServerId == s && m.UserId == Uid) ? s : null;
        var client = Request.Headers["X-Vyron-Version"].ToString();
        var m = new FeedbackMessage { UserId = Uid, Kind = kind, Text = text, ServerId = sid, Client = client.Length > 40 ? client[..40] : client };
        db.FeedbackMessages.Add(m);
        await db.SaveChangesAsync();
        var t = await db.FeedbackThreads.FirstOrDefaultAsync(x => x.UserId == Uid);
        if (t == null) { t = new FeedbackThread { UserId = Uid }; db.FeedbackThreads.Add(t); }
        t.Status = "aberta"; t.LastAt = m.CreatedAt; t.LastKind = kind; t.LastFromStaff = false; t.Count++; t.UserReadId = Math.Max(t.UserReadId, m.Id);
        await db.SaveChangesAsync();
        // os outros aparelhos da pessoa mostram a mensagem também
        try { await hub.Clients.Group($"user:{Uid}").SendAsync("FeedbackChanged", new { unread = 0, fromStaff = false }); } catch { }
        return Ok(Dto(m, new Dictionary<int, string>()));
    }
}

/// <summary>v6.18 — Painel /admin › Opiniões: todas as conversas, responder e marcar como resolvida (qualquer pessoa da equipe).</summary>
[Authorize, ApiController, Route("api/admin/feedback"), EnableRateLimiting("admin"), TypeFilter(typeof(AdminAuditFilter))]
public sealed class AdminFeedbackController(AppDbContext db, IConfiguration cfg, IHubContext<ChatHub> hub) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    Task<ObjectResult?> Gate(params string[] areas) => AdminGate.Deny(HttpContext, db, cfg, Uid, areas);

    /// <summary>Esperando resposta: a última mensagem é da pessoa e a conversa não foi resolvida.</summary>
    [HttpGet("count")]
    public async Task<IActionResult> Count()
    {
        if (await Gate() is { } deny) return deny;
        return Ok(new { waiting = await db.FeedbackThreads.AsNoTracking().CountAsync(t => !t.LastFromStaff && t.Status != "resolvida") });
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? status = null, [FromQuery] string? kind = null, [FromQuery] string? q = null)
    {
        if (await Gate() is { } deny) return deny;
        var threads = db.FeedbackThreads.AsNoTracking().AsQueryable();
        if (status == "esperando") threads = threads.Where(t => !t.LastFromStaff && t.Status != "resolvida");
        else if (status is "aberta" or "respondida" or "resolvida") threads = threads.Where(t => t.Status == status);
        if (FeedbackSettings.Kinds.Contains(kind ?? "")) threads = threads.Where(t => db.FeedbackMessages.Any(m => m.UserId == t.UserId && !m.FromStaff && m.Kind == kind));
        var term = (q ?? "").Trim().ToLowerInvariant();
        if (term.Length > 0)
            threads = threads.Where(t => db.Users.Any(u => u.Id == t.UserId && u.Username.ToLower().Contains(term))
                                      || db.UserProfiles.Any(p => p.UserId == t.UserId && p.DisplayName.ToLower().Contains(term))
                                      || db.FeedbackMessages.Any(m => m.UserId == t.UserId && m.Text.ToLower().Contains(term)));
        var page = await threads.OrderByDescending(t => t.LastAt).Take(150).ToListAsync();
        var ids = page.Select(t => t.UserId).ToList();
        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.Username }).ToDictionaryAsync(u => u.Id);
        var profs = await db.UserProfiles.AsNoTracking().Where(p => ids.Contains(p.UserId)).Select(p => new { p.UserId, p.DisplayName, p.AvatarUrl }).ToDictionaryAsync(p => p.UserId);
        var lastIds = await db.FeedbackMessages.AsNoTracking().Where(m => ids.Contains(m.UserId)).GroupBy(m => m.UserId).Select(g => g.Max(m => m.Id)).ToListAsync();
        var lasts = await db.FeedbackMessages.AsNoTracking().Where(m => lastIds.Contains(m.Id)).ToDictionaryAsync(m => m.UserId);
        var unread = new Dictionary<int, int>();
        foreach (var t in page.Where(t => !t.LastFromStaff))
            unread[t.UserId] = await db.FeedbackMessages.AsNoTracking().CountAsync(m => m.UserId == t.UserId && !m.FromStaff && m.Id > t.StaffReadId);
        var waiting = await db.FeedbackThreads.AsNoTracking().CountAsync(t => !t.LastFromStaff && t.Status != "resolvida");
        var kinds = await db.FeedbackMessages.AsNoTracking().Where(m => !m.FromStaff).GroupBy(m => m.Kind).Select(g => new { kind = g.Key, n = g.Count() }).ToListAsync();
        return Ok(new
        {
            waiting, kinds, settings = FeedbackSettings.Public(),
            items = page.Select(t =>
            {
                users.TryGetValue(t.UserId, out var u); profs.TryGetValue(t.UserId, out var p); lasts.TryGetValue(t.UserId, out var last);
                var preview = last?.Text ?? ""; if (preview.Length > 140) preview = preview[..140] + "…";
                return new
                {
                    t.UserId, username = u?.Username ?? "(conta excluída)", displayName = string.IsNullOrWhiteSpace(p?.DisplayName) ? u?.Username ?? "" : p!.DisplayName, avatarUrl = p?.AvatarUrl ?? "",
                    t.Status, t.LastAt, t.LastKind, lastKindLabel = FeedbackSettings.Label(t.LastKind), t.LastFromStaff, t.Count, preview,
                    unread = unread.TryGetValue(t.UserId, out var n) ? n : 0
                };
            })
        });
    }

    [HttpGet("{userId:int}")]
    public async Task<IActionResult> Thread(int userId)
    {
        if (await Gate() is { } deny) return deny;
        var t = await db.FeedbackThreads.FirstOrDefaultAsync(x => x.UserId == userId);
        if (t == null) return NotFound("Conversa não encontrada.");
        var rows = await db.FeedbackMessages.AsNoTracking().Where(m => m.UserId == userId).OrderByDescending(m => m.Id).Take(300).ToListAsync();
        rows.Reverse();
        var names = await FeedbackController.StaffNames(db, rows.Where(r => r.StaffUserId != null).Select(r => r.StaffUserId!.Value));
        var u = await db.Users.AsNoTracking().Where(x => x.Id == userId).Select(x => new { x.Id, x.Username, x.CreatedAt, x.PremiumUntil, x.Disabled }).FirstOrDefaultAsync();
        var p = await db.UserProfiles.AsNoTracking().Where(x => x.UserId == userId).Select(x => new { x.DisplayName, x.AvatarUrl }).FirstOrDefaultAsync();
        var serverIds = rows.Where(r => r.ServerId != null).Select(r => r.ServerId!.Value).Distinct().ToList();
        var servers = await db.Servers.AsNoTracking().Where(s => serverIds.Contains(s.Id)).Select(s => new { s.Id, s.Name }).ToDictionaryAsync(s => s.Id, s => s.Name);
        if (rows.Count > 0 && rows[^1].Id > t.StaffReadId) { t.StaffReadId = rows[^1].Id; await db.SaveChangesAsync(); }
        return Ok(new
        {
            user = u == null ? null : new { u.Id, u.Username, displayName = string.IsNullOrWhiteSpace(p?.DisplayName) ? u.Username : p!.DisplayName, avatarUrl = p?.AvatarUrl ?? "", u.CreatedAt, premium = u.PremiumUntil > DateTime.UtcNow, u.Disabled },
            t.Status,
            messages = rows.Select(r => new
            {
                r.Id, r.FromStaff, r.Kind, kindLabel = FeedbackSettings.Label(r.Kind), r.Text, r.CreatedAt, r.Client,
                server = r.ServerId is int s && servers.TryGetValue(s, out var sn) ? sn : null,
                staffName = r.FromStaff ? (r.StaffUserId is int st && names.TryGetValue(st, out var n) ? n : "Equipe VYRON") : null
            })
        });
    }

    public sealed record ReplyRequest(string? Text, bool Resolve);

    [HttpPost("{userId:int}/reply")]
    public async Task<IActionResult> Reply(int userId, ReplyRequest r)
    {
        if (await Gate() is { } deny) return deny;
        var t = await db.FeedbackThreads.FirstOrDefaultAsync(x => x.UserId == userId);
        if (t == null) return NotFound("Conversa não encontrada.");
        var text = new string((r.Text ?? "").Where(c => c == '\n' || c == '\t' || !char.IsControl(c)).ToArray()).Replace("\r", "").Trim();
        if (text.Length == 0) return BadRequest("Escreva a resposta.");
        if (text.Length > 4000) text = text[..4000];
        var m = new FeedbackMessage { UserId = userId, FromStaff = true, StaffUserId = Uid, Kind = t.LastKind, Text = text };
        db.FeedbackMessages.Add(m);
        await db.SaveChangesAsync();
        t.Status = r.Resolve ? "resolvida" : "respondida"; t.LastAt = m.CreatedAt; t.LastFromStaff = true; t.Count++; t.StaffReadId = Math.Max(t.StaffReadId, m.Id);
        await db.SaveChangesAsync();
        var unread = await FeedbackController.UnreadFor(db, userId);
        try { await hub.Clients.Group($"user:{userId}").SendAsync("FeedbackChanged", new { unread, fromStaff = true }); } catch { }
        return Ok(new { m.Id, status = t.Status });
    }

    public sealed record StatusRequest(string? Status);

    [HttpPost("{userId:int}/status")]
    public async Task<IActionResult> SetStatus(int userId, StatusRequest r)
    {
        if (await Gate() is { } deny) return deny;
        if (r.Status is not ("aberta" or "respondida" or "resolvida")) return BadRequest("Situação inválida.");
        var t = await db.FeedbackThreads.FirstOrDefaultAsync(x => x.UserId == userId);
        if (t == null) return NotFound("Conversa não encontrada.");
        t.Status = r.Status;
        await db.SaveChangesAsync();
        return Ok(new { status = t.Status });
    }

    [HttpGet("settings")]
    public async Task<IActionResult> GetSettings() { if (await Gate() is { } deny) return deny; return Ok(FeedbackSettings.Public()); }

    public sealed record SettingsRequest(bool Enabled, string? Name, string? Intro);

    [HttpPut("settings")]
    public async Task<IActionResult> PutSettings(SettingsRequest r)
    {
        if (await Gate(StaffRole.Tech) is { } deny) return deny;
        FeedbackSettings.Save(new FeedbackSettings.Values(r.Enabled, r.Name ?? "", r.Intro ?? ""));
        try { await hub.Clients.All.SendAsync("FeedbackConfigChanged", FeedbackSettings.Public()); } catch { }
        return Ok(FeedbackSettings.Public());
    }
}
