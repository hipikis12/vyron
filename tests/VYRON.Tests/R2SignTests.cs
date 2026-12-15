using Vyron.Server.Services;
using Xunit;

namespace Vyron.Tests;

/// <summary>v7.57 — assinatura AWS V4 do R2, com o exemplo oficial da documentação da AWS (link assinado de leitura).</summary>
public sealed class R2SignTests
{
    [Fact]
    public void Link_assinado_igual_ao_exemplo_da_documentacao_da_AWS()
    {
        var url = R2Sign.PresignGet("https", "examplebucket.s3.amazonaws.com", "/test.txt", null, "AKIA" + "IOSFODNN7EXAMPLE",
            "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY", "us-east-1", new DateTime(2013, 5, 24, 0, 0, 0, DateTimeKind.Utc), 86400);
        Assert.Equal("https://examplebucket.s3.amazonaws.com/test.txt?X-Amz-Algorithm=AWS4-HMAC-SHA256&X-Amz-Credential=AKIA" + "IOSFODNN7EXAMPLE%2F20130524%2Fus-east-1%2Fs3%2Faws4_request&X-Amz-Date=20130524T000000Z&X-Amz-Expires=86400&X-Amz-SignedHeaders=host&X-Amz-Signature=aeeed9bbccd4d02ee5c0109b86d86835f995330da4c265957d157751f604d404", url);
    }

    [Fact]
    public void Codificacao_da_AWS()
    {
        Assert.Equal("a%20b%2Fc~-_.", R2Sign.Enc("a b/c~-_."));
        Assert.Equal("/a/b%20c", R2Sign.Enc("/a/b c", true));
        Assert.Equal("relat%C3%B3rio", R2Sign.Enc("relatório"));
    }

    [Fact]
    public void Cabecalho_de_autorizacao_tem_o_formato_certo_e_muda_com_o_pedido()
    {
        var t = new DateTime(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc);
        var (a1, d1) = R2Sign.Authorize("PUT", "h.example.com", "/b/k", null, "AK", "SK", "auto", t);
        var (a2, _) = R2Sign.Authorize("DELETE", "h.example.com", "/b/k", null, "AK", "SK", "auto", t);
        Assert.Equal("20261124T120000Z", d1);
        Assert.StartsWith("AWS4-HMAC-SHA256 Credential=AK/20261124/auto/s3/aws4_request, SignedHeaders=host;x-amz-content-sha256;x-amz-date, Signature=", a1);
        Assert.NotEqual(a1, a2);
    }
}
