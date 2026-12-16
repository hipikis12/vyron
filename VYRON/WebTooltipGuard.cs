using System.Runtime.InteropServices;
using System.Text;

namespace Vyron;

/// <summary>
/// v6.43 — Rede de segurança para a dica nativa do navegador interno (WebView2).
/// A dica do Chromium é uma janela própria do msedgewebview2 (classe Chrome_WidgetWin_1, sempre por cima, que não recebe
/// clique), "dona" da janela do VYRON. Se a página some enquanto a dica está para abrir, ela pode ficar presa no canto da
/// tela (0,0) por cima de tudo — foi o caso do nome que aparecia no canto. As páginas do VYRON já não têm dica nativa
/// (Web/tips.js); isto esconde qualquer uma que ainda escape (vídeo do YouTube no chat, por exemplo) quando ela está
/// longe do mouse, a janela dona está minimizada/escondida, ou já ficou aberta tempo demais.
/// Só mexe em janelas cuja dona é uma janela deste processo.
/// </summary>
internal static class WebTooltipGuard
{
    static System.Windows.Forms.Timer? _timer;
    static readonly Dictionary<IntPtr, DateTime> _seen = new();
    static readonly HashSet<IntPtr> _alive = new();
    static readonly uint _myPid = (uint)Environment.ProcessId;

    public static void Start()
    {
        if (_timer != null) return;
        _timer = new System.Windows.Forms.Timer { Interval = 700 };
        _timer.Tick += (_, _) => { try { Tick(); } catch { } };
        _timer.Start();
    }

    static DateTime _hiddenSince = DateTime.MaxValue;
    static void Tick()
    {
        // v7.89: com o VYRON todo escondido (bandeja) ou minimizado há mais de 10 s não há dica para esconder — para de varrer as
        // janelas do Windows (antes: a cada 0,7 s o tempo todo). Os primeiros 10 s cobrem a dica que fica presa ao minimizar.
        bool anyVisible = false;
        try { foreach (Form f in Application.OpenForms) if (f.Visible && f.WindowState != FormWindowState.Minimized) { anyVisible = true; break; } } catch { anyVisible = true; }
        if (anyVisible) _hiddenSince = DateTime.MaxValue;
        else if (_hiddenSince == DateTime.MaxValue) _hiddenSince = DateTime.UtcNow;
        else if (DateTime.UtcNow - _hiddenSince > TimeSpan.FromSeconds(10)) return;
        _alive.Clear();
        var now = DateTime.UtcNow;
        GetCursorPos(out var cur);
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            var owner = GetWindow(h, GW_OWNER);
            if (owner == IntPtr.Zero) return true;
            GetWindowThreadProcessId(owner, out var ownerPid);
            if (ownerPid != _myPid) return true;                       // só janelas "donas" do VYRON
            GetWindowThreadProcessId(h, out var pid);
            if (pid == _myPid) return true;                            // janelas do próprio VYRON (WinForms) não entram
            long ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
            if ((ex & WS_EX_TRANSPARENT) == 0 || (ex & WS_EX_TOPMOST) == 0 || (ex & WS_EX_NOACTIVATE) == 0) return true;   // dica: não recebe clique, por cima, não ativa
            if (!IsChromeWidget(h)) return true;
            if (!GetWindowRect(h, out var r)) return true;
            int w = r.Right - r.Left, ht = r.Bottom - r.Top;
            if (w <= 0 || ht <= 0 || w > 800 || ht > 400) return true;

            _alive.Add(h);
            if (!_seen.TryGetValue(h, out var since)) _seen[h] = since = now;
            const int Near = 90;
            bool nearMouse = cur.X >= r.Left - Near && cur.X <= r.Right + Near && cur.Y >= r.Top - Near && cur.Y <= r.Bottom + Near;
            var top = GetAncestor(owner, GA_ROOT);
            bool ownerGone = !IsWindowVisible(owner) || IsIconic(owner) || (top != IntPtr.Zero && IsIconic(top));
            if (!nearMouse || ownerGone || now - since > TimeSpan.FromSeconds(15))
            {
                ShowWindowAsync(h, SW_HIDE);
                _seen.Remove(h);
            }
            return true;
        }, IntPtr.Zero);
        if (_seen.Count > 0) foreach (var k in _seen.Keys.Where(k => !_alive.Contains(k)).ToList()) _seen.Remove(k);
    }

    static bool IsChromeWidget(IntPtr h)
    {
        var sb = new StringBuilder(64);
        return GetClassName(h, sb, sb.Capacity) > 0 && sb.ToString().StartsWith("Chrome_WidgetWin_", StringComparison.Ordinal);
    }

    const uint GW_OWNER = 4, GA_ROOT = 2;
    const int GWL_EXSTYLE = -20, SW_HIDE = 0;
    const long WS_EX_TRANSPARENT = 0x20, WS_EX_TOPMOST = 0x8, WS_EX_NOACTIVATE = 0x08000000;

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    delegate bool EnumProc(IntPtr h, IntPtr l);

    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h, int cmd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
}
