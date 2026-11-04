using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Vyron;

/// <summary>
/// v5.10 — Limites e opções do site definidos pelo administrador (/admin → Configurações).
/// O app confere antes de enviar; o servidor confere de novo. Sem resposta do servidor (antigo), valem os padrões de antes.
/// </summary>
internal static class ServerLimits
{
    public static long MaxUploadBytes { get; private set; } = 500L * 1024 * 1024;
    public static long MaxImageBytes { get; private set; } = 8L * 1024 * 1024;
    public static long MaxEmojiBytes { get; private set; } = 512L * 1024;
    /// <summary>Câmera e tela também rodam no servidor próprio (sem passar a sala para o Tencent).</summary>
    public static bool VideoOnOwnServer { get; private set; }
    /// <summary>v6.18: canal "💬 fale-com-o-vyron" no topo dos servidores (o admin liga/desliga e escolhe o nome).</summary>
    public static bool FeedbackEnabled { get; private set; }
    public static string FeedbackName { get; private set; } = "fale-com-o-vyron";
    public static string FeedbackIntro { get; private set; } = "";
    public static event Action? FeedbackChanged;
    /// <summary>v7.15: integração com a Steam ligada no painel (mostra "🎮 Steam" no menu).</summary>
    public static bool SteamEnabled { get; private set; }

    public static string Mb(long bytes) => $"{bytes / 1024 / 1024} MB";
    public static string Kb(long bytes) => $"{bytes / 1024} KB";

    [System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]   // JSON: nomes não podem mudar
    public sealed record Info(
        [property: JsonPropertyName("maxUploadMB")] int MaxUploadMB,
        [property: JsonPropertyName("maxImageMB")] int MaxImageMB,
        [property: JsonPropertyName("maxEmojiKB")] int MaxEmojiKB,
        [property: JsonPropertyName("videoOnOwnServer")] bool VideoOnOwnServer,
        [property: JsonPropertyName("feedback")] FeedbackInfo? Feedback = null,   // v6.18 (servidor antigo: não vem → canal escondido)
        [property: JsonPropertyName("steam")] bool Steam = false);   // v7.15

    [System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
    public sealed record FeedbackInfo(
        [property: JsonPropertyName("enabled")] bool Enabled,
        [property: JsonPropertyName("name")] string? Name = null,
        [property: JsonPropertyName("intro")] string? Intro = null);

    public static void ApplyFeedback(FeedbackInfo f)
    {
        FeedbackEnabled = f.Enabled;
        if (!string.IsNullOrWhiteSpace(f.Name)) FeedbackName = f.Name!;
        FeedbackIntro = f.Intro ?? "";
        FeedbackChanged?.Invoke();
    }

    public static void Apply(Info i)
    {
        if (i.MaxUploadMB > 0) MaxUploadBytes = i.MaxUploadMB * 1024L * 1024;
        if (i.MaxImageMB > 0) MaxImageBytes = i.MaxImageMB * 1024L * 1024;
        if (i.MaxEmojiKB > 0) MaxEmojiBytes = i.MaxEmojiKB * 1024L;
        VideoOnOwnServer = i.VideoOnOwnServer;
        if (i.Feedback != null) ApplyFeedback(i.Feedback);
        SteamEnabled = i.Steam;
    }

    public static async Task RefreshAsync(ApiClient api)
    {
        try { if (await api.SiteConfig() is Info i) Apply(i); } catch { /* servidor antigo: padrões */ }
    }
}
