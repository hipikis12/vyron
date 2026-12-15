using Xunit;

namespace Vyron.Tests;

/// <summary>
/// Chat da Twitch (IRC): cada linha crua que a Twitch manda vira (ou não) um evento do Estúdio
/// {kind: chat|gift, name, text, gift, count, diamonds, src: "twitch"}.
/// </summary>
public class TwitchChatTests
{
    static async Task<List<System.Text.Json.Nodes.JsonObject>> Feed(params string[] lines)
    {
        var src = new TwitchChatSource("canal");
        var got = Cap.Collect(src);
        using var ws = Cap.Idle();
        foreach (var l in lines) await src.Handle(ws, l, CancellationToken.None);
        return got;
    }

    [Fact]
    public async Task Comentario_vira_chat_com_o_nome_de_exibicao()
    {
        var e = Assert.Single(await Feed("@display-name=Ana\\sMaria;color=#fff :ana!ana@ana.tmi.twitch.tv PRIVMSG #canal :oi pessoal"));
        Assert.Equal("chat", Cap.Kind(e));
        Assert.Equal("Ana Maria", Cap.Name(e));   // \s do IRC = espaço
        Assert.Equal("oi pessoal", Cap.Text(e));
        Assert.Equal("twitch", e["src"]!.GetValue<string>());
    }

    [Fact]
    public async Task Sem_nome_de_exibicao_usa_o_apelido_do_prefixo()
    {
        var e = Assert.Single(await Feed(":beto!beto@beto.tmi.twitch.tv PRIVMSG #canal :salve"));
        Assert.Equal("beto", Cap.Name(e));
    }

    [Fact]
    public async Task Comentario_com_acao_me_perde_o_marcador()
    {
        var e = Assert.Single(await Feed(":duda!d@d.tmi.twitch.tv PRIVMSG #canal :\u0001ACTION acenou\u0001"));
        Assert.Equal("acenou", Cap.Text(e));
    }

    [Fact]
    public async Task Caracteres_de_controle_e_texto_enorme_sao_limpos()
    {
        var e = Assert.Single(await Feed(":x!x@x.tmi.twitch.tv PRIVMSG #canal :a\tb\u202eb " + new string('z', 1000)));
        var t = Cap.Text(e);
        Assert.DoesNotContain('\t', t);
        Assert.DoesNotContain('\u202e', t);
        Assert.True(t.Length <= 300);
    }

    [Fact]
    public async Task Bits_viram_presente_antes_do_comentario()
    {
        var got = await Feed("@display-name=Caio;bits=250 :caio!c@c.tmi.twitch.tv PRIVMSG #canal :cheer250 boa live");
        Assert.Equal(2, got.Count);
        Assert.Equal("gift", Cap.Kind(got[0]));
        Assert.Equal("Bits", Cap.Gift(got[0]));
        Assert.Equal(250, Cap.Diamonds(got[0]));
        Assert.Equal("chat", Cap.Kind(got[1]));
    }

    [Theory]
    [InlineData("", 500)]        // plano 1 (Prime/Tier 1)
    [InlineData("1000", 500)]
    [InlineData("2000", 1000)]
    [InlineData("3000", 2500)]
    public async Task Inscricao_vira_presente_pelo_plano(string plano, int diamantes)
    {
        var tags = "@display-name=Eva;msg-id=sub" + (plano == "" ? "" : ";msg-param-sub-plan=" + plano);
        var e = Assert.Single(await Feed(tags + " :tmi.twitch.tv USERNOTICE #canal"));
        Assert.Equal("Inscrição", Cap.Gift(e));
        Assert.Equal(diamantes, Cap.Diamonds(e));
    }

    [Fact]
    public async Task Reinscricao_com_mensagem_gera_presente_e_comentario()
    {
        var got = await Feed("@display-name=Eva;msg-id=resub :tmi.twitch.tv USERNOTICE #canal :3 meses, valeu!");
        Assert.Equal(new[] { "gift", "chat" }, got.Select(Cap.Kind).ToArray());
        Assert.Equal("3 meses, valeu!", Cap.Text(got[1]));
    }

    [Fact]
    public async Task Presente_em_massa_conta_uma_vez_e_o_individual_da_mesma_campanha_e_ignorado()
    {
        var got = await Feed(
            "@display-name=Gil;msg-id=submysterygift;msg-param-mass-gift-count=5 :tmi.twitch.tv USERNOTICE #canal",
            "@display-name=Gil;msg-id=subgift;msg-param-community-gift-id=123 :tmi.twitch.tv USERNOTICE #canal",   // parte da campanha: não conta de novo
            "@display-name=Gil;msg-id=subgift :tmi.twitch.tv USERNOTICE #canal");                                 // presente avulso: conta
        Assert.Equal(2, got.Count);
        Assert.Equal(5, Cap.Count(got[0]));
        Assert.Equal("Inscrições de presente", Cap.Gift(got[0]));
        Assert.Equal("Inscrição de presente", Cap.Gift(got[1]));
    }

    [Fact]
    public async Task Quantidade_do_presente_em_massa_e_limitada_a_1000()
    {
        var e = Assert.Single(await Feed("@display-name=Gil;msg-id=submysterygift;msg-param-mass-gift-count=999999 :tmi.twitch.tv USERNOTICE #canal"));
        Assert.Equal(1000, Cap.Count(e));
    }

    [Fact]
    public async Task Bits_absurdos_sao_limitados()
    {
        var got = await Feed("@display-name=Caio;bits=99999999999 :caio!c@c.tmi.twitch.tv PRIVMSG #canal :oi");
        Assert.Single(got.Where(g => Cap.Kind(g) == "chat"));   // bits fora do limite do inteiro: nenhum presente, só o comentário
        Assert.DoesNotContain(got, g => Cap.Kind(g) == "gift" && Cap.Diamonds(g) > 1_000_000);
    }

    [Theory]
    [InlineData(":tmi.twitch.tv 001 justinfan1 :Welcome, GLHF!")]
    [InlineData(":tmi.twitch.tv NOTICE * :Login unsuccessful")]
    [InlineData("coisa sem forma")]
    [InlineData("")]
    public async Task Linhas_que_nao_sao_do_canal_nao_geram_evento(string linha) => Assert.Empty(await Feed(linha));

    [Fact]
    public async Task No_maximo_40_eventos_por_segundo()
    {
        var linhas = Enumerable.Range(0, 100).Select(i => $":u{i}!u@u.tmi.twitch.tv PRIVMSG #canal :msg {i}").ToArray();
        Assert.Equal(40, (await Feed(linhas)).Count);
    }

    [Theory]
    [InlineData("twitch.tv/Gaules", "gaules")]
    [InlineData("https://www.twitch.tv/Canal_01?foo=1", "canal_01")]
    [InlineData("@meucanal", "meucanal")]
    [InlineData("#meucanal", "meucanal")]
    [InlineData("  umcanal  ", "umcanal")]
    [InlineData("ab", null)]                 // curto demais
    [InlineData("canal com espaço", null)]
    [InlineData("canal;rm", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Nome_do_canal_e_limpo_ou_recusado(string? entrada, string? esperado) =>
        Assert.Equal(esperado, TwitchChatSource.CleanChannel(entrada));
}
