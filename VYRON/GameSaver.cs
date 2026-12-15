using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Vyron;

/// <summary>
/// v7.17 — Economia com o VYRON atrás de um jogo ou minimizado. A VOZ NÃO MUDA (microfone, som de quem fala, a
/// prioridade da sala no Windows, a sua transmissão de tela): só o que você não está vendo deixa de gastar.
///
///  • Leve (1): o VYRON está visível em outro monitor enquanto você joga, ou sem foco há mais de 1 minuto →
///    as animações do chat e dos avatares param e a página do chat fica com prioridade baixa no Windows.
///  • Profunda (2): o VYRON está minimizado/na bandeja, ou um jogo em tela cheia está por cima dele no mesmo monitor →
///    também param a imagem das telas e das câmeras que chegam (o som da tela e a voz continuam) e o chat usa menos memória.
/// Entra na profunda depois de ~6 s (troca rápida de janela não pisca); sai na hora quando você volta para o VYRON.
/// Desliga em Configurações › Voz e vídeo › Desempenho nos jogos.
/// </summary>
internal static class GameSaver
{
    public static int Level { get; private set; }
    /// <summary>O nível mudou (no fio da janela).</summary>
    public static event Action<int>? Changed;
    /// <summary>Processos (páginas do chat) que ficam com prioridade baixa — o VoiceGuard não sobe esses.</summary>
    public static readonly HashSet<int> LowPids = new();

    static System.Windows.Forms.Timer? _timer;
    static Form? _main;
    static Func<bool>? _watching;
    static DateTime _lastOurs = DateTime.UtcNow;
    static int _wantLast, _wantTicks;

    /// <summary>watchingFull = a sala está em tela cheia (você está assistindo).</summary>
    public static void Start(Form main, Func<bool> watchingFull)
    {
        _main = main; _watching = watchingFull;   // depois de sair e entrar de novo: a janela nova
        if (_timer != null) return;
        _timer = new System.Windows.Forms.Timer { Interval = 2000 };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    /// <summary>v7.17.1: confere agora (a janela voltou).</summary>
    public static void Poke() { if (_timer != null) Tick(); }

    static void Tick()
    {
        var m = _main; if (m == null || m.IsDisposed) return;
        int want = 0;
        try { want = Decide(m); } catch { }
        // v7.17.1: sem pisca-pisca ao alternar jogo ↔ VYRON (o relatório mostrou trocas a cada 4–6 s): entrar só com o
        // estado firme — leve depois de ~4 s, profunda depois de ~10 s; sair (voltar ao normal) na hora
        if (want > Level)
        {
            if (want == _wantLast) _wantTicks++; else { _wantLast = want; _wantTicks = 1; }
            int need = want == 2 ? 5 : 2;
            if (_wantTicks < need) { if (want == 2 && Level == 0 && _wantTicks >= 2) want = 1; else return; }
        }
        else { _wantLast = want; _wantTicks = 0; }
        if (want == Level) return;
        Level = want;
        ErrorReporter.Crumb("desempenho", "economia em segundo plano: " + (want == 0 ? "desligada" : want == 1 ? "leve" : "profunda"));
        try { Changed?.Invoke(want); } catch { }
    }

    static int Decide(Form m)
    {
        if (!AppSettings.Current.BackgroundSaver) return 0;
        bool minimized = !m.Visible || m.WindowState == FormWindowState.Minimized;
        bool full = _watching?.Invoke() == true;
        var fg = GetForegroundWindow();
        bool ours = false;
        if (fg != IntPtr.Zero) { GetWindowThreadProcessId(fg, out var pid); ours = (int)pid == Environment.ProcessId; }
        if (ours) { _lastOurs = DateTime.UtcNow; return 0; }
        if (minimized && !full) return 2;
        bool game = fg != IntPtr.Zero && IsFullscreenApp(fg);
        if (game)
        {
            // jogo por cima do VYRON (mesmo monitor) → profunda; VYRON visível em outro monitor → leve
            return Screen.FromHandle(fg).DeviceName == Screen.FromHandle(m.Handle).DeviceName ? 2 : 1;
        }
        return DateTime.UtcNow - _lastOurs > TimeSpan.FromMinutes(1) ? 1 : 0;
    }

    /// <summary>Jogo/vídeo em tela cheia (DirectX exclusivo, "ocupado" do Windows ou janela sem borda cobrindo o monitor inteiro).</summary>
    static bool IsFullscreenApp(IntPtr fg)
    {
        try { if (SHQueryUserNotificationState(out var st) == 0 && st is 2 or 3) return true; } catch { }   // QUNS_BUSY / QUNS_RUNNING_D3D_FULL_SCREEN
        if (fg == GetShellWindow() || fg == GetDesktopWindow()) return false;
        if (!GetWindowRect(fg, out var r)) return false;
        var b = Screen.FromHandle(fg).Bounds;
        return r.Left <= b.Left && r.Top <= b.Top && r.Right >= b.Right && r.Bottom >= b.Bottom;
    }

    /// <summary>Prioridade das páginas do chat (só as que não têm sala/chamada/som de tela no mesmo processo).</summary>
    public static async Task ApplyChatPriority(bool low)
    {
        try
        {
            var env = await MessageView.SharedEnvironment();
            var infos = await env.GetProcessExtendedInfosAsync();
            var chat = new HashSet<int>(); var voice = new HashSet<int>();
            foreach (var x in infos)
            {
                if (x.ProcessInfo.Kind != Microsoft.Web.WebView2.Core.CoreWebView2ProcessKind.Renderer) continue;
                var src = x.AssociatedFrameInfos.Select(f => f.Source ?? "").ToList();
                if (src.Any(s => s.Contains("room.html") || s.Contains("call.html") || s.Contains("screenaudio.html") || s.Contains("phonecam") || s.Contains("studio.html"))) voice.Add(x.ProcessInfo.ProcessId);
                else if (src.Count > 0 && src.All(s => s.Contains("chat.html") || s.Length == 0 || s.StartsWith("about:"))) chat.Add(x.ProcessInfo.ProcessId);
            }
            chat.ExceptWith(voice);
            lock (LowPids) { LowPids.Clear(); if (low) LowPids.UnionWith(chat); }
            foreach (var pid in chat)
            {
                try
                {
                    using var p = Process.GetProcessById(pid);
                    var cls = low ? ProcessPriorityClass.BelowNormal : (VoiceGuard.Active ? ProcessPriorityClass.AboveNormal : ProcessPriorityClass.Normal);
                    if (p.PriorityClass != cls) p.PriorityClass = cls;
                    EcoQoS(p.Handle, low);   // v7.17.1: "modo de eficiência" do Windows 11 — núcleos econômicos e frequência baixa
                }
                catch { }
            }
        }
        catch { }
    }

    public static bool IsLow(int pid) { lock (LowPids) return LowPids.Contains(pid); }

    /// <summary>
    /// v7.17.1: EcoQoS (Windows 10 21H2+/11) — o Windows roda o processo nos núcleos mais econômicos e na frequência mais
    /// baixa (o "modo de eficiência" do Gerenciador de Tarefas). Só nas páginas do chat, nunca na sala de voz.
    /// </summary>
    static void EcoQoS(IntPtr handle, bool on)
    {
        try
        {
            var st = new PROCESS_POWER_THROTTLING_STATE { Version = 1, ControlMask = on ? 1u : 0u /* EXECUTION_SPEED; 0 = volta ao padrão do Windows */, StateMask = on ? 1u : 0u };
            SetProcessInformation(handle, 4 /* ProcessPowerThrottling */, ref st, (uint)Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>());
        }
        catch { }
    }
    [StructLayout(LayoutKind.Sequential)] struct PROCESS_POWER_THROTTLING_STATE { public uint Version, ControlMask, StateMask; }
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetProcessInformation(IntPtr h, int infoClass, ref PROCESS_POWER_THROTTLING_STATE info, uint size);

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] static extern IntPtr GetDesktopWindow();
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
}
