using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Hubs;
using Vyron.Server.Models;

namespace Vyron.Server.Services;

/// <summary>v6.3 passo 3: um degrau da escada — com tantos pontos, faz isto. Action: "timeout" (servidor), "kick" (servidor), "suspend" (VYRON), "review" (VYRON: vai para a fila).</summary>
public sealed record LadderStep(int Points, string Action, int Minutes = 0);

/// <summary>v6.3 passo 3: configuração da escada do VYRON (painel /admin). Fica em Data/moderation.json.</summary>
/// v6.3 passo 4: SupportEnabled liga o acolhimento; SupportPhrases = frases extras (além das padrão) que indicam risco à própria pessoa.
public sealed record ModSettings(int PointsTtlDays = 30, Dictionary<string, int>? Points = null, List<LadderStep>? SiteLadder = null, List<LadderStep>? ServerLadder = null,
    bool SupportEnabled = true, List<string>? SupportPhrases = null,
    bool AiEnabled = false, int AiDailyLimit = 300);   // v6.3 passo 5: moderação por IA (segunda camada) e limite de análises por dia

/// <summary>v6.3 passo 3: escada de um servidor (o dono muda; vazio = a padrão do VYRON).</summary>
public sealed record ServerModSettings(bool AutoPunish = true, List<LadderStep>? Ladder = null);

public sealed class ModerationConfig
{
    public static readonly Dictionary<string, int> DefaultPoints = new()
    {
        ["palavrao"] = 1, ["ofensa"] = 1, ["spam"] = 1, ["outro"] = 1, ["sexual"] = 2, ["dados"] = 2,
        ["odio"] = 3, ["autolesao"] = 3, ["ameaca"] = 4, ["menor"] = 5, ["risco"] = 0
    };
    public static readonly List<LadderStep> DefaultServerLadder = new() { new(3, "timeout", 10), new(6, "timeout", 24 * 60), new(10, "kick") };
    public static readonly List<LadderStep> DefaultSiteLadder = new() { new(10, "suspend", 24 * 60), new(20, "suspend", 7 * 24 * 60), new(30, "review") };

    static string FilePath => Path.Combine("Data", "moderation.json");
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    readonly object _gate = new();
    ModSettings _v;

    public ModerationConfig(ILogger<ModerationConfig> log)
    {
        _v = Clean(new ModSettings());
        try { if (File.Exists(FilePath) && JsonSerializer.Deserialize<ModSettings>(File.ReadAllText(FilePath), Json) is { } s) _v = Clean(s); }
        catch (Exception ex) { log.LogWarning("Moderação: arquivo inválido ignorado ({Erro})", ex.Message); }
    }

    public ModSettings Current { get { lock (_gate) return _v; } }

    public static List<LadderStep> CleanLadder(List<LadderStep>? l, List<LadderStep> def, bool site) =>
        (l ?? def).Where(x => x.Points is > 0 and <= 1000 && (site ? x.Action is "suspend" or "review" : x.Action is "timeout" or "kick"))
            .Select(x => x with { Minutes = x.Action is "timeout" or "suspend" ? Math.Clamp(x.Minutes, 1, 60 * 24 * 28) : 0 })
            .GroupBy(x => x.Points).Select(g => g.First()).OrderBy(x => x.Points).Take(8).ToList();

    public static ModSettings Clean(ModSettings s)
    {
        var pts = new Dictionary<string, int>(DefaultPoints);
        if (s.Points != null) foreach (var (k, v) in s.Points) if (pts.ContainsKey(k)) pts[k] = Math.Clamp(v, 0, 50);
        pts["risco"] = 0;   // pedir ajuda nunca vale pontos
        var phrases = (s.SupportPhrases ?? new()).Select(x => (x ?? "").Trim()).Where(x => x.Length is >= 4 and <= 80 && WordFilter.Tokens(x).Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(200).ToList();
        return new ModSettings(Math.Clamp(s.PointsTtlDays, 1, 365), pts, CleanLadder(s.SiteLadder, DefaultSiteLadder, true), CleanLadder(s.ServerLadder, DefaultServerLadder, false), s.SupportEnabled, phrases, s.AiEnabled, Math.Clamp(s.AiDailyLimit, 1, 100000));
    }

    public ModSettings Save(ModSettings s)
    {
        s = Clean(s);
        lock (_gate)
        {
            Directory.CreateDirectory("Data");
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(s, Json));
            File.Move(tmp, FilePath, overwrite: true);
            _v = s;
        }
        return s;
    }

    public int PointsFor(string category) => Current.Points!.TryGetValue(category, out var p) ? p : 1;

    public ServerModSettings ServerSettings(string? json)
    {
        ServerModSettings? s = null;
        try { if (!string.IsNullOrWhiteSpace(json)) s = JsonSerializer.Deserialize<ServerModSettings>(json, Json); } catch { }
        s ??= new ServerModSettings();
        return s with { Ladder = CleanLadder(s.Ladder, Current.ServerLadder!, false) };
    }

    public static string Serialize(ServerModSettings s) => JsonSerializer.Serialize(s, Json);
}

/// <summary>
/// v6.3 passo 3 — Punições com prazo e a escada de pontos.
///  • Cada infração vale pontos (por categoria) e os pontos vencem (padrão 30 dias) — quem melhora volta a ficar limpo.
///  • Ao cruzar um degrau, a punição é automática: no servidor, silenciar (timeout) e expulsar; no VYRON, suspender (só lê) e,
///    no último degrau, mandar para a fila da equipe (banir de vez é sempre uma decisão humana).
///  • De onde vêm os pontos: o filtro (termo bloqueado ou escondido) e denúncias resolvidas (não as arquivadas).
///    "Só avisa a moderação" não dá pontos até alguém confirmar. Pedir ajuda (risco) nunca dá pontos.
///  • Silenciado num servidor: não escreve, não reage, não envia arquivo e não entra na voz desse servidor.
///    Suspenso no VYRON: não escreve em lugar nenhum (servidores e DMs) e não cria servidor; continua lendo.
/// </summary>
public sealed class Discipline(AppDbContext db, ModerationConfig cfg, IHubContext<ChatHub> hub, Membership membership, ServerEvents events, AuditLog audit, ILogger<Discipline> log)
{
    // ── trava de escrita (cache curto; quem aplica/tira limpa o cache) ──
    static readonly ConcurrentDictionary<(int User, int Server), (DateTime? Until, DateTime Loaded)> Cache = new();
    static void Forget(int userId, int? serverId) { Cache.TryRemove((userId, serverId ?? 0), out _); }

    static async Task<DateTime?> ActiveUntil(AppDbContext db, int userId, int? serverId)
    {
        var key = (userId, serverId ?? 0);
        if (Cache.TryGetValue(key, out var c) && DateTime.UtcNow - c.Loaded < TimeSpan.FromSeconds(20)) return c.Until > DateTime.UtcNow ? c.Until : null;
        var now = DateTime.UtcNow;
        var until = await db.Sanctions.AsNoTracking()
            .Where(s => s.UserId == userId && s.LiftedAt == null && s.Until > now && (serverId == null ? s.ServerId == null && s.Kind == "suspension" : s.ServerId == serverId && s.Kind == "timeout"))
            .OrderByDescending(s => s.Until).Select(s => (DateTime?)s.Until).FirstOrDefaultAsync();
        Cache[key] = (until, DateTime.UtcNow);
        return until;
    }

    /// <summary>null = pode escrever. Senão, a mensagem para mostrar (suspensão no VYRON vale em todo lugar).</summary>
    public static async Task<string?> WriteBlock(AppDbContext db, int userId, int? serverId)
    {
        if (await ActiveUntil(db, userId, null) is DateTime s)
            return $"Sua conta está suspensa pela moderação do VYRON até {Local(s)}: você pode ler, mas não pode enviar mensagens.";
        if (serverId is int sid && await ActiveUntil(db, userId, sid) is DateTime t)
            return $"Você está silenciado neste servidor até {Local(t)} (decisão da moderação). Ainda dá para ler os canais.";
        return null;
    }

    static string Local(DateTime utc)
    {
        try { var tz = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo"); return TimeZoneInfo.ConvertTimeFromUtc(utc, tz).ToString("dd/MM 'às' HH:mm") + " (Brasília)"; }
        catch { return utc.ToString("dd/MM HH:mm") + " UTC"; }
    }

    // ── pontos ─────────────────────────────────────────────────
    /// <summary>O filtro bloqueou ou escondeu: pontos no servidor (se foi lá) e no VYRON (se o termo é da lista global).</summary>
    public async Task FromFilter(FilterResult fr, int userId, int? serverId)
    {
        var hit = fr.Hits.Where(h => h.Action is "block" or "hide").OrderByDescending(h => cfg.PointsFor(h.Category)).FirstOrDefault();
        if (hit == null) return;
        var pts = cfg.PointsFor(hit.Category);
        if (pts <= 0) return;
        var note = "Filtro: " + (hit.Global ? "lista do VYRON" : "lista do servidor") + (hit.Action == "block" ? " (bloqueada)" : " (escondida)");
        if (serverId != null) await Add(userId, serverId, pts, hit.Category, "filtro", null, 0, note);
        if (hit.Global) await Add(userId, null, pts, hit.Category, "filtro", null, 0, note);
    }

    /// <summary>Denúncia resolvida (não arquivada): pontos no nível de quem decidiu.</summary>
    public async Task FromReport(Report r, int byUserId, bool site)
    {
        if (r.PointsApplied || r.Status == "dismissed") return;
        r.PointsApplied = true; await db.SaveChangesAsync();
        var pts = cfg.PointsFor(r.Reason);
        if (pts <= 0) return;
        if (site) await Add(r.TargetUserId, null, pts, r.Reason, "denúncia", r.Id, byUserId, $"Denúncia #{r.Id}");
        else if (r.ServerId is int sid) await Add(r.TargetUserId, sid, pts, r.Reason, "denúncia", r.Id, byUserId, $"Denúncia #{r.Id}");
    }

    public async Task<int> ActivePoints(int userId, int? serverId)
    {
        var now = DateTime.UtcNow;
        return await db.Infractions.AsNoTracking().Where(x => x.UserId == userId && x.ServerId == serverId && x.ExpiresAt > now).SumAsync(x => (int?)x.Points) ?? 0;
    }

    async Task Add(int userId, int? serverId, int points, string category, string source, long? reportId, int byUserId, string note)
    {
        var before = await ActivePoints(userId, serverId);
        db.Infractions.Add(new Infraction
        {
            UserId = userId, ServerId = serverId, Points = points, Category = category, Source = source, ReportId = reportId, ByUserId = byUserId,
            ExpiresAt = DateTime.UtcNow.AddDays(cfg.Current.PointsTtlDays), Note = note.Length > 300 ? note[..300] : note
        });
        await db.SaveChangesAsync();
        var after = before + points;
        // degrau cruzado agora (do maior para o menor: só o mais alto vale)
        List<LadderStep> ladder; bool auto = true;
        if (serverId is int sid)
        {
            var json = await db.Servers.AsNoTracking().Where(s => s.Id == sid).Select(s => s.ModerationJson).FirstOrDefaultAsync();
            var ss = cfg.ServerSettings(json); auto = ss.AutoPunish; ladder = ss.Ladder!;
        }
        else ladder = cfg.Current.SiteLadder!;
        if (!auto) return;
        var step = ladder.Where(x => x.Points > before && x.Points <= after).OrderByDescending(x => x.Points).FirstOrDefault();
        if (step == null) return;
        var reason = $"Punição automática: {after} pontos ({WordFilter.Label(category)})";
        log.LogInformation("Escada: usuário {User} chegou a {Pts} pontos ({Scope}) → {Action}", userId, after, serverId?.ToString() ?? "VYRON", step.Action);
        switch (step.Action)
        {
            case "timeout" when serverId is int s1: await Timeout(userId, s1, step.Minutes, reason, 0, automatic: true); break;
            case "kick" when serverId is int s2: await KickAuto(userId, s2, reason); break;
            case "suspend": await Suspend(userId, step.Minutes, reason, 0, automatic: true); break;
            case "review": await ReviewQueue(userId, after); break;
        }
    }

    // ── punições ───────────────────────────────────────────────
    public async Task<Sanction> Timeout(int userId, int serverId, int minutes, string reason, int byUserId, bool automatic = false)
    {
        var s = new Sanction { UserId = userId, ServerId = serverId, Kind = "timeout", Until = DateTime.UtcNow.AddMinutes(Math.Clamp(minutes, 1, 60 * 24 * 28)), Reason = Clip(reason), ByUserId = byUserId, Automatic = automatic };
        db.Sanctions.Add(s); await db.SaveChangesAsync();
        Forget(userId, serverId);
        await audit.Add(serverId, byUserId, automatic ? "Silenciou (automático)" : "Silenciou membro", userId, $"{minutes} min • {s.Reason}");
        var name = await db.Servers.AsNoTracking().Where(x => x.Id == serverId).Select(x => x.Name).FirstOrDefaultAsync() ?? "";
        await hub.Clients.User(userId.ToString()).SendAsync("ModerationNotice", new
        {
            kind = "timeout", serverId, until = s.Until, title = "Você foi silenciado",
            text = $"Você está silenciado no servidor \"{name}\" até {Local(s.Until)}.\n\nMotivo: {s.Reason}\n\nAté lá você pode ler, mas não pode escrever, reagir, enviar arquivos nem entrar na voz desse servidor."
        });
        await KickFromVoice(userId, serverId);
        return s;
    }

    public async Task<Sanction> Suspend(int userId, int minutes, string reason, int byUserId, bool automatic = false)
    {
        var s = new Sanction { UserId = userId, ServerId = null, Kind = "suspension", Until = DateTime.UtcNow.AddMinutes(Math.Clamp(minutes, 1, 60 * 24 * 365)), Reason = Clip(reason), ByUserId = byUserId, Automatic = automatic };
        db.Sanctions.Add(s); await db.SaveChangesAsync();
        Forget(userId, null);
        log.LogWarning("Conta {User} suspensa até {Until} ({Reason})", userId, s.Until, s.Reason);
        await hub.Clients.User(userId.ToString()).SendAsync("ModerationNotice", new
        {
            kind = "suspension", serverId = (int?)null, until = s.Until, title = "Conta suspensa",
            text = $"A moderação do VYRON suspendeu a sua conta até {Local(s.Until)}.\n\nMotivo: {s.Reason}\n\nAté lá você pode ler, mas não pode enviar mensagens nem criar servidores. Acha que foi um engano? Responda pela contestação (em breve) ou fale com a administração."
        });
        foreach (var sid in await db.ServerMembers.AsNoTracking().Where(m => m.UserId == userId).Select(m => m.ServerId).ToListAsync()) await KickFromVoice(userId, sid);
        return s;
    }

    public async Task<bool> Lift(long sanctionId, int byUserId, int? onlyServer = null)
    {
        var s = await db.Sanctions.FirstOrDefaultAsync(x => x.Id == sanctionId && x.LiftedAt == null);
        if (s == null || (onlyServer != null && s.ServerId != onlyServer)) return false;
        s.LiftedAt = DateTime.UtcNow; s.LiftedByUserId = byUserId; await db.SaveChangesAsync();
        Forget(s.UserId, s.ServerId);
        if (s.ServerId is int sid) await audit.Add(sid, byUserId, "Tirou o silêncio", s.UserId);
        await hub.Clients.User(s.UserId.ToString()).SendAsync("ModerationNotice", new { kind = "lifted", serverId = s.ServerId, title = "Punição retirada", text = s.Kind == "suspension" ? "A suspensão da sua conta foi retirada." : "Você não está mais silenciado no servidor." });
        return true;
    }

    async Task KickAuto(int userId, int serverId, string reason)
    {
        var target = await db.ServerMembers.FirstOrDefaultAsync(x => x.ServerId == serverId && x.UserId == userId);
        if (target == null || target.Role is "Owner" or "Admin") return;   // dono e admins nunca saem sozinhos
        db.MemberRoles.RemoveRange(db.MemberRoles.Where(m => m.ServerId == serverId && m.UserId == userId));
        db.ServerMembers.Remove(target);
        await db.SaveChangesAsync();
        await audit.Add(serverId, 0, "Expulsou (automático)", userId, Clip(reason));
        await membership.Detach(serverId, userId, notifyRemoved: true, by: "a moderação automática");
        await events.RolesChanged(serverId);
    }

    /// <summary>Último degrau do VYRON: vai para a fila da equipe decidir (banir é sempre uma decisão humana).</summary>
    async Task ReviewQueue(int userId, int points)
    {
        var name = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Username).FirstOrDefaultAsync() ?? "#" + userId;
        db.Reports.Add(new Report
        {
            ReporterUserId = 0, TargetUserId = userId, Scope = "profile", Reason = "outro", Level = "site", PointsApplied = true,
            Note = $"Reincidência: {points} pontos ativos no VYRON. Decida se a conta deve ser desativada.",
            Evidence = JsonSerializer.Serialize(new { autor = name, autorId = userId, pontos = points })
        });
        await db.SaveChangesAsync();
    }

    /// <summary>Tira das salas de voz desse servidor (o app sai sozinho ao receber o aviso).</summary>
    async Task KickFromVoice(int userId, int serverId)
    {
        try
        {
            foreach (var (conn, m) in VoiceTracker.ConnectionsOf(userId).Where(x => x.Member.ServerId == serverId).ToList())
                await hub.Clients.Client(conn).SendAsync("VoiceKicked", m.ChannelId, "a moderação");
        }
        catch { }
    }

    static string Clip(string s) => s.Length > 300 ? s[..300] : s;

    /// <summary>Ficha de alguém (pontos ativos, punições ativas e histórico curto) para as telas de moderação.</summary>
    public async Task<object> Record(int userId, int? serverId)
    {
        var now = DateTime.UtcNow;
        var inf = await db.Infractions.AsNoTracking().Where(x => x.UserId == userId && x.ServerId == serverId).OrderByDescending(x => x.Id).Take(30).ToListAsync();
        var sanc = await db.Sanctions.AsNoTracking().Where(x => x.UserId == userId && (serverId == null ? x.ServerId == null : x.ServerId == serverId)).OrderByDescending(x => x.Id).Take(20).ToListAsync();
        return new
        {
            points = inf.Where(x => x.ExpiresAt > now).Sum(x => x.Points),
            infractions = inf.Select(x => new { x.Id, x.CreatedAt, x.Points, category = WordFilter.Label(x.Category), x.Source, x.Note, active = x.ExpiresAt > now, x.ExpiresAt }),
            sanctions = sanc.Select(x => new { x.Id, x.Kind, x.Until, x.Reason, x.Automatic, x.CreatedAt, x.LiftedAt, active = x.LiftedAt == null && x.Until > now })
        };
    }
}
