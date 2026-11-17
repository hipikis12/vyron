using System.Text.Json.Nodes;
using Xunit;

namespace Vyron.Tests;

/// <summary>Chat do YouTube (API v3): leitura do link/@ e conversão de cada item de liveChat/messages em evento do Estúdio.</summary>
public class YouTubeChatTests
{
    static List<JsonObject> Feed(string json)
    {
        var src = new YouTubeChatSource("dQw4w9WgXcQ");
        var got = Cap.Collect(src);
        src.Item(JsonNode.Parse(json));
        return got;
    }

    static string Item(string type, string author, string snippetExtra) =>
        "{\"snippet\":{\"type\":\"" + type + "\"" + snippetExtra + "},\"authorDetails\":{\"displayName\":\"" + author + "\"}}";

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "dQw4w9WgXcQ", null)]
    [InlineData("https://www.youtube.com/watch?feature=share&v=dQw4w9WgXcQ", "dQw4w9WgXcQ", null)]
    [InlineData("https://youtu.be/dQw4w9WgXcQ?t=10", "dQw4w9WgXcQ", null)]
    [InlineData("youtube.com/live/dQw4w9WgXcQ", "dQw4w9WgXcQ", null)]
    [InlineData("https://www.youtube.com/shorts/dQw4w9WgXcQ", "dQw4w9WgXcQ", null)]
    [InlineData("dQw4w9WgXcQ", "dQw4w9WgXcQ", null)]
    [InlineData("@meucanal", null, "meucanal")]
    [InlineData("https://www.youtube.com/@Meu.Canal-01/live", null, "Meu.Canal-01")]
    [InlineData("isto não é um link", null, null)]
    [InlineData("", null, null)]
    [InlineData(null, null, null)]
    public void Link_id_ou_arroba_sao_entendidos(string? entrada, string? video, string? handle)
    {
        var (v, h) = YouTubeChatSource.Parse(entrada);
        Assert.Equal(video, v);
        Assert.Equal(handle, h);
    }

    [Fact]
    public void Comentario_vira_chat()
    {
        var e = Assert.Single(Feed(Item("textMessageEvent", "Ana", ",\"displayMessage\":\"oi gente\"")));
        Assert.Equal("chat", Cap.Kind(e));
        Assert.Equal("Ana", Cap.Name(e));
        Assert.Equal("oi gente", Cap.Text(e));
        Assert.Equal("youtube", e["src"]!.GetValue<string>());
    }

    [Fact]
    public void Super_Chat_vira_presente_proporcional_ao_valor_e_o_recado_vira_comentario()
    {
        var got = Feed(Item("superChatEvent", "Bia", ",\"superChatDetails\":{\"amountMicros\":\"5000000\",\"userComment\":\"parabéns!\"}"));
        Assert.Equal(new[] { "gift", "chat" }, got.Select(Cap.Kind).ToArray());
        Assert.Equal("Super Chat", Cap.Gift(got[0]));
        Assert.Equal(500, Cap.Diamonds(got[0]));   // R$ 5 (5.000.000 micros) = 500
        Assert.Equal("parabéns!", Cap.Text(got[1]));
    }

    [Theory]
    [InlineData("0", 1)]              // valor mínimo: 1
    [InlineData("999999999999999", 1_000_000)]   // máximo: 1.000.000
    public void Valor_do_Super_Chat_fica_entre_1_e_1_milhao(string micros, int esperado)
    {
        var e = Assert.Single(Feed(Item("superChatEvent", "Bia", ",\"superChatDetails\":{\"amountMicros\":\"" + micros + "\"}")));
        Assert.Equal(esperado, Cap.Diamonds(e));
    }

    [Fact]
    public void Super_Sticker_e_membro_novo_sao_presentes()
    {
        var s = Assert.Single(Feed(Item("superStickerEvent", "Caio", ",\"superStickerDetails\":{\"amountMicros\":\"2000000\"}")));
        Assert.Equal("Super Sticker", Cap.Gift(s));
        Assert.Equal(200, Cap.Diamonds(s));
        var m = Assert.Single(Feed(Item("newSponsorEvent", "Duda", "")));
        Assert.Equal("Membro", Cap.Gift(m));
        Assert.Equal(500, Cap.Diamonds(m));
    }

    [Fact]
    public void Membros_de_presente_contam_a_quantidade_limitada_a_1000()
    {
        var e = Assert.Single(Feed(Item("membershipGiftingEvent", "Edu", ",\"membershipGiftingDetails\":{\"giftMembershipsCount\":50000}")));
        Assert.Equal("Membros de presente", Cap.Gift(e));
        Assert.Equal(1000, Cap.Count(e));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"snippet\":{\"type\":\"textMessageEvent\",\"displayMessage\":\"oi\"}}")]                                                 // sem autor
    [InlineData("{\"snippet\":{\"type\":\"messageDeletedEvent\"},\"authorDetails\":{\"displayName\":\"X\"}}")]                              // tipo que não interessa
    [InlineData("{\"snippet\":{\"type\":\"textMessageEvent\",\"displayMessage\":\"\"},\"authorDetails\":{\"displayName\":\"X\"}}")]         // vazio
    public void Itens_sem_o_que_mostrar_nao_geram_evento(string json) => Assert.Empty(Feed(json));
}
