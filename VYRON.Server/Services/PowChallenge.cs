using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace Vyron.Server.Services;

/// <summary>
/// v6.98 — proteção contra robôs no cadastro (sem serviço de fora, sem rastrear ninguém): antes de criar a conta, o app
/// resolve um pequeno "desafio de trabalho" — achar um número que, junto com o desafio, dá um SHA-256 começando com N
/// bits zero. Para uma pessoa é ~1 s (o app faz sozinho enquanto ela clica em "Criar conta"); para quem quer criar
/// milhares de contas, vira horas de processador. Soma-se aos limites por IP (Security:RegistrationsPerIpPerDay).
///
/// O desafio é assinado (HMAC com uma chave derivada da chave do servidor), vale 5 min e só uma vez — não fica nada no
/// banco. Security:RegisterPowBits (padrão 16; 0 desliga, máximo 24).
/// </summary>
public static class PowChallenge
{
    public static readonly TimeSpan Life = TimeSpan.FromMinutes(5);
    static readonly ConcurrentDictionary<string, DateTime> Used = new();
    static byte[]? _key;
    static byte[] Key => _key ??= HMACSHA256.HashData(Encoding.UTF8.GetBytes(JwtService.SigningKey.Length > 0 ? JwtService.SigningKey : Guid.NewGuid().ToString()), "vyron-pow-v1"u8.ToArray());

    public static int Bits(IConfiguration cfg) => Math.Clamp(cfg.GetValue<int?>("Security:RegisterPowBits") ?? 16, 0, 24);

    static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    static byte[]? Unb64(string s)
    {
        try { s = s.Replace('-', '+').Replace('_', '/'); return Convert.FromBase64String(s + new string('=', (4 - s.Length % 4) % 4)); }
        catch (FormatException) { return null; }
    }

    /// <summary>"dados.assinatura" — dados = 16 bytes aleatórios + validade (unix, 8 bytes) + bits (1 byte).</summary>
    public static string Issue(int bits)
    {
        var data = new byte[25];
        RandomNumberGenerator.Fill(data.AsSpan(0, 16));
        BitConverter.TryWriteBytes(data.AsSpan(16, 8), DateTimeOffset.UtcNow.Add(Life).ToUnixTimeSeconds());
        data[24] = (byte)bits;
        var sig = HMACSHA256.HashData(Key, data).AsSpan(0, 16).ToArray();
        return B64(data) + "." + B64(sig);
    }

    /// <summary>pow = "desafio:número". Confere a assinatura, a validade, se já foi usado e o trabalho.</summary>
    public static bool Verify(string? pow, int minBits)
    {
        if (string.IsNullOrEmpty(pow) || pow.Length > 200) return false;
        var i = pow.LastIndexOf(':'); if (i <= 0) return false;
        var challenge = pow[..i]; var nonce = pow[(i + 1)..];
        if (nonce.Length is 0 or > 20 || !nonce.All(char.IsAsciiDigit)) return false;
        var parts = challenge.Split('.'); if (parts.Length != 2) return false;
        var data = Unb64(parts[0]); var sig = Unb64(parts[1]);
        if (data == null || sig == null || data.Length != 25 || sig.Length != 16) return false;
        if (!CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(Key, data).AsSpan(0, 16), sig)) return false;
        var exp = DateTimeOffset.FromUnixTimeSeconds(BitConverter.ToInt64(data, 16)).UtcDateTime;
        if (exp < DateTime.UtcNow) return false;
        int bits = data[24]; if (bits < minBits) return false;
        if (LeadingZeroBits(SHA256.HashData(Encoding.UTF8.GetBytes(challenge + ":" + nonce))) < bits) return false;
        // uma vez só (e limpa os vencidos de vez em quando)
        if (!Used.TryAdd(parts[0], exp)) return false;
        if (Used.Count > 5000) foreach (var kv in Used) if (kv.Value < DateTime.UtcNow) Used.TryRemove(kv.Key, out _);
        return true;
    }

    public static int LeadingZeroBits(byte[] h)
    {
        int n = 0;
        foreach (var b in h)
        {
            if (b == 0) { n += 8; continue; }
            n += System.Numerics.BitOperations.LeadingZeroCount((uint)b) - 24;
            break;
        }
        return n;
    }

    /// <summary>Resolve o desafio (o app do Windows usa a mesma conta; aqui para os testes do servidor).</summary>
    public static string Solve(string challenge)
    {
        var data = Unb64(challenge.Split('.')[0])!; int bits = data[24];
        for (long n = 0; ; n++) if (LeadingZeroBits(SHA256.HashData(Encoding.UTF8.GetBytes(challenge + ":" + n))) >= bits) return challenge + ":" + n;
    }
}
