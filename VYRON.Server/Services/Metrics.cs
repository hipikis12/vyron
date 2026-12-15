using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Vyron.Server.Services;

/// <summary>
/// v7.40 — números do painel "⏱️ Desempenho" (só na memória, zeram quando o servidor reinicia):
///  • tempo das rotas da API (quantas vezes, média, pior e quantas passaram de 1 s);
///  • conexões do banco em uso agora / no pico, dos pedidos e das tarefas de fundo, e quanto tempo se espera para pegar uma;
///  • conexões do tempo real, pessoas online, caches.
/// </summary>
public static class Metrics
{
    sealed class Route { public long Count, TotalMs, MaxMs, Slow, Errors; }
    static readonly ConcurrentDictionary<string, Route> Routes = new();
    static DateTime _since = DateTime.UtcNow;

    public static void Record(string key, long ms, int status)
    {
        if (Routes.Count > 2000 && !Routes.ContainsKey(key)) return;
        var r = Routes.GetOrAdd(key, _ => new Route());
        Interlocked.Increment(ref r.Count);
        Interlocked.Add(ref r.TotalMs, ms);
        long max; while (ms > (max = Interlocked.Read(ref r.MaxMs)) && Interlocked.CompareExchange(ref r.MaxMs, ms, max) != max) { }
        if (ms >= 1000) Interlocked.Increment(ref r.Slow);
        if (status >= 500) Interlocked.Increment(ref r.Errors);
    }

    // ── banco ─────────────────────────────────────────────────
    sealed class Open { public bool Bg; public long Started; public bool Counted; }
    static readonly ConditionalWeakTable<DbConnection, Open> Opens = new();
    static int _fg, _bg, _fgPeak, _bgPeak;
    static long _opened, _waitTotalMs, _waitMaxMs, _waitSlow;

    public static void DbOpening(DbConnection c) => Opens.AddOrUpdate(c, new Open { Bg = Vyron.Server.Data.DbSetup.InBackground, Started = Stopwatch.GetTimestamp() });
    public static void DbOpened(DbConnection c)
    {
        if (!Opens.TryGetValue(c, out var o) || o.Counted) return;
        o.Counted = true;
        var ms = (long)Stopwatch.GetElapsedTime(o.Started).TotalMilliseconds;
        Interlocked.Increment(ref _opened); Interlocked.Add(ref _waitTotalMs, ms);
        long max; while (ms > (max = Interlocked.Read(ref _waitMaxMs)) && Interlocked.CompareExchange(ref _waitMaxMs, ms, max) != max) { }
        if (ms >= 500) Interlocked.Increment(ref _waitSlow);
        if (o.Bg) Peak(ref _bgPeak, Interlocked.Increment(ref _bg)); else Peak(ref _fgPeak, Interlocked.Increment(ref _fg));
    }
    public static void DbClosed(DbConnection c)
    {
        if (!Opens.TryGetValue(c, out var o) || !o.Counted) return;
        o.Counted = false; Opens.Remove(c);
        if (o.Bg) Interlocked.Decrement(ref _bg); else Interlocked.Decrement(ref _fg);
    }
    public static void DbFailed(DbConnection c) => Opens.Remove(c);
    static void Peak(ref int peak, int now) { int p; while (now > (p = Volatile.Read(ref peak)) && Interlocked.CompareExchange(ref peak, now, p) != p) { } }

    public static void Reset()
    {
        Routes.Clear(); _since = DateTime.UtcNow;
        Interlocked.Exchange(ref _fgPeak, Volatile.Read(ref _fg)); Interlocked.Exchange(ref _bgPeak, Volatile.Read(ref _bg));
        Interlocked.Exchange(ref _opened, 0); Interlocked.Exchange(ref _waitTotalMs, 0); Interlocked.Exchange(ref _waitMaxMs, 0); Interlocked.Exchange(ref _waitSlow, 0);
    }

    public static object Snapshot(IConfiguration cfg)
    {
        var routes = Routes.Select(kv => new
        {
            route = kv.Key, count = kv.Value.Count, avgMs = kv.Value.Count == 0 ? 0 : kv.Value.TotalMs / kv.Value.Count,
            maxMs = kv.Value.MaxMs, slow = kv.Value.Slow, errors = kv.Value.Errors, totalMs = kv.Value.TotalMs
        }).OrderByDescending(x => x.totalMs).Take(25).ToList();
        var opened = Interlocked.Read(ref _opened);
        var (hits, misses, chans, auds, authors) = HotCache.Stats;
        var proc = Process.GetCurrentProcess();
        ThreadPool.GetAvailableThreads(out var wFree, out _); ThreadPool.GetMaxThreads(out var wMax, out _);
        return new
        {
            since = _since,
            routes,
            db = new
            {
                inUse = Volatile.Read(ref _fg), peak = Volatile.Read(ref _fgPeak), max = cfg.GetValue<int?>("Database:MaxPool") ?? 10,
                bgInUse = Volatile.Read(ref _bg), bgPeak = Volatile.Read(ref _bgPeak), bgMax = cfg.GetValue<int?>("Database:BackgroundMaxPool") ?? 3,
                opens = opened, waitAvgMs = opened == 0 ? 0 : Interlocked.Read(ref _waitTotalMs) / opened, waitMaxMs = Interlocked.Read(ref _waitMaxMs), waitSlow = Interlocked.Read(ref _waitSlow),
                down = DbGate.Down
            },
            realtime = new { connections = Vyron.Server.Hubs.ChatHub.ConnectionCount, online = Vyron.Server.Hubs.PresenceTracker.Count, publicViewers = Vyron.Server.Hubs.PresenceAudience.PublicViewerCount },
            cache = new { hits, misses, channels = chans, audiences = auds, authors },
            process = new
            {
                memoryMb = proc.WorkingSet64 / 1024 / 1024, gcMb = GC.GetTotalMemory(false) / 1024 / 1024, threads = proc.Threads.Count,
                poolBusy = wMax - wFree, pendingWork = ThreadPool.PendingWorkItemCount, uptimeMin = (long)(DateTime.Now - proc.StartTime).TotalMinutes,
                watchdog = SystemdWatchdog.Active ? SystemdWatchdog.LastPing : (DateTime?)null
            }
        };
    }
}
