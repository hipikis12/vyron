using Vyron.Server.Services;
using Xunit;

namespace Vyron.Server.Tests;

/// <summary>Assinatura dos avisos do Mercado Pago (x-signature).</summary>
public class SignatureTests
{
    const string S = TestDb.Secret;

    [Fact]
    public void Assinatura_valida_passa()
    {
        var sig = Mp.Sign(S, "123456", "req-1", 1700000000);
        Assert.True(MercadoPagoPayments.VerifySignature(S, sig, "req-1", "123456"));
    }

    [Fact]
    public void Id_alfanumerico_e_conferido_em_minusculas()
    {
        var sig = Mp.Sign(S, "abc123", "req-1", 1700000000);
        Assert.True(MercadoPagoPayments.VerifySignature(S, sig, "req-1", "ABC123"));
    }

    [Theory]
    [InlineData("999999", "req-1")]   // outro pagamento
    [InlineData("123456", "req-2")]   // outro pedido
    public void Assinatura_de_outro_aviso_falha(string dataId, string requestId)
    {
        var sig = Mp.Sign(S, "123456", "req-1", 1700000000);
        Assert.False(MercadoPagoPayments.VerifySignature(S, sig, requestId, dataId));
    }

    [Fact]
    public void Assinatura_com_outra_chave_falha()
    {
        var sig = Mp.Sign("outra-chave", "123456", "req-1", 1700000000);
        Assert.False(MercadoPagoPayments.VerifySignature(S, sig, "req-1", "123456"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("ts=1700000000")]
    [InlineData("v1=abc")]
    [InlineData("ts=1700000000,v1=00")]
    [InlineData("lixo")]
    public void Cabecalho_ausente_ou_quebrado_falha(string header)
    {
        Assert.False(MercadoPagoPayments.VerifySignature(S, header, "req-1", "123456"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Chave_vazia_sempre_falha(string secret)
    {
        // antes: sem chave configurada, qualquer aviso passava
        var sig = Mp.Sign(secret, "123456", "req-1", 1700000000);
        Assert.False(MercadoPagoPayments.VerifySignature(secret, sig, "req-1", "123456"));
    }
}
