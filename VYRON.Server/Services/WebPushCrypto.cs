using System.Security.Cryptography;
using System.Text;

namespace Vyron.Server.Services;

/// <summary>
/// v6.22 — Notificação push na web (Web Push) só com a criptografia do .NET, sem biblioteca de fora:
///  • VAPID (RFC 8292): o servidor se identifica para o serviço de push (Google, Mozilla, Apple, Microsoft) com um JWT ES256.
///  • Conteúdo cifrado (RFC 8291, "aes128gcm"): só o navegador da pessoa consegue ler o aviso — o serviço de push não.
/// A compilação do GitHub confere este arquivo contra a biblioteca de referência (tools/pushcheck).
/// </summary>
public static class WebPushCrypto
{
    public static string B64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    public static byte[] FromB64Url(string s)
    {
        s = (s ?? "").Trim().Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }

    /// <summary>Par de chaves VAPID novo: (pública = ponto não comprimido de 65 bytes, privada = 32 bytes), em base64url.</summary>
    public static (string Public, string Private) NewVapidKeys()
    {
        using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var p = ec.ExportParameters(true);
        return (B64Url(Point(p.Q)), B64Url(p.D!));
    }

    static byte[] Point(ECPoint q) { var b = new byte[65]; b[0] = 4; q.X!.CopyTo(b, 1); q.Y!.CopyTo(b, 33); return b; }
    static ECParameters PublicParams(byte[] point)
    {
        if (point.Length != 65 || point[0] != 4) throw new ArgumentException("Chave pública inválida.");
        return new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = point[1..33], Y = point[33..65] } };
    }

    /// <summary>JWT do VAPID para o serviço de push (aud = origem do endpoint). Vale 12 horas.</summary>
    public static string VapidJwt(string audience, string subject, string publicKey, string privateKey, DateTimeOffset now)
    {
        var pub = FromB64Url(publicKey);
        var prm = PublicParams(pub); prm.D = FromB64Url(privateKey);
        using var ec = ECDsa.Create(prm);
        string head = B64Url(Encoding.UTF8.GetBytes("{\"typ\":\"JWT\",\"alg\":\"ES256\"}"));
        string body = B64Url(Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(new { aud = audience, exp = now.AddHours(12).ToUnixTimeSeconds(), sub = subject })));
        var sig = ec.SignData(Encoding.ASCII.GetBytes(head + "." + body), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return head + "." + body + "." + B64Url(sig);
    }

    /// <summary>Cifra o aviso para um navegador (RFC 8291). p256dh e auth vêm da inscrição do navegador.</summary>
    public static byte[] Encrypt(byte[] payload, string p256dh, string auth) => Encrypt(payload, p256dh, auth, null, null);

    /// <summary>Com sal e chave do servidor fixos — só para o teste da compilação (tools/pushcheck).</summary>
    public static byte[] Encrypt(byte[] payload, string p256dh, string auth, byte[]? fixedSalt, ECDiffieHellman? fixedServerKey)
    {
        if (payload.Length > 3800) throw new ArgumentException("Aviso grande demais para push.");
        var uaPublic = FromB64Url(p256dh);
        var authSecret = FromB64Url(auth);
        if (authSecret.Length < 16) throw new ArgumentException("Inscrição inválida (auth).");
        using var server = fixedServerKey ?? ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        using var ua = ECDiffieHellman.Create(PublicParams(uaPublic));
        byte[] asPublic = Point(server.ExportParameters(false).Q);
        byte[] ecdh = server.DeriveRawSecretAgreement(ua.PublicKey);

        // IKM = HKDF(auth, ecdh, "WebPush: info\0" || ua_public || as_public, 32)
        var keyInfo = Concat(Encoding.ASCII.GetBytes("WebPush: info\0"), uaPublic, asPublic);
        var ikm = HKDF.DeriveKey(HashAlgorithmName.SHA256, ecdh, 32, authSecret, keyInfo);
        var salt = fixedSalt ?? RandomNumberGenerator.GetBytes(16);
        var prk = HKDF.Extract(HashAlgorithmName.SHA256, ikm, salt);
        var cek = HKDF.Expand(HashAlgorithmName.SHA256, prk, 16, Encoding.ASCII.GetBytes("Content-Encoding: aes128gcm\0"));
        var nonce = HKDF.Expand(HashAlgorithmName.SHA256, prk, 12, Encoding.ASCII.GetBytes("Content-Encoding: nonce\0"));

        var plain = new byte[payload.Length + 1]; payload.CopyTo(plain, 0); plain[^1] = 2;   // 0x02 = último (e único) bloco, sem enchimento
        var cipher = new byte[plain.Length]; var tag = new byte[16];
        using (var gcm = new AesGcm(cek, 16)) gcm.Encrypt(nonce, plain, cipher, tag);

        // cabeçalho: sal (16) | tamanho do bloco (4, big-endian) | tamanho da chave (1) | chave pública do servidor (65)
        var header = new byte[16 + 4 + 1 + 65];
        salt.CopyTo(header, 0);
        header[16] = 0; header[17] = 0; header[18] = 0x10; header[19] = 0;   // 4096
        header[20] = 65; asPublic.CopyTo(header, 21);
        return Concat(header, cipher, tag);
    }

    static byte[] Concat(params byte[][] parts)
    {
        var r = new byte[parts.Sum(p => p.Length)]; int o = 0;
        foreach (var p in parts) { p.CopyTo(r, o); o += p.Length; }
        return r;
    }

    /// <summary>Só serviços de push conhecidos (o endereço vem do navegador: nada de o servidor chamar endereços quaisquer).</summary>
    public static bool AllowedEndpoint(string endpoint)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || endpoint.Length > 1000 || !u.IsDefaultPort) return false;
        var h = u.Host.ToLowerInvariant();
        return h == "fcm.googleapis.com" || h == "android.googleapis.com" || h == "updates.push.services.mozilla.com"
            || h.EndsWith(".push.apple.com") || h.EndsWith(".notify.windows.com") || h == "push.services.mozilla.com";
    }
}
