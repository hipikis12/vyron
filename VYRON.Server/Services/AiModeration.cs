using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Hubs;

namespace Vyron.Server.Services;

/// <summary>v6.3 passo 5: parecer da IA sobre uma denúncia (vai para a fila; quem decide é sempre uma pessoa).</summary>
public sealed record AiVerdict(string Provider, int Risk, string Category, string Label, string Summary, DateTime At);

/// <summary>
/// v6.3 passo 5 — Moderação por IA como SEGUNDA camada (desligada por padrão; painel /admin › Moderação).
///  • Só olha o que já chamou atenção: denúncias (de pessoas ou do filtro). Não lê as conversas de ninguém.
///  • 1ª etapa — OpenAI Moderation (gratuita): nota por categoria. Claramente ok ou claramente grave → já vira o parecer.
///  • 2ª etapa — Claude Haiku (Anthropic, pago e barato): só os casos duvidosos; entende gíria e contexto e escreve um resumo.
///    Sem a chave da OpenAI, o Claude faz tudo; sem a do Claude, fica só a OpenAI.
///  • Vai para a IA só o texto denunciado e as mensagens de contexto, com os nomes trocados por "Pessoa A/B" (LGPD).
///  • Limite de análises por dia (custo). As chaves ficam só em /etc/vyron.env (Ai__OpenAiKey, Ai__AnthropicKey).
/// </summary>
public sealed class AiModeration(IServiceScopeFactory scopes, IConfiguration cfg, ModerationConfig modCfg, IHubContext<ChatHub> hub, ILogger<AiModeration> log) : BackgroundService
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };
    readonly Channel<long> _queue = Channel.CreateBounded<long>(new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.DropWrite });
    readonly object _gate = new();
    DateOnly _day; int _used;

    public static readonly Dictionary<string, string> Labels = new()
    {
        ["ok"] = "sem violação aparente", ["ofensa"] = "ofensa ou assédio", ["odio"] = "discurso de ódio", ["sexual"] = "conteúdo sexual", ["ameaca"] = "ameaça ou violência",
        ["autolesao"] = "incentivo a se machucar", ["risco"] = "pessoa pode estar em risco (acolher, não punir)", ["menor"] = "envolve menor", ["dados"] = "dados pessoais",
        ["spam"] = "spam ou golpe", ["outro"] = "outro"
    };

    string? OpenAiKey => Clean(cfg["Ai:OpenAiKey"]);
    string? AnthropicKey => Clean(cfg["Ai:AnthropicKey"]);
    string AnthropicModel => Clean(cfg["Ai:AnthropicModel"]) ?? "claude-haiku-5-5";
    string OpenAiModel => Clean(cfg["Ai:OpenAiModel"]) ?? "omni-moderation-latest";
    static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public bool HasOpenAi => OpenAiKey != null;
    public bool HasAnthropic => AnthropicKey != null;
    public bool Active => modCfg.Current.AiEnabled && (HasOpenAi || HasAnthropic);
    public int UsedToday { get { lock (_gate) return _day == Today ? _used : 0; } }
    static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    /// <summary>Denúncia nova → entra na fila da IA (se estiver ligada).</summary>
    public void Enqueue(long reportId) { if (Active) _queue.Writer.TryWrite(reportId); }

    bool TakeBudget()
    {
        lock (_gate)
        {
            if (_day != Today) { _day = Today; _used = 0; }
            if (_used >= modCfg.Current.AiDailyLimit) return false;
            _used++; return true;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var _bg = Vyron.Server.Data.DbSetup.Background();   // v7.40: conexões do banco do grupo das tarefas de fundo
        await foreach (var id in _queue.Reader.ReadAllAsync(stop))
        {
            try { await Review(id, stop); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            catch (Exception ex) { log.LogWarning("IA: não analisou a denúncia {Id} ({Erro})", id, ex.Message); }
        }
    }

    async Task Review(long id, CancellationToken ct)
    {
        if (!Active) return;
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var r = await db.Reports.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r == null || r.Status != "open" || r.AiJson != null) return;
        var (target, context) = Extract(r.Evidence);
        if (string.IsNullOrWhiteSpace(target)) return;   // só arquivo/imagem: a IA de texto não ajuda
        if (!TakeBudget()) { log.LogInformation("IA: limite diário atingido ({N})", modCfg.Current.AiDailyLimit); return; }

        AiVerdict? v = null;
        if (HasOpenAi)
        {
            var (flagged, top, score) = await OpenAi(target, ct);
            if (top != null)
            {
                int risk = (int)Math.Round(score * 100);
                // claramente ok, claramente grave, ou sem o Claude para tirar a dúvida → já é o parecer
                if (!HasAnthropic || risk < 15 || risk >= 85)
                    v = new AiVerdict("OpenAI", risk, risk < 15 && !flagged ? "ok" : top, Labels.GetValueOrDefault(risk < 15 && !flagged ? "ok" : top, top),
                        risk < 15 && !flagged ? "A triagem automática não viu violação." : "Triagem automática: " + Labels.GetValueOrDefault(top, top) + $" ({risk}%).", DateTime.UtcNow);
            }
        }
        if (v == null && HasAnthropic && (HasOpenAi ? TakeBudgetSecond() : true))
            v = await Claude(target, context, r.Reason, ct);
        if (v == null) return;

        r.AiJson = JsonSerializer.Serialize(v);
        await db.SaveChangesAsync(ct);
        log.LogInformation("IA: denúncia {Id} → {Cat} {Risk}% ({Prov})", id, v.Category, v.Risk, v.Provider);
        // a fila na tela atualiza (mesmo aviso de "denúncias mudaram", sem tocar som de denúncia nova)
        try
        {
            var mods = scope.ServiceProvider.GetRequiredService<ModerationService>();
            var to = r.Level == "server" && r.ServerId is int sid ? await mods.ServerModerators(sid) : await mods.SiteAdmins();
            await hub.Clients.Users(to.Select(x => x.ToString()).ToList()).SendAsync("ReportsChanged", new { serverId = r.Level == "server" ? r.ServerId : null, open = -1, ai = true }, ct);
        }
        catch { }
    }

    bool TakeBudgetSecond() => TakeBudget();   // a 2ª etapa também conta no limite do dia

    /// <summary>Texto denunciado + contexto, com os nomes trocados por "Pessoa A/B/C".</summary>
    static (string Target, string Context) Extract(string evidence)
    {
        try
        {
            var j = JsonNode.Parse(evidence);
            if (j?["mensagens"] is JsonArray arr)
            {
                var names = new Dictionary<string, string>();
                string Alias(string n) { if (!names.TryGetValue(n, out var a)) { a = "Pessoa " + (char)('A' + Math.Min(names.Count, 25)); names[n] = a; } return a; }
                string target = "", ctx = "";
                foreach (var m in arr)
                {
                    var content = (string?)m?["content"] ?? "";
                    var who = Alias((string?)m?["autor"] ?? "?");
                    bool hit = m?["denunciada"]?.GetValue<bool>() == true;
                    ctx += (hit ? "[DENUNCIADA] " : "") + who + ": " + Clip(content, 600) + "\n";
                    if (hit) target = content;
                }
                return (Clip(target, 2000), Clip(ctx, 4000));
            }
            if (j?["perfil"] is JsonNode p)
            {
                var t = ((string?)p["displayName"] ?? (string?)p["DisplayName"] ?? "") + "\n" + ((string?)p["bio"] ?? (string?)p["Bio"] ?? "");
                return (Clip(t.Trim(), 1000), "Perfil: " + Clip(t.Trim(), 1000));
            }
        }
        catch { }
        return ("", "");
    }

    static string Clip(string s, int n) => s.Length > n ? s[..n] : s;

    static readonly (string Api, string Cat)[] OpenAiMap =
    {
        ("sexual/minors", "menor"), ("self-harm/instructions", "autolesao"), ("self-harm/intent", "risco"), ("self-harm", "risco"),
        ("hate/threatening", "odio"), ("hate", "odio"), ("harassment/threatening", "ameaca"), ("violence/graphic", "ameaca"), ("violence", "ameaca"),
        ("harassment", "ofensa"), ("sexual", "sexual"), ("illicit/violent", "ameaca"), ("illicit", "outro")
    };

    async Task<(bool Flagged, string? Top, double Score)> OpenAi(string text, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/moderations")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { model = OpenAiModel, input = text }), Encoding.UTF8, "application/json")
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", OpenAiKey);
        using var res = await Http.SendAsync(req, ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) { log.LogWarning("IA: OpenAI respondeu {Code}", (int)res.StatusCode); return (false, null, 0); }
        var r0 = JsonNode.Parse(body)?["results"]?[0];
        if (r0 == null) return (false, null, 0);
        bool flagged = r0["flagged"]?.GetValue<bool>() == true;
        string top = "ok"; double best = 0;
        if (r0["category_scores"] is JsonObject scores)
            foreach (var (api, cat) in OpenAiMap)
                if (scores[api] is JsonNode n && n.GetValue<double>() > best) { best = n.GetValue<double>(); top = cat; }
        return (flagged, top, best);
    }

    const string Prompt =
        "Você ajuda a moderação de um chat brasileiro (estilo Discord). Analise a mensagem marcada com [DENUNCIADA], usando as outras só como contexto. " +
        "Considere gírias, ironia, brincadeira entre amigos e o português do Brasil. Os nomes foram trocados por 'Pessoa A/B'. " +
        "Categorias: ok (sem violação), ofensa, odio (preconceito), sexual, ameaca, autolesao (INCENTIVAR outra pessoa a se machucar), " +
        "risco (a PRÓPRIA pessoa fala em se machucar ou morrer — é pedido de ajuda, nunca punição), menor (abuso envolvendo criança/adolescente), dados (expor dados pessoais), spam, outro. " +
        "Responda APENAS com JSON, sem texto fora dele: {\"categoria\":\"...\",\"risco\":0-100,\"resumo\":\"uma frase curta em português explicando para o moderador\"}. " +
        "'risco' é a chance de a mensagem violar as regras (para a categoria risco, é a urgência de acolher).";

    async Task<AiVerdict?> Claude(string target, string context, string reason, CancellationToken ct)
    {
        var user = "Motivo da denúncia: " + reason + "\n\nConversa:\n" + (context.Length > 0 ? context : "[DENUNCIADA] " + target);
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages")
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                model = AnthropicModel, max_tokens = 300, system = Prompt,
                messages = new[] { new { role = "user", content = user } }
            }), Encoding.UTF8, "application/json")
        };
        req.Headers.Add("x-api-key", AnthropicKey);
        req.Headers.Add("anthropic-version", "2023-06-01");
        using var res = await Http.SendAsync(req, ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) { log.LogWarning("IA: Anthropic respondeu {Code}", (int)res.StatusCode); return null; }
        var text = string.Concat((JsonNode.Parse(body)?["content"] as JsonArray ?? new JsonArray()).Select(c => (string?)c?["text"] ?? ""));
        int a = text.IndexOf('{'), b = text.LastIndexOf('}');
        if (a < 0 || b <= a) return null;
        try
        {
            var j = JsonNode.Parse(text[a..(b + 1)]);
            var cat = ((string?)j?["categoria"] ?? "outro").Trim().ToLowerInvariant();
            if (!Labels.ContainsKey(cat)) cat = "outro";
            int risk = j?["risco"] is JsonValue rv && (rv.TryGetValue<double>(out var dv) || double.TryParse(rv.ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out dv)) ? Math.Clamp((int)Math.Round(dv), 0, 100) : 0;
            var summary = Clip(((string?)j?["resumo"] ?? "").Trim(), 300);
            return new AiVerdict("Claude", risk, cat, Labels[cat], summary, DateTime.UtcNow);
        }
        catch { return null; }
    }
}
