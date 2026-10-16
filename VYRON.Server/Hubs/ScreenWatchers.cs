using System.Collections.Concurrent;

namespace Vyron.Server.Hubs;

/// <summary>v5.4 — Quem está assistindo a tela de quem, em cada sala de voz (só na memória).</summary>
public static class ScreenWatchers
{
    static readonly ConcurrentDictionary<(int Channel, int Sharer), ConcurrentDictionary<int, string>> Map = new();

    public static bool Set(int channelId, int sharerId, int watcherId, string watcherName, bool on)
    {
        if (on) return Map.GetOrAdd((channelId, sharerId), _ => new()).TryAdd(watcherId, watcherName);
        return Map.TryGetValue((channelId, sharerId), out var set) && set.TryRemove(watcherId, out _);
    }

    public static string[] Names(int channelId, int sharerId) =>
        Map.TryGetValue((channelId, sharerId), out var set) ? set.Values.OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToArray() : Array.Empty<string>();

    /// <summary>A pessoa saiu da sala (ou trocou de modo): deixa de assistir tudo. Devolve de quem eram as telas.</summary>
    public static List<int> RemoveWatcher(int channelId, int watcherId)
    {
        var changed = new List<int>();
        foreach (var ((ch, sharer), set) in Map) if (ch == channelId && set.TryRemove(watcherId, out _)) changed.Add(sharer);
        return changed;
    }

    /// <summary>Parou de transmitir: ninguém mais assiste.</summary>
    public static bool ClearSharer(int channelId, int sharerId) => Map.TryRemove((channelId, sharerId), out var set) && !set.IsEmpty;

    public static List<(int Sharer, string[] Names)> InChannel(int channelId) =>
        Map.Where(x => x.Key.Channel == channelId && !x.Value.IsEmpty).Select(x => (x.Key.Sharer, Names(channelId, x.Key.Sharer))).ToList();
}
