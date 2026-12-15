using System.Text.Json.Nodes;
using Xunit;

namespace Vyron.Tests;

/// <summary>
/// Chat da Kick (Pusher, caminho não oficial): o número da sala e cada mensagem do canal em tempo real.
/// A Kick manda o conteúdo como TEXTO JSON dentro do JSON ("data"), por isso os testes montam as mensagens assim.
/// </summary>
public class KickChatTests
{
    /// <summary>Monta a mensagem do Pusher: {"event": evento, "data": "<json em texto>"}.</summary>
    static string Pusher(string evento, JsonObject dados) =>
        new JsonObject { ["event"] = evento, ["channel"] = "chatrooms.1.v2", ["data"] = dados.ToJsonString() }.ToJsonString();

    static async Task<List<JsonObject>> Feed(params string[] mensagens)
    {
        var src = new KickChatSource("canal", null);
        var got = Cap.Collect(src);
        using var ws = Cap.Idle();
        foreach (var m in mensagens) await src.Handle(ws, m, 1, CancellationToken.None);
        return got;
    }

    [Fact]
    public async Task Comentario_vira_chat_e_o_emote_vira_o_nome()
    {
        var e = Assert.Single(await Feed(Pusher(@"App\Events\ChatMessageEvent", new JsonObject
        {
            ["sender"] = new JsonObject { ["username"] = "Ana" },
            ["content"] = "oi [emote:37226:KEKW] bora [emote:1:Pog]",
        })));
        Assert.Equal("chat", Cap.Kind(e));
        Assert.Equal("Ana", Cap.Name(e));
        Assert.Equal("oi KEKW bora Pog", Cap.Text(e));
        Assert.Equal("kick", e["src"]!.GetValue<string>());
    }

    [Fact]
    public async Task Inscricao_e_presente_de_inscricoes()
    {
        var got = await Feed(
            Pusher(@"App\Events\SubscriptionEvent", new JsonObject { ["username"] = "Beto" }),
            Pusher(@"App\Events\GiftedSubscriptionsEvent", new JsonObject { ["gifter_username"] = "Caio", ["gifted_usernames"] = new JsonArray("a", "b", "c") }));
        Assert.Equal(2, got.Count);
        Assert.Equal("Inscrição", Cap.Gift(got[0]));
        Assert.Equal("Inscrições de presente", Cap.Gift(got[1]));
        Assert.Equal(3, Cap.Count(got[1]));
        Assert.Equal(500, Cap.Diamonds(got[1]));
    }

    [Fact]
    public async Task Kicks_viram_presente_pelo_valor_e_com_o_nome_do_presente()
    {
        var e = Assert.Single(await Feed(Pusher(@"App\Events\KicksGiftedEvent", new JsonObject
        {
            ["sender"] = new JsonObject { ["username"] = "Duda" },
            ["gift"] = new JsonObject { ["name"] = "Rosa", ["amount"] = "100" },
        })));
        Assert.Equal("Rosa", Cap.Gift(e));
        Assert.Equal(100, Cap.Diamonds(e));
    }

    [Fact]
    public async Task Dados_podem_vir_como_objeto_e_nao_so_como_texto()
    {
        var msg = new JsonObject { ["event"] = @"App\Events\ChatMessageEvent", ["data"] = new JsonObject { ["sender"] = new JsonObject { ["username"] = "Edu" }, ["content"] = "oi" } }.ToJsonString();
        Assert.Equal("oi", Cap.Text(Assert.Single(await Feed(msg))));
    }

    [Theory]
    [InlineData("isto não é json")]
    [InlineData("[]")]
    [InlineData("{\"event\":\"pusher_internal:subscription_succeeded\"}")]
    [InlineData("{\"event\":\"pusher:error\",\"data\":\"{}\"}")]
    [InlineData("{\"event\":\"App\\\\Events\\\\ChatMessageEvent\",\"data\":\"{}\"}")]                                  // sem nome nem texto
    [InlineData("{\"event\":\"App\\\\Events\\\\ChatMessageEvent\",\"data\":\"não é json\"}")]
    [InlineData("{\"event\":\"App\\\\Events\\\\OutraCoisaEvent\",\"data\":\"{\\\"username\\\":\\\"X\\\"}\"}")]       // evento que não conhecemos
    public async Task Mensagens_sem_o_que_mostrar_nao_geram_evento(string mensagem) => Assert.Empty(await Feed(mensagem));

    [Fact]
    public async Task Nome_e_texto_sao_limpos_e_limitados()
    {
        var e = Assert.Single(await Feed(Pusher(@"App\Events\ChatMessageEvent", new JsonObject
        {
            ["sender"] = new JsonObject { ["username"] = new string('n', 200) },
            ["content"] = "a\u0007b" + new string('x', 1000),
        })));
        Assert.True(Cap.Name(e).Length <= 40);
        Assert.True(Cap.Text(e).Length <= 300);
        Assert.DoesNotContain('\u0007', Cap.Text(e));
    }

    [Theory]
    [InlineData("{\"chatroom\":{\"id\":123456}}", 123456L)]
    [InlineData("{\"id\":9,\"chatroom\":{\"id\":\"777\"}}", 777L)]                       // id como texto
    [InlineData("<html>...\"chatroom\":{\"channel_id\":1,\"id\":4242,\"x\":2}...</html>", 4242L)]   // página no lugar do JSON (navegador escondido)
    [InlineData("{\"chatroom\":{\"id\":0}}", null)]
    [InlineData("{\"chatroom\":{}}", null)]
    [InlineData("{\"message\":\"Not Found\"}", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Numero_da_sala_vem_do_json_ou_do_texto_da_pagina(string? corpo, long? esperado) =>
        Assert.Equal(esperado, KickChatSource.ChatroomId(corpo));

    [Theory]
    [InlineData("kick.com/Xqc", "xqc")]
    [InlineData("https://kick.com/Meu_Canal-1/chatroom", "meu_canal-1")]
    [InlineData("@canal", "canal")]
    [InlineData("a", null)]
    [InlineData("canal com espaço", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Nome_do_canal_e_limpo_ou_recusado(string? entrada, string? esperado) =>
        Assert.Equal(esperado, KickChatSource.CleanChannel(entrada));
}
