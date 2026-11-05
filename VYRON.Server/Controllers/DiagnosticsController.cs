using System.Diagnostics;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Hubs;
using Vyron.Server.Models;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v5.6 — Relatórios de erro.
///  • POST /api/diagnostics/errors: os apps mandam os erros que aconteceram (com ou sem login; limitado por pessoa/IP).
///  • GET  /api/diagnostics/errors, /errors/{id}, /status e DELETE: só administradores (Diagnostics:AdminUserIds; padrão: conta nº 1).
/// Nenhum conteúdo de mensagem é enviado — só o erro, a versão do app e o que o app estava fazendo (ex.: "voz: conectando livekit").
/// </summary>
[ApiController, Route("api/diagnostics")]
public sealed class DiagnosticsController(AppDbContext db, IConfiguration cfg, LiveKitService livekit) : ControllerBase
{
    int? Uid => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
    async Task<bool> IsAdminAsync() => Uid is int u && (await SiteAdmins.RolesAsync(db, cfg, u)).Contains(StaffRole.Tech);   // v6.3: suporte técnico (e o dono)   // v5.8: inclui administradores marcados no painel

    public sealed record ReportIn(string? Source, string? Kind, string? Area, string? Message, string? Stack, string? Context, string? Crumbs,
        string? Version, string? Os, string? Session, int? Count);
    public sealed record ReportBatch(List<ReportIn>? Reports);

    [AllowAnonymous, HttpPost("errors"), EnableRateLimiting("diag"), RequestSizeLimit(256 * 1024)]
    public IActionResult Post([FromBody] ReportBatch body)
    {
        var sink = ErrorSink.Current;
        if (sink == null || body.Reports == null) return NoContent();
        foreach (var r in body.Reports.Take(20))
        {
            if (string.IsNullOrWhiteSpace(r.Message) && string.IsNullOrWhiteSpace(r.Stack)) continue;
            var source = r.Source is "page" or "manual" ? r.Source : "app";   // "server" só o próprio servidor grava
            // v7.23: conta do Tencent suspensa (só vale aviso de quem está logado): para de mandar salas para lá por 10 min
            if (Uid != null && TencentHealth.LooksSuspended(r.Message)) TencentHealth.Suspend();
            sink.Enqueue(new ErrorReport
            {
                Source = source, Kind = r.Kind ?? "", Area = r.Area ?? "", Message = r.Message ?? "", Stack = r.Stack ?? "",
                Context = r.Context ?? "", Crumbs = r.Crumbs ?? "", AppVersion = r.Version ?? "", Os = r.Os ?? "",
                Session = r.Session ?? "", Count = Math.Clamp(r.Count ?? 1, 1, 1000), UserId = Uid
            });
        }
        return NoContent();
    }

    /// <summary>
    /// v6.95 — O navegador avisa o que a CSP barrou (ou barraria, na regra "só avisando"). Vai para os relatórios de erro
    /// do painel (origem "csp"), agrupado pela regra + o que foi barrado. Só o caminho da página (sem ?/#) e o arquivo
    /// do script; nada do conteúdo. Aceita o formato antigo (report-uri: application/csp-report) e o novo (reports+json).
    /// </summary>
    [AllowAnonymous, HttpPost("csp"), EnableRateLimiting("diag"), RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> Csp()
    {
        var sink = ErrorSink.Current; if (sink == null) return NoContent();
        string raw;
        using (var rd = new StreamReader(Request.Body)) raw = await rd.ReadToEndAsync();
        if (raw.Length == 0 || raw.Length > 16 * 1024) return NoContent();
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(raw);
            var items = new List<System.Text.Json.JsonElement>();
            if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                foreach (var r in doc.RootElement.EnumerateArray().Take(10))
                    if (r.TryGetProperty("body", out var b) && b.ValueKind == System.Text.Json.JsonValueKind.Object) items.Add(b);
            }
            else if (doc.RootElement.TryGetProperty("csp-report", out var cr) && cr.ValueKind == System.Text.Json.JsonValueKind.Object) items.Add(cr);
            foreach (var it in items)
            {
                string S(params string[] names) { foreach (var n in names) if (it.TryGetProperty(n, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String) return v.GetString() ?? ""; return ""; }
                var directive = Cut(S("effectiveDirective", "effective-directive", "violated-directive"), 60);
                var blocked = CleanUri(S("blockedURL", "blocked-uri"));
                var page = CleanUri(S("documentURL", "document-uri"));
                var file = CleanUri(S("sourceFile", "source-file"));
                int line = 0;
                foreach (var key in new[] { "lineNumber", "line-number" })
                    if (it.TryGetProperty(key, out var ln) && ln.ValueKind == System.Text.Json.JsonValueKind.Number && ln.TryGetInt32(out var lv)) { line = lv; break; }
                var only = S("disposition") == "report";
                if (directive.Length == 0) continue;
                sink.Enqueue(new ErrorReport
                {
                    Source = "csp", Kind = only ? "aviso (só avisando)" : "barrado", Area = directive,
                    Message = "CSP " + directive + ": " + (blocked.Length > 0 ? blocked : "?") + " em " + (page.Length > 0 ? page : "?"),
                    Stack = file.Length > 0 ? file + (line > 0 ? ":" + line : "") : "", Os = Cut(Request.Headers.UserAgent.ToString(), 80),
                    Count = 1, UserId = Uid
                });
            }
        }
        catch (System.Text.Json.JsonException) { }
        return NoContent();
    }
    static string Cut(string s, int max) => s.Length > max ? s[..max] : s;
    /// <summary>só esquema + endereço + caminho (sem ?consulta nem #fragmento, que podem ter dados); "inline", "eval" etc. passam</summary>
    static string CleanUri(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        if (Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https" || u.Scheme == "ws" || u.Scheme == "wss"))
            return Cut(u.GetLeftPart(UriPartial.Path), 200);
        var i = s.IndexOfAny(new[] { '?', '#', ':' });
        return Cut(i > 0 && s[i] == ':' ? s[..(i + 1)] : i > 0 ? s[..i] : s, 60);   // blob:, data:, inline, eval
    }

    [Authorize, HttpGet("errors")]
    public async Task<IActionResult> List(int days = 7, string? source = null, string? q = null)
    {
        if (!await IsAdminAsync()) return StatusCode(403, "Só o administrador do servidor VYRON vê os relatórios de erro.");
        var since = DateTime.UtcNow.AddDays(-Math.Clamp(days, 1, 30));
        var query = db.ErrorReports.AsNoTracking().Where(e => e.LastAt >= since);
        if (!string.IsNullOrWhiteSpace(source)) query = query.Where(e => e.Source == source);
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(e => e.Message.Contains(q) || e.Area.Contains(q) || e.Kind.Contains(q));
        var rows = await query.OrderByDescending(e => e.LastAt).Take(300)
            .Select(e => new { e.Id, e.CreatedAt, e.LastAt, e.Count, e.Users, e.Source, e.Kind, e.Area, e.Message, e.AppVersion, e.UserId }).ToListAsync();
        var ids = rows.Where(r => r.UserId != null).Select(r => r.UserId!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);
        return Ok(rows.Select(r => new { r.Id, r.CreatedAt, r.LastAt, r.Count, r.Users, r.Source, r.Kind, r.Area, r.Message, r.AppVersion,
            User = r.UserId is int id && names.TryGetValue(id, out var n) ? n : "" }));
    }

    [Authorize, HttpGet("errors/{id:long}")]
    public async Task<IActionResult> Get(long id)
    {
        if (!await IsAdminAsync()) return StatusCode(403, "Só o administrador do servidor VYRON vê os relatórios de erro.");
        var e = await db.ErrorReports.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
        if (e == null) return NotFound();
        var user = e.UserId is int uid ? await db.Users.AsNoTracking().Where(u => u.Id == uid).Select(u => u.Username).FirstOrDefaultAsync() : null;
        return Ok(new { e.Id, e.CreatedAt, e.LastAt, e.Count, e.Users, e.Source, e.Kind, e.Area, e.Message, e.Stack, e.Context, e.Crumbs, e.AppVersion, e.Os, e.Session, User = user ?? "" });
    }

    [Authorize, HttpDelete("errors")]
    public async Task<IActionResult> Clear()
    {
        if (Uid is not int me) return Unauthorized();
        if (await AdminGate.Deny(HttpContext, db, cfg, me, StaffRole.Tech) is { } deny) return deny;   // v6.2: apagar exige o painel desbloqueado
        var n = await db.ErrorReports.ExecuteDeleteAsync();
        await AdminGate.Audit(db, HttpContext, me, "Apagou todos os relatórios de erro", n + " relatórios");
        return Ok(new { deleted = n });
    }

    [Authorize, HttpDelete("errors/{id:long}")]
    public async Task<IActionResult> Delete(long id)
    {
        if (Uid is not int me) return Unauthorized();
        if (await AdminGate.Deny(HttpContext, db, cfg, me, StaffRole.Tech) is { } deny) return deny;   // v6.2: apagar exige o painel desbloqueado
        await db.ErrorReports.Where(e => e.Id == id).ExecuteDeleteAsync();
        return NoContent();
    }

    /// <summary>Retrato do servidor agora (útil durante os testes de carga).</summary>
    [Authorize, HttpGet("status")]
    public async Task<IActionResult> Status()
    {
        if (!await IsAdminAsync()) return StatusCode(403, "Só o administrador do servidor VYRON vê o estado do servidor.");
        var p = Process.GetCurrentProcess();
        ThreadPool.GetAvailableThreads(out var freeWorkers, out _);
        ThreadPool.GetMaxThreads(out var maxWorkers, out _);
        var hourAgo = DateTime.UtcNow.AddHours(-1);
        bool lkUp = livekit.Enabled && await livekit.Healthy();
        var rooms = VoiceTracker.Channels().Select(c => new { c.ChannelId, c.Users, c.Video, Mode = VoiceModes.Get(c.ChannelId, livekit.Enabled), Pinned = VoiceModes.PinReason(c.ChannelId) }).ToList();
        return Ok(new
        {
            Version = typeof(DiagnosticsController).Assembly.GetName().Version?.ToString(),
            UptimeMinutes = (int)(DateTime.UtcNow - ErrorSink.StartedAt).TotalMinutes,
            OnlineUsers = PresenceTracker.Count,
            ClientVersions = VoiceSeats.VersionsInUse(),   // v5.9.2: conexões abertas por versão do app (e web)
            VoiceRooms = rooms,
            PendingVoiceLeaves = VoiceRooms.PendingLeaves,
            LiveKit = livekit.Enabled ? (lkUp ? "no ar" : "fora do ar") : "não configurado",
            MemoryMb = p.WorkingSet64 / (1024 * 1024),
            GcHeapMb = GC.GetTotalMemory(false) / (1024 * 1024),
            CpuSeconds = (int)p.TotalProcessorTime.TotalSeconds,
            ThreadPoolBusy = maxWorkers - freeWorkers,
            Errors = new
            {
                LastHour = await db.ErrorReports.AsNoTracking().Where(e => e.LastAt >= hourAgo).SumAsync(e => (int?)e.Count) ?? 0,
                Received = ErrorSink.Current?.Received ?? 0,
                Dropped = ErrorSink.Current?.Dropped ?? 0
            }
        });
    }
}
