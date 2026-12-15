using System.Security.Cryptography;
using System.Text;

namespace Vyron.Server.Services;

/// <summary>
/// v7.57 — assinatura AWS Signature V4 (a que o R2 usa na API S3), escrita à mão: sem pacote novo. Só funções puras
/// (testadas com o exemplo da documentação da AWS). O segredo nunca sai daqui: só entram a data, os dados do pedido e a chave.
/// </summary>
public static class R2Sign
{
    public const string Unsigned = "UNSIGNED-PAYLOAD";

    public static string Hex(byte[] b) => Convert.ToHexString(b).ToLowerInvariant();
    static byte[] Hmac(byte[] key, string data) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(data));
    public static string Sha256Hex(string s) => Hex(SHA256.HashData(Encoding.UTF8.GetBytes(s)));

    /// <summary>Codificação da AWS: só A-Z a-z 0-9 - _ . ~ ficam; o resto vira %XX (maiúsculo). A barra só fica no caminho.</summary>
    public static string Enc(string s, bool keepSlash = false)
    {
        var sb = new StringBuilder();
        foreach (var by in Encoding.UTF8.GetBytes(s))
        {
            char c = (char)by;
            if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c is '-' or '_' or '.' or '~' || (keepSlash && c == '/')) sb.Append(c);
            else sb.Append('%').Append(by.ToString("X2"));
        }
        return sb.ToString();
    }

    static byte[] SigningKey(string secret, string date, string region, string service)
        => Hmac(Hmac(Hmac(Hmac(Encoding.UTF8.GetBytes("AWS4" + secret), date), region), service), "aws4_request");

    public static string Stamp(DateTime utc) => utc.ToString("yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    static string CanonicalQuery(IEnumerable<KeyValuePair<string, string>> q)
        => string.Join("&", q.Select(p => (Enc(p.Key), Enc(p.Value))).OrderBy(p => p.Item1, StringComparer.Ordinal).ThenBy(p => p.Item2, StringComparer.Ordinal).Select(p => p.Item1 + "=" + p.Item2));

    /// <summary>Endereço assinado (vale por "expires" segundos) para baixar um objeto. path = caminho já sem codificar (ex.: /bucket/chave).</summary>
    public static string PresignGet(string scheme, string host, string path, IDictionary<string, string>? extra, string accessKey, string secret, string region, DateTime nowUtc, int expires)
        => Presign("GET", scheme, host, path, extra, accessKey, secret, region, nowUtc, expires);

    /// <summary>v7.58: o mesmo link assinado para outro método (PUT = enviar um pedaço direto para o R2).</summary>
    public static string Presign(string method, string scheme, string host, string path, IDictionary<string, string>? extra, string accessKey, string secret, string region, DateTime nowUtc, int expires)
    {
        var amz = Stamp(nowUtc); var date = amz[..8]; var scope = $"{date}/{region}/s3/aws4_request";
        var q = new List<KeyValuePair<string, string>>
        {
            new("X-Amz-Algorithm", "AWS4-HMAC-SHA256"), new("X-Amz-Credential", accessKey + "/" + scope), new("X-Amz-Date", amz),
            new("X-Amz-Expires", expires.ToString()), new("X-Amz-SignedHeaders", "host"),
        };
        if (extra != null) q.AddRange(extra);
        var cq = CanonicalQuery(q);
        var canonical = $"{method}\n{Enc(path, true)}\n{cq}\nhost:{host}\n\nhost\n{Unsigned}";
        var sts = $"AWS4-HMAC-SHA256\n{amz}\n{scope}\n{Sha256Hex(canonical)}";
        var sig = Hex(HMACSHA256.HashData(SigningKey(secret, date, region, "s3"), Encoding.UTF8.GetBytes(sts)));
        return $"{scheme}://{host}{Enc(path, true)}?{cq}&X-Amz-Signature={sig}";
    }

    /// <summary>Cabeçalho "Authorization" para pedidos normais (PUT, DELETE, HEAD, GET de lista). Corpo não assinado (HTTPS).</summary>
    public static (string Authorization, string AmzDate) Authorize(string method, string host, string path, IEnumerable<KeyValuePair<string, string>>? query, string accessKey, string secret, string region, DateTime nowUtc)
    {
        var amz = Stamp(nowUtc); var date = amz[..8]; var scope = $"{date}/{region}/s3/aws4_request";
        var cq = CanonicalQuery(query ?? Array.Empty<KeyValuePair<string, string>>());
        var canonical = $"{method}\n{Enc(path, true)}\n{cq}\nhost:{host}\nx-amz-content-sha256:{Unsigned}\nx-amz-date:{amz}\n\nhost;x-amz-content-sha256;x-amz-date\n{Unsigned}";
        var sts = $"AWS4-HMAC-SHA256\n{amz}\n{scope}\n{Sha256Hex(canonical)}";
        var sig = Hex(HMACSHA256.HashData(SigningKey(secret, date, region, "s3"), Encoding.UTF8.GetBytes(sts)));
        return ($"AWS4-HMAC-SHA256 Credential={accessKey}/{scope}, SignedHeaders=host;x-amz-content-sha256;x-amz-date, Signature={sig}", amz);
    }
}
