using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Vyron.Server.Hubs;

namespace Vyron.Server.Services;

/// <summary>
/// v5.11 — Uso das VPS (CPU, memória, rede, disco) e do servidor de mídia, para o painel de administração.
///  • Esta VPS é medida aqui mesmo a cada 10 s (lendo /proc no Linux); fica 24 h de histórico (1 ponto por minuto)
///    guardado em Data/usage-history.json.
///  • Outras VPS (futuras: mais servidores de mídia, por exemplo) mandam o uso delas para
///    POST /api/usage/report com o token de Usage:NodeToken (script deploy/usage-agent.sh).
///  • Perto do limite (painel → Configurações): com "tudo no servidor próprio", câmera e tela passam para o Tencent
///    sozinhas até a VPS aliviar. Só a voz continua no servidor próprio.
/// </summary>
public sealed class UsageMonitor(SiteConfig site, LiveKitService livekit, IConfiguration cfg, ILogger<UsageMonitor> log) : BackgroundService
{
    public sealed record Sample(DateTime At, double CpuPct, double MemPct, long MemUsedMb, long MemTotalMb, double NetInMbps, double NetOutMbps, double DiskPct, double Load1);
    public sealed record MediaLoad(int Rooms, int Participants, int VideoTracks, int AudioTracks);

    public sealed class Node
    {
        public string Name { get; init; } = "";
        public string Role { get; set; } = "";
        public bool Local { get; init; }
        public DateTime LastSeen { get; set; }
        public Sample? Latest { get; set; }
        public List<Sample> History { get; set; } = new();   // 1 por minuto, 24 h
        internal readonly List<Sample> Recent = new();         // últimas amostras de 10 s (para a média do minuto)
    }

    static readonly TimeSpan Keep = TimeSpan.FromHours(24);
    static string FilePath => Path.Combine("Data", "usage-history.json");
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    readonly ConcurrentDictionary<string, Node> _nodes = new(StringComparer.OrdinalIgnoreCase);
    readonly object _gate = new();
    public string LocalName { get; } = (cfg["Usage:NodeName"] is { Length: > 0 } n ? n : Environment.MachineName);
    public MediaLoad Media { get; private set; } = new(0, 0, 0, 0);
    public bool Overloaded { get; private set; }
    public string? OverloadReason { get; private set; }
    public DateTime? OverloadSince { get; private set; }
    int _hot, _cool;

    /// <summary>Câmera e tela podem rodar no servidor próprio agora? (tudo no próprio e a VPS não está no limite)</summary>
    /// v7.37: sem o Tencent como reserva, câmera e tela sempre rodam nas VPS (o "vídeo no servidor próprio" vale como ligado).
    public bool VideoAllowedOnOwnServer => (site.VideoOnOwnServer || !Features.TencentFallbackOn) && !(Overloaded && site.Current.AutoFallback);

    public IReadOnlyCollection<Node> Nodes => _nodes.Values.ToList();

    // ── leitura do /proc ───────────────────────────────────────
    (long Idle, long Total)? _lastCpu;
    (long Rx, long Tx, DateTime At)? _lastNet;

    static (long Idle, long Total)? ReadCpu()
    {
        try
        {
            var line = File.ReadLines("/proc/stat").First(l => l.StartsWith("cpu "));
            var v = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(long.Parse).ToArray();
            long idle = v[3] + (v.Length > 4 ? v[4] : 0);
            return (idle, v.Sum());
        }
        catch { return null; }
    }

    static (long Rx, long Tx)? ReadNet()
    {
        try
        {
            long rx = 0, tx = 0;
            foreach (var l in File.ReadLines("/proc/net/dev").Skip(2))
            {
                var parts = l.Split(':', 2);
                if (parts.Length < 2) continue;
                var name = parts[0].Trim();
                if (name == "lo" || name.StartsWith("docker") || name.StartsWith("veth") || name.StartsWith("br-")) continue;
                var f = parts[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                rx += long.Parse(f[0]); tx += long.Parse(f[8]);
            }
            return (rx, tx);
        }
        catch { return null; }
    }

    static (long UsedMb, long TotalMb)? ReadMem()
    {
        try
        {
            long total = 0, avail = 0;
            foreach (var l in File.ReadLines("/proc/meminfo"))
            {
                if (l.StartsWith("MemTotal:")) total = long.Parse(l.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]);
                else if (l.StartsWith("MemAvailable:")) avail = long.Parse(l.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]);
            }
            return total > 0 ? ((total - avail) / 1024, total / 1024) : null;
        }
        catch { return null; }
    }

    Sample Measure()
    {
        var now = DateTime.UtcNow;
        double cpu = 0;
        var c = ReadCpu();
        if (c is { } cc && _lastCpu is { } lc && cc.Total > lc.Total) cpu = 100.0 * (1 - (double)(cc.Idle - lc.Idle) / (cc.Total - lc.Total));
        _lastCpu = c;
        double inMbps = 0, outMbps = 0;
        var n = ReadNet();
        if (n is { } nn && _lastNet is { } ln)
        {
            var secs = Math.Max(0.5, (now - ln.At).TotalSeconds);
            inMbps = Math.Max(0, (nn.Rx - ln.Rx) * 8 / secs / 1_000_000);
            outMbps = Math.Max(0, (nn.Tx - ln.Tx) * 8 / secs / 1_000_000);
        }
        if (n is { } nn2) _lastNet = (nn2.Rx, nn2.Tx, now);
        long used = 0, total = 0;
        if (ReadMem() is { } m) { used = m.UsedMb; total = m.TotalMb; }
        else { used = Process.GetCurrentProcess().WorkingSet64 / 1048576; total = Math.Max(used, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1048576); }   // fora do Linux: só o processo
        double disk = 0;
        try { var d = new DriveInfo(Path.GetPathRoot(Path.GetFullPath("Data")) ?? "/"); if (d.TotalSize > 0) disk = 100.0 * (d.TotalSize - d.AvailableFreeSpace) / d.TotalSize; } catch { }
        double load = 0;
        try { load = double.Parse(File.ReadAllText("/proc/loadavg").Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture); } catch { }
        return new Sample(now, Math.Round(Math.Clamp(cpu, 0, 100), 1), total > 0 ? Math.Round(100.0 * used / total, 1) : 0, used, total,
            Math.Round(inMbps, 2), Math.Round(outMbps, 2), Math.Round(disk, 1), load);
    }

    // ── laço principal ─────────────────────────────────────────
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var _bg = Vyron.Server.Data.DbSetup.Background();   // v7.40: conexões do banco do grupo das tarefas de fundo
        Load();
        var local = _nodes.GetOrAdd(LocalName, k => new Node { Name = k, Role = "principal", Local = true });
        Measure();   // primeira leitura só serve de base para a próxima
        int tick = 0;
        while (!stop.IsCancellationRequested)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(10), stop); } catch (TaskCanceledException) { break; }
            try
            {
                var s = Measure();
                Add(local, s);
                if (++tick % 3 == 0 && livekit.Enabled)
                {
                    try { var l = await livekit.Load(); Media = new MediaLoad(l.Rooms, l.Participants, l.VideoTracks, l.AudioTracks); } catch { }
                }
                await Evaluate(s);
                if (tick % 30 == 0) Save();   // a cada 5 min
            }
            catch (Exception ex) { log.LogWarning("Uso da VPS: {Error}", ex.Message); }
        }
        Save();
    }

    void Add(Node node, Sample s)
    {
        lock (_gate)
        {
            node.Latest = s; node.LastSeen = s.At;
            node.Recent.Add(s);
            var last = node.History.LastOrDefault();
            if (last == null || s.At - last.At >= TimeSpan.FromMinutes(1))
            {
                var r = node.Recent;
                node.History.Add(new Sample(s.At, Math.Round(r.Average(x => x.CpuPct), 1), Math.Round(r.Average(x => x.MemPct), 1), (long)r.Average(x => x.MemUsedMb), s.MemTotalMb,
                    Math.Round(r.Average(x => x.NetInMbps), 2), Math.Round(r.Average(x => x.NetOutMbps), 2), s.DiskPct, Math.Round(r.Average(x => x.Load1), 2)));
                r.Clear();
                var cut = DateTime.UtcNow - Keep;
                node.History.RemoveAll(x => x.At < cut);
            }
        }
    }

    /// <summary>Uso mandado por outra VPS (script deploy/usage-agent.sh).</summary>
    public void Report(string name, string role, Sample s)
    {
        name = new string((name ?? "").Where(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.').Take(40).ToArray());
        if (name.Length == 0 || name.Equals(LocalName, StringComparison.OrdinalIgnoreCase)) return;
        if (_nodes.Count >= 50 && !_nodes.ContainsKey(name)) return;   // proteção
        var node = _nodes.GetOrAdd(name, k => new Node { Name = k });
        node.Role = (role ?? "").Length > 30 ? role![..30] : role ?? "";
        Add(node, s with { At = DateTime.UtcNow });
    }

    /// <summary>Perto do limite por 30 s → vídeo vai para o Tencent; abaixo do limite (com folga) por 2 min → volta.</summary>
    async Task Evaluate(Sample s)
    {
        var v = site.Current;
        string? reason = null;
        if (s.CpuPct >= v.CpuLimitPct) reason = $"CPU em {s.CpuPct:0}% (limite {v.CpuLimitPct}%)";
        else if (s.MemPct >= v.MemLimitPct) reason = $"memória em {s.MemPct:0}% (limite {v.MemLimitPct}%)";
        else if (v.BandwidthLimitMbps > 0 && Math.Max(s.NetInMbps, s.NetOutMbps) >= v.BandwidthLimitMbps * v.BandwidthLimitPct / 100.0)
            reason = $"rede em {Math.Max(s.NetInMbps, s.NetOutMbps):0} Mbps ({v.BandwidthLimitPct}% de {v.BandwidthLimitMbps} Mbps)";
        bool cool = s.CpuPct < v.CpuLimitPct - 10 && s.MemPct < v.MemLimitPct - 5 &&
                    (v.BandwidthLimitMbps == 0 || Math.Max(s.NetInMbps, s.NetOutMbps) < v.BandwidthLimitMbps * (v.BandwidthLimitPct - 10) / 100.0);
        if (reason != null) { _hot++; _cool = 0; } else if (cool) { _cool++; _hot = 0; } else { _hot = 0; _cool = 0; }

        if (!Overloaded && _hot >= 3)
        {
            Overloaded = true; OverloadReason = reason; OverloadSince = DateTime.UtcNow;
            log.LogWarning("VPS perto do limite: {Reason}", reason);
            ErrorSink.CaptureMessage("Capacidade", "vps:limite", $"VPS {LocalName} perto do limite: {reason}" + (site.VideoOnOwnServer && v.AutoFallback ? " — câmera e tela passam para o Tencent" : ""));
            if (site.VideoOnOwnServer && v.AutoFallback && Features.TencentFallbackOn) await MoveVideoToTencent();   // v7.37: só com a reserva ligada
        }
        else if (Overloaded && _cool >= 12)
        {
            log.LogInformation("VPS aliviou (estava: {Reason})", OverloadReason);
            Overloaded = false; OverloadReason = null; OverloadSince = null;
        }
        else if (Overloaded && reason != null) OverloadReason = reason;
    }

    /// <summary>Salas do servidor próprio com câmera/tela ligadas passam para o Tencent (os apps reconectam e retomam a câmera/tela lá).</summary>
    static async Task MoveVideoToTencent()
    {
        foreach (var (ch, _, video) in VoiceTracker.Channels())
            if (video && VoiceModes.Get(ch, true) == VoiceModes.Audio) await VoiceModes.Set(ch, VoiceModes.Video);
    }

    // ── guardar / carregar ─────────────────────────────────────
    sealed record Stored(string Name, string Role, bool Local, List<Sample> History);

    void Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            var list = JsonSerializer.Deserialize<List<Stored>>(File.ReadAllText(FilePath), Json) ?? new();
            var cut = DateTime.UtcNow - Keep;
            foreach (var st in list)
            {
                var name = st.Local ? LocalName : st.Name;
                var node = _nodes.GetOrAdd(name, k => new Node { Name = k, Role = st.Role, Local = st.Local });
                node.History = st.History.Where(x => x.At >= cut).ToList();
                node.LastSeen = node.History.LastOrDefault()?.At ?? DateTime.MinValue;
            }
        }
        catch (Exception ex) { log.LogWarning("Histórico de uso ignorado: {Error}", ex.Message); }
    }

    void Save()
    {
        try
        {
            List<Stored> list;
            lock (_gate) list = _nodes.Values.Select(n => new Stored(n.Name, n.Role, n.Local, n.History.ToList())).ToList();
            Directory.CreateDirectory("Data");
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(list, Json));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception ex) { log.LogWarning("Não foi possível guardar o histórico de uso: {Error}", ex.Message); }
    }

    /// <summary>Histórico para o gráfico: 1 h (minuto a minuto) ou 24 h (média a cada 5 min).</summary>
    public List<Sample> Series(Node node, bool day)
    {
        List<Sample> h;
        lock (_gate) h = node.History.ToList();
        if (!day) return h.Where(x => x.At >= DateTime.UtcNow.AddHours(-1)).ToList();
        return h.GroupBy(x => new DateTime(x.At.Year, x.At.Month, x.At.Day, x.At.Hour, x.At.Minute / 5 * 5, 0, DateTimeKind.Utc))
            .Select(g => new Sample(g.Key, Math.Round(g.Average(x => x.CpuPct), 1), Math.Round(g.Average(x => x.MemPct), 1), (long)g.Average(x => x.MemUsedMb), g.Last().MemTotalMb,
                Math.Round(g.Average(x => x.NetInMbps), 2), Math.Round(g.Average(x => x.NetOutMbps), 2), g.Last().DiskPct, Math.Round(g.Average(x => x.Load1), 2)))
            .ToList();
    }
}
