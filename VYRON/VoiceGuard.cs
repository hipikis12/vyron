using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Vyron;

/// <summary>
/// v6.38 — Enquanto você está numa sala/chamada, o VYRON e as páginas dele (WebView2: microfone, voz, transmissão) ficam
/// com prioridade "acima do normal" no Windows — o microfone é atendido antes do jogo, que costuma estar em "normal".
/// v7.88: a verificação do processador saiu (medir a cada 2 s, avisos "Processador no limite", selo "PC no limite",
/// baixar a qualidade da tela sozinho e o registro "voz:processador"). Fica só a prioridade da voz.
/// </summary>
internal static class VoiceGuard
{
    static bool _on;

    /// <summary>v7.17: numa sala/chamada agora.</summary>
    public static bool Active => _on;

    public static void Start()
    {
        if (_on) return;
        _on = true;
        SetPriority(ProcessPriorityClass.AboveNormal);
        ErrorReporter.Crumb("voz", "prioridade acima do normal (sala/chamada)");
    }

    public static void Stop()
    {
        if (!_on) return;
        _on = false;
        SetPriority(ProcessPriorityClass.Normal);
    }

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
