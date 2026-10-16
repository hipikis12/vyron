using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Vyron.Server.Services;

public sealed class TrtcUserSigService(IConfiguration cfg)
{
    public string Generate(string userId, int expireSeconds = 24 * 60 * 60)   // v3.5: 24 h (cada entrada na sala pede um novo)
    {
        var sdkAppId = cfg.GetValue<long>("TRTC:SdkAppId");
        var secret = cfg["TRTC:SecretKey"]?.Trim();
        if (sdkAppId <= 0) throw new InvalidOperationException("TRTC:SdkAppId não configurado no servidor.");
        if (string.IsNullOrWhiteSpace(secret) || secret.StartsWith("PUT-", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("TRTC:SecretKey não configurada no servidor.");
        return Generate(userId, sdkAppId, secret, expireSeconds);
    }

    /// <summary>v6.0: UserSig com o SDKAppID e a chave de outro app TRTC (servidor com Tencent próprio).</summary>
    public static string Generate(string userId, long sdkAppId, string secret, int expireSeconds = 24 * 60 * 60)
        => Sign(userId, sdkAppId, secret, expireSeconds, null);

    /// <summary>
    /// v6.1 — PrivateMapKey ("controle avançado de permissões" do TRTC): o passe diz em qual sala a pessoa entra e o que
    /// ela pode enviar (voz, câmera, tela). Com o recurso ligado no console do TRTC, o próprio Tencent recusa o que não
    /// estiver no passe — um app modificado não consegue ligar câmera/tela fora do plano. Mesmo formato do TLSSigAPIv2.GenPrivateMapKey.
    /// </summary>
    public static string PrivateMapKey(string userId, long sdkAppId, string secret, uint roomId, uint privileges, int expireSeconds = 24 * 60 * 60)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var acc = Encoding.UTF8.GetBytes(userId);
        using var ms = new MemoryStream();
        void U32(uint v) { ms.WriteByte((byte)(v >> 24)); ms.WriteByte((byte)(v >> 16)); ms.WriteByte((byte)(v >> 8)); ms.WriteByte((byte)v); }
        ms.WriteByte(0);                                   // cVer 0: sala com número (roomId)
        ms.WriteByte((byte)(acc.Length >> 8)); ms.WriteByte((byte)acc.Length);
        ms.Write(acc, 0, acc.Length);
        U32((uint)sdkAppId);
        U32(roomId);                                       // dwAuthId = a sala
        U32((uint)(now + expireSeconds));                  // validade do passe
        U32(privileges);                                   // TrtcPrivilege.*
        U32(0);                                            // dwAccountType
        return Sign(userId, sdkAppId, secret, expireSeconds, ms.ToArray());
    }

    static string Sign(string userId, long sdkAppId, string secret, int expireSeconds, byte[]? userBuf)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var buf = userBuf == null ? null : Convert.ToBase64String(userBuf);
        var raw = $"TLS.identifier:{userId}\nTLS.sdkappid:{sdkAppId}\nTLS.time:{now}\nTLS.expire:{expireSeconds}\n" + (buf == null ? "" : $"TLS.userbuf:{buf}\n");
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var sig = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(raw)));
        var fields = new Dictionary<string, object>
        {
            ["TLS.ver"] = "2.0", ["TLS.identifier"] = userId, ["TLS.sdkappid"] = sdkAppId,
            ["TLS.expire"] = expireSeconds, ["TLS.time"] = now, ["TLS.sig"] = sig
        };
        if (buf != null) fields["TLS.userbuf"] = buf;
        var json = JsonSerializer.Serialize(fields);
        using var output = new MemoryStream();
        using (var z = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen:true))
        { var bytes = Encoding.UTF8.GetBytes(json); z.Write(bytes,0,bytes.Length); }
        return Convert.ToBase64String(output.ToArray()).Replace('+','*').Replace('/','-').Replace('=','_');
    }
}

/// <summary>v6.1: bits do PrivateMapKey do TRTC (o que a pessoa pode na sala).</summary>
public static class TrtcPrivilege
{
    public const uint CreateRoom = 1, EnterRoom = 2, SendAudio = 4, RecvAudio = 8, SendVideo = 16, RecvVideo = 32, SendScreen = 64, RecvScreen = 128;
    /// <summary>Entrar, falar, ouvir e assistir — sem câmera nem tela.</summary>
    public const uint Base = CreateRoom | EnterRoom | SendAudio | RecvAudio | RecvVideo | RecvScreen;
    public const uint All = 255;
}
