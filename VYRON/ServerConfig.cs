namespace Vyron;

/// <summary>
/// v3.4 — Endereço do servidor fixo no código (o campo "Servidor" saiu da tela de login).
/// O mesmo endereço é usado para as atualizações automáticas ({Url}/updates).
/// v6.4 — Domínio próprio atrás da Cloudflare (vyronbr.com.br).
/// v6.13 — O endereço antigo (o nome automático da VPS) saiu: o app só fala com o domínio do túnel. Se o DNS do Windows
/// falhar, o NetFix acha o endereço por um DNS seguro (e conecta por IPv4 ou IPv6, o que responder primeiro).
/// </summary>
internal static class ServerConfig
{
    public const string Primary = "https://vyronbr.com.br";
    /// <summary>Servidor de voz e vídeo principal (só para o teste de conexão e para descobrir o endereço cedo).</summary>
    public const string Media = "https://media.vyronbr.com.br";
    /// <summary>Endereços antigos: só para aproveitar a sessão salva (o login continua valendo) — o app nunca conecta neles.</summary>
    static readonly string[] Legacy = { "https://vps71979.publiccloud.com.br" };

    public static string Url { get; private set; } = Primary;

    /// <summary>Endereço das atualizações publicadas pelo servidor (pasta Releases).</summary>
    public static string UpdatesUrl => Url.TrimEnd('/') + "/updates";

    static string Norm(string? u) => (u ?? "").Trim().TrimEnd('/').ToLowerInvariant();
    public static bool IsKnown(string? u) => Norm(u) == Norm(Primary) || Legacy.Any(l => Norm(u) == Norm(l));

    /// <summary>Ao abrir: o endereço é sempre o do domínio; já começa a descobrir o IP (DNS do Windows ou o seguro).</summary>
    public static void Choose()
    {
        Url = Primary;
        ClientSession.ServerUrl = Url;
        NetFix.Warmup(Primary, Media);
    }
}
