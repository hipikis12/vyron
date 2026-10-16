using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Hubs;
using Vyron.Server.Models;

namespace Vyron.Server.Services;

/// <summary>v6.3 passo 4: o que o detector achou numa mensagem. Joking = tinha risada (kkk, rsrs, 😂): só o aviso privado, sem alertar a moderação.
/// Incite = também tem incentivo ("se mata", "vai se matar") — aí o filtro de incentivo continua valendo.</summary>
public sealed record SelfRiskSignal(string Phrase, bool Joking, bool Incite);

public sealed record SupportResource(string Name, string? Phone, string? Url, string Detail);

/// <summary>
/// v6.3 passo 4 — Acolhimento em caso de risco de suicídio ou de se machucar.
/// Regra de ouro: quem pede ajuda NUNCA é punido. A mensagem sai normal, sem pontos e sem esconder;
/// só a própria pessoa recebe (em particular) um recado gentil com o CVV 188 e o SAMU 192.
/// A moderação do servidor recebe um alerta discreto (como denúncia "risco", que nunca dá pontos nem permite punir).
/// Menores de 18 (pela data de nascimento) vão para a equipe do VYRON. Em DMs de adultos ninguém é alertado (privacidade).
/// Quem só incentiva ("vai se matar") continua no filtro (categoria "incentivo a se machucar") e é punido normalmente.
/// </summary>
public static class SupportCare
{
    /// <summary>Frases em primeira pessoa (passam pela mesma normalização do filtro: acentos, leetspeak, letras repetidas).</summary>
    public static readonly string[] DefaultPhrases =
    {
        "quero morrer", "queria morrer", "quero me matar", "queria me matar", "vou me matar", "vou se matar", "eu vou me matar",
        "penso em me matar", "pensando em me matar", "pensei em me matar", "vontade de me matar", "vontade de morrer",
        "nao quero mais viver", "nao aguento mais viver", "cansei de viver", "cansado de viver", "cansada de viver",
        "tirar minha vida", "tirar a minha vida", "acabar com minha vida", "acabar com a minha vida", "acabar com tudo de vez",
        "me suicidar", "cometer suicidio", "pensamentos suicidas", "pensando em suicidio", "penso em suicidio",
        "vou me cortar", "quero me cortar", "me cortei de novo", "me machucar de novo",
        "seria melhor sem mim", "melhor se eu morresse", "ninguem sentiria minha falta", "ninguem vai sentir minha falta",
        "queria nao existir", "nao vejo mais saida", "quero sumir pra sempre", "quero desaparecer pra sempre",
        "kill myself", "want to die", "end my life", "suicidal",
    };

    /// <summary>"quero morrer de rir/vergonha/fome…" não é pedido de ajuda.</summary>
    static readonly HashSet<string> JokeWords = new() { "rir", "vergonha", "fome", "sono", "tedio", "calor", "frio", "cansaco", "saudade", "inveja", "amor", "susto", "curiosidade", "rindo" };

    /// <summary>Incentivo (segunda pessoa): se aparecer, o filtro de "incentivo a se machucar" continua valendo.</summary>
    static readonly string[][] Incitement = new[] { "se mata", "se mate", "vai se matar", "va se matar", "devia se matar", "deveria se matar", "se suicida", "kys", "se joga da ponte", "te mata logo" }
        .Select(WordFilter.Tokens).ToArray();

    static readonly ConcurrentDictionary<string, (string Text, string[] Tokens)[]> Compiled = new();

    static (string Text, string[] Tokens)[] Phrases(IEnumerable<string>? extra)
    {
        var all = DefaultPhrases.Concat(extra ?? Array.Empty<string>()).ToList();
        var key = string.Join("|", all);
        return Compiled.GetOrAdd(key, _ =>
        {
            if (Compiled.Count > 8) Compiled.Clear();
            return all.Select(x => (x, WordFilter.Tokens(x))).Where(t => t.Item2.Length > 0).ToArray();
        });
    }

    static int IndexOf(string[] text, string[] term)
    {
        if (term.Length == 0 || term.Length > text.Length) return -1;
        for (int i = 0; i + term.Length <= text.Length; i++)
        {
            int k = 0;
            while (k < term.Length && text[i + k] == term[k]) k++;
            if (k == term.Length) return i;
        }
        return -1;
    }

    /// <summary>Procura sinais de risco nas palavras já normalizadas (WordFilter.Tokens). null = nada.</summary>
    public static SelfRiskSignal? Detect(string raw, string[] tokens, IEnumerable<string>? extra)
    {
        if (tokens.Length == 0) return null;
        foreach (var (text, p) in Phrases(extra))
        {
            int at = IndexOf(tokens, p);
            if (at < 0) continue;
            int after = at + p.Length;
            // "quero morrer de rir" → brincadeira comum, ignora
            if (after + 1 < tokens.Length && tokens[after] == "de" && JokeWords.Contains(tokens[after + 1])) continue;
            bool joking = tokens.Any(t => t is "k" or "kk" or "rs" || t.StartsWith("rsrs") || t.StartsWith("haha") || t.StartsWith("hehe") || t == "lol")
                || raw.Contains("😂") || raw.Contains("🤣") || raw.Contains("😆");
            bool incite = Incitement.Any(i => IndexOf(tokens, i) >= 0);
            return new SelfRiskSignal(text, joking, incite);
        }
        return null;
    }

    public static readonly SupportResource[] Resources =
    {
        new("CVV — Centro de Valorização da Vida", "188", "https://cvv.org.br", "Ligação gratuita, 24 horas, todos os dias. No site também tem chat. Você não precisa estar em crise para ligar."),
        new("SAMU", "192", null, "Se você ou alguém corre perigo agora."),
        new("Emergência (Polícia)", "190", null, "Se a vida de alguém estiver em risco imediato."),
        new("CAPS ou posto de saúde (SUS)", null, null, "Atendimento de saúde mental gratuito na sua cidade, sem precisar de encaminhamento no CAPS."),
    };

    // ── travas para não incomodar (memória; zera se o servidor reiniciar, o que é aceitável) ──
    static readonly ConcurrentDictionary<int, DateTime> LastNotice = new();
    static readonly ConcurrentDictionary<(int User, int Scope), DateTime> LastAlert = new();
    static readonly ConcurrentDictionary<(int From, int To), DateTime> LastConcern = new();

    static bool Throttle<TK>(ConcurrentDictionary<TK, DateTime> d, TK key, TimeSpan every) where TK : notnull
    {
        var now = DateTime.UtcNow;
        if (d.TryGetValue(key, out var last) && now - last < every) return false;
        d[key] = now;
        if (d.Count > 20000) foreach (var k in d.Where(x => now - x.Value > TimeSpan.FromDays(1)).Select(x => x.Key).ToList()) d.TryRemove(k, out _);
        return true;
    }

    public static bool ConcernAllowed(int from, int to) => Throttle(LastConcern, (from, to), TimeSpan.FromHours(24));
    public static bool AlertAllowed(int user, int? serverId) => Throttle(LastAlert, (user, serverId ?? 0), TimeSpan.FromHours(12));

    public static async Task<bool> IsMinor(AppDbContext db, int userId)
    {
        var bd = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.BirthDate).FirstOrDefaultAsync();
        return bd is DateTime b && b.AddYears(18) > DateTime.UtcNow.Date;
    }

    /// <summary>
    /// Manda o recado de apoio (só para a pessoa). kind: "self" (o que ela escreveu), "concern" (alguém ficou preocupado),
    /// "care" (a moderação mandou). force = ignora a trava de 6 h (moderação). Nunca diz quem pediu.
    /// </summary>
    public static async Task<bool> Notice(IHubContext<ChatHub> hub, AppDbContext db, int userId, string kind, bool force = false)
    {
        if (!force && !Throttle(LastNotice, userId, TimeSpan.FromHours(6))) return false;
        if (force) LastNotice[userId] = DateTime.UtcNow;
        bool minor = await IsMinor(db, userId);
        var (title, text) = kind switch
        {
            "self" => ("Você não está sozinho 💛",
                "Algumas palavras na sua mensagem nos deixaram preocupados com você. Se você estiver passando por um momento difícil, conversar com alguém pode ajudar — de verdade, e sem julgamento.\n\n" +
                "Se a gente entendeu errado, tudo bem: é só ignorar. Sua mensagem foi enviada normalmente e só você está vendo este recado."),
            "concern" => ("Alguém aqui se importa com você 💛",
                "Uma pessoa que conversa com você no VYRON ficou preocupada e pediu para a gente te mandar este recado (não contamos quem foi).\n\n" +
                "Se estiver tudo bem, pode ignorar. Se não estiver, você não precisa passar por isso sozinho."),
            _ => ("Um recado da moderação 💛",
                "A moderação ficou preocupada com você e quis deixar este recado: você importa, e existe gente pronta para te ouvir agora mesmo, de graça.\n\n" +
                "Isto não é uma punição e nada muda na sua conta.")
        };
        if (minor) text += "\n\nConverse também com um adulto de confiança — pai, mãe, responsável, professor ou alguém da escola.";
        await hub.Clients.User(userId.ToString()).SendAsync("SupportNotice", new
        {
            kind, title, text, minor,
            resources = Resources.Select(r => new { name = r.Name, phone = r.Phone, url = r.Url, detail = r.Detail })
        });
        return true;
    }
}

/// <summary>v6.3 passo 4: depois que a mensagem foi salva — recado para quem escreveu e alerta discreto para a moderação.</summary>
public sealed class Wellbeing(AppDbContext db, IHubContext<ChatHub> hub, ModerationService mod, ILogger<Wellbeing> log)
{
    public async Task After(FilterResult fr, string scope, long messageId, int authorId, int? serverId)
    {
        if (fr.Risk is not { } risk) return;
        try
        {
            await SupportCare.Notice(hub, db, authorId, "self");
            if (risk.Joking) return;                                   // risada junto: só o recado particular
            bool minor = await SupportCare.IsMinor(db, authorId);
            if (scope == "dm" && !minor) return;                       // DM de adulto: privacidade, ninguém é alertado
            if (!SupportCare.AlertAllowed(authorId, scope == "dm" ? null : serverId)) return;
            var note = $"Detecção de apoio: a mensagem tem \"{risk.Phrase}\". A pessoa já recebeu, em particular, os contatos do CVV (188) e do SAMU (192). " +
                       "NÃO é para punir: se puder, mande uma palavra de apoio ou use \"Enviar mensagem de apoio\"." + (minor ? " ⚠ Pessoa menor de 18 anos." : "");
            var level = minor ? "site" : "server";
            var (rep, _) = scope == "dm"
                ? await mod.FromDirectMessage(0, messageId, "risco", note, automatic: true, level: "site")
                : await mod.FromChannelMessage(0, messageId, "risco", note, automatic: true, level: level);
            if (rep != null && !rep.PointsApplied) { rep.PointsApplied = true; await db.SaveChangesAsync(); }
            log.LogInformation("Apoio: alerta {Level} para a mensagem {Msg} ({Scope})", level, messageId, scope);
        }
        catch (Exception ex) { log.LogWarning("Apoio falhou: {Erro}", ex.Message); }
    }
}
