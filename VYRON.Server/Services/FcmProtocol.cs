using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Vyron.Server.Services;

/// <summary>v6.82 — Aviso para o app Android (Firebase Cloud Messaging).</summary>
/// <param name="Kind">dm, mention, call, voice ou test</param>
/// <param name="Channel">canal do Android: mensagens, chamadas ou salas (criados pelo app)</param>
/// <param name="Tag">aviso novo com a mesma etiqueta substitui o anterior (ex.: dm-12)</param>
/// <param name="DataOnly">v6.83: só dados, sem aviso pronto — o app monta (chamada recebida com tela cheia, fim da chamada)</param>
public sealed record AppPush(string Kind, string Title, string Body, string Channel, string Tag, int TtlSeconds, IReadOnlyDictionary<string, string> Data, bool DataOnly = false);

/// <summary>Conta de serviço do Firebase (só no servidor, nunca no app nem na página).</summary>
public sealed record FcmAccount(string ProjectId, string ClientEmail, string PrivateKeyPem);

/// <summary>
/// v6.82 — FCM HTTP v1 sem biblioteca do Google: a "assertion" JWT (RS256) para trocar por um token de acesso e o JSON
/// da mensagem. Só funções puras (testadas em tools/fcmcheck). Os endereços do Google são fixos aqui — o arquivo da
/// conta de serviço não escolhe para onde o servidor manda nada.
/// </summary>
public static class FcmProtocol
{
    public const string TokenUri = "https://oauth2.googleapis.com/token";
    public const string Scope = "https://www.googleapis.com/auth/firebase.messaging";
    static readonly Regex ProjectRx = new(@"^[a-z][a-z0-9-]{4,61}[a-z0-9]$", RegexOptions.CultureInvariant);
    static readonly Regex EmailRx = new(@"^[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}$", RegexOptions.CultureInvariant);
    static readonly Regex TokenRx = new(@"^[A-Za-z0-9_:.\-]{20,4096}$", RegexOptions.CultureInvariant);

    /// <summary>Lê o JSON da conta de serviço baixado do Firebase (Configurações › Contas de serviço).</summary>
    public static FcmAccount ParseAccount(string json)
    {
        using var d = JsonDocument.Parse(json);
        var r = d.RootElement;
        string Get(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        if (Get("type") != "service_account") throw new FormatException("não é uma conta de serviço (type != service_account)");
        var project = Get("project_id"); var email = Get("client_email"); var key = Get("private_key");
        if (!ProjectRx.IsMatch(project)) throw new FormatException("project_id inválido");
        if (!EmailRx.IsMatch(email)) throw new FormatException("client_email inválido");
        if (!key.Contains("PRIVATE KEY", StringComparison.Ordinal)) throw new FormatException("private_key ausente");
        using (var rsa = RSA.Create()) rsa.ImportFromPem(key);   // confere já na leitura
        return new FcmAccount(project, email, key);
    }

    static string B64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>JWT assinado (RS256) que o Google troca por um token de acesso de até 1 hora.</summary>
    public static string Assertion(FcmAccount a, DateTimeOffset now)
    {
        var header = B64Url(Encoding.UTF8.GetBytes("{\"alg\":\"RS256\",\"typ\":\"JWT\"}"));
        var iat = now.ToUnixTimeSeconds();
        var claims = B64Url(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
        {
            ["iss"] = a.ClientEmail, ["scope"] = Scope, ["aud"] = TokenUri, ["iat"] = iat, ["exp"] = iat + 3600
        }));
        var signingInput = header + "." + claims;
        using var rsa = RSA.Create();
        rsa.ImportFromPem(a.PrivateKeyPem);
        var sig = rsa.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return signingInput + "." + B64Url(sig);
    }

    public static string SendUrl(FcmAccount a) => "https://fcm.googleapis.com/v1/projects/" + a.ProjectId + "/messages:send";

    /// <summary>Identificador do aparelho que o app manda (token do FCM ou, no futuro, o FID — vão no mesmo campo).</summary>
    public static bool ValidToken(string? t) => t != null && TokenRx.IsMatch(t);

    static string Cut(string s, int max) { s = (s ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim(); return s.Length <= max ? s : s[..(max - 1)] + "…"; }

    /// <summary>Corpo do POST messages:send. "data" só aceita textos; o Android mostra o aviso mesmo com o app fechado.</summary>
    public static byte[] Message(string token, AppPush p)
    {
        var data = new Dictionary<string, string>(StringComparer.Ordinal) { ["kind"] = p.Kind };
        foreach (var kv in p.Data) if (kv.Key.Length is > 0 and <= 40 && !kv.Key.StartsWith("google", StringComparison.OrdinalIgnoreCase) && kv.Key != "from") data[kv.Key] = Cut(kv.Value, 200);
        var title = Cut(p.Title, 100); var body = Cut(p.Body, 240);
        var ttl = Math.Clamp(p.TtlSeconds, 0, 28 * 24 * 3600);
        if (p.DataOnly)   // v6.83: o app recebe mesmo fechado (prioridade alta) e decide o que mostrar
            return JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object> { ["message"] = new Dictionary<string, object>
            {
                ["token"] = token, ["data"] = data,
                ["android"] = new Dictionary<string, object> { ["priority"] = "HIGH", ["ttl"] = ttl + "s", ["collapse_key"] = Cut(p.Tag, 60) }
            } });
        var msg = new Dictionary<string, object>
        {
            ["token"] = token,
            ["notification"] = new Dictionary<string, string> { ["title"] = title, ["body"] = body },
            ["data"] = data,
            ["android"] = new Dictionary<string, object>
            {
                ["priority"] = "HIGH",
                ["ttl"] = ttl + "s",
                ["collapse_key"] = Cut(p.Tag, 60),
                ["notification"] = new Dictionary<string, object>
                {
                    ["channel_id"] = p.Channel,
                    ["tag"] = Cut(p.Tag, 60),
                    ["icon"] = "ic_stat_vyron",
                    ["color"] = "#E0242F",
                    // tela bloqueada com senha: aparece "VYRON — conteúdo oculto" (o Android decide pelo canal e pela escolha da pessoa)
                    ["visibility"] = "PRIVATE"
                }
            }
        };
        return JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object> { ["message"] = msg });
    }

    /// <summary>O Google disse que este aparelho não existe mais (app desinstalado, dados apagados, outro projeto)?</summary>
    public static bool IsDeadToken(int status, string? body)
    {
        body ??= "";
        if (status == 404) return true;
        if (body.Contains("UNREGISTERED", StringComparison.Ordinal) || body.Contains("SENDER_ID_MISMATCH", StringComparison.Ordinal)) return true;
        return status == 400 && body.Contains("registration token", StringComparison.OrdinalIgnoreCase);
    }
}
