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

    public static bool Down { get { lock (Lock) return _downSince != null; } }
    public static DateTime? DownSince { get { lock (Lock) return _downSince; } }

    /// <summary>Quedas recentes (as últimas 50, só para o painel).</summary>
    public static IReadOnlyList<Outage> Recent(TimeSpan window)
    {
        var since = DateTime.UtcNow - window;
        lock (Lock) return _history.Where(o => o.Start >= since).ToList();
    }

    /// <summary>Não conseguiu falar com o banco.</summary>
    public static void Failed()
    {
        lock (Lock)
        {
            _probing = false; _lastProbe = DateTime.UtcNow;   // o teste em andamento falhou: o próximo daqui a 1 s
            if (_downSince != null) return;
            _downSince = DateTime.UtcNow; _rejected = 0;
        }
    }

    /// <summary>Viu um erro de "banco não respondeu": conta como falha de verdade (a recusa rápida do próprio DbGate não conta).</summary>
    public static void Saw(Exception? e)
    {
        for (var x = e; x != null; x = x.InnerException) if (x is DbUnavailableException) return;
        Failed();
    }

    /// <summary>Abriu uma conexão: o banco está no ar.</summary>
    public static void Ok()
    {
        Outage? done = null;
        lock (Lock)
        {
            _probing = false;
            if (_downSince is not DateTime start) return;
            done = new Outage(start, DateTime.UtcNow - start, _rejected);
            _downSince = null;
            _history.Add(done);
            if (_history.Count > 50) _history.RemoveAt(0);
        }
        ErrorSink.CaptureMessage("Rede", "banco",
            $"O banco ficou sem responder por {Secs(done.Length)} (desde {done.Start.ToLocalTime():dd/MM HH:mm:ss}); {done.Rejected} pedido(s) recusado(s) na hora em vez de esperar.",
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
                else if (age > TimeSpan.FromSeconds(2)) { Failed(); break; }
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
        if (DbGate.ShouldFailFast()) throw new DbUnavailableException();
        DbGate.BeginOpen(connection);
        return result;
    }
    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        if (DbGate.ShouldFailFast()) throw new DbUnavailableException();
        DbGate.BeginOpen(connection);
        return ValueTask.FromResult(result);
    }
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) { DbGate.EndOpen(connection); DbGate.Ok(); }
    public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default) { ConnectionOpened(connection, eventData); return Task.CompletedTask; }
    public override void ConnectionFailed(DbConnection connection, ConnectionErrorEventData eventData)
    {
        DbGate.EndOpen(connection);
        if (DbGate.IsDbDown(eventData.Exception)) DbGate.Saw(eventData.Exception);
    }
    public override Task ConnectionFailedAsync(DbConnection connection, ConnectionErrorEventData eventData, CancellationToken cancellationToken = default) { ConnectionFailed(connection, eventData); return Task.CompletedTask; }
}
