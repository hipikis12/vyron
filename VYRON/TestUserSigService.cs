#if DEBUG
using tencentyun;

namespace Vyron;

/// <summary>Só existe em compilação Debug (v3.5): a SecretKey nunca deve ir dentro do app dos usuários.</summary>
internal static class TestUserSigService
{
    public static string Generate(uint sdkAppId, string secretKey, string userId)
    {
        if (sdkAppId == 0) throw new ArgumentException("SDKAppID inválido.");
        if (string.IsNullOrWhiteSpace(secretKey)) throw new ArgumentException("SecretKey não informada.");
        if (string.IsNullOrWhiteSpace(userId)) throw new ArgumentException("User ID não informado.");
        var api = new TLSSigAPIv2(checked((int)sdkAppId), secretKey.Trim());
        return api.GenSig(userId.Trim(), 7 * 24 * 60 * 60);
    }
}
#endif
