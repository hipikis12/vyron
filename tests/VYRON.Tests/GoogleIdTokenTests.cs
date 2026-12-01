using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Vyron.Server.Services;
using Xunit;

namespace Vyron.Tests;

/// <summary>v7.77 — conferência do id_token do login com Google (assinatura, emissor, público, validade, nonce, e-mail verificado).</summary>
public sealed class GoogleIdTokenTests
{
    const string Client = "123-abc.apps.googleusercontent.com", Nonce = "n0nce-de-teste-123";
    static readonly RSA Key = RSA.Create(2048);
    static readonly DateTime Now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    static string B64(object o) => B64(JsonSerializer.SerializeToUtf8Bytes(o));
    static List<GoogleIdToken.Jwk> Keys()
    {
        var p = Key.ExportParameters(false);
        return GoogleIdToken.ParseJwks(JsonSerializer.Serialize(new { keys = new[] { new { kid = "k1", kty = "RSA", alg = "RS256", n = B64(p.Modulus!), e = B64(p.Exponent!) } } }));
    }
    static string Token(Dictionary<string, object> body, string alg = "RS256", string kid = "k1", RSA? signer = null)
    {
        var head = B64(new { alg, kid, typ = "JWT" }) + "." + B64(body);
        var sig = (signer ?? Key).SignData(Encoding.ASCII.GetBytes(head), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return head + "." + B64(sig);
    }
    static Dictionary<string, object> Body(Action<Dictionary<string, object>>? change = null)
    {
        long t = new DateTimeOffset(Now).ToUnixTimeSeconds();
        var b = new Dictionary<string, object> { ["iss"] = "https://accounts.google.com", ["aud"] = Client, ["azp"] = Client, ["sub"] = "1098765",
            ["email"] = "Ana@Gmail.com", ["email_verified"] = true, ["name"] = "Ana", ["nonce"] = Nonce, ["iat"] = t - 10, ["exp"] = t + 3600 };
        change?.Invoke(b);
        return b;
    }

    [Fact]
    public void Token_valido_passa_e_normaliza_o_email()
    {
        var (c, why) = GoogleIdToken.Validate(Token(Body()), Keys(), Client, Nonce, Now);
        Assert.Null(why);
        Assert.Equal("1098765", c!.Subject);
        Assert.Equal("ana@gmail.com", c.Email);
        Assert.True(c.EmailVerified);
    }

    [Theory]
    [InlineData("aud", "outro-app")]
    [InlineData("iss", "https://evil.example.com")]
    [InlineData("nonce", "outro-nonce-qualquer")]
    [InlineData("azp", "outro-app")]
    public void Campo_errado_e_recusado(string field, string value)
    {
        var (c, why) = GoogleIdToken.Validate(Token(Body(b => b[field] = value)), Keys(), Client, Nonce, Now);
        Assert.Null(c); Assert.NotNull(why);
    }

    [Fact]
    public void Vencido_e_recusado()
    {
        var (c, why) = GoogleIdToken.Validate(Token(Body()), Keys(), Client, Nonce, Now.AddHours(2));
        Assert.Null(c); Assert.Equal("vencido", why);
    }

    [Fact]
    public void Assinatura_de_outra_chave_alg_none_e_kid_desconhecido_sao_recusados()
    {
        using var other = RSA.Create(2048);
        Assert.Equal("assinatura", GoogleIdToken.Validate(Token(Body(), signer: other), Keys(), Client, Nonce, Now).Error);
        Assert.Equal("algoritmo", GoogleIdToken.Validate(Token(Body(), alg: "none"), Keys(), Client, Nonce, Now).Error);
        Assert.Equal("chave", GoogleIdToken.Validate(Token(Body(), kid: "k9"), Keys(), Client, Nonce, Now).Error);
        var t = Token(Body()); var parts = t.Split('.');
        var forged = parts[0] + "." + B64(Body(b => b["email"] = "vitima@gmail.com")) + "." + parts[2];   // corpo trocado, assinatura antiga
        Assert.Equal("assinatura", GoogleIdToken.Validate(forged, Keys(), Client, Nonce, Now).Error);
    }

    [Fact]
    public void Email_nao_verificado_volta_marcado()
    {
        var (c, _) = GoogleIdToken.Validate(Token(Body(b => b["email_verified"] = false)), Keys(), Client, Nonce, Now);
        Assert.False(c!.EmailVerified);
        var (c2, _) = GoogleIdToken.Validate(Token(Body(b => b["email_verified"] = "true")), Keys(), Client, Nonce, Now);
        Assert.True(c2!.EmailVerified);
    }
}
