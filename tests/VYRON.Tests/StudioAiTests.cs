using Xunit;

namespace Vyron.Tests;

/// <summary>Partes puras da IA do Estúdio (StudioAI.cs): marca de emoção, nome de modelo e validação da chave do YouTube.</summary>
public class StudioAiTests
{
    [Theory]
    [InlineData("[feliz] Oi, pessoal!", "Oi, pessoal!", "feliz")]
    [InlineData("(Surpresa): nossa!", "nossa!", "surpreso")]
    [InlineData("  [BRAVO] hum", "hum", "bravo")]
    [InlineData("[triste]. vixe", "vixe", "triste")]
    [InlineData("[pensativo] será?", "será?", "pensativo")]
    [InlineData("[neutro] ok", "ok", "")]
    [InlineData("sem marca nenhuma", "sem marca nenhuma", "")]
    [InlineData("o [feliz] no meio fica", "o [feliz] no meio fica", "")]   // só vale no começo (no meio o app tira antes de falar)
    public void Marca_de_emocao_sai_do_comeco_da_resposta(string entrada, string texto, string emocao)
    {
        var (t, m) = StudioAI.SplitMood(entrada);
        Assert.Equal(texto, t);
        Assert.Equal(emocao, m);
    }

    [Fact]
    public void Resposta_nula_nao_quebra() => Assert.Equal(("", ""), StudioAI.SplitMood(null!));

    [Theory]
    [InlineData("google/gemini-2.5-flash-lite", true)]
    [InlineData("openai/gpt-4o-mini", true)]
    [InlineData("meta-llama/llama-3.1-8b-instruct:free", true)]
    [InlineData("ab", false)]
    [InlineData("tem espaço", false)]
    [InlineData("modelo;rm -rf", false)]
    [InlineData("a/b\nc", false)]
    public void Nome_de_modelo_so_aceita_o_que_o_OpenRouter_usa(string modelo, bool valido) =>
        Assert.Equal(valido, StudioAI.ValidModel(modelo));

    [Fact]
    public void Modelo_com_100_ou_mais_caracteres_e_recusado() => Assert.False(StudioAI.ValidModel(new string('a', 100)));

    [Theory]
    [InlineData("curta")]
    [InlineData("AIzaSy com espaço no meio da chave 123456")]
    [InlineData("AIzaSy!!!!!!!!!!!!!!!!!!!!!!!!!!!!")]
    public void Chave_do_YouTube_que_nao_parece_chave_e_recusada_sem_gravar(string chave)
    {
        var erro = StudioYouTubeKey.SaveKey(chave);
        Assert.NotNull(erro);
        Assert.Contains("não parece certa", erro);
    }
}
