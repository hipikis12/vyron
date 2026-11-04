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
    /// <summary>v6.41: a última medida passou do limite.</summary>
    public static bool IsHot { get; private set; }
    /// <summary>v7.17: numa sala/chamada agora.</summary>
    public static bool Active => _on;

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
            IsHot = pct >= Threshold;
            if (pct >= Threshold) { _hot++; _cool = 0; } else { _cool++; _hot = Math.Max(0, _hot - 1); }
            if (_hot >= 5)
            {
                _hot = 0;
                int p0 = pct;
                _ui?.Post(_ => Pressure?.Invoke(p0), null);   // v6.39: próxima etapa da escada (a cada ~10 s no limite)
                if (DateTime.UtcNow - _lastWarn > TimeSpan.FromMinutes(5))   // aviso: no máximo um a cada 5 min (v6.41)
                {
                    _lastWarn = DateTime.UtcNow; _warned = true;
                    var (name, share, mineShare) = HeaviestAndMine();
                    ErrorReporter.Report("voz:processador", $"Processador no limite ({pct}%) durante a sala/chamada" + (name.Length > 0 ? $" — mais pesado: {name} ({share}%)" : "") +
                        $" · VYRON inteiro: {mineShare}% · {Environment.ProcessorCount} núcleos",
                        $"economia em segundo plano: {(GameSaver.Level == 0 ? "desligada" : GameSaver.Level == 1 ? "leve" : "profunda")}");   // v7.17.1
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
                if (cls != ProcessPriorityClass.Normal && GameSaver.IsLow(pid)) continue;   // v7.17: página do chat com o jogo na frente fica baixa (a sala não entra aqui)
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
    static (string Name, int Pct) HeaviestProcess() { var (n, p, _) = HeaviestAndMine(); return (n, p); }

    /// <summary>v7.17.1: o mais pesado (sem o VYRON) e quanto o VYRON inteiro usa (app + páginas + processo da tela).</summary>
    static (string Name, int Pct, int Mine) HeaviestAndMine()
    {
        try
        {
            var mine = new HashSet<int>(Descendants()) { Environment.ProcessId };
            var first = new Dictionary<int, (string Name, TimeSpan Cpu)>();
            var mineFirst = new Dictionary<int, TimeSpan>();
            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    if (p.Id <= 4) continue;
                    try { if (mine.Contains(p.Id)) mineFirst[p.Id] = p.TotalProcessorTime; else first[p.Id] = (p.ProcessName, p.TotalProcessorTime); } catch { }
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
            double mineMs = 0;
            foreach (var (pid, c0) in mineFirst) { try { using var p = Process.GetProcessById(pid); mineMs += (p.TotalProcessorTime - c0).TotalMilliseconds; } catch { } }
            int minePct = (int)Math.Round(100 * mineMs / Math.Max(1, elapsed));
            return best.Length == 0 ? ("", 0, minePct) : (best + ".exe", (int)Math.Round(100 * bestMs / Math.Max(1, elapsed)), minePct);
        }
        catch { return ("", 0, 0); }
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

/// <summary>
/// v6.41 — Mensagem curta no canto da tela (some sozinha em ~5 s): não pega o mouse nem tira o foco do jogo.
/// Substitui a janela de aviso com botões da v6.38.
/// </summary>
internal sealed class CornerToast : Form
{
    static CornerToast? _cur;
    readonly System.Windows.Forms.Timer _life = new();
    readonly string _text;

    public static void Show(Form owner, string text, int ms = 5000)
    {
        if (owner.IsDisposed) return;
        try { _cur?.Close(); } catch { }
        var f = new CornerToast(text, ms);
        _cur = f;
        var area = Screen.FromControl(owner).WorkingArea;
        f.Location = new Point(area.Right - f.Width - 16, area.Bottom - f.Height - 16);
        f.Show();
    }

    public static void CloseIfOpen() { try { _cur?.Close(); } catch { } }

    CornerToast(string text, int ms)
    {
        _text = text;
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; TopMost = true;
        BackColor = Color.FromArgb(24, 25, 31); ForeColor = Color.White; Font = ModernTheme.F(10f);
        var size = TextRenderer.MeasureText(text, Font, new Size(380, 200), TextFormatFlags.WordBreak);
        ClientSize = new Size(Math.Min(400, size.Width + 32), size.Height + 22);
        DarkWindow.RoundCorners(this);
        _life.Interval = Math.Clamp(ms, 1500, 15000);
        _life.Tick += (_, _) => { _life.Stop(); Close(); };
        _life.Start();
    }

    protected override bool ShowWithoutActivation => true;   // não tira o foco do jogo
    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 /* NOACTIVATE */ | 0x80 /* TOOLWINDOW */ | 0x20 /* TRANSPARENT: o clique passa */ | 0x08 /* TOPMOST */; return cp; }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using (var b = new SolidBrush(Color.FromArgb(240, 178, 50))) e.Graphics.FillRectangle(b, 0, 0, 4, Height);
        TextRenderer.DrawText(e.Graphics, _text, Font, new Rectangle(16, 11, Width - 26, Height - 16), ForeColor, TextFormatFlags.WordBreak);
    }

    protected override void OnFormClosed(FormClosedEventArgs e) { _life.Dispose(); if (ReferenceEquals(_cur, this)) _cur = null; base.OnFormClosed(e); }
}

/// <summary>v6.39 — Uma sala/chamada que sabe aliviar o PC (escada: IA de ruído → fps → resolução → pausa da tela).</summary>
internal interface IVoiceRelief
{
    /// <summary>Próxima etapa da escada (o app mediu o processador no limite).</summary>
    void Relieve();
    /// <summary>Desfaz tudo ("Voltar à qualidade anterior").</summary>
    void RestoreQuality();
    /// <summary>v6.41: o PC voltou ao normal → sobe UM degrau.</summary>
    void Recover();
    /// <summary>v6.41: "no limite agora" (o selo para quem assiste segue isto, não a escada).</summary>
    void SetHotNow(bool on);
    /// <summary>Etapa atual (0 = normal) e o que foi feito.</summary>
    event Action<int, string>? ReliefChanged;
}
