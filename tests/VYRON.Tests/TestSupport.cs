using System.Net.WebSockets;
using System.Text.Json.Nodes;

namespace Vyron.Tests;

/// <summary>Ajudas dos testes dos leitores de chat.</summary>
internal static class Cap
{
    /// <summary>Guarda os eventos que a fonte de chat entrega à página do Estúdio.</summary>
    public static List<JsonObject> Collect(StudioChatSource src)
    {
        var list = new List<JsonObject>();
        src.ChatEvent += e => list.Add(e);
        return list;
    }

    /// <summary>Um WebSocket que nunca conectou: serve para os casos em que o leitor só recebe (nenhuma resposta é enviada).</summary>
    public static ClientWebSocket Idle() => new();

    public static string Kind(JsonObject e) => e["kind"]!.GetValue<string>();
    public static string Name(JsonObject e) => e["name"]!.GetValue<string>();
    public static string Text(JsonObject e) => e["text"]!.GetValue<string>();
    public static string Gift(JsonObject e) => e["gift"]!.GetValue<string>();
    public static int Count(JsonObject e) => e["count"]!.GetValue<int>();
    public static int Diamonds(JsonObject e) => e["diamonds"]!.GetValue<int>();
}
