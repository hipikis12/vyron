using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Vyron;

/// <summary>
/// v5.8.1 — Duplo clique sobre o vídeo. O TRTC desenha o vídeo numa janela nativa que "engole" o mouse, então os
/// eventos DoubleClick do WinForms nunca chegam quando há vídeo na tela. Este gancho de mouse (só do botão esquerdo,
/// na própria thread da interface) avisa onde aconteceu o duplo clique; quem assina confere se foi sobre a sua janela.
/// Só fica ligado enquanto alguém assina (sala de vídeo aberta ou miniatura flutuante na tela).
/// </summary>
internal static class GlobalMouse
{
    static IntPtr _hook = IntPtr.Zero;
    static readonly HookProc Proc = Callback;   // referência fixa: o coletor de lixo não pode levar o delegate
    static readonly List<Action<Point>> Subscribers = new();
    static long _lastTick; static Point _lastPoint;
    static SynchronizationContext? _ui;

    public static void Subscribe(Action<Point> onDoubleClick)
    {
        _ui ??= SynchronizationContext.Current;
        if (Subscribers.Contains(onDoubleClick)) return;
        Subscribers.Add(onDoubleClick);
        if (_hook == IntPtr.Zero)
        {
            using var p = Process.GetCurrentProcess();
            using var m = p.MainModule;
            _hook = SetWindowsHookEx(WH_MOUSE_LL, Proc, GetModuleHandle(m?.ModuleName), 0);
        }
    }

    public static void Unsubscribe(Action<Point> onDoubleClick)
    {
        Subscribers.Remove(onDoubleClick);
        if (Subscribers.Count == 0 && _hook != IntPtr.Zero) { UnhookWindowsHookEx(_hook); _hook = IntPtr.Zero; }
    }

    /// <summary>A janela sob o ponto pertence a esta janela de topo (e não a outro programa por cima)?</summary>
    public static bool IsOver(IntPtr topLevel, Point screen)
    {
        var w = WindowFromPoint(screen);
        return w != IntPtr.Zero && GetAncestor(w, GA_ROOT) == topLevel;
    }

    static IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (code >= 0 && (int)wParam == WM_LBUTTONDOWN)
            {
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                var pt = new Point(info.x, info.y);
                long now = Environment.TickCount64;
                var size = SystemInformation.DoubleClickSize;
                bool dbl = now - _lastTick <= SystemInformation.DoubleClickTime
                    && Math.Abs(pt.X - _lastPoint.X) <= size.Width && Math.Abs(pt.Y - _lastPoint.Y) <= size.Height;
                if (dbl)
                {
                    _lastTick = 0;
                    // não trava o mouse: trata depois, na fila da interface
                    var list = Subscribers.ToArray();
                    _ui?.Post(_ => { foreach (var s in list) { try { s(pt); } catch { } } }, null);
                }
                else { _lastTick = now; _lastPoint = pt; }
            }
        }
        catch { }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    const int WH_MOUSE_LL = 14, WM_LBUTTONDOWN = 0x0201, GA_ROOT = 2;
    delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
    [StructLayout(LayoutKind.Sequential)] struct MSLLHOOKSTRUCT { public int x, y; public uint mouseData, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int idHook, HookProc fn, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
    static IntPtr WindowFromPoint(Point p) => WindowFromPoint(new POINT { X = p.X, Y = p.Y });
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, int flags);
}
