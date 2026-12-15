using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;

namespace Vyron.Server.Services;

/// <summary>Um aviso do monitoramento (painel /admin e e-mail para a equipe).</summary>
/// <param name="Level">"warn" (atenção) ou "bad" (problema)</param>
public sealed record HealthAlert(string Key, string Level, string Text, DateTime Since);

/// <summary>
/// v6.11 — Monitoramento: a cada 5 minutos confere o banco, o disco, as cópias de segurança (do banco e do servidor)
/// e as VPS de voz. O que estiver errado aparece no topo do painel /admin e vai por e-mail para a equipe técnica
/// (no máximo 1 e-mail a cada 6 h por problema). /api/health responde para um monitor de fora (UptimeRobot, Cloudflare).
/// </summary>
public sealed class HealthWatch(IServiceProvider services, IConfiguration cfg, LiveKitService livekit, Mailer mail, ILogger<HealthWatch> log) : BackgroundService
{
    static volatile IReadOnlyList<HealthAlert> _alerts = Array.Empty<HealthAlert>();
    static readonly ConcurrentDictionary<string, DateTime> Since = new(), Mailed = new();
    public static IReadOnlyList<HealthAlert> Current => _alerts;
    public static DateTime CheckedAt { get; private set; }
    /// <summary>Situação das cópias para o painel (texto curto).</summary>
    public static string BackupDb { get; private set; } = "—";
    public static string BackupApp { get; private set; } = "—";
    public static long? DatabaseBytes { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var _bg = Vyron.Server.Data.DbSetup.Background();   // v7.40: conexões do banco do grupo das tarefas de fundo
        try { await Task.Delay(TimeSpan.FromSeconds(90), stop); } catch (TaskCanceledException) { return; }
        while (!stop.IsCancellationRequested)
        {
            try { await Check(stop); }
            catch (Exception ex) { log.LogWarning("Monitoramento: {Error}", ex.Message); }
            try { await Task.Delay(TimeSpan.FromMinutes(5), stop); } catch (TaskCanceledException) { return; }
        }
    }

    public async Task Check(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var found = new List<(string Key, string Level, string Text)>();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // ── banco ──
        var (dbOk, dbErr) = await Ping(db, TimeSpan.FromSeconds(10), ct);
        if (!dbOk) found.Add(("db", "bad", "O banco de dados não responde." + (dbErr != null ? " (" + dbErr + ")" : "")));
        bool postgres = (db.Database.ProviderName ?? "").Contains("Npgsql", StringComparison.OrdinalIgnoreCase);
        bool production = OperatingSystem.IsLinux() && File.Exists("/etc/vyron.env");

        // ── cópia do banco (o script da VPS do banco grava a situação como comentário do próprio banco) ──
        if (dbOk && postgres)
        {
            var (comment, size) = await DbInfo(db, ct);
            DatabaseBytes = size;
            var b = Parse(comment);
            // v6.99: banco fora (Supabase): a cópia é feita pela VPS do servidor e a situação fica em Data/db-backup-status.txt
            var extFile = Path.Combine("Data", "db-backup-status.txt");
            if (File.Exists(extFile))
            {
                var e = Parse(await File.ReadAllTextAsync(extFile, ct));
                if (e != null && (b == null || e.Value.At > b.Value.At)) b = e;
            }
            if (b == null) { BackupDb = "sem registro"; if (production) found.Add(("bk-db", "warn", "O banco ainda não registrou nenhuma cópia de segurança. Rode a versão nova do cluster.sh na VPS do banco: sudo bash cluster.sh db")); }
            else
            {
                BackupDb = $"{Ago(now - b.Value.At)} • {(b.Value.Local == "ok" ? "local ok" : "local FALHOU")} • {Remote(b.Value.Remote)}" + (b.Value.Test is { } td ? $" • restauração testada em {td:dd/MM}" : " • restauração nunca testada");
                // v7.41: cópia que nunca foi restaurada de verdade = sem garantia (a da Supabase só era listada até a 7.40)
                if (b.Value.Test == null && production) found.Add(("bk-test", "warn", "A restauração da cópia do banco nunca foi testada. Com a Supabase, na VPS do servidor: sudo bash cluster.sh supabase-backup"));
                if (b.Value.Local != "ok") found.Add(("bk-db", "bad", "A última cópia de segurança do banco falhou."));
                else if (now - b.Value.At > TimeSpan.FromHours(36)) found.Add(("bk-db", "bad", $"A última cópia de segurança do banco foi há {Ago(now - b.Value.At)}."));
                if (b.Value.Remote == "fail") found.Add(("bk-db-r", "bad", "A cópia do banco não foi enviada para fora (R2). Na VPS do banco: sudo bash cluster.sh backup-test --remote"));
                else if (b.Value.Remote == "off") found.Add(("bk-db-r", "warn", "A cópia do banco fica só dentro da VPS do banco. Configure a cópia externa: sudo bash cluster.sh backup-r2"));
                if (b.Value.Test is DateTime tested && now - tested > TimeSpan.FromDays(40)) found.Add(("bk-test", "warn", $"A restauração da cópia não é testada desde {tested:dd/MM}. Na VPS que faz a cópia (com a Supabase: a do servidor): sudo bash cluster.sh backup-test"));
            }
        }
        else if (!postgres) BackupDb = "SQLite (sem cópia automática)";

        // ── cópia do servidor (chaves e anexos): Data/backup-status.txt ──
        var statusFile = Path.Combine("Data", "backup-status.txt");
        if (File.Exists(statusFile))
        {
            var b = Parse(await File.ReadAllTextAsync(statusFile, ct));
            if (b != null)
            {
                BackupApp = $"{Ago(now - b.Value.At)} • {(b.Value.Local == "ok" ? "local ok" : "local FALHOU")} • {Remote(b.Value.Remote)}";
                if (b.Value.Local != "ok" || now - b.Value.At > TimeSpan.FromHours(36)) found.Add(("bk-app", "bad", "A cópia das chaves e configurações do servidor está atrasada ou falhou."));
                if (b.Value.Remote == "fail") found.Add(("bk-app-r", "bad", "Os anexos e as chaves não foram enviados para fora (R2). Na VPS do servidor: sudo bash cluster.sh backup-test"));
                else if (b.Value.Remote == "off") found.Add(("bk-app-r", "warn", "Os anexos (imagens e arquivos) não têm cópia fora da VPS. Configure: sudo bash cluster.sh backup-r2"));
            }
        }
        else if (production) { BackupApp = "sem registro"; found.Add(("bk-app", "warn", "O servidor ainda não registrou cópia de segurança. Rode a versão nova do cluster.sh: sudo bash cluster.sh app")); }

        // ── disco (onde ficam os anexos) ──
        try
        {
            var root = Path.GetFullPath(cfg["Storage:Root"] ?? "Uploads");
            var drive = DriveInfo.GetDrives().Where(d => d.IsReady && root.StartsWith(d.RootDirectory.FullName, StringComparison.Ordinal))
                .OrderByDescending(d => d.RootDirectory.FullName.Length).FirstOrDefault();
            if (drive != null && drive.TotalSize > 0)
            {
                double used = 1 - (double)drive.AvailableFreeSpace / drive.TotalSize;
                var free = Bytes(drive.AvailableFreeSpace);
                if (used >= 0.90) found.Add(("disk", "bad", $"Disco do servidor {used:P0} cheio (sobram {free}). Libere espaço ou aumente o disco."));
                else if (used >= 0.80) found.Add(("disk", "warn", $"Disco do servidor {used:P0} cheio (sobram {free})."));
            }
        }
        catch { }

        // ── v6.17: piscadas do banco (o servidor recusou pedidos na hora em vez de travar) ──
        var blips = DbGate.Recent(TimeSpan.FromHours(24));
        if (blips.Count > 0)
        {
            var worst = blips.MaxBy(o => o.Length)!;
            found.Add(("db-blip", blips.Count >= 5 || worst.Length > TimeSpan.FromMinutes(1) ? "bad" : "warn",
                $"O banco ficou sem responder {blips.Count} vez(es) nas últimas 24 h (a maior: {(worst.Length.TotalSeconds < 90 ? $"{worst.Length.TotalSeconds:0} s" : $"{worst.Length.TotalMinutes:0.#} min")}, " +
                $"em {worst.Start.ToLocalTime():dd/MM HH:mm}). Quase sempre é a rede entre a VPS do servidor e a do banco: veja INFRA-3VPS.md › Quedas rápidas."));
        }

        // ── VPS de voz ──
        foreach (var n in livekit.Nodes.Where(n => n.Valid))
            if (!n.Healthy && n.DownSince is DateTime down && now - down > TimeSpan.FromMinutes(2))
                found.Add(("voice:" + n.Name, "bad", $"Servidor de voz {n.Name} fora do ar desde {down.ToLocalTime():dd/MM HH:mm}."));

        // ── resultado ──
        var keys = found.Select(f => f.Key).ToHashSet();
        foreach (var k in Since.Keys) if (!keys.Contains(k)) Since.TryRemove(k, out _);
        _alerts = found.Select(f => new HealthAlert(f.Key, f.Level, f.Text, Since.GetOrAdd(f.Key, now))).ToList();
        CheckedAt = now;

        var toMail = _alerts.Where(a => a.Level == "bad" && (!Mailed.TryGetValue(a.Key, out var at) || now - at > TimeSpan.FromHours(6))).ToList();
        if (toMail.Count > 0 && mail.Configured)
        {
            foreach (var a in toMail) Mailed[a.Key] = now;
            var emails = await TechEmails(db, ct);
            if (emails.Count > 0)
            {
                var site = cfg["App:PublicUrl"] is { Length: > 0 } pu ? pu : null;
                var (text, html) = Mailer.Template("Problema no VYRON", string.Join("\n\n", toMail.Select(a => "• " + a.Text)),
                    site != null ? "Abrir o painel" : null, site != null ? site.TrimEnd('/') + "/admin/" : null,
                    "Aviso automático do monitoramento (no máximo 1 por problema a cada 6 horas).");
                foreach (var to in emails) mail.SendInBackground(to, "VYRON: " + toMail[0].Text, text, html);
            }
        }
    }

    /// <summary>Resposta curta para /api/health (sem detalhes internos): banco e voz.</summary>
    public static async Task<(bool Ok, object Body)> Probe(AppDbContext db, LiveKitService livekit, CancellationToken ct)
    {
        var (dbOk, _) = await Ping(db, TimeSpan.FromSeconds(6), ct);
        var nodes = livekit.Nodes.Where(n => n.Valid).ToList();
        int up = nodes.Count(n => n.Healthy);
        string status = !dbOk ? "down" : nodes.Count > 0 && up < nodes.Count ? "degraded" : "ok";
        return (dbOk, new { status, database = dbOk ? "ok" : "down", voice = nodes.Count == 0 ? "off" : $"{up}/{nodes.Count}", alerts = _alerts.Count(a => a.Level == "bad") });
    }

    /// <summary>
    /// v7.02 — O banco responde? "SELECT 1" pela conexão de sempre (reaproveitada) e em modo silencioso: se falhar, só o
    /// monitoramento fica sabendo — não derruba o servidor nem recusa os pedidos das pessoas. Antes: o CanConnect abria uma
    /// conexão NOVA a cada 5 min e, se ela demorasse, o servidor inteiro recusava pedidos por alguns segundos.
    /// </summary>
    static async Task<(bool Ok, string? Error)> Ping(AppDbContext db, TimeSpan limit, CancellationToken ct)
    {
        using var quiet = DbGate.Quiet();
        try
        {
            using var t = CancellationTokenSource.CreateLinkedTokenSource(ct); t.CancelAfter(limit);
            await db.Database.ExecuteSqlRawAsync("SELECT 1", t.Token);
            return (true, null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return (false, $"não respondeu em {limit.TotalSeconds:0} s"); }
        catch (Exception ex) { var d = DbGate.Describe(ex); return (false, d.Length > 200 ? d[..200] + "…" : d); }
    }

    static async Task<(string? Comment, long? Size)> DbInfo(AppDbContext db, CancellationToken ct)
    {
        using var quiet = DbGate.Quiet();   // v7.02
        var conn = db.Database.GetDbConnection();
        bool opened = false;
        try
        {
            if (conn.State != System.Data.ConnectionState.Open) { await conn.OpenAsync(ct); opened = true; }
            await using DbCommand cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT shobj_description(d.oid, 'pg_database'), pg_database_size(d.datname) FROM pg_database d WHERE d.datname = current_database()";
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return (null, null);
            return (r.IsDBNull(0) ? null : r.GetString(0), r.IsDBNull(1) ? null : r.GetInt64(1));
        }
        catch { return (null, null); }
        finally { if (opened) await conn.CloseAsync(); }
    }

    /// <summary>"vyron-backup 2026-10-14T03:30:12Z local=ok remote=ok size=123 test=2026-10-05"</summary>
    static (DateTime At, string Local, string Remote, DateTime? Test)? Parse(string? s)
    {
        if (string.IsNullOrWhiteSpace(s) || !s.TrimStart().StartsWith("vyron-backup ")) return null;
        var parts = s.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || !DateTime.TryParse(parts[1], null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var at)) return null;
        string Val(string k) => parts.FirstOrDefault(p => p.StartsWith(k + "="))?[(k.Length + 1)..] ?? "";
        DateTime? test = DateTime.TryParse(Val("test"), null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var t) ? t : null;
        return (at, Val("local"), Val("remote"), test);
    }

    static string Remote(string r) => r switch { "ok" => "R2 ok", "fail" => "R2 FALHOU", _ => "sem cópia externa" };
    static string Ago(TimeSpan t) => t.TotalMinutes < 90 ? $"{(int)t.TotalMinutes} min" : t.TotalHours < 48 ? $"{(int)t.TotalHours} h" : $"{(int)t.TotalDays} dias";
    static string Bytes(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):0.0} GB" : $"{b / (double)(1L << 20):0} MB";

    /// <summary>E-mails da equipe que cuida do servidor: donos do site (conta fixa e administradores) e a função "técnico".</summary>
    async Task<List<string>> TechEmails(AppDbContext db, CancellationToken ct)
    {
        var roots = DiagnosticsAdmins.Ids(cfg).ToList();
        var rows = await db.Users.AsNoTracking().Where(u => !u.Disabled && u.Email != null && (roots.Contains(u.Id) || u.SiteAdmin || u.StaffRoles.Contains("tech")))
            .Select(u => u.Email!).ToListAsync(ct);
        return rows.Where(e => e.Contains('@')).Distinct().Take(10).ToList();
    }
}
