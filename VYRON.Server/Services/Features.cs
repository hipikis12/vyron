using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Vyron.Server.Services;

/// <summary>
/// v7.35 — Chaves de liga/desliga do painel (/admin › Configurações › Lojas e IA). Ficam em Data/features.json; sem o arquivo
/// valem os padrões abaixo (tudo das lojas ligado, a IA do servidor geral desligada até o dono do VYRON ligar).
/// </summary>
public sealed class Features
{
    /// <param name="Shops">Lojas nos servidores (desligado: as lojas somem e ninguém compra; os dados ficam guardados).</param>
    /// <param name="ShopPixManual">Pix pela chave da loja ("copia e cola" + confirmação da equipe).</param>
    /// <param name="ShopMpOAuth">"Conectar com Mercado Pago" (autorização da loja; confirmação automática).</param>
    /// <param name="ShopExtWebhook">Webhook do próprio sistema da loja (as chaves do Mercado Pago ficam só com a loja).</param>
    /// <param name="ShopAssistantAi">IA (OpenRouter) no atendimento automático das lojas (desligado: só pela pergunta mais parecida).</param>
    /// <param name="GuideAi">IA no canal "geral" do servidor geral, para orientar os novos usuários.</param>
    /// <param name="AiModel">Modelo do OpenRouter (ex.: openai/gpt-4o-mini).</param>
    /// <param name="GuideKnowledge">O que a IA precisa saber além da Central de ajuda (texto livre do dono do VYRON).</param>
    /// <param name="GuideDailyCap">Respostas da IA do servidor geral por dia (o VYRON inteiro).</param>
    /// <param name="GuidePerUserHour">Respostas por pessoa por hora.</param>
    /// <param name="TencentFallback">v7.37: Tencent do VYRON como reserva automática (VPS fora, VPS cheia, câmera/tela, rede de alguém bloqueada).
    /// Desligado (padrão): voz e transmissão ficam só nas VPS (uma cobre a outra); sem nenhuma VPS no ar a sala tenta de novo sozinha.
    /// Servidores com o Tencent próprio do dono continuam no Tencent deles.</param>
    /// <param name="AndroidNativeVoice">v7.52: o app Android fala pela voz nativa (LiveKit no Android) nas chamadas e nas salas.
    /// Desligado (padrão): tudo pelo navegador interno do app, como sempre. Cada celular ainda pode desligar a dele.</param>
    public sealed record Values(bool Shops = true, bool ShopPixManual = true, bool ShopMpOAuth = true, bool ShopExtWebhook = true, bool ShopAssistantAi = true,
        bool GuideAi = false, string AiModel = "openai/gpt-4o-mini", string GuideKnowledge = "", int GuideDailyCap = 300, int GuidePerUserHour = 10,
        bool TencentFallback = false, bool AndroidNativeVoice = false);

    /// <summary>v7.37: para quem não recebe por injeção (VoiceModes, monitores estáticos).</summary>
    public static Features? Instance { get; private set; }
    /// <summary>v7.37: o Tencent do VYRON pode entrar sozinho como reserva?</summary>
    public static bool TencentFallbackOn => Instance?.Current.TencentFallback ?? false;
    /// <summary>v7.52: voz nativa do app Android (chamadas e salas) — desligada até ser confirmada num celular de verdade.</summary>
    public static bool AndroidNativeVoiceOn => Instance?.Current.AndroidNativeVoice ?? false;

    static string FilePath => Path.Combine("Data", "features.json");
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    readonly object _gate = new();
    Values _v = new();

    public Features(ILogger<Features> log)
    {
        Instance = this;
        try { if (File.Exists(FilePath) && JsonSerializer.Deserialize<Values>(File.ReadAllText(FilePath), Json) is { } v) _v = Clean(v); }
        catch (Exception ex) { log.LogWarning("Chaves do painel ignoradas (arquivo inválido): {Error}", ex.Message); }
    }

    public Values Current { get { lock (_gate) return _v; } }

    public static Values Clean(Values v) => v with
    {
        AiModel = System.Text.RegularExpressions.Regex.IsMatch(v.AiModel ?? "", @"^[a-z0-9][a-z0-9._\-]*/[A-Za-z0-9._:\-]{1,80}$") ? v.AiModel! : "openai/gpt-4o-mini",
        GuideKnowledge = (v.GuideKnowledge ?? "").Length > 12000 ? v.GuideKnowledge![..12000] : v.GuideKnowledge ?? "",
        GuideDailyCap = Math.Clamp(v.GuideDailyCap, 0, 20000), GuidePerUserHour = Math.Clamp(v.GuidePerUserHour, 1, 200)
    };

    public Values Save(Values v)
    {
        v = Clean(v);
        lock (_gate)
        {
            Directory.CreateDirectory("Data");
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(v, Json));
            File.Move(tmp, FilePath, overwrite: true);
            _v = v;
        }
        return v;
    }
}

/// <summary>
/// v7.35 — IA pelo OpenRouter (uma chave só para o VYRON: OpenRouter__ApiKey em /etc/vyron.env, nunca no app nem na página).
/// Vai para a IA só o texto (sem e-mail, sem dados da conta); nomes viram apelidos ("Pessoa 1"). Resposta com no máximo ~1200 caracteres.
/// </summary>
public static class AiClient
{
    static readonly HttpClient Http = new() { BaseAddress = new Uri("https://openrouter.ai/api/v1/"), Timeout = TimeSpan.FromSeconds(30) };

    public static bool Configured(IConfiguration cfg) => (cfg["OpenRouter:ApiKey"] ?? "").Trim().Length > 20;

    /// <summary>messages: (role "user"|"assistant", texto). Devolve null em qualquer falha (a pessoa nunca vê erro da IA).</summary>
    public static async Task<string?> Chat(IConfiguration cfg, string model, string system, IEnumerable<(string Role, string Text)> messages, int maxTokens = 400)
    {
        var key = (cfg["OpenRouter:ApiKey"] ?? "").Trim();
        if (key.Length <= 20) return null;
        try
        {
            var msgs = new JsonArray { new JsonObject { ["role"] = "system", ["content"] = system } };
            foreach (var (role, msgText) in messages) msgs.Add(new JsonObject { ["role"] = role == "assistant" ? "assistant" : "user", ["content"] = msgText.Length > 2000 ? msgText[..2000] : msgText });
            var body = new JsonObject { ["model"] = model, ["max_tokens"] = maxTokens, ["temperature"] = 0.3, ["messages"] = msgs };
            using var req = new HttpRequestMessage(HttpMethod.Post, "chat/completions") { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
            var site = (cfg["App:PublicUrl"] ?? "https://vyronbr.com.br").Trim();
            req.Headers.TryAddWithoutValidation("HTTP-Referer", site);
            req.Headers.TryAddWithoutValidation("X-Title", "VYRON");
            using var res = await Http.SendAsync(req);
            if (!res.IsSuccessStatusCode) return null;
            var text = (string?)JsonNode.Parse(await res.Content.ReadAsStringAsync())?["choices"]?[0]?["message"]?["content"];
            text = text?.Trim();
            return string.IsNullOrEmpty(text) ? null : text.Length > 1200 ? text[..1200] + "…" : text;
        }
        catch { return null; }
    }
}
