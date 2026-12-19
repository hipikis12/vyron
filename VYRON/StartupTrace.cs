using System.Diagnostics;
using System.Text;

namespace Vyron;

/// <summary>
/// v7.92 — tempos da abertura do app, para achar o que segura a tela de carregamento. Cada etapa marca quando terminou
/// (ms desde o processo começar); quando a janela aparece, vai UMA linha para o log ("abertura: ...").
/// </summary>
internal static class StartupTrace
{
    static readonly Stopwatch Clock = Stopwatch.StartNew();
    static readonly double PreMainMs = PreMain();
    static readonly StringBuilder Marks = new();
    static bool _done;

    static double PreMain()
    {
        try { return Math.Max(0, (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds); } catch { return 0; }
    }

    /// <summary>ms desde o processo começar.</summary>
    public static long Now => (long)(PreMainMs + Clock.Elapsed.TotalMilliseconds);

    public static void Mark(string step)
    {
        if (_done) return;
        lock (Marks) Marks.Append(Marks.Length == 0 ? "" : " • ").Append(step).Append(' ').Append(Now);
    }

    /// <summary>A janela apareceu: grava a linha (uma vez).</summary>
    public static void Done(string step)
    {
        if (_done) return;
        Mark(step);
        _done = true;
        string line; lock (Marks) line = Marks.ToString();
        ErrorReporter.Crumb("abertura", line + " (ms desde o processo começar)");
    }
}
