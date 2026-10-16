using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Dtos;
using Vyron.Server.Models;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v6.3 — Moderação do lado do usuário e do servidor: denunciar (mensagem, mensagem direta, perfil), fila de denúncias do
/// servidor (quem tem "Gerenciar mensagens") e filtro de palavras do servidor (quem tem "Gerenciar servidor").
/// </summary>
[Authorize, ApiController, Route("api")]
public sealed class ModerationController(AppDbContext db, ModerationService mod, WordFilter filter, ServerPermissionService perms, AuditLog audit, Discipline discipline, ModerationConfig modCfg) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet("reports/reasons"), DisableRateLimiting]
    public IActionResult ReasonList() => Ok(ModerationService.Reasons.Select(x => new { id = x.Key, label = x.Value }));

    [HttpPost("reports"), EnableRateLimiting("report")]
    public async Task<IActionResult> Create(ReportRequest r)
    {
        var note = (r.Note ?? "").Trim();
        var (report, error) = r.Scope switch
        {
            "message" when r.MessageId is long mid => await mod.FromChannelMessage(Uid, mid, r.Reason, note),
            "dm" when r.MessageId is long dmid => await mod.FromDirectMessage(Uid, dmid, r.Reason, note),
            "profile" when r.UserId is int uid => await mod.FromProfile(Uid, uid, r.Reason, note),
            _ => (null, "Denúncia inválida.")
        };
        if (report == null) return BadRequest(error);
        // passo 4: avisou que alguém corre risco → a pessoa recebe o recado de apoio (anônimo; com trava de tempo)
        if (r.Reason == "risco" && report.TargetUserId != Uid && SupportCare.ConcernAllowed(Uid, report.TargetUserId))
            await SupportCare.Notice(HttpContext.RequestServices.GetRequiredService<Microsoft.AspNetCore.SignalR.IHubContext<Vyron.Server.Hubs.ChatHub>>(), db, report.TargetUserId, "concern");
        return Ok(new
        {
            id = report.Id, level = report.Level,
            message = r.Reason == "risco" ? "Obrigado por se importar 💛 A equipe do VYRON foi avisada e a pessoa vai receber um recado de apoio (sem saber quem pediu). Se for urgente, ligue 192 ou 190." : report.Level == "site" ? "Denúncia enviada para a equipe do VYRON. Obrigado — vamos analisar." : "Denúncia enviada para a moderação do servidor. Obrigado!"
        });
    }

    // ── fila do servidor ───────────────────────────────────────
    [HttpGet("servers/{serverId:int}/reports"), DisableRateLimiting]
    public async Task<IActionResult> ServerQueue(int serverId, [FromQuery] string status = "open")
    {
        if (!await perms.Has(serverId, Uid, Perm.ManageMessages)) return StatusCode(403, "Só a moderação do servidor vê as denúncias.");
        var q = db.Reports.AsNoTracking().Where(x => x.ServerId == serverId && x.Level == "server");
        q = status == "open" ? q.Where(x => x.Status == "open") : q;
        var rows = await q.OrderByDescending(x => x.Id).Take(200).ToListAsync();
        var sentUp = await db.Reports.CountAsync(x => x.ServerId == serverId && x.Level == "site" && x.Status == "open");
        return Ok(new
        {
            reports = await mod.Rows(rows), open = await db.Reports.CountAsync(x => x.ServerId == serverId && x.Level == "server" && x.Status == "open"),
            sentToVyron = sentUp, actions = ModerationService.ServerActions,
            can = new { kick = await perms.Has(serverId, Uid, Perm.KickMembers), ban = await perms.Has(serverId, Uid, Perm.BanMembers) }
        });
    }

    [HttpPost("servers/{serverId:int}/reports/{id:long}/resolve")]
    public async Task<IActionResult> ServerResolve(int serverId, long id, ResolveReportRequest r)
    {
        if (!await perms.Has(serverId, Uid, Perm.ManageMessages)) return StatusCode(403, "Só a moderação do servidor resolve denúncias.");
        var rep = await db.Reports.FirstOrDefaultAsync(x => x.Id == id && x.ServerId == serverId && x.Level == "server");
        if (rep == null) return NotFound();
        if (rep.TargetUserId == Uid) return BadRequest("Você não pode resolver uma denúncia contra você mesmo.");
        if (!ModerationService.ServerActions.Contains(r.Action)) return BadRequest("Ação inválida.");
        var err = await mod.Resolve(rep, Uid, r.Action, (r.Note ?? "").Trim(), site: false, r.Minutes);
        return err == null ? NoContent() : BadRequest(err);
    }

    // ── v6.3 passo 3: punições do servidor ─────────────────────
    /// <summary>Escada automática do servidor, punições ativas e a tabela de pontos (definida pelo VYRON).</summary>
    [HttpGet("servers/{serverId:int}/moderation"), DisableRateLimiting]
    public async Task<IActionResult> ServerModeration(int serverId)
    {
        if (!await perms.Has(serverId, Uid, Perm.ManageMessages)) return StatusCode(403, "Só a moderação do servidor.");
        var json = await db.Servers.AsNoTracking().Where(s => s.Id == serverId).Select(s => s.ModerationJson).FirstOrDefaultAsync();
        var now = DateTime.UtcNow;
        var active = await db.Sanctions.AsNoTracking().Where(s => s.ServerId == serverId && s.Kind == "timeout" && s.LiftedAt == null && s.Until > now).OrderBy(s => s.Until).ToListAsync();
        var ids = active.Select(s => s.UserId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);
        return Ok(new
        {
            settings = modCfg.ServerSettings(json), defaults = modCfg.Current.ServerLadder, points = modCfg.Current.Points, ttlDays = modCfg.Current.PointsTtlDays,
            active = active.Select(s => new { s.Id, s.UserId, user = names.GetValueOrDefault(s.UserId, "#" + s.UserId), s.Until, s.Reason, s.Automatic, s.CreatedAt }),
            can = new { configure = await perms.Has(serverId, Uid, Perm.ManageServer), timeout = await perms.Has(serverId, Uid, Perm.KickMembers) }
        });
    }

    [HttpPut("servers/{serverId:int}/moderation")]
    public async Task<IActionResult> SaveServerModeration(int serverId, ServerModRequest r)
    {
        if (!await perms.Has(serverId, Uid, Perm.ManageServer)) return StatusCode(403, "Só quem gerencia o servidor muda a escada.");
        var s = await db.Servers.FirstOrDefaultAsync(x => x.Id == serverId); if (s == null) return NotFound();
        var clean = new ServerModSettings(r.AutoPunish, ModerationConfig.CleanLadder(r.Ladder, modCfg.Current.ServerLadder!, site: false));
        s.ModerationJson = ModerationConfig.Serialize(clean);
        await db.SaveChangesAsync();
        await audit.Add(serverId, Uid, "Mudou a punição automática", null, clean.AutoPunish ? string.Join(", ", clean.Ladder!.Select(x => $"{x.Points} pts → {x.Action}{(x.Minutes > 0 ? $" {x.Minutes} min" : "")}")) : "desligada");
        return Ok(clean);
    }

    /// <summary>Silenciar alguém (timeout) — quem tem "Expulsar membros", só abaixo do próprio cargo.</summary>
    [HttpPost("servers/{serverId:int}/members/{userId:int}/timeout")]
    public async Task<IActionResult> TimeoutMember(int serverId, int userId, SanctionRequest r)
    {
        if (!await perms.Has(serverId, Uid, Perm.KickMembers)) return StatusCode(403, "Você não tem permissão para silenciar membros.");
        if (userId == Uid) return BadRequest("Você não pode silenciar a si mesmo.");
        if (!await db.ServerMembers.AnyAsync(m => m.ServerId == serverId && m.UserId == userId)) return NotFound("Essa pessoa não está no servidor.");
        if (!await perms.Outranks(serverId, Uid, userId)) return StatusCode(403, "Você só pode silenciar pessoas com cargo abaixo do seu.");
        if (r.Minutes < 1 || r.Minutes > 60 * 24 * 28) return BadRequest("Tempo inválido (de 1 minuto a 28 dias).");
        var s = await discipline.Timeout(userId, serverId, r.Minutes, string.IsNullOrWhiteSpace(r.Reason) ? "Decisão da moderação" : r.Reason.Trim(), Uid);
        return Ok(new { s.Id, s.Until });
    }

    [HttpDelete("servers/{serverId:int}/sanctions/{id:long}")]
    public async Task<IActionResult> LiftTimeout(int serverId, long id)
    {
        if (!await perms.Has(serverId, Uid, Perm.KickMembers)) return StatusCode(403, "Você não tem permissão para tirar o silêncio.");
        return await discipline.Lift(id, Uid, onlyServer: serverId) ? NoContent() : NotFound();
    }

    /// <summary>Ficha da pessoa neste servidor: pontos ativos, histórico e punições.</summary>
    [HttpGet("servers/{serverId:int}/members/{userId:int}/record"), DisableRateLimiting]
    public async Task<IActionResult> MemberRecord(int serverId, int userId)
    {
        if (!await perms.Has(serverId, Uid, Perm.ManageMessages)) return StatusCode(403, "Só a moderação do servidor.");
        return Ok(await discipline.Record(userId, serverId));
    }

    // ── filtro do servidor ─────────────────────────────────────
    [HttpGet("servers/{serverId:int}/filter"), DisableRateLimiting]
    public async Task<IActionResult> ServerFilter(int serverId)
    {
        if (!await perms.Has(serverId, Uid, Perm.ManageServer)) return StatusCode(403, "Só quem gerencia o servidor mexe no filtro.");
        var rules = await db.FilterRules.AsNoTracking().Where(x => x.ServerId == serverId).OrderBy(x => x.Term).ToListAsync();
        return Ok(new
        {
            rules = rules.Select(x => new { x.Id, x.Term, x.Match, x.Action, x.Category, categoryLabel = WordFilter.Label(x.Category), x.CreatedAt }),
            globalCount = await db.FilterRules.CountAsync(x => x.ServerId == null),
            categories = WordFilter.Categories.Select(x => new { id = x.Key, label = x.Value })
        });
    }

    [HttpPost("servers/{serverId:int}/filter")]
    public async Task<IActionResult> AddServerRule(int serverId, FilterRuleRequest r)
    {
        if (!await perms.Has(serverId, Uid, Perm.ManageServer)) return StatusCode(403, "Só quem gerencia o servidor mexe no filtro.");
        if (FilterRules.Problem(r, allowRegex: false) is string p) return BadRequest(p);
        if (await db.FilterRules.CountAsync(x => x.ServerId == serverId) >= 500) return BadRequest("Limite de 500 termos por servidor.");
        var term = r.Term.Trim();
        if (await db.FilterRules.AnyAsync(x => x.ServerId == serverId && x.Term == term)) return Conflict("Esse termo já está na lista.");
        var rule = new FilterRule { ServerId = serverId, Term = term, Match = r.Match, Action = r.Action, Category = r.Category, CreatedByUserId = Uid };
        db.FilterRules.Add(rule); await db.SaveChangesAsync();
        filter.Invalidate();
        await audit.Add(serverId, Uid, "Adicionou termo ao filtro", null, $"{WordFilter.Label(rule.Category)} • {rule.Action}");
        return Ok(new { rule.Id });
    }

    [HttpDelete("servers/{serverId:int}/filter/{id:int}")]
    public async Task<IActionResult> RemoveServerRule(int serverId, int id)
    {
        if (!await perms.Has(serverId, Uid, Perm.ManageServer)) return StatusCode(403, "Só quem gerencia o servidor mexe no filtro.");
        var n = await db.FilterRules.Where(x => x.Id == id && x.ServerId == serverId).ExecuteDeleteAsync();
        if (n == 0) return NotFound();
        filter.Invalidate();
        await audit.Add(serverId, Uid, "Removeu termo do filtro");
        return NoContent();
    }

    /// <summary>Testar uma frase: mostra o que aconteceria (lista global + a do servidor).</summary>
    [HttpPost("servers/{serverId:int}/filter/test")]
    public async Task<IActionResult> TestServer(int serverId, FilterTestRequest r)
    {
        if (!await perms.Has(serverId, Uid, Perm.ManageServer)) return StatusCode(403, "Só quem gerencia o servidor mexe no filtro.");
        return Ok(FilterRules.TestResult(await filter.Check(r.Text, serverId), showGlobalTerms: false));
    }
}

/// <summary>v6.3 — Validação dos termos e resposta do "testar" (usada pelo servidor e pelo painel admin).</summary>
public static class FilterRules
{
    public static string? Problem(FilterRuleRequest r, bool allowRegex)
    {
        var t = (r.Term ?? "").Trim();
        if (t.Length < 2 || t.Length > (r.Match == "regex" ? 200 : 100)) return "O termo precisa ter de 2 a 100 caracteres.";
        if (!WordFilter.Matches.Contains(r.Match) || (r.Match == "regex" && !allowRegex)) return "Tipo de busca inválido.";
        if (!WordFilter.Actions.Contains(r.Action)) return "Ação inválida.";
        if (!WordFilter.Categories.ContainsKey(r.Category)) return "Categoria inválida.";
        if (r.Match == "regex") { try { _ = new System.Text.RegularExpressions.Regex(t, System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(50)); } catch { return "Expressão regular inválida."; } }
        else if (WordFilter.Tokens(t).Length == 0) return "O termo precisa ter letras ou números.";
        return null;
    }

    public static object TestResult(FilterResult fr, bool showGlobalTerms) => new
    {
        blocked = fr.Blocked, message = fr.BlockMessage, text = fr.Text,
        outcome = fr.Blocked ? "bloqueada" : fr.Hits.Any(h => h.Action == "hide") ? "escondida" : fr.Hits.Count > 0 ? "enviada e marcada para a moderação" : "enviada normalmente",
        hits = fr.Hits.Select(h => new { term = h.Global && !showGlobalTerms ? "(termo da lista do VYRON)" : h.Term, h.Action, category = WordFilter.Label(h.Category), h.Global }),
        // passo 4: sinal de risco à própria pessoa (a mensagem sai normal; a pessoa recebe o recado de apoio)
        support = fr.Risk == null ? null : fr.Risk.Joking ? "Parece pedido de ajuda (com risada): só a pessoa recebe o recado de apoio, sem alertar a moderação."
            : "Parece pedido de ajuda: a mensagem sai normal, sem punição; a pessoa recebe o recado de apoio (CVV 188) e a moderação um alerta discreto."
    };
}

/// <summary>v6.3 — Painel /admin: fila de denúncias do VYRON e lista global de palavras (exige o painel desbloqueado; tudo vai para o registro).</summary>
[Authorize, ApiController, Route("api/admin"), EnableRateLimiting("admin"), TypeFilter(typeof(AdminAuditFilter))]
public sealed class AdminModerationController(AppDbContext db, IConfiguration cfg, ModerationService mod, WordFilter filter, Discipline discipline, ModerationConfig modCfg, AiModeration ai) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    async Task<ObjectResult?> Gate() => await AdminGate.Deny(HttpContext, db, cfg, Uid, StaffRole.Mod);   // v6.3: só moderação (e o dono)

    [HttpGet("reports")]
    public async Task<IActionResult> Queue([FromQuery] string status = "open", [FromQuery] string level = "site")
    {
        if (await Gate() is { } deny) return deny;
        var q = db.Reports.AsNoTracking().AsQueryable();
        if (level != "all") q = q.Where(x => x.Level == "site");
        if (status == "open") q = q.Where(x => x.Status == "open");
        var rows = await q.OrderByDescending(x => x.Reason == "menor" || x.Reason == "risco" || x.Reason == "ameaca").ThenByDescending(x => x.Id).Take(300).ToListAsync();
        return Ok(new
        {
            reports = await mod.Rows(rows), actions = ModerationService.SiteActions,
            open = await db.Reports.CountAsync(x => x.Level == "site" && x.Status == "open"),
            openServers = await db.Reports.CountAsync(x => x.Level == "server" && x.Status == "open")
        });
    }

    [HttpPost("reports/{id:long}/resolve")]
    public async Task<IActionResult> Resolve(long id, ResolveReportRequest r)
    {
        if (await Gate() is { } deny) return deny;
        var rep = await db.Reports.FirstOrDefaultAsync(x => x.Id == id); if (rep == null) return NotFound();
        if (!ModerationService.SiteActions.Contains(r.Action)) return BadRequest("Ação inválida.");
        var err = await mod.Resolve(rep, Uid, r.Action, (r.Note ?? "").Trim(), site: true, r.Minutes);
        return err == null ? NoContent() : BadRequest(err);
    }

    // ── v6.3 passo 3: pontos, escada do VYRON e suspensões ──
    [HttpGet("moderation")]
    public async Task<IActionResult> Settings()
    {
        if (await Gate() is { } deny) return deny;
        var now = DateTime.UtcNow;
        var active = await db.Sanctions.AsNoTracking().Where(s => s.Kind == "suspension" && s.LiftedAt == null && s.Until > now).OrderBy(s => s.Until).ToListAsync();
        var timeouts = await db.Sanctions.CountAsync(s => s.Kind == "timeout" && s.LiftedAt == null && s.Until > now);
        var ids = active.Select(s => s.UserId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);
        return Ok(new
        {
            settings = modCfg.Current, defaults = new { points = ModerationConfig.DefaultPoints, site = ModerationConfig.DefaultSiteLadder, server = ModerationConfig.DefaultServerLadder },
            categories = WordFilter.Categories.Select(x => new { id = x.Key, label = x.Value }).Concat(new[] { new { id = "menor", label = "envolve menor" }, new { id = "risco", label = "risco à própria pessoa (nunca pune)" } }),
            suspended = active.Select(s => new { s.Id, s.UserId, user = names.GetValueOrDefault(s.UserId, "#" + s.UserId), s.Until, s.Reason, s.Automatic, s.CreatedAt }),
            activeTimeouts = timeouts, supportDefaults = SupportCare.DefaultPhrases,
            ai = new { openAi = ai.HasOpenAi, anthropic = ai.HasAnthropic, usedToday = ai.UsedToday }   // v6.3 passo 5: só diz se a chave existe (nunca a chave)
        });
    }

    [HttpPut("moderation")]
    public async Task<IActionResult> SaveSettings(ModSettings body)
    {
        if (await Gate() is { } deny) return deny;
        var s = modCfg.Save(body with { Points = body.Points == null ? null : body.Points.Where(x => x.Key != "risco").ToDictionary(x => x.Key, x => x.Value) });   // pedir ajuda nunca vale pontos
        return Ok(s);
    }

    [HttpPost("users/{id:int}/suspend")]
    public async Task<IActionResult> SuspendUser(int id, SanctionRequest r)
    {
        if (await Gate() is { } deny) return deny;
        if (id == Uid) return BadRequest("Você não pode suspender a si mesmo.");
        if (SiteAdmins.IsRoot(cfg, id)) return BadRequest("Essa conta é o administrador principal.");
        if (!await db.Users.AnyAsync(u => u.Id == id)) return NotFound();
        if (r.Minutes < 1 || r.Minutes > 60 * 24 * 365) return BadRequest("Tempo inválido.");
        var s = await discipline.Suspend(id, r.Minutes, string.IsNullOrWhiteSpace(r.Reason) ? "Decisão da administração" : r.Reason.Trim(), Uid);
        return Ok(new { s.Id, s.Until });
    }

    [HttpDelete("sanctions/{id:long}")]
    public async Task<IActionResult> Lift(long id)
    {
        if (await Gate() is { } deny) return deny;
        return await discipline.Lift(id, Uid) ? NoContent() : NotFound();
    }

    [HttpGet("users/{id:int}/record")]
    public async Task<IActionResult> Record(int id)
    {
        if (await Gate() is { } deny) return deny;
        return Ok(await discipline.Record(id, null));
    }

    [HttpGet("filter")]
    public async Task<IActionResult> GlobalFilter()
    {
        if (await Gate() is { } deny) return deny;
        var rules = await db.FilterRules.AsNoTracking().Where(x => x.ServerId == null).OrderBy(x => x.Category).ThenBy(x => x.Term).ToListAsync();
        return Ok(new
        {
            rules = rules.Select(x => new { x.Id, x.Term, x.Match, x.Action, x.Category, categoryLabel = WordFilter.Label(x.Category), x.CreatedAt }),
            serverRules = await db.FilterRules.CountAsync(x => x.ServerId != null),
            categories = WordFilter.Categories.Select(x => new { id = x.Key, label = x.Value })
        });
    }

    [HttpPost("filter")]
    public async Task<IActionResult> AddGlobal(FilterRuleRequest r)
    {
        if (await Gate() is { } deny) return deny;
        if (FilterRules.Problem(r, allowRegex: true) is string p) return BadRequest(p);
        var term = r.Term.Trim();
        if (await db.FilterRules.AnyAsync(x => x.ServerId == null && x.Term == term)) return Conflict("Esse termo já está na lista.");
        var rule = new FilterRule { ServerId = null, Term = term, Match = r.Match, Action = r.Action, Category = r.Category, CreatedByUserId = Uid };
        db.FilterRules.Add(rule); await db.SaveChangesAsync();
        filter.Invalidate();
        return Ok(new { rule.Id });
    }

    [HttpDelete("filter/{id:int}")]
    public async Task<IActionResult> RemoveGlobal(int id)
    {
        if (await Gate() is { } deny) return deny;
        var n = await db.FilterRules.Where(x => x.Id == id && x.ServerId == null).ExecuteDeleteAsync();
        if (n == 0) return NotFound();
        filter.Invalidate();
        return NoContent();
    }

    [HttpPost("filter/test")]
    public async Task<IActionResult> Test(FilterTestRequest r)
    {
        if (await Gate() is { } deny) return deny;
        return Ok(FilterRules.TestResult(await filter.Check(r.Text, null), showGlobalTerms: true));
    }

    /// <summary>Coloca na lista global os termos da lista inicial que ainda não estão lá.</summary>
    [HttpPost("filter/starter")]
    public async Task<IActionResult> Starter()
    {
        if (await Gate() is { } deny) return deny;
        int added = await Seed(db, Uid);
        filter.Invalidate();
        return Ok(new { added });
    }

    public static async Task<int> Seed(AppDbContext db, int by)
    {
        var have = (await db.FilterRules.Where(x => x.ServerId == null).Select(x => x.Term).ToListAsync()).ToHashSet();
        int n = 0;
        foreach (var (term, match, action, cat) in WordFilter.Starter)
            if (!have.Contains(term)) { db.FilterRules.Add(new FilterRule { Term = term, Match = match, Action = action, Category = cat, CreatedByUserId = by }); n++; }
        await db.SaveChangesAsync();
        return n;
    }
}
