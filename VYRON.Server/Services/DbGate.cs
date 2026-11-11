using System.Collections.Concurrent;
using System.Data.Common;
using System.Net.Sockets;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Vyron.Server.Services;

/// <summary>Recusado na hora: o banco não está respondendo agora (sem esperar o tempo esgotar).</summary>
public sealed class DbUnavailableException() : Exception("O banco de dados não está respondendo agora.");

/// <summary>
/// v6.17 — "Falhar rápido" quando o banco pisca (rede entre as VPS, banco reiniciando):
///  • a primeira falha ao abrir conexão marca o banco como fora;
///  • enquanto estiver fora, os pedidos são recusados na hora (503 "instabilidade, tente de novo") em vez de cada um
///    ficar até 30 s pendurado; 1 pedido por segundo continua testando — o primeiro que conseguir libera tudo;
///  • ao voltar, grava UM relatório com a duração (em vez de dezenas de erros iguais) e o painel mostra o aviso.
/// </summary>
public static class DbGate
{
    public sealed record Outage(DateTime Start, TimeSpan Length, int Rejected);

    static readonly object Lock = new();
    static DateTime? _downSince;
    static DateTime _lastProbe;
    static int _rejected;
    static bool _probing;   // um teste de cada vez (com limite de 6 s, caso o teste nunca termine)
    static readonly List<Outage> _history = new();
    static readonly ConcurrentDictionary<DbConnection, DateTime> Opening = new();   // conexões abrindo agora (normal: milissegundos)
    static DateTime? _suspectAt;      // v7.02: 1ª falha — só conta como queda se outra falhar logo em seguida
    static string? _cause;            // v7.02: o erro de verdade que derrubou (vai para o log e para o relatório)
    static readonly AsyncLocal<bool> QuietFlow = new();

    /// <summary>
    /// v7.02 — Abrir conexão demorando mais que isso = banco travado. Antes era 2 s fixo: uma conexão nova até o pooler da
    /// Supabase (TLS + senha) às vezes leva 2–3 s e isso derrubava o servidor inteiro sem o banco ter caído.
    /// Padrão: o tempo de abrir da conexão + 1 s (Database:SlowOpenSeconds muda).
    /// </summary>
    public static TimeSpan SlowOpen { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// v7.02 — Teste "silencioso" (monitoramento, /api/health): se falhar, NÃO derruba o servidor nem recusa os pedidos das
    /// pessoas — só o teste fica sabendo. Use: using (DbGate.Quiet()) { ... }
    /// </summary>
    public static IDisposable Quiet() { var old = QuietFlow.Value; QuietFlow.Value = true; return new Restore(old); }
    public static bool IsQuiet => QuietFlow.Value;
    sealed class Restore(bool old) : IDisposable { public void Dispose() => QuietFlow.Value = old; }

    /// <summary>v7.02: o erro em uma linha (tipo, código do PostgreSQL e mensagem, com os de dentro) — para o log.</summary>
    public static string Describe(Exception? e)
    {
        var parts = new List<string>();
        for (int i = 0; e != null && i < 6; e = e.InnerException, i++)
        {
            if (e is DbUnavailableException) continue;
            var code = e is PostgresException pg ? $" [{pg.SqlState}]" : e is SocketException se ? $" [{se.SocketErrorCode}]" : "";
            parts.Add(e.GetType().Name + code + ": " + e.Message.Replace('\n', ' ').Replace('\r', ' '));
        }
        var s = string.Join(" → ", parts);
        return s.Length > 600 ? s[..600] + "…" : s;
    }

    public static bool Down { get { lock (Lock) return _downSince != null; } }
    public static DateTime? DownSince { get { lock (Lock) return _downSince; } }

    /// <summary>Quedas recentes (as últimas 50, só para o painel).</summary>
    public static IReadOnlyList<Outage> Recent(TimeSpan window)
    {
        var since = DateTime.UtcNow - window;
        lock (Lock) return _history.Where(o => o.Start >= since).ToList();
    }

    /// <summary>
    /// Não conseguiu falar com o banco. v7.02: uma falha sozinha não derruba — só se outra falhar em até 5 s (ou se o
    /// banco já estava fora). Antes, um único pedido azarado fazia o servidor recusar todo mundo.
    /// </summary>
    public static void Failed(string? cause = null)
    {
        bool wentDown = false;
        lock (Lock)
        {
            _probing = false; _lastProbe = DateTime.UtcNow;   // o teste em andamento falhou: o próximo daqui a 1 s
            if (cause != null) _cause = cause;
            if (_downSince != null) return;
            var now = DateTime.UtcNow;
            if (_suspectAt is not DateTime first || now - first > TimeSpan.FromSeconds(5)) { _suspectAt = now; Log($"uma falha ao falar com o banco (ainda não conta como queda): {cause ?? "?"}"); return; }
            _downSince = now; _rejected = 0; _suspectAt = null; wentDown = true;
        }
        if (wentDown) Log($"banco marcado como FORA (2 falhas seguidas) — recusando pedidos na hora até voltar. Motivo: {_cause ?? "?"}");
    }

    /// <summary>Viu um erro de "banco não respondeu": conta como falha de verdade (a recusa rápida do próprio DbGate não conta).</summary>
    public static void Saw(Exception? e)
    {
        for (var x = e; x != null; x = x.InnerException) if (x is DbUnavailableException) return;
        if (IsQuiet) { Log($"teste do monitoramento falhou (não derruba o servidor): {Describe(e)}"); return; }
        Failed(Describe(e));
    }

    /// <summary>v7.02: vai para o log do serviço (journalctl -u vyron), com o prefixo para achar fácil: grep DbGate</summary>
    static void Log(string msg) { try { Console.WriteLine($"warn: DbGate: {msg}"); } catch { } }

    /// <summary>Abriu uma conexão: o banco está no ar.</summary>
    public static void Ok()
    {
        Outage? done = null;
        lock (Lock)
        {
            _probing = false; _suspectAt = null;
            if (_downSince is not DateTime start) return;
            done = new Outage(start, DateTime.UtcNow - start, _rejected);
            _downSince = null;
            _history.Add(done);
            if (_history.Count > 50) _history.RemoveAt(0);
        }
        var cause = _cause; _cause = null;
        Log($"banco voltou depois de {Secs(done.Length)} ({done.Rejected} pedido(s) recusado(s)).");
        ErrorSink.CaptureMessage("Rede", "banco",
            $"O banco ficou sem responder por {Secs(done.Length)} (desde {done.Start.ToLocalTime():dd/MM HH:mm:ss}); {done.Rejected} pedido(s) recusado(s) na hora em vez de esperar." + (cause != null ? " Motivo: " + cause : ""),
            "Quase sempre é a rede entre a VPS do servidor e a do banco (ou o banco reiniciando). Quem estava conectado continuou conectado.");
    }

    /// <summary>Uma conexão começou/terminou de abrir.</summary>
    public static void BeginOpen(DbConnection c) => Opening[c] = DateTime.UtcNow;
    public static void EndOpen(DbConnection c) => Opening.TryRemove(c, out _);

    /// <summary>
    /// Antes de abrir uma conexão: banco fora → recusa na hora, menos 1 teste por segundo.
    /// Percebe a queda cedo: se alguma conexão está há mais de 2 s tentando abrir (o normal é instantâneo), o banco já
    /// conta como fora — sem esperar o tempo dela esgotar com dezenas de pedidos pendurados atrás.
    /// </summary>
    public static bool ShouldFailFast()
    {
        if (!Down && !Opening.IsEmpty)
        {
            var now = DateTime.UtcNow;
            foreach (var kv in Opening)
            {
                var age = now - kv.Value;
                if (age > TimeSpan.FromSeconds(30)) Opening.TryRemove(kv.Key, out _);   // sobra (aviso de fim que não veio)
                else if (age > SlowOpen) { Opening.TryRemove(kv.Key, out _); Failed($"uma conexão ficou {age.TotalSeconds:0.#} s tentando abrir"); break; }
            }
        }
        lock (Lock)
        {
            if (_downSince == null) return false;
            var now = DateTime.UtcNow;
            var since = now - _lastProbe;
            if ((!_probing && since >= TimeSpan.FromSeconds(1)) || since >= TimeSpan.FromSeconds(6)) { _lastProbe = now; _probing = true; return false; }
            _rejected++;
            return true;
        }
    }

    /// <summary>O erro é "o banco não respondeu" (e não um defeito do VYRON)?</summary>
    public static bool IsDbDown(Exception? e)
    {
        for (int i = 0; e != null && i < 12; e = e.InnerException, i++)
        {
            if (e is DbUnavailableException) return true;
            if (e is AggregateException ag && ag.InnerExceptions.Any(IsDbDown)) return true;
            if (e is PostgresException pg) return pg.SqlState is "57P01" or "57P02" or "57P03" or "53300";   // banco desligando/reiniciando, conexões esgotadas
            if (e is NpgsqlException n && (n.InnerException is TimeoutException or SocketException or IOException || n.Message.Contains("timed out", StringComparison.OrdinalIgnoreCase)
                                           || n.Message.Contains("Exception while connecting", StringComparison.OrdinalIgnoreCase) || n.Message.Contains("Exception while reading", StringComparison.OrdinalIgnoreCase)))
                return true;
        }
        return false;
    }

    public const string UserMessage = "O VYRON está com uma instabilidade de conexão agora. Tente de novo em alguns segundos.";

    static string Secs(TimeSpan t) => t.TotalSeconds < 90 ? $"{t.TotalSeconds:0} s" : $"{t.TotalMinutes:0.#} min";
}

/// <summary>Liga o DbGate às conexões do EF (só PostgreSQL).</summary>
public sealed class DbGateInterceptor : DbConnectionInterceptor
{
    public static readonly DbGateInterceptor Instance = new();

    public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
    {
        if (!DbGate.IsQuiet && DbGate.ShouldFailFast()) throw new DbUnavailableException();
        if (!DbGate.IsQuiet) DbGate.BeginOpen(connection);   // v7.02: teste silencioso lento não conta como "banco travado"
        Metrics.DbOpening(connection);   // v7.40: painel de desempenho
        return result;
    }
    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        if (!DbGate.IsQuiet && DbGate.ShouldFailFast()) throw new DbUnavailableException();
        if (!DbGate.IsQuiet) DbGate.BeginOpen(connection);   // v7.02: teste silencioso lento não conta como "banco travado"
        Metrics.DbOpening(connection);   // v7.40
        return ValueTask.FromResult(result);
    }
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) { DbGate.EndOpen(connection); DbGate.Ok(); Metrics.DbOpened(connection); }
    public override void ConnectionClosed(DbConnection connection, ConnectionEndEventData eventData) => Metrics.DbClosed(connection);   // v7.40
    public override Task ConnectionClosedAsync(DbConnection connection, ConnectionEndEventData eventData) { Metrics.DbClosed(connection); return Task.CompletedTask; }
    public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default) { ConnectionOpened(connection, eventData); return Task.CompletedTask; }
    public override void ConnectionFailed(DbConnection connection, ConnectionErrorEventData eventData)
    {
        DbGate.EndOpen(connection); Metrics.DbFailed(connection);
        if (DbGate.IsDbDown(eventData.Exception)) DbGate.Saw(eventData.Exception);
        else if (eventData.Exception is not DbUnavailableException) Console.WriteLine($"warn: DbGate: conexão não abriu (não conta como queda): {DbGate.Describe(eventData.Exception)}");
    }
    public override Task ConnectionFailedAsync(DbConnection connection, ConnectionErrorEventData eventData, CancellationToken cancellationToken = default) { ConnectionFailed(connection, eventData); return Task.CompletedTask; }
}
