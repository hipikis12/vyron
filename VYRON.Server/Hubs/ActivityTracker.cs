using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Vyron.Server.Hubs;

/// <summary>
/// v5.1 — "Jogando agora": o app de cada pessoa detecta o jogo aberto e avisa o servidor (nome + ícone pequeno em PNG).
/// Fica só na memória enquanto a pessoa está online; quem entra depois recebe a lista atual.
/// </summary>
public static class ActivityTracker
{
    public sealed record Activity(int UserId, string Name, string Icon);

    static readonly ConcurrentDictionary<int, Activity> Current = new();
    static readonly Regex Base64 = new("^[A-Za-z0-9+/=]*$", RegexOptions.Compiled);

    /// <summary>Valida e guarda. Retorna o que deve ser avisado (null = parou de jogar), ou "sem mudança".</summary>
    public static (bool Changed, Activity? Value) Set(int userId, string? name, string? icon)
    {
        name = (name ?? "").Trim();
        if (name.Length > 64) name = name[..64];
        icon ??= "";
        // ícone: PNG pequeno em base64 (até ~12 KB); qualquer coisa estranha é descartada (o app mostra um controle de jogo)
        if (icon.Length > 16384 || !Base64.IsMatch(icon) || (icon.Length > 0 && !icon.StartsWith("iVBORw0KGgo", StringComparison.Ordinal))) icon = "";
        if (name.Length == 0)
            return Current.TryRemove(userId, out _) ? (true, null) : (false, null);
        var a = new Activity(userId, name, icon);
        if (Current.TryGetValue(userId, out var old) && old == a) return (false, a);
        Current[userId] = a;
        return (true, a);
    }

    public static bool Clear(int userId) { Owner.TryRemove(userId, out _); return Current.TryRemove(userId, out _); }

    static readonly ConcurrentDictionary<int, string> Owner = new();          // conexão (computador) que está jogando
    static readonly ConcurrentDictionary<int, DateTime> LastChange = new();

    /// <summary>
    /// No máximo uma troca a cada 3 s por pessoa; e "parei de jogar" vindo de outro computador da mesma conta
    /// (que nunca mandou jogo) não apaga o jogo do computador onde a pessoa está jogando.
    /// </summary>
    public static bool Allow(int userId, string connectionId, string? name)
    {
        bool stopping = string.IsNullOrWhiteSpace(name);
        if (stopping && Owner.TryGetValue(userId, out var owner) && owner != connectionId) return false;
        var now = DateTime.UtcNow;
        if (!stopping && LastChange.TryGetValue(userId, out var last) && (now - last).TotalSeconds < 3) return false;
        LastChange[userId] = now;
        if (stopping) Owner.TryRemove(userId, out _); else Owner[userId] = connectionId;
        return true;
    }

    /// <summary>A conexão que estava jogando caiu: o jogo some (se a pessoa continua online em outro computador).</summary>
    public static bool DropConnection(int userId, string connectionId)
    {
        if (!Owner.TryGetValue(userId, out var owner) || owner != connectionId) return false;
        return Clear(userId);
    }

    public static IReadOnlyCollection<Activity> All() => Current.Values.ToList();
}
