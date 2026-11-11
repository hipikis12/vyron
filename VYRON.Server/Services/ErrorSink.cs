using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Models;

namespace Vyron.Server.Services;

/// <summary>
/// v5.6 — Guarda os erros (do servidor, dos apps e das páginas de voz/chamada) na tabela ErrorReports.
/// • Nunca trava quem gerou o erro: tudo entra numa fila e é gravado aos poucos por esta tarefa de fundo.
/// • Erros iguais (mesma "impressão digital") no mesmo dia viram UMA linha com contador e quantas pessoas tiveram.
/// • Apaga o que tiver mais de 30 dias.
/// </summary>
public sealed class ErrorSink(IServiceProvider services, ILogger<ErrorSink> log) : BackgroundService
{
    /// <summary>Instância ativa (para o registrador de logs e capturas estáticas). Null antes de iniciar.</summary>
    public static ErrorSink? Current { get; private set; }
    public static readonly DateTime StartedAt = DateTime.UtcNow;

    readonly Channel<ErrorReport> _queue = System.Threading.Channels.Channel.CreateBounded<ErrorReport>(new BoundedChannelOptions(2000) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
    // pessoas diferentes por erro no dia (só na memória: serve para mostrar "afetou N pessoas")
    readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> _who = new();
    long _received, _dropped;
    public long Received => Interlocked.Read(ref _received);
    public long Dropped => Interlocked.Read(ref _dropped);

    public override Task StartAsync(CancellationToken ct) { Current = this; return base.StartAsync(ct); }

    // ── entrada ────────────────────────────────────────────────
    public static string Clip(string? s, int max) => string.IsNullOrEmpty(s) ? "" : s.Length <= max ? s : s[..max] + "…";

    /// <summary>Impressão digital: mesma origem + tipo + área + mensagem (sem números) + 3 primeiras linhas da pilha.</summary>
    public static string Fingerprint(string source, string kind, string area, string message, string stack)
    {
        static string norm(string s) => System.Text.RegularExpressions.Regex.Replace(s ?? "", @"\d+", "#");
        var top = string.Join("\n", (stack ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(3));
        var raw = $"{source}|{kind}|{area}|{norm(Clip(message, 300))}|{norm(top)}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..20];
    }

    public bool Enqueue(ErrorReport r)
    {
        Interlocked.Increment(ref _received);
        r.Source = Clip(r.Source, 16); r.Kind = Clip(r.Kind, 40); r.Area = Clip(r.Area, 80);
        r.Message = Clip(r.Message, 2000); r.Stack = Clip(r.Stack, 12000); r.Context = Clip(r.Context, 2000);
        r.Crumbs = Clip(r.Crumbs, 12000); r.AppVersion = Clip(r.AppVersion, 40); r.Os = Clip(r.Os, 80); r.Session = Clip(r.Session, 40);
        if (r.Count < 1) r.Count = 1; if (r.Count > 10000) r.Count = 10000;
        if (string.IsNullOrEmpty(r.Fingerprint)) r.Fingerprint = Fingerprint(r.Source, r.Kind, r.Area, r.Message, r.Stack);
        var who = r.UserId?.ToString() ?? (r.Session.Length > 0 ? "s:" + r.Session : "?");
        _who.GetOrAdd(r.Fingerprint + DateTime.UtcNow.ToString("yyyyMMdd"), _ => new()).TryAdd(who, 0);
        if (_queue.Writer.TryWrite(r)) return true;
        Interlocked.Increment(ref _dropped);
        return false;
    }

    /// <summary>Erro do próprio servidor.</summary>
    public static void Capture(Exception ex, string area, string? context = null, int? userId = null)
    {
        var sink = Current; if (sink == null) return;
        // v6.17: "banco não respondeu" não vira dezenas de relatórios iguais — o DbGate grava um só, com a duração, quando o banco volta
        if (DbGate.IsDbDown(ex)) { DbGate.Saw(ex); return; }
        try
        {
            var root = ex is AggregateException ag ? ag.Flatten().InnerException ?? ex : ex;
            sink.Enqueue(new ErrorReport
            {
                Source = "server", Kind = root.GetType().Name, Area = area, Message = root.Message,
                Stack = root.ToString(), Context = context ?? "", UserId = userId,
                AppVersion = typeof(ErrorSink).Assembly.GetName().Version?.ToString() ?? "", Os = Environment.OSVersion.ToString()
            });
        }
        catch { /* capturar erro nunca pode gerar outro */ }
    }

    public static void CaptureMessage(string kind, string area, string message, string? detail = null)
    {
        var sink = Current; if (sink == null) return;
        try
        {
            sink.Enqueue(new ErrorReport
            {
                Source = "server", Kind = kind, Area = area, Message = message, Stack = detail ?? "",
                AppVersion = typeof(ErrorSink).Assembly.GetName().Version?.ToString() ?? "", Os = Environment.OSVersion.ToString()
            });
        }
        catch { }
    }

    // ── gravação ───────────────────────────────────────────────
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var _bg = Vyron.Server.Data.DbSetup.Background();   // v7.40: conexões do banco do grupo das tarefas de fundo
        var lastPurge = DateTime.MinValue;
        var batch = new List<ErrorReport>();
        while (!stop.IsCancellationRequested)
        {
            try
            {
                if (!await _queue.Reader.WaitToReadAsync(stop)) break;
                // junta o que chegou em ~1 s numa gravação só
                try { await Task.Delay(1000, stop); } catch (TaskCanceledException) { }
                while (batch.Count < 200 && _queue.Reader.TryRead(out var r)) batch.Add(r);
                await Save(batch);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { log.LogInformation("Relatórios de erro: não consegui gravar ({Error})", ex.Message); }   // Information: não volta para cá
            finally { batch.Clear(); }

            if (DateTime.UtcNow - lastPurge > TimeSpan.FromHours(1))
            {
                lastPurge = DateTime.UtcNow;
                try { await Purge(); } catch (Exception ex) { log.LogInformation("Relatórios de erro: limpeza falhou ({Error})", ex.Message); }
            }
        }
    }

    async Task Save(List<ErrorReport> batch)
    {
        if (batch.Count == 0) return;
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var since = DateTime.UtcNow.AddHours(-24);
        var newRows = new List<ErrorReport>();
        foreach (var group in batch.GroupBy(r => r.Fingerprint))
        {
            var last = group.Last();
            int count = group.Sum(r => r.Count);
            var row = await db.ErrorReports.Where(e => e.Fingerprint == group.Key && e.LastAt >= since).OrderByDescending(e => e.Id).FirstOrDefaultAsync();
            int users = _who.TryGetValue(group.Key + DateTime.UtcNow.ToString("yyyyMMdd"), out var set) ? set.Count : 1;
            if (row != null)
            {
                row.Count = (int)Math.Min(int.MaxValue, (long)row.Count + count);
                row.LastAt = DateTime.UtcNow;
                row.Users = Math.Max(row.Users, users);
                // guarda o contexto mais recente (o que estava acontecendo da última vez)
                if (last.Context.Length > 0) row.Context = last.Context;
                if (last.Crumbs.Length > 0) row.Crumbs = last.Crumbs;
                if (last.AppVersion.Length > 0) row.AppVersion = last.AppVersion;
                if (last.UserId != null) row.UserId = last.UserId;
            }
            else
            {
                last.Id = 0; last.Count = count; last.Users = users; last.CreatedAt = last.LastAt = DateTime.UtcNow;
                newRows.Add(last);
            }
        }
        db.ErrorReports.AddRange(newRows);
        await db.SaveChangesAsync();
    }

    async Task Purge()
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var old = DateTime.UtcNow.AddDays(-30);
        await db.ErrorReports.Where(e => e.LastAt < old).ExecuteDeleteAsync();
        var today = DateTime.UtcNow.ToString("yyyyMMdd");
        foreach (var k in _who.Keys.Where(k => !k.EndsWith(today, StringComparison.Ordinal)).ToList()) _who.TryRemove(k, out _);
    }
}

/// <summary>v5.6: quem pode ver os relatórios de erro (Diagnostics:AdminUserIds no appsettings / Diagnostics__AdminUserIds__0 no vyron.env). Sem configurar: a conta nº 1 (a primeira criada).</summary>
public static class DiagnosticsAdmins
{
    public static IReadOnlyList<int> Ids(IConfiguration cfg)
    {
        var ids = cfg.GetSection("Diagnostics:AdminUserIds").Get<int[]>() ?? Array.Empty<int>();
        return ids.Length > 0 ? ids : new[] { 1 };
    }
    public static bool Is(IConfiguration cfg, int userId) => Ids(cfg).Contains(userId);
}

/// <summary>
/// v5.8: administradores do site (painel /admin e relatórios de erro): as contas em Diagnostics:AdminUserIds
/// (padrão: a conta nº 1) e as que um administrador marcou como administrador no painel.
/// </summary>
public static class SiteAdmins
{
    /// <summary>v6.3: qualquer pessoa da equipe (dono ou com alguma função) — abre o painel, mas só vê a parte da sua função.</summary>
    public static async Task<bool> IsAsync(Vyron.Server.Data.AppDbContext db, IConfiguration cfg, int userId) => (await RolesAsync(db, cfg, userId)).Count > 0;

    /// <summary>v6.3: funções da pessoa. Dono (conta fixa ou SiteAdmin) tem todas: owner, mod, sales, tech.</summary>
    public static async Task<HashSet<string>> RolesAsync(Vyron.Server.Data.AppDbContext db, IConfiguration cfg, int userId)
    {
        if (DiagnosticsAdmins.Is(cfg, userId)) return StaffRole.All();
        var u = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(
            System.Linq.Queryable.Select(System.Linq.Queryable.Where(db.Users, x => x.Id == userId && !x.Disabled), x => new { x.SiteAdmin, x.StaffRoles }));
        if (u == null) return new();
        if (u.SiteAdmin) return StaffRole.All();
        return StaffRole.Parse(u.StaffRoles);
    }
    /// <summary>Administrador "fixo" (configuração do servidor): não pode ser rebaixado nem desativado pelo painel.</summary>
    public static bool IsRoot(IConfiguration cfg, int userId) => DiagnosticsAdmins.Is(cfg, userId);
}

/// <summary>v5.6: manda para a tabela de erros tudo que o servidor registrar como erro (e avisos do próprio VYRON).</summary>
public sealed class ErrorSinkLoggerProvider : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new SinkLogger(categoryName);
    public void Dispose() { }

    sealed class SinkLogger(string category) : ILogger
    {
        // categorias que não podem voltar para cá (gravar o erro no banco geraria outro erro do banco)
        static readonly string[] Skip =
        {
            "Microsoft.EntityFrameworkCore", "Vyron.Server.Services.ErrorSink",
            "Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware",   // já capturado com a rota no tratador de erros
            "Microsoft.AspNetCore.Server.Kestrel.Connections",               // conexões que caem (internet ruim do outro lado) não são erro nosso
        };
        readonly bool _skip = Skip.Any(s => category.StartsWith(s, StringComparison.Ordinal));
        readonly bool _ours = category.StartsWith("Vyron.Server", StringComparison.Ordinal);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => !_skip && (level >= LogLevel.Error || (_ours && level == LogLevel.Warning));
        public void Log<TState>(LogLevel level, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(level)) return;
            var sink = ErrorSink.Current; if (sink == null) return;
            try
            {
                var msg = formatter(state, exception);
                var area = category.StartsWith("Vyron.Server.", StringComparison.Ordinal) ? category["Vyron.Server.".Length..] : category;
                if (exception != null) ErrorSink.Capture(exception, area, msg);
                else ErrorSink.CaptureMessage(level == LogLevel.Warning ? "Aviso" : level.ToString(), area, msg);
            }
            catch { }
        }
    }
}

/// <summary>
/// v6.3 — Funções da equipe do VYRON no painel /admin:
///  • owner (dono): tudo, inclusive dar funções e ver o registro do painel.
///  • mod (moderação de conteúdo): denúncias, filtro, punições, desativar contas, apagar servidores.
///  • sales (planos e promoções): planos, assinantes, pagamentos, Premium manual, mensagens/promoções e avisos.
///  • tech (suporte técnico): uso das VPS, erros, configurações técnicas, manutenção e avisos.
/// O servidor confere a função em CADA ação (não basta esconder o menu).
/// </summary>
public static class StaffRole
{
    public const string Owner = "owner", Mod = "mod", Sales = "sales", Tech = "tech";
    public static readonly string[] Assignable = { Mod, Sales, Tech };
    public static readonly Dictionary<string, string> Labels = new() { [Owner] = "Dono", [Mod] = "Moderação de conteúdo", [Sales] = "Planos e promoções", [Tech] = "Suporte técnico" };
    public static HashSet<string> All() => new() { Owner, Mod, Sales, Tech };
    public static HashSet<string> Parse(string? s) => (s ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(Assignable.Contains).ToHashSet();
    public static string Join(IEnumerable<string>? roles) => string.Join(",", (roles ?? Array.Empty<string>()).Where(Assignable.Contains).Distinct().OrderBy(x => x));
}
