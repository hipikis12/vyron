using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Vyron;

/// <summary>
/// v6.38 — Protege a voz quando o PC está no limite (jogo pesado):
///  • enquanto você está numa sala/chamada, o VYRON e as páginas dele (WebView2: microfone, voz, transmissão) ficam com
///    prioridade "acima do normal" no Windows — o microfone é atendido antes do jogo, que costuma estar em "normal";
///  • mede o processador a cada 2 s; se ficar ≥ 90% por ~10 s, avisa (uma vez a cada 3 min) dizendo o programa mais pesado,
///    e anota nos relatórios de erro (Diagnósticos).
/// </summary>
internal static class VoiceGuard
{
    static System.Threading.Timer? _timer;
    static bool _on;
    static long _lastIdle, _lastTotal;
    static int _hot, _cool;
    static DateTime _lastWarn = DateTime.MinValue;
    static bool _warned;
    static SynchronizationContext? _ui;

    /// <summary>(processador %, programa mais pesado ou "", % dele) — chamado no fio da janela.</summary>
    public static event Action<int, string, int>? Overloaded;
    /// <summary>O processador voltou ao normal depois de um aviso.</summary>
    public static event Action? Recovered;
    /// <summary>v6.39: continua no limite (a cada ~10 s) — hora da próxima etapa da escada.</summary>
    public static event Action<int>? Pressure;

    public const int Threshold = 90;

    public static void Start()
    {
        if (_on) return;
        _on = true; _hot = _cool = 0; _warned = false;
        _ui = SynchronizationContext.Current;
        SetPriority(ProcessPriorityClass.AboveNormal);
        Sample(out _lastIdle, out _lastTotal);
        _timer = new System.Threading.Timer(_ => Tick(), null, 2000, 2000);
        ErrorReporter.Crumb("voz", "prioridade acima do normal (sala/chamada)");
    }

    public static void Stop()
    {
        if (!_on) return;
        _on = false;
        try { _timer?.Dispose(); } catch { }
        _timer = null;
        SetPriority(ProcessPriorityClass.Normal);
    }

    static int _ticks;
    static void Tick()
    {
        if (!_on) return;
        try
        {
            if (++_ticks % 5 == 0) SetPriority(ProcessPriorityClass.AboveNormal);   // páginas novas (sala trocou de modo, transmissão)
            if (!Sample(out var idle, out var total)) return;
            long dIdle = idle - _lastIdle, dTotal = total - _lastTotal;
            _lastIdle = idle; _lastTotal = total;
            if (dTotal <= 0) return;
            int pct = (int)Math.Round(100.0 * (dTotal - dIdle) / dTotal);
            if (pct >= Threshold) { _hot++; _cool = 0; } else { _cool++; _hot = Math.Max(0, _hot - 1); }
            if (_hot >= 5)
            {
                _hot = 0;
                int p0 = pct;
                _ui?.Post(_ => Pressure?.Invoke(p0), null);   // v6.39: próxima etapa da escada (a cada ~10 s no limite)
                if (DateTime.UtcNow - _lastWarn > TimeSpan.FromMinutes(3))   // aviso: no máximo um a cada 3 min
                {
                    _lastWarn = DateTime.UtcNow; _warned = true;
                    var (name, share) = HeaviestProcess();
                    ErrorReporter.Report("voz:processador", $"Processador no limite ({pct}%) durante a sala/chamada" + (name.Length > 0 ? $" — mais pesado: {name} ({share}%)" : ""));
                    _ui?.Post(_ => Overloaded?.Invoke(pct, name, share), null);
                }
            }
            else if (_warned && _cool >= 15)   // ~30 s tranquilo
            {
                _warned = false;
                _ui?.Post(_ => Recovered?.Invoke(), null);
            }
        }
        catch { }
    }

    // ── prioridade: o VYRON e as páginas dele (processos do WebView2 abertos por ele) ──
    static void SetPriority(ProcessPriorityClass cls)
    {
        try { using var me = Process.GetCurrentProcess(); if (me.PriorityClass != cls) me.PriorityClass = cls; } catch { }
        foreach (var pid in Descendants())
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                if (!p.ProcessName.Contains("webview", StringComparison.OrdinalIgnoreCase)) continue;
                if (p.PriorityClass != cls) p.PriorityClass = cls;
            }
            catch { }
        }
    }

    static List<int> Descendants()
    {
        var list = new List<int>();
        try
        {
            var map = ScreenAudioSources.ParentMap();
            var self = Environment.ProcessId;
            var mine = new HashSet<int> { self };
            bool grew = true;
            for (int round = 0; grew && round < 8; round++)
            {
                grew = false;
                foreach (var (pid, parent) in map)
                    if (!mine.Contains(pid) && mine.Contains(parent) && pid != parent) { mine.Add(pid); list.Add(pid); grew = true; }
            }
        }
        catch { }
        return list;
    }

    /// <summary>O programa que mais usa o processador agora (medido em ~0,7 s), sem contar o VYRON.</summary>
    static (string Name, int Pct) HeaviestProcess()
    {
        try
        {
            var mine = new HashSet<int>(Descendants()) { Environment.ProcessId };
            var first = new Dictionary<int, (string Name, TimeSpan Cpu)>();
            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    if (p.Id <= 4 || mine.Contains(p.Id)) continue;
                    try { first[p.Id] = (p.ProcessName, p.TotalProcessorTime); } catch { }
                }
            }
            var sw = Stopwatch.StartNew();
            Thread.Sleep(700);
            double elapsed = sw.Elapsed.TotalMilliseconds * Environment.ProcessorCount;
            string best = ""; double bestMs = 0;
            foreach (var (pid, a) in first)
            {
                try
                {
                    using var p = Process.GetProcessById(pid);
                    var ms = (p.TotalProcessorTime - a.Cpu).TotalMilliseconds;
                    if (ms > bestMs) { bestMs = ms; best = a.Name; }
                }
                catch { }
            }
            return best.Length == 0 ? ("", 0) : (best + ".exe", (int)Math.Round(100 * bestMs / Math.Max(1, elapsed)));
        }
        catch { return ("", 0); }
    }

    [StructLayout(LayoutKind.Sequential)] struct FILETIME { public uint Low, High; public long Value => ((long)High << 32) | Low; }
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);
    static bool Sample(out long idle, out long total)
    {
        idle = total = 0;
        if (!GetSystemTimes(out var i, out var k, out var u)) return false;
        idle = i.Value; total = k.Value + u.Value;   // o tempo do kernel já inclui o ocioso
        return true;
    }

    /// <summary>Dicas para quem está com o PC no limite.</summary>
    public const string Tips =
        "• Limite os quadros por segundo do jogo (por exemplo, 60 fps) — libera muito processador.\n" +
        "• Ligue o Modo de Jogo do Windows e feche abas do navegador e programas que não está usando.\n" +
        "• Na transmissão de tela, escolha o modo \"Jogo\" e uma qualidade menor (720p 30).\n" +
        "• Se a \"Supressão de ruído com IA (RNNoise)\" estiver ligada (Configurações de usuário › Voz), ela também usa o processador.";
}

/// <summary>v6.38 — Aviso "processador no limite": aparece no canto, sem tirar o foco do jogo.</summary>
internal sealed class CpuWarnForm : ModernModal
{
    static CpuWarnForm? _cur;
    readonly Label _text = new() { AutoSize = false, ForeColor = ModernTheme.TextNormal, BackColor = Color.Transparent };

    public static void ShowFor(Form owner, int pct, string heavy, int heavyPct)
    {
        try { _cur?.Close(); } catch { }
        if (owner.IsDisposed) return;
        var f = new CpuWarnForm(pct, heavy, heavyPct);
        _cur = f;
        f.StartPosition = FormStartPosition.Manual;
        var area = Screen.FromControl(owner).WorkingArea;
        f.Location = new Point(area.Right - f.Width - 16, area.Bottom - f.Height - 16);
        f.Show(owner);
    }

    public static void CloseIfOpen() { try { _cur?.Close(); } catch { } }

    protected override bool ShowWithoutActivation => true;   // não tira o foco do jogo

    CpuWarnForm(int pct, string heavy, int heavyPct) : base("⚠ Processador no limite", $"{pct}% em uso" + (heavy.Length > 0 ? $" — o mais pesado: {heavy} ({heavyPct}%)" : ""), 460)
    {
        _text.Font = ModernTheme.F(10f);
        _text.Text = "Sua voz e a sua transmissão podem travar. O VYRON já deu prioridade para a sua voz, mas o processador está cheio.\n\n" + VoiceGuard.Tips;
        _text.SetBounds(16, 0, Width - 32, 196);
        Body.Controls.Add(_text);
        if (AppSettings.Current.AiNoiseSuppression)
        {
            var off = AddFooterButton("Desligar a IA de ruído", ButtonKind.Secondary, DialogResult.None);
            off.Click += (_, _) =>
            {
                var st = AppSettings.Current.Clone(); st.AiNoiseSuppression = false; AppSettings.Save(st);
                off.Enabled = false; off.Text = "IA de ruído desligada";
            };
        }
        var ok = AddFooterButton("Entendi", ButtonKind.Primary, DialogResult.OK);
        ok.Click += (_, _) => Close();
        SetBodyHeight(200);
    }

    protected override void OnFormClosed(FormClosedEventArgs e) { if (ReferenceEquals(_cur, this)) _cur = null; base.OnFormClosed(e); }
}

/// <summary>v6.39 — Uma sala/chamada que sabe aliviar o PC (escada: IA de ruído → fps → resolução → pausa da tela).</summary>
internal interface IVoiceRelief
{
    /// <summary>Próxima etapa da escada (o app mediu o processador no limite).</summary>
    void Relieve();
    /// <summary>Desfaz tudo ("Voltar à qualidade anterior").</summary>
    void RestoreQuality();
    /// <summary>Etapa atual (0 = normal) e o que foi feito.</summary>
    event Action<int, string>? ReliefChanged;
}
