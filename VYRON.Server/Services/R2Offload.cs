using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;

namespace Vyron.Server.Services;

/// <summary>
/// v7.57 — move anexos do disco do servidor para o R2 (bucket privado) e, uma vez por dia, apaga do R2 o que não tem mais mensagem.
/// Só mexe em arquivo com mais de R2:OffloadAfterSeconds (1 hora), maior que R2:OffloadMinBytes (256 KB), e que NÃO seja áudio
/// temporário nem "apagar depois de baixado" (esses ficam no servidor, onde as regras deles funcionam). Antes de apagar do disco,
/// confere que o R2 tem o arquivo com o mesmo tamanho. Imagens ganham a miniatura antes (ela fica no disco).
/// </summary>
public sealed class R2Offload(IServiceProvider services, IConfiguration cfg, ILogger<R2Offload> log) : BackgroundService
{
    public static string LastRun = "";
    DateTime _lastSweep = DateTime.UtcNow;   // a primeira limpeza vem só depois de um intervalo (R2:SweepEverySeconds, 1 dia)

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var r2 = R2Store.Instance; if (r2 == null) return;
        log.LogInformation("R2: anexos grandes vão para o bucket privado depois de {S}s", r2.AfterSeconds);
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(r2.EverySeconds), ct); } catch { return; }
            try { await Cycle(r2, ct); } catch (OperationCanceledException) { return; } catch (Exception ex) { log.LogWarning(ex, "R2: ciclo falhou"); LastRun = $"{DateTime.UtcNow:dd/MM HH:mm} UTC • erro: {ex.GetType().Name}"; }
        }
    }

    public async Task<int> Cycle(R2Store r2, CancellationToken ct)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var root = Path.GetFullPath(cfg["Storage:Root"] ?? "Uploads");
        if (!Directory.Exists(root)) return 0;
        var cutoff = DateTime.UtcNow.AddSeconds(-r2.AfterSeconds);
        var cand = new DirectoryInfo(root).EnumerateFiles("*", SearchOption.TopDirectoryOnly)
            .Where(f => f.LastWriteTimeUtc < cutoff && f.Length >= r2.MinBytes && !f.Name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)).Take(300).ToList();
        int moved = 0; long bytes = 0;
        var started = DateTime.UtcNow;
        if (cand.Count > 0)
        {
            var names = cand.Select(f => f.Name).ToList();
            var rows = await db.Attachments.AsNoTracking().Where(a => names.Contains(a.StoredName) && !a.Once && a.DeleteMode == "" && !a.ContentType.StartsWith("audio/") )
                .Select(a => new { a.StoredName, a.ContentType, a.Size }).ToListAsync(ct);
            var byName = rows.GroupBy(r => r.StoredName).ToDictionary(g => g.Key, g => g.First());
            foreach (var f in cand)
            {
                if (ct.IsCancellationRequested || DateTime.UtcNow - started > TimeSpan.FromMinutes(4)) break;
                if (!byName.TryGetValue(f.Name, out var a)) continue;
                try
                {
                    var type = SecurityPolicy.SafeContentType(a.ContentType);
                    if (type.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) await Thumbs.GetOrCreate(root, f.Name, type, a.Size, ct);   // a miniatura fica no disco
                    var len = f.Length;
                    if (!await r2.PutFileAsync(f.Name, f.FullName, type, ct)) continue;
                    if (await r2.HeadAsync(f.Name, ct) != len) continue;   // não confere: fica no disco e tenta de novo depois
                    if (!await db.Attachments.AnyAsync(x => x.StoredName == f.Name, ct)) { await r2.DeleteAsync(f.Name, ct); continue; }   // a mensagem sumiu durante o envio
                    f.Delete(); moved++; bytes += len;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { log.LogWarning("R2: {F} não foi movido: {M}", f.Name, ex.Message); }
            }
        }
        if (moved > 0) log.LogInformation("R2: {N} arquivo(s) movido(s), {MB} MB", moved, bytes / 1024 / 1024);
        LastRun = $"{DateTime.UtcNow:dd/MM HH:mm} UTC • {moved} movido(s) ({bytes / 1024 / 1024} MB)";
        if (DateTime.UtcNow - _lastSweep > TimeSpan.FromSeconds(Math.Max(5, cfg.GetValue("R2:SweepEverySeconds", 86400)))) { _lastSweep = DateTime.UtcNow; await Sweep(r2, db, ct); }
        return moved;
    }

    /// <summary>Apaga do R2 o que tem mais de 24 h e não tem anexo no banco (com a mesma trava da limpeza do disco).</summary>
    public async Task<int> Sweep(R2Store r2, AppDbContext db, CancellationToken ct)
    {
        var used = (await db.Attachments.AsNoTracking().Select(a => a.StoredName).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var orphans = new List<string>(); int total = 0; string? tok = null;
        do
        {
            var (items, next) = await r2.ListAsync(tok, ct); tok = next; total += items.Count;
            orphans.AddRange(items.Where(i => i.Modified < DateTime.UtcNow.AddHours(-24) && !used.Contains(i.Key)).Select(i => i.Key));
        } while (tok != null && total < 2_000_000);
        if (total > 20 && orphans.Count > total / 2) { log.LogWarning("R2: {O} de {T} objetos sem mensagem — parece errado, nada foi apagado", orphans.Count, total); return 0; }
        int n = 0; foreach (var k in orphans) if (await r2.DeleteAsync(k, ct)) n++;
        if (n > 0) log.LogInformation("R2: {N} objeto(s) sem mensagem apagado(s)", n);
        return n;
    }
}
