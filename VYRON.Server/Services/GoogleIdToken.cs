using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Vyron.Server.Services;

/// <summary>
/// v7.77 — Conferência do "id_token" do Google (OpenID Connect), sem biblioteca de fora:
///  • assinatura RS256 com a chave pública do Google (JWKS, pelo "kid" do cabeçalho; nada de "alg: none" nem HS256);
///  • emissor (accounts.google.com), público (o nosso Client ID), azp (se vier), validade (exp/iat com 5 min de folga),
///    nonce (o mesmo que mandamos — impede reaproveitar um token antigo) e e-mail verificado pelo Google.
/// Usado depois de trocar o código pelo token direto no Google (HTTPS) — a conferência é uma segunda camada.
/// </summary>
public static class GoogleIdToken
{
    public sealed record Claims(string Subject, string Email, bool EmailVerified, string Name, string? Picture);
    public sealed record Jwk(string Kid, string N, string E);

    static readonly string[] Issuers = ["accounts.google.com", "https://accounts.google.com"];
    static readonly TimeSpan Skew = TimeSpan.FromMinutes(5);

    public static byte[] B64Url(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        s += new string('=', (4 - s.Length % 4) % 4);
        return Convert.FromBase64String(s);
    }

    /// <summary>Lê as chaves de um JWKS ({"keys":[{kid,kty:"RSA",n,e,alg}]}). Só RSA.</summary>
    public static List<Jwk> ParseJwks(string json)
    {
        var list = new List<Jwk>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("keys", out var keys) || keys.ValueKind != JsonValueKind.Array) return list;
        foreach (var k in keys.EnumerateArray())
        {
            string S(string p) => k.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            if (S("kty") != "RSA" || S("kid").Length == 0 || S("n").Length == 0 || S("e").Length == 0) continue;
            if (S("alg") is { Length: > 0 } alg && alg != "RS256") continue;
            list.Add(new Jwk(S("kid"), S("n"), S("e")));
        }
        return list;
    }

    /// <summary>Confere o token. Devolve (dados, null) ou (null, motivo).</summary>
    public static (Claims? Claims, string? Error) Validate(string token, IReadOnlyList<Jwk> keys, string clientId, string nonce, DateTime nowUtc)
    {
        var parts = (token ?? "").Split('.');
        if (parts.Length != 3) return (null, "formato");
        JsonElement head, body;
        try
        {
            head = JsonDocument.Parse(B64Url(parts[0])).RootElement.Clone();
            body = JsonDocument.Parse(B64Url(parts[1])).RootElement.Clone();
        }
        catch { return (null, "formato"); }
        string H(string p) => head.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        if (H("alg") != "RS256") return (null, "algoritmo");
        var key = keys.FirstOrDefault(k => k.Kid == H("kid"));
        if (key == null) return (null, "chave");
        try
        {
            using var rsa = RSA.Create();
            rsa.ImportParameters(new RSAParameters { Modulus = B64Url(key.N), Exponent = B64Url(key.E) });
            if (!rsa.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), B64Url(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                return (null, "assinatura");
        }
        catch { return (null, "assinatura"); }

        string S(string p) => body.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        long? N(string p) => body.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var l) ? l : null;
        if (!Issuers.Contains(S("iss"))) return (null, "emissor");
        bool audOk = body.TryGetProperty("aud", out var aud) && (aud.ValueKind == JsonValueKind.String ? aud.GetString() == clientId
            : aud.ValueKind == JsonValueKind.Array && aud.EnumerateArray().Any(a => a.GetString() == clientId));
        if (!audOk) return (null, "público");
        if (S("azp") is { Length: > 0 } azp && azp != clientId) return (null, "azp");
        if (N("exp") is not long exp || DateTimeOffset.FromUnixTimeSeconds(exp).UtcDateTime + Skew < nowUtc) return (null, "vencido");
        if (N("iat") is long iat && DateTimeOffset.FromUnixTimeSeconds(iat).UtcDateTime - Skew > nowUtc) return (null, "data");
        var tokNonce = S("nonce");
        if (nonce.Length == 0 || tokNonce.Length != nonce.Length || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(tokNonce), Encoding.UTF8.GetBytes(nonce)))
            return (null, "nonce");
        var sub = S("sub");
        if (sub.Length == 0 || sub.Length > 255) return (null, "sub");
        bool verified = body.TryGetProperty("email_verified", out var ev) && (ev.ValueKind == JsonValueKind.True || (ev.ValueKind == JsonValueKind.String && ev.GetString() == "true"));
        var email = S("email").Trim().ToLowerInvariant();
        var name = S("name").Trim();
        var pic = S("picture");
        return (new Claims(sub, email, verified, name.Length > 100 ? name[..100] : name, pic.StartsWith("https://") ? pic : null), null);
    }
}
