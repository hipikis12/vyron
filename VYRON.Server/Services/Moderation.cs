using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Hubs;
using Vyron.Server.Models;

namespace Vyron.Server.Services;

/// <summary>v6.3: o que o filtro achou numa mensagem.</summary>
public sealed record FilterHit(int RuleId, string Term, string Action, string Category, bool Global);

/// <summary>v6.3: resultado do filtro — texto final (talvez escondido em spoiler), recusa ou nada.</summary>
/// v6.3 passo 4: Risk = sinal de risco à própria pessoa (a mensagem sai normal; Wellbeing.After manda o recado de apoio).
public sealed record FilterResult(string Text, string? BlockMessage, IReadOnlyList<FilterHit> Hits, SelfRiskSignal? Risk = null)
{
    public bool Blocked => BlockMessage != null;
    public bool Flag => Hits.Any(h => h.Action is "flag" or "hide");   // escondida ou marcada: a moderação fica sabendo
    public static readonly FilterResult Clean = new("", null, Array.Empty<FilterHit>());
}

/// <summary>
/// v6.3 — Filtro de palavras em dois níveis:
///  • Global (dono do VYRON, painel /admin): vale em todos os servidores e nas mensagens diretas; ninguém desliga.
///  • Do servidor (dono/admins do servidor): só vale ali; soma com a global — o servidor pode ser mais rígido, nunca mais solto.
/// Cada termo tem uma ação: "block" (a mensagem não é enviada), "hide" (vai escondida como spoiler e a moderação é avisada)
/// ou "flag" (vai normal e vira denúncia automática para a moderação olhar).
/// Normalização contra disfarces: minúsculas, sem acentos, leetspeak (p0rr4), letras separadas (p.o.r.r.a) e repetidas (viadooo).
/// "word" casa palavras inteiras (evita pegar "ânus" dentro de "bônus"); "contains" casa em qualquer lugar, mesmo grudado.
/// </summary>
public sealed class WordFilter(IServiceScopeFactory scopes, ModerationConfig modCfg)
{
    public static readonly string[] Actions = { "block", "hide", "flag" };
    public static readonly string[] Matches = { "word", "contains", "regex" };
    public static readonly Dictionary<string, string> Categories = new()
    {
        ["ofensa"] = "ofensa", ["odio"] = "discurso de ódio", ["sexual"] = "conteúdo sexual", ["ameaca"] = "ameaça",
        ["autolesao"] = "incentivo a se machucar", ["dados"] = "dados pessoais", ["spam"] = "spam ou golpe", ["palavrao"] = "palavrão", ["outro"] = "outro"
    };

    sealed record Compiled(int Id, int? ServerId, string Term, string[] Tokens, string Squash, string Match, string Action, string Category, Regex? Rx);
    List<Compiled>? _rules;
    readonly SemaphoreSlim _gate = new(1, 1);

    public void Invalidate() => _rules = null;

    async Task<List<Compiled>> Rules()
    {
        var r = _rules;
        if (r != null) return r;
        await _gate.WaitAsync();
        try
        {
            if (_rules != null) return _rules;
            using var s = scopes.CreateScope();
            var db = s.ServiceProvider.GetRequiredService<AppDbContext>();
            var rows = await db.FilterRules.AsNoTracking().ToListAsync();
            _rules = rows.Select(x =>
            {
                Regex? rx = null;
                if (x.Match == "regex") { try { rx = new Regex(x.Term, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50)); } catch { } }
                var tokens = Tokens(x.Term);
                return new Compiled(x.Id, x.ServerId, x.Term, tokens, string.Concat(tokens), x.Match, x.Action, x.Category, rx);
            }).Where(x => x.Match == "regex" ? x.Rx != null : x.Squash.Length > 0).ToList();
            return _rules;
        }
        finally { _gate.Release(); }
    }

    // ── normalização ───────────────────────────────────────────
    static readonly Dictionary<char, char> Leet = new() { ['0'] = 'o', ['1'] = 'i', ['3'] = 'e', ['4'] = 'a', ['5'] = 's', ['7'] = 't', ['8'] = 'b', ['@'] = 'a', ['$'] = 's', ['!'] = 'i', ['|'] = 'i' };

    /// <summary>Texto → palavras normalizadas (letras soltas seguidas viram uma palavra: "p o r r a" → "pora").</summary>
    public static string[] Tokens(string text)
    {
        var d = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var plain = new StringBuilder(d.Length);
        foreach (var ch in d) if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) plain.Append(ch);   // tira acentos
        var sb = new StringBuilder(plain.Length);
        for (int i = 0; i < plain.Length; i++)
        {
            var ch = plain[i];
            // números viram letras sempre (p0rr4); símbolos (@ $ ! |) só no meio da palavra ("FDP!" não vira "fdpi")
            bool inWord = i + 1 < plain.Length && char.IsLetterOrDigit(plain[i + 1]) && i > 0 && char.IsLetterOrDigit(plain[i - 1]);
            var c = Leet.TryGetValue(ch, out var l) && (char.IsDigit(ch) || inWord) ? l : ch;
            sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
        }
        var raw = sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var outp = new List<string>(raw.Length);
        var run = new StringBuilder();
        foreach (var t in raw)
        {
            if (t.Length == 1) { run.Append(t); continue; }      // letras separadas por ponto/espaço
            if (run.Length > 0) { outp.Add(Collapse(run.ToString())); run.Clear(); }
            outp.Add(Collapse(t));
        }
        if (run.Length > 0) outp.Add(Collapse(run.ToString()));
        return outp.Where(x => x.Length > 0).ToArray();
    }

    /// <summary>Letras repetidas viram uma ("viadooo" → "viado", "porra" → "pora" — o termo passa pela mesma conta).</summary>
    static string Collapse(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) if (sb.Length == 0 || sb[^1] != c) sb.Append(c);
        return sb.ToString();
    }

    static bool HasSequence(string[] text, string[] term)
    {
        if (term.Length == 0 || term.Length > text.Length) return false;
        for (int i = 0; i + term.Length <= text.Length; i++)
        {
            int k = 0;
            while (k < term.Length && text[i + k] == term[k]) k++;
            if (k == term.Length) return true;
        }
        return false;
    }

    // ── conferir ───────────────────────────────────────────────
    /// <summary>Confere o texto contra a lista global e (se houver) a do servidor. DMs: serverId null (só a global).</summary>
    public async Task<FilterResult> Check(string? text, int? serverId)
    {
        if (string.IsNullOrWhiteSpace(text)) return FilterResult.Clean with { Text = text ?? "" };
        var tokens = Tokens(text);
        var cfg = modCfg.Current;
        var risk = cfg.SupportEnabled ? SupportCare.Detect(text, tokens, cfg.SupportPhrases) : null;   // passo 4
        var rules = await Rules();
        var hits = new List<FilterHit>();
        if (rules.Count > 0)
        {
            var squash = string.Concat(tokens);
            foreach (var r in rules)
            {
                if (r.ServerId != null && r.ServerId != serverId) continue;
                bool hit = r.Match switch
                {
                    "contains" => squash.Contains(r.Squash, StringComparison.Ordinal),
                    "regex" => SafeRegex(r.Rx!, text),
                    _ => HasSequence(tokens, r.Tokens) || (r.Tokens.Length > 1 && squash.Contains(r.Squash, StringComparison.Ordinal))
                };
                if (hit) hits.Add(new FilterHit(r.Id, r.Term, r.Action, r.Category, r.ServerId == null));
            }
        }
        // passo 4: "vou se matar" bate em "se mata" (incentivo) — quem fala de si mesmo não é escondido nem punido
        if (risk != null && !risk.Incite) hits.RemoveAll(h => h.Category == "autolesao");
        return Compose(text, hits) with { Risk = risk };
    }

    static FilterResult Compose(string text, List<FilterHit> hits)
    {
        if (hits.Count == 0) return new FilterResult(text, null, hits);
        var block = hits.FirstOrDefault(h => h.Action == "block");
        if (block != null)
            return new FilterResult(text, $"Sua mensagem não foi enviada: ela tem um termo bloqueado {(block.Global ? "pelas regras do VYRON" : "neste servidor")} ({Label(block.Category)}). Reescreva sem ele.", hits);
        var hide = hits.FirstOrDefault(h => h.Action == "hide");
        if (hide != null)
            return new FilterResult($"⚠️ Ocultada pelo filtro ({Label(hide.Category)}) — clique para ver: ||{text.Replace("||", "")}||", null, hits);
        return new FilterResult(text, null, hits);
    }

    /// <summary>Nomes (perfil, servidor, canal): qualquer termo "block" ou "hide" da lista global recusa o nome.</summary>
    public async Task<string?> NameProblem(string? name, int? serverId = null)
    {
        var r = await Check(name, serverId);
        var h = r.Hits.FirstOrDefault(x => x.Action is "block" or "hide");
        return h == null ? null : $"Esse nome tem um termo não permitido ({Label(h.Category)}). Escolha outro.";
    }

    public static string Label(string category) => Categories.TryGetValue(category, out var l) ? l : category;

    static bool SafeRegex(Regex rx, string text) { try { return rx.IsMatch(text); } catch (RegexMatchTimeoutException) { return false; } }

    /// <summary>Lista inicial da lista global (só se a global estiver vazia na primeira vez). O admin revisa e muda no painel.</summary>
    public static readonly (string Term, string Match, string Action, string Category)[] Starter =
    {
        // ofensas pesadas: escondidas (quem quiser vê clicando) e a moderação é avisada
        ("filho da puta", "word", "hide", "ofensa"), ("fdp", "word", "hide", "ofensa"), ("vai tomar no cu", "word", "hide", "ofensa"), ("vtnc", "word", "hide", "ofensa"),
        ("arrombado", "word", "hide", "ofensa"), ("vagabunda", "word", "hide", "ofensa"), ("desgraçado", "word", "hide", "ofensa"),
        // discurso de ódio: não é enviado
        ("traveco", "word", "block", "odio"), ("crioulo", "word", "block", "odio"), ("macaco imundo", "word", "block", "odio"),
        ("viado", "word", "hide", "odio"), ("retardado", "word", "hide", "odio"),
        // incentivo a se machucar: escondido + vai para a fila (quem fala de si mesmo — "vou se matar" — é poupado: passo 4)
        ("se mata", "word", "hide", "autolesao"), ("vai se matar", "word", "hide", "autolesao"), ("se mate", "word", "hide", "autolesao"), ("kys", "word", "hide", "autolesao"),
        // ameaças: vão normais, mas viram denúncia automática
        ("vou te matar", "word", "flag", "ameaca"), ("te mato", "word", "flag", "ameaca"), ("vou te achar", "word", "flag", "ameaca"),
        // dados pessoais: CPF escondido
        (@"\b\d{3}\.?\d{3}\.?\d{3}-?\d{2}\b", "regex", "hide", "dados"),
    };
}

/// <summary>
/// v6.3 — Denúncias: criar (pelo usuário ou pelo filtro), avisar a moderação, resolver (apagar, avisar, expulsar, banir,
/// repassar ao VYRON, desativar conta) e responder a quem denunciou.
/// </summary>
public sealed class ModerationService(AppDbContext db, IConfiguration cfg, IHubContext<ChatHub> hub, ServerPermissionService perms, ServerEvents events,
    AuditLog audit, Membership membership, MessageExtras extras, Discipline discipline, AiModeration ai, ILogger<ModerationService> log)
{
    public static readonly Dictionary<string, string> Reasons = new()
    {
        ["ofensa"] = "Ofensa ou assédio", ["odio"] = "Discurso de ódio ou preconceito", ["spam"] = "Spam ou golpe", ["sexual"] = "Conteúdo sexual",
        ["ameaca"] = "Ameaça ou violência", ["risco"] = "Alguém pode estar em risco de se machucar", ["menor"] = "Envolve criança ou adolescente",
        ["dados"] = "Expôs dados pessoais (endereço, documento, telefone)", ["outro"] = "Outro motivo"
    };
    /// <summary>Motivos graves vão direto para a fila do VYRON (o servidor não decide sozinho).</summary>
    static readonly HashSet<string> Grave = new() { "menor", "ameaca", "risco", "dados", "autolesao" };

    static string Clip(string? s, int max) { s ??= ""; return s.Length > max ? s[..max] + "…" : s; }

    async Task<Dictionary<int, string>> Names(IEnumerable<int> ids)
    {
        var list = ids.Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);
    }

    /// <summary>Cópia da mensagem (e, nas DMs, das 5 anteriores para dar contexto) — fica na denúncia mesmo se apagarem.</summary>
    public async Task<(Report? Report, string? Error)> FromChannelMessage(int reporterId, long messageId, string reason, string note, bool automatic = false, string? level = null)
    {
        var m = await db.Messages.AsNoTracking().FirstOrDefaultAsync(x => x.Id == messageId);
        if (m == null) return (null, "Mensagem não encontrada.");
        var ch = await db.Channels.AsNoTracking().FirstOrDefaultAsync(c => c.Id == m.ChannelId);
        if (ch == null) return (null, "Canal não encontrado.");
        if (!automatic && !await perms.CanAccessChannel(m.ChannelId, reporterId)) return (null, "Sem acesso a essa mensagem.");
        var server = await db.Servers.AsNoTracking().Where(s => s.Id == ch.ServerId).Select(s => s.Name).FirstOrDefaultAsync() ?? "";
        var names = await Names(new[] { m.UserId });
        var att = await db.Attachments.AsNoTracking().Where(a => a.Scope == "c" && a.MessageId == m.Id).Select(a => new { a.OriginalName, a.StoredName, a.ContentType }).FirstOrDefaultAsync();
        var evidence = JsonSerializer.Serialize(new
        {
            servidor = server, canal = ch.Name, autor = names.GetValueOrDefault(m.UserId, "#" + m.UserId), autorId = m.UserId,
            mensagens = new[] { new { m.Id, autor = names.GetValueOrDefault(m.UserId, ""), m.Content, m.Type, m.CreatedAt, anexo = att?.OriginalName, arquivo = att?.StoredName, tipo = att?.ContentType, denunciada = true } }
        });
        return (await Save(reporterId, m.UserId, "message", ch.ServerId, ch.Id, m.Id, null, reason, note, evidence, level), null);
    }

    public async Task<(Report? Report, string? Error)> FromDirectMessage(int reporterId, long messageId, string reason, string note, bool automatic = false, string? level = null)
    {
        var m = await db.DirectMessages.AsNoTracking().FirstOrDefaultAsync(x => x.Id == messageId);
        if (m == null) return (null, "Mensagem não encontrada.");
        var c = await db.DirectConversations.AsNoTracking().FirstOrDefaultAsync(x => x.Id == m.ConversationId);
        if (c == null || (!automatic && c.User1Id != reporterId && c.User2Id != reporterId)) return (null, "Sem acesso a essa conversa.");
        if (!automatic && m.SenderUserId == reporterId) return (null, "Você não pode denunciar a sua própria mensagem.");
        var prev = await db.DirectMessages.AsNoTracking().Where(x => x.ConversationId == m.ConversationId && x.Id <= m.Id).OrderByDescending(x => x.Id).Take(6).ToListAsync();
        prev.Reverse();
        var names = await Names(new[] { c.User1Id, c.User2Id });
        var evidence = JsonSerializer.Serialize(new
        {
            conversa = $"{names.GetValueOrDefault(c.User1Id)} ↔ {names.GetValueOrDefault(c.User2Id)}", autor = names.GetValueOrDefault(m.SenderUserId, "#" + m.SenderUserId), autorId = m.SenderUserId,
            mensagens = prev.Select(x => new { x.Id, autor = names.GetValueOrDefault(x.SenderUserId, ""), x.Content, x.Type, x.CreatedAt, denunciada = x.Id == m.Id })
        });
        return (await Save(reporterId, m.SenderUserId, "dm", null, null, m.Id, m.ConversationId, reason, note, evidence, level), null);
    }

    public async Task<(Report? Report, string? Error)> FromProfile(int reporterId, int userId, string reason, string note)
    {
        if (userId == reporterId) return (null, "Você não pode denunciar a si mesmo.");
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId);
        if (u == null) return (null, "Usuário não encontrado.");
        var p = await db.UserProfiles.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId);
        var evidence = JsonSerializer.Serialize(new { autor = u.Username, autorId = u.Id, perfil = new { p?.DisplayName, p?.Bio, p?.AvatarUrl, p?.Status } });
        return (await Save(reporterId, userId, "profile", null, null, null, null, reason, note, evidence), null);
    }

    async Task<Report?> Save(int reporterId, int targetId, string scope, int? serverId, int? channelId, long? messageId, long? convId, string reason, string note, string evidence, string? forceLevel = null)
    {
        if (!Reasons.ContainsKey(reason) && !WordFilter.Categories.ContainsKey(reason)) reason = "outro";
        // mesma pessoa denunciando a mesma coisa de novo: só atualiza a observação
        if (reporterId != 0)
        {
            var dup = await db.Reports.FirstOrDefaultAsync(x => x.ReporterUserId == reporterId && x.Scope == scope && x.MessageId == messageId && x.TargetUserId == targetId && x.Status == "open");
            if (dup != null) { if (note.Length > 0) { dup.Note = Clip(note, 500); await db.SaveChangesAsync(); } return dup; }
        }
        // servidor só modera o que é dele; DMs, perfis e motivos graves vão para o VYRON
        var level = forceLevel is "server" or "site" && (forceLevel == "site" || scope == "message") ? forceLevel! : scope == "message" && !Grave.Contains(reason) ? "server" : "site";   // passo 4: alerta de apoio de adulto fica no servidor
        var r = new Report
        {
            ReporterUserId = reporterId, TargetUserId = targetId, Scope = scope, ServerId = serverId, ChannelId = channelId, MessageId = messageId, ConversationId = convId,
            Reason = reason, Note = Clip(note, 500), Evidence = Clip(evidence, 16000), Level = level
        };
        db.Reports.Add(r);
        await db.SaveChangesAsync();
        log.LogInformation("Denúncia {Id} ({Reason}, {Level}) de {Reporter} contra {Target}", r.Id, reason, level, reporterId == 0 ? "filtro" : reporterId, targetId);
        await NotifyQueue(r);
        ai.Enqueue(r.Id);   // v6.3 passo 5: segunda camada (IA), se estiver ligada
        return r;
    }

    /// <summary>Filtro escondeu/marcou uma mensagem: vira denúncia automática (sem quem denunciou).</summary>
    public async Task AutoReport(FilterResult fr, string scope, long messageId, int authorId)
    {
        if (!fr.Flag) return;
        var h = fr.Hits.OrderByDescending(x => x.Global).First(x => x.Action is "flag" or "hide");
        var note = "Filtro automático: \"" + h.Term + "\"" + (h.Global ? " (lista do VYRON)" : " (lista do servidor)");
        try
        {
            var (rep, _) = scope == "dm" ? await FromDirectMessage(0, messageId, h.Category, note, automatic: true) : await FromChannelMessage(0, messageId, h.Category, note, automatic: true);
            if (rep != null && h.Action == "hide" && !rep.PointsApplied) { rep.PointsApplied = true; await db.SaveChangesAsync(); }   // passo 3: o filtro já contou os pontos
        }
        catch (Exception ex) { log.LogWarning("Denúncia automática falhou: {Erro}", ex.Message); }
    }

    // ── quem modera ────────────────────────────────────────────
    public async Task<List<int>> ServerModerators(int serverId)
    {
        var members = await db.ServerMembers.AsNoTracking().Where(m => m.ServerId == serverId).Select(m => m.UserId).ToListAsync();
        var mods = new List<int>();
        foreach (var uid in members) if (await perms.Has(serverId, uid, Perm.ManageMessages)) mods.Add(uid);
        return mods;
    }

    public async Task<List<int>> SiteAdmins()
    {
        var ids = await db.Users.AsNoTracking().Where(u => (u.SiteAdmin || u.StaffRoles.Contains("mod")) && !u.Disabled).Select(u => u.Id).ToListAsync();   // v6.3: dono + moderação
        ids.AddRange(cfg.GetSection("Diagnostics:AdminUserIds").Get<int[]>() ?? Array.Empty<int>());
        return ids.Distinct().ToList();
    }

    async Task NotifyQueue(Report r)
    {
        try
        {
            var to = r.Level == "server" && r.ServerId is int sid ? await ServerModerators(sid) : await SiteAdmins();
            var open = r.Level == "server" && r.ServerId is int s2
                ? await db.Reports.CountAsync(x => x.ServerId == s2 && x.Level == "server" && x.Status == "open")
                : await db.Reports.CountAsync(x => x.Level == "site" && x.Status == "open");
            await hub.Clients.Users(to.Select(x => x.ToString()).ToList()).SendAsync("ReportsChanged", new { serverId = r.Level == "server" ? r.ServerId : null, open, reason = r.Reason, label = Reasons.GetValueOrDefault(r.Reason, WordFilter.Label(r.Reason)), priority = r.Reason == "risco" && r.Status == "open" });
        }
        catch { }
    }

    // ── resolver ───────────────────────────────────────────────
    public static readonly string[] ServerActions = { "dismiss", "resolve", "support", "delete", "warn", "timeout", "kick", "ban", "escalate" };
    public static readonly string[] SiteActions = { "dismiss", "resolve", "support", "delete", "warn", "suspend", "disable" };
    /// <summary>v6.3 passo 4: "risco à própria pessoa" nunca leva a punição — só acolher, resolver, apagar (ex.: imagem) ou repassar.</summary>
    public static readonly string[] CareActions = { "dismiss", "resolve", "support", "delete", "escalate" };

    /// <summary>Aplica a decisão. actorId = quem decidiu (moderador do servidor ou admin do VYRON).</summary>
    public async Task<string?> Resolve(Report r, int actorId, string action, string note, bool site, int minutes = 0)
    {
        if (r.Status != "open") return "Esta denúncia já foi resolvida.";
        note = Clip(note, 500);
        if (r.Reason == "risco" && !CareActions.Contains(action)) return "Risco à própria pessoa não leva a punição: envie a mensagem de apoio, resolva ou repasse ao VYRON.";
        switch (action)
        {
            case "support":   // passo 4: recado de apoio (anônimo, sem trava de tempo)
                await SupportCare.Notice(hub, db, r.TargetUserId, "care", force: true);
                if (r.ServerId is int ssid && !site) await audit.Add(ssid, actorId, "Enviou mensagem de apoio", r.TargetUserId, $"denúncia #{r.Id}");
                break;
            case "delete":
                if (r.MessageId is not long mid) return "Esta denúncia não é de uma mensagem.";
                await DeleteMessage(r, mid, actorId);
                break;
            case "warn":
                await Warn(r, note);
                break;
            case "timeout":
                if (site || r.ServerId is not int tsid) return "Ação só para o servidor.";
                if (!await perms.Outranks(tsid, actorId, r.TargetUserId)) return "Você só pode punir pessoas com cargo abaixo do seu.";
                if (minutes < 1) return "Escolha por quanto tempo.";
                await discipline.Timeout(r.TargetUserId, tsid, minutes, note.Length > 0 ? note : "Denúncia: " + Reasons.GetValueOrDefault(r.Reason, r.Reason), actorId);
                break;
            case "suspend":
                if (!site) return "Só a administração do VYRON suspende contas.";
                if (minutes < 1) return "Escolha por quanto tempo.";
                await discipline.Suspend(r.TargetUserId, minutes, note.Length > 0 ? note : "Denúncia: " + Reasons.GetValueOrDefault(r.Reason, r.Reason), actorId);
                break;
            case "kick" or "ban":
                if (site || r.ServerId is not int sid) return "Ação só para o servidor.";
                if (!await perms.Outranks(sid, actorId, r.TargetUserId)) return "Você só pode punir pessoas com cargo abaixo do seu.";
                if (!await perms.Has(sid, actorId, action == "ban" ? Perm.BanMembers : Perm.KickMembers)) return action == "ban" ? "Você não tem permissão para banir." : "Você não tem permissão para expulsar.";
                await RemoveFromServer(sid, r.TargetUserId, actorId, action == "ban", note);
                break;
            case "escalate":
                if (site) return "Já está na fila do VYRON.";
                r.Level = "site"; r.Note = Clip((r.Note.Length > 0 ? r.Note + "\n" : "") + "[Repassada pelo servidor] " + note, 1000);
                await db.SaveChangesAsync();
                if (r.ServerId is int esid) await audit.Add(esid, actorId, "Repassou denúncia ao VYRON", r.TargetUserId, $"#{r.Id}");
                await NotifyQueue(r);
                return null;   // continua aberta, agora na fila do VYRON
            case "disable":
                if (!site) return "Só a administração do VYRON desativa contas.";
                if (SiteAdminsRoot(r.TargetUserId)) return "Essa conta é o administrador principal.";
                var u = await db.Users.FirstOrDefaultAsync(x => x.Id == r.TargetUserId);
                if (u != null) { u.Disabled = true; u.SiteAdmin = false; u.StaffRoles = ""; u.TokenVersion++; await db.SaveChangesAsync(); await Sessions.RevokeAll(db, u.Id); SecurityPolicy.Forget(u.Id); await hub.Clients.Group($"user:{u.Id}").SendAsync("SessionRevoked"); ChatHub.AbortUser(u.Id); }
                break;
            case "dismiss" or "resolve": break;
            default: return "Ação inválida.";
        }
        r.Status = action == "dismiss" ? "dismissed" : "resolved";
        r.Action = action; r.Resolution = note; r.HandledByUserId = actorId; r.HandledAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        if (action is not ("dismiss" or "support")) await discipline.FromReport(r, actorId, site);   // passo 3: confirmada → pontos (apoio não é punição)
        if (!site && r.ServerId is int asid) await audit.Add(asid, actorId, action == "dismiss" ? "Arquivou denúncia" : "Resolveu denúncia", r.TargetUserId, $"#{r.Id} ({action})");
        // quem denunciou fica sabendo (sem detalhes da punição)
        if (r.ReporterUserId > 0)
            await hub.Clients.User(r.ReporterUserId.ToString()).SendAsync("ReportResolved", new
            {
                id = r.Id, outcome = r.Reason == "risco" ? "A moderação viu o seu aviso e está cuidando para que a pessoa receba apoio. Obrigado por se importar 💛" : action == "dismiss" ? "A moderação analisou a sua denúncia e não encontrou violação das regras." : "A moderação analisou a sua denúncia e tomou providências. Obrigado por ajudar a manter o VYRON seguro."
            });
        await NotifyQueue(r);
        return null;
    }

    bool SiteAdminsRoot(int userId) => Vyron.Server.Services.SiteAdmins.IsRoot(cfg, userId);

    async Task Warn(Report r, string note)
    {
        string where = "";
        if (r.ServerId is int sid) where = await db.Servers.AsNoTracking().Where(s => s.Id == sid).Select(s => s.Name).FirstOrDefaultAsync() ?? "";
        var text = (where.Length > 0 ? $"A moderação do servidor \"{where}\"" : "A moderação do VYRON") + " analisou uma denúncia sobre você (" + Reasons.GetValueOrDefault(r.Reason, WordFilter.Label(r.Reason)) + ")." +
            (note.Length > 0 ? "\n\nRecado: " + note : "") + "\n\nRepetir pode levar a punições. Leia as regras em /termos/#conduta.";
        await hub.Clients.User(r.TargetUserId.ToString()).SendAsync("ModerationNotice", new { kind = "warn", serverId = r.ServerId, title = "Aviso da moderação", text });
    }

    async Task DeleteMessage(Report r, long id, int actorId)
    {
        bool keepFiles = r.Reason == "menor";   // ECA: prova de abuso de menor não sai do disco (só do chat)
        var files = new List<string>();
        if (r.Scope == "dm")
        {
            var m = await db.DirectMessages.FirstOrDefaultAsync(x => x.Id == id); if (m == null) return;
            foreach (var a in await db.Attachments.Where(a => a.Scope == "d" && a.MessageId == id).ToListAsync()) { files.Add(a.StoredName); db.Attachments.Remove(a); }
            db.MessageReactions.RemoveRange(db.MessageReactions.Where(x => x.Scope == "d" && x.MessageId == id));
            db.DirectMessages.Remove(m); await db.SaveChangesAsync();
            await hub.Clients.Group($"dm:{m.ConversationId}").SendAsync("DirectMessageDeleted", m.ConversationId, id);
        }
        else
        {
            var m = await db.Messages.FirstOrDefaultAsync(x => x.Id == id); if (m == null) return;
            foreach (var a in await db.Attachments.Where(a => a.Scope == "c" && a.MessageId == id).ToListAsync()) { files.Add(a.StoredName); db.Attachments.Remove(a); }
            db.MessageReactions.RemoveRange(db.MessageReactions.Where(x => x.Scope == "c" && x.MessageId == id));
            db.Messages.Remove(m); await db.SaveChangesAsync();
            if (r.ServerId is int sid) await audit.Add(sid, actorId, "Excluiu mensagem denunciada", m.UserId, $"denúncia #{r.Id}: {Clip(m.Content, 80)}");
            await hub.Clients.Group($"channel:{m.ChannelId}").SendAsync("MessageDeleted", m.ChannelId, id);
        }
        if (!keepFiles) foreach (var f in files) extras.DeleteStored(f);
    }

    async Task RemoveFromServer(int serverId, int userId, int actorId, bool ban, string reason)
    {
        var target = await db.ServerMembers.FirstOrDefaultAsync(x => x.ServerId == serverId && x.UserId == userId);
        db.MemberRoles.RemoveRange(db.MemberRoles.Where(m => m.ServerId == serverId && m.UserId == userId));
        if (ban && !await db.ServerBans.AnyAsync(x => x.ServerId == serverId && x.UserId == userId))
            db.ServerBans.Add(new ServerBan { ServerId = serverId, UserId = userId, BannedByUserId = actorId, Reason = "Denúncia: " + reason });
        if (target != null) db.ServerMembers.Remove(target);
        await db.SaveChangesAsync();
        await audit.Add(serverId, actorId, ban ? "Baniu membro (denúncia)" : "Expulsou membro (denúncia)", userId, reason);
        await membership.Detach(serverId, userId, notifyRemoved: true);
        await events.RolesChanged(serverId);
    }

    /// <summary>Linha da fila (com nomes) para as telas de moderação.</summary>
    public async Task<List<object>> Rows(IEnumerable<Report> reports)
    {
        var list = reports.ToList();
        var names = await Names(list.SelectMany(r => new[] { r.ReporterUserId, r.TargetUserId, r.HandledByUserId ?? 0 }));
        var sids = list.Where(r => r.ServerId != null).Select(r => r.ServerId!.Value).Distinct().ToList();
        var servers = await db.Servers.AsNoTracking().Where(s => sids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name);
        // histórico: quantas denúncias (de qualquer pessoa) a pessoa denunciada já teve — ajuda a ver quem é reincidente
        var tids = list.Select(r => r.TargetUserId).Distinct().ToList();
        var counts = await db.Reports.AsNoTracking().Where(x => tids.Contains(x.TargetUserId) && x.Status != "dismissed").GroupBy(x => x.TargetUserId)
            .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        return list.Select(r => (object)new
        {
            r.Id, r.CreatedAt, r.Scope, r.ServerId, server = r.ServerId is int s && servers.TryGetValue(s, out var sn) ? sn : null, r.ChannelId, r.MessageId,
            r.Reason, reasonLabel = Reasons.GetValueOrDefault(r.Reason, WordFilter.Label(r.Reason)), r.Note, evidence = JsonDocument.Parse(r.Evidence.Length > 0 && r.Evidence.TrimEnd().EndsWith('}') ? r.Evidence : "{}").RootElement,
            r.Level, r.Status, r.Action, r.Resolution, r.HandledAt,
            reporter = r.ReporterUserId == 0 ? "Filtro automático" : names.GetValueOrDefault(r.ReporterUserId, "#" + r.ReporterUserId), reporterId = r.ReporterUserId,
            target = names.GetValueOrDefault(r.TargetUserId, "#" + r.TargetUserId), targetId = r.TargetUserId,
            handledBy = r.HandledByUserId is int h ? names.GetValueOrDefault(h, "#" + h) : null,
            ai = string.IsNullOrEmpty(r.AiJson) ? null : JsonSerializer.Deserialize<AiVerdict>(r.AiJson),   // v6.3 passo 5
            targetReports = counts.GetValueOrDefault(r.TargetUserId)
        }).ToList();
    }
}

/// <summary>v6.3: atalhos para os controladores pegarem o filtro e a moderação sem mudar os construtores.</summary>
public static class ModerationExt
{
    public static WordFilter Filter(this Microsoft.AspNetCore.Mvc.ControllerBase c) => c.HttpContext.RequestServices.GetRequiredService<WordFilter>();
    public static ModerationService Mod(this Microsoft.AspNetCore.Mvc.ControllerBase c) => c.HttpContext.RequestServices.GetRequiredService<ModerationService>();
    public static Discipline Disc(this Microsoft.AspNetCore.Mvc.ControllerBase c) => c.HttpContext.RequestServices.GetRequiredService<Discipline>();
    public static Wellbeing Care(this Microsoft.AspNetCore.Mvc.ControllerBase c) => c.HttpContext.RequestServices.GetRequiredService<Wellbeing>();
}
