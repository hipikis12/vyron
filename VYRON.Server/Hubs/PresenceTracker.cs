using System.Collections.Concurrent;

namespace Vyron.Server.Hubs;

/// <summary>
/// v2.8: presença real baseada em conexões SignalR. Um usuário com várias janelas/conexões
/// só fica Offline quando a última conexão cai.
/// </summary>
public static class PresenceTracker
{
    static readonly ConcurrentDictionary<int, int> Connections = new();

    /// <returns>true se esta é a primeira conexão do usuário.</returns>
    public static bool Connected(int userId) => Connections.AddOrUpdate(userId, 1, (_, n) => n + 1) == 1;

    /// <returns>true se esta era a última conexão do usuário.</returns>
    public static bool Disconnected(int userId)
    {
        while (true)
        {
            if (!Connections.TryGetValue(userId, out var n)) return true;
            if (n <= 1)
            {
                if (Connections.TryRemove(new KeyValuePair<int, int>(userId, n))) return true;
            }
            else if (Connections.TryUpdate(userId, n - 1, n)) return false;
        }
    }

    public static bool IsOnline(int userId) => Connections.ContainsKey(userId);
    /// <summary>v5.6: pessoas online agora.</summary>
    public static int Count => Connections.Count;

    /// <summary>Status visível: o status escolhido no perfil se conectado, senão Offline.</summary>
    public static string Visible(int userId, string? profileStatus) =>
        IsOnline(userId) ? (string.IsNullOrWhiteSpace(profileStatus) ? "Online" : profileStatus) : "Offline";
}
