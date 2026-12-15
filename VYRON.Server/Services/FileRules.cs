using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;

namespace Vyron.Server.Services;

/// <summary>
/// v6.22 — Quando os arquivos somem:
///  • o dono do servidor escolhe um prazo (ex.: 30 dias) — arquivos mais velhos que isso são apagados (texto fica);
///  • quem envia escolhe na hora: nunca, 1 hora, 1 dia, 1 semana, "depois que a primeira pessoa baixar" (first) ou
///    "depois que todos baixarem" (all). Baixado = quem enviou não conta; depois da condição, ainda há 10 minutos para
///    terminar o download e então o arquivo some (como a mensagem temporária).
/// </summary>
public static class FileRules
{
    public static readonly TimeSpan Grace = TimeSpan.FromMinutes(10);
    /// <summary>"Apagar depois de baixado" que ninguém baixou some em 30 dias.</summary>
    public static readonly TimeSpan DownloadFallback = TimeSpan.FromDays(30);
    static readonly ConcurrentDictionary<int, (int Days, DateTime At)> Cache = new();

    public static string Mode(string? s) => s is "first" or "all" ? s : "";

    public static async Task<int> RetentionDays(AppDbContext db, int serverId)
    {
        if (Cache.TryGetValue(serverId, out var c) && DateTime.UtcNow - c.At < TimeSpan.FromMinutes(5)) return c.Days;
        var d = await db.Servers.AsNoTracking().Where(s => s.Id == serverId).Select(s => s.FileRetentionDays).FirstOrDefaultAsync();
        Cache[serverId] = (d, DateTime.UtcNow);
        return d;
    }
    public static void Forget(int serverId) => Cache.TryRemove(serverId, out _);

    /// <summary>Prazo final do arquivo: o menor entre o escolhido por quem enviou, o do servidor e o de "apagar depois de baixado".</summary>
    public static DateTime? Expiry(DateTime? chosen, int serverDays, string deleteMode)
    {
        var r = chosen;
        if (serverDays > 0) { var s = DateTime.UtcNow.AddDays(serverDays); if (r == null || s < r) r = s; }
        if (deleteMode.Length > 0) { var f = DateTime.UtcNow + DownloadFallback; if (r == null || f < r) r = f; }
        return r;
    }

    public static readonly string[] FileMessageTypes = ["File", "Image", "Video", "Voice"];

    /// <summary>Prazo do servidor: marca para sumir agora os arquivos mais velhos que o prazo (a limpeza das mensagens temporárias apaga).</summary>
    public static async Task<int> SweepRetention(AppDbContext db)
    {
        var now = DateTime.UtcNow; int total = 0;
        var servers = await db.Servers.AsNoTracking().Where(s => s.FileRetentionDays > 0).Select(s => new { s.Id, s.FileRetentionDays }).ToListAsync();
        foreach (var s in servers)
        {
            var cutoff = now.AddDays(-s.FileRetentionDays);
            var types = FileMessageTypes;
            total += await db.Messages.Where(m => db.Channels.Any(c => c.Id == m.ChannelId && c.ServerId == s.Id) && types.Contains(m.Type) && m.CreatedAt < cutoff && (m.ExpiresAt == null || m.ExpiresAt > now))
                .ExecuteUpdateAsync(u => u.SetProperty(m => m.ExpiresAt, now));
        }
        return total;
    }
}
