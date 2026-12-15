using System.Runtime.InteropServices;

namespace Vyron;

/// <summary>
/// v7.42 — memória do app do Windows parado na bandeja (a meta: ~150–180 MB parado, ~250–280 MB em chamada).
///  • Na bandeja e sem chamada há 10 s: a página do chat "dorme" (TrySuspend + memória baixa do WebView2), a página
///    escondida das molduras fecha (ItemArt) e o .NET devolve a memória livre ao Windows. Acorda na hora ao aparecer
///    (ícone da bandeja, aviso, chamada tocando).
/// </summary>
public sealed partial class ChatHomeForm
{
    readonly System.Windows.Forms.Timer _traySleep = new() { Interval = 10_000 };
    bool _sleepingInTray;

    void InitTraySleep()
    {
        _traySleep.Tick += (_, _) => { _traySleep.Stop(); SleepInTray(); };
        VisibleChanged += (_, _) =>
        {
            if (!Visible) { _traySleep.Stop(); _traySleep.Start(); return; }
            _traySleep.Stop();
            if (_sleepingInTray)
            {
                _sleepingInTray = false;
                try { _view.Wake(); _view.SetSaver(GameSaver.Level, false); } catch { }
            }
        };
        FormClosed += (_, _) => _traySleep.Dispose();
    }

    void SleepInTray()
    {
        if (Visible || IsDisposed || _voice != null || _incoming != null) return;   // em chamada/sala: a voz continua como está
        _sleepingInTray = true;
        try { _view.SetSaver(2, true); } catch { }
        ItemArt.Release();
        MemoryTrim.Now();
    }
}

/// <summary>v7.42: o .NET devolve a memória livre ao Windows (coleta compactando e solta as páginas não usadas).</summary>
internal static class MemoryTrim
{
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);

    public static void Now()
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(1500);   // deixa a tela voltar ao chat antes da coleta bloqueante (ela pausa a interface por instantes)
                System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
                SetProcessWorkingSetSize(GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1));
            }
            catch { }
        });
    }
}
