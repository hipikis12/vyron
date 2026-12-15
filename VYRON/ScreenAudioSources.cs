using System.Runtime.InteropServices;
using trtc;

namespace Vyron;

/// <summary>
/// v5.9.2 — De quais programas vem o som de uma transmissão.
///  • Janela: o programa dono dela (em apps da Loja/UWP, o processo real e não o "ApplicationFrameHost").
///  • Tela inteira: só os programas com janela aberta (visível, não minimizada) naquele monitor — antes ia o som do PC todo.
/// Processos filhos de outro já incluído saem da lista (a captura inclui a "árvore" do processo; senão o som dobraria).
/// </summary>
internal static class ScreenAudioSources
{
    /// <summary>Processo que toca o som da janela (null = o próprio VYRON ou desconhecido).</summary>
    public static int? ProcessOfWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return null;
        try
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0) return null;
            // app da Loja: a moldura é do ApplicationFrameHost; o app de verdade é a janela filha (CoreWindow)
            if (ClassOf(hwnd) == "ApplicationFrameWindow")
            {
                uint inner = 0;
                EnumChildWindows(hwnd, (child, _) =>
                {
                    GetWindowThreadProcessId(child, out var cp);
                    if (cp != 0 && cp != pid) { inner = cp; return false; }
                    return true;
                }, IntPtr.Zero);
                if (inner != 0) pid = inner;
            }
            if (pid == (uint)System.Environment.ProcessId) return null;
            return (int)pid;
        }
        catch { return null; }
    }

    /// <summary>
    /// Programas com janela no monitor transmitido. null = não deu para saber qual é o monitor
    /// (quem chama volta ao jeito antigo: tudo menos o VYRON).
    /// </summary>
    public static HashSet<int>? ForMonitor(TRTCScreenCaptureSourceInfo source)
    {
        IntPtr oldCtx = IntPtr.Zero;
        try { oldCtx = SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch { }   // coordenadas reais (PER_MONITOR_AWARE_V2)
        try
        {
            IntPtr monitor = IntPtr.Zero;
            if (source.width > 0 && source.height > 0)
            {
                var r = new RECT { Left = source.x, Top = source.y, Right = source.x + (int)source.width, Bottom = source.y + (int)source.height };
                monitor = MonitorFromRect(ref r, MONITOR_DEFAULTTONULL);
            }
            if (monitor == IntPtr.Zero && source.isMainScreen) monitor = MonitorFromPoint(new POINT(), MONITOR_DEFAULTTOPRIMARY);
            if (monitor == IntPtr.Zero && Screen.AllScreens.Length == 1) monitor = MonitorFromPoint(new POINT(), MONITOR_DEFAULTTOPRIMARY);
            return monitor == IntPtr.Zero ? null : ForMonitorHandle(monitor);
        }
        catch { return null; }
        finally { if (oldCtx != IntPtr.Zero) { try { SetThreadDpiAwarenessContext(oldCtx); } catch { } } }
    }

    /// <summary>Programas com janela aberta no monitor (HMONITOR).</summary>
    public static HashSet<int>? ForMonitorHandle(IntPtr monitor)
    {
        if (monitor == IntPtr.Zero) return null;
        IntPtr oldCtx = IntPtr.Zero;
        try { oldCtx = SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch { }
        try
        {
            var pids = new HashSet<int>();
            EnumWindows((h, _) =>
            {
                try
                {
                    if (Qualifies(h) && MonitorFromWindow(h, MONITOR_DEFAULTTONULL) == monitor && ProcessOfWindow(h) is int pid) pids.Add(pid);
                }
                catch { }
                return true;
            }, IntPtr.Zero);
            return RemoveDescendants(pids);
        }
        catch { return null; }
        finally { if (oldCtx != IntPtr.Zero) { try { SetThreadDpiAwarenessContext(oldCtx); } catch { } } }
    }

    // ── v5.10: fonte escolhida no seletor do navegador (chamada de DM, sala de vídeo do servidor próprio) ──
    // O Chromium devolve no "label" da trilha algo como "window:263412:0" (janela) ou "screen:1:0" (monitor);
    // em algumas versões vem o título da janela. Daqui sai a janela ou o monitor de verdade.

    /// <summary>Janela escolhida (0 = não deu para saber).</summary>
    public static IntPtr WindowForDisplayMedia(string label)
    {
        try
        {
            var m = System.Text.RegularExpressions.Regex.Match(label ?? "", @"^window:(\d+):");
            if (m.Success && long.TryParse(m.Groups[1].Value, out var h) && IsWindow(new IntPtr(h))) return new IntPtr(h);
            if (string.IsNullOrWhiteSpace(label) || label.StartsWith("screen:", StringComparison.Ordinal)) return IntPtr.Zero;
            IntPtr found = IntPtr.Zero;
            EnumWindows((w, _) =>
            {
                if (!IsWindowVisible(w)) return true;
                var sb = new System.Text.StringBuilder(512);
                GetWindowText(w, sb, sb.Capacity);
                if (sb.ToString() == label) { found = w; return false; }
                return true;
            }, IntPtr.Zero);
            return found;
        }
        catch { return IntPtr.Zero; }
    }

    /// <summary>Monitor escolhido: pelo número no label (\\.\DISPLAY{n+1}), pelo formato da imagem, ou o principal.</summary>
    public static IntPtr MonitorForDisplayMedia(string label, int width, int height)
    {
        IntPtr oldCtx = IntPtr.Zero;
        try { oldCtx = SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch { }
        try
        {
            var mons = new List<(IntPtr H, RECT R, string Device, bool Primary)>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (h, _, _, _) =>
            {
                var mi = new MONITORINFOEX { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFOEX>() };
                if (GetMonitorInfo(h, ref mi)) mons.Add((h, mi.rcMonitor, mi.szDevice ?? "", (mi.dwFlags & 1) != 0));
                return true;
            }, IntPtr.Zero);
            if (mons.Count == 0) return IntPtr.Zero;
            if (mons.Count == 1) return mons[0].H;
            var m = System.Text.RegularExpressions.Regex.Match(label ?? "", @"^screen:(-?\d+):");
            if (m.Success && int.TryParse(m.Groups[1].Value, out var id) && id >= 0)
            {
                var dev = $"\\\\.\\DISPLAY{id + 1}";
                var byName = mons.FirstOrDefault(x => string.Equals(x.Device, dev, StringComparison.OrdinalIgnoreCase));
                if (byName.H != IntPtr.Zero) return byName.H;
            }
            if (width > 0 && height > 0)
            {
                double want = (double)width / height;
                var same = mons.Where(x => Math.Abs((double)(x.R.Right - x.R.Left) / Math.Max(1, x.R.Bottom - x.R.Top) - want) < 0.02).ToList();
                var exact = same.Where(x => x.R.Right - x.R.Left == width && x.R.Bottom - x.R.Top == height).ToList();
                if (exact.Count == 1) return exact[0].H;
                if (same.Count == 1) return same[0].H;
            }
            return mons.FirstOrDefault(x => x.Primary).H is var p && p != IntPtr.Zero ? p : mons[0].H;
        }
        catch { return IntPtr.Zero; }
        finally { if (oldCtx != IntPtr.Zero) { try { SetThreadDpiAwarenessContext(oldCtx); } catch { } } }
    }

    static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow", "Windows.UI.Core.CoreWindow" };

    /// <summary>Janela "de verdade" na tela: visível, não minimizada, não escondida pelo Windows, com tamanho.</summary>
    static bool Qualifies(IntPtr h)
    {
        if (!IsWindowVisible(h) || IsIconic(h)) return false;
        if (DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return false;
        long ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
        if ((ex & WS_EX_TOOLWINDOW) != 0 && (ex & WS_EX_APPWINDOW) == 0) return false;
        if (!GetWindowRect(h, out var r) || r.Right - r.Left < 60 || r.Bottom - r.Top < 40) return false;
        return !ShellClasses.Contains(ClassOf(h));
    }

    static string ClassOf(IntPtr h)
    {
        var sb = new System.Text.StringBuilder(128);
        return GetClassName(h, sb, sb.Capacity) > 0 ? sb.ToString() : "";
    }

    /// <summary>Tira processos que já são filhos (netos...) de outro da lista — e tudo que é filho do VYRON.</summary>
    static HashSet<int> RemoveDescendants(HashSet<int> pids)
    {
        if (pids.Count == 0) return pids;
        var parent = ParentMap();
        int self = System.Environment.ProcessId;
        var result = new HashSet<int>();
        foreach (var pid in pids)
        {
            bool drop = false;
            int cur = pid;
            for (int depth = 0; depth < 32 && parent.TryGetValue(cur, out var pp) && pp != 0 && pp != cur; depth++)
            {
                if (pp == self || pids.Contains(pp)) { drop = true; break; }
                cur = pp;
            }
            if (!drop && pid != self) result.Add(pid);
        }
        return result;
    }

    // ── v5.11.1: esconde a barrinha "… está compartilhando sua tela — Parar compartilhamento / Ocultar" ──
    // Ela é do navegador embutido (WebView2) e aparece ao transmitir pelo servidor próprio e na chamada de DM.
    // A página não consegue desligá-la; o app faz o mesmo que clicar em "Ocultar": procura, por alguns segundos,
    // janelas pequenas de primeiro nível dos processos do WebView2 do próprio VYRON e as esconde.
    // (Parar a transmissão continua pelos botões do VYRON.)

    /// <summary>Começa a procurar a barrinha por ~6 s (chamar na thread da interface, logo depois de começar a transmitir).</summary>
    public static void HideShareBarSoon()
    {
        int ticks = 0;
        var t = new System.Windows.Forms.Timer { Interval = 250 };
        t.Tick += (_, _) =>
        {
            try { HideShareBars(); } catch { }
            if (++ticks >= 24) { t.Stop(); t.Dispose(); }
        };
        t.Start();
    }

    static void HideShareBars()
    {
        int self = System.Environment.ProcessId;
        Dictionary<int, int>? parents = null;
        var mine = new Dictionary<int, bool>();
        bool OursWebView(int pid)
        {
            if (mine.TryGetValue(pid, out var r)) return r;
            parents ??= ParentMap();
            r = false;
            int cur = pid;
            for (int i = 0; i < 16 && parents.TryGetValue(cur, out var pp) && pp != 0 && pp != cur; i++)
            {
                if (pp == self) { r = true; break; }
                cur = pp;
            }
            if (r) { try { using var p = System.Diagnostics.Process.GetProcessById(pid); r = p.ProcessName.Contains("webview", StringComparison.OrdinalIgnoreCase); } catch { r = false; } }
            return mine[pid] = r;
        }
        EnumWindows((h, _) =>
        {
            try
            {
                if (!IsWindowVisible(h) || !GetWindowRect(h, out var rc)) return true;
                int w = rc.Right - rc.Left, hgt = rc.Bottom - rc.Top;
                if (w <= 0 || hgt <= 0 || w > 900 || hgt > 160) return true;   // a barrinha é pequena
                GetWindowThreadProcessId(h, out var pid);
                if (pid == 0 || pid == (uint)self || !OursWebView((int)pid)) return true;
                ShowWindow(h, 0 /* SW_HIDE */);
            }
            catch { }
            return true;
        }, IntPtr.Zero);
    }
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int cmd);

    internal static Dictionary<int, int> ParentMap()   // v6.38: também usado pelo VoiceGuard
    {
        var map = new Dictionary<int, int>();
        var snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return map;
        try
        {
            var e = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
            if (!Process32FirstW(snap, ref e)) return map;
            do { map[(int)e.th32ProcessID] = (int)e.th32ParentProcessID; } while (Process32NextW(snap, ref e));
        }
        finally { CloseHandle(snap); }
        return map;
    }

    // ── Win32 ──────────────────────────────────────────────────
    const uint MONITOR_DEFAULTTONULL = 0, MONITOR_DEFAULTTOPRIMARY = 1;
    const int DWMWA_CLOAKED = 14, GWL_EXSTYLE = -20;
    const long WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000;
    const uint TH32CS_SNAPPROCESS = 0x2;

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PROCESSENTRY32W
    {
        public uint dwSize, cntUsage, th32ProcessID; public IntPtr th32DefaultHeapID; public uint th32ModuleID, cntThreads, th32ParentProcessID;
        public int pcPriClassBase; public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }
    delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MONITORINFOEX { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice; }
    delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, IntPtr rect, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc cb, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX mi);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, System.Text.StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr lParam);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromRect(ref RECT r, uint flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT p, uint flags);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr snap, ref PROCESSENTRY32W e);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr snap, ref PROCESSENTRY32W e);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
}
