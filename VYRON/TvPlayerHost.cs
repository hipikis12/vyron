using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Vyron;

/// <summary>
/// v6.24 — Lado do VYRON do player de TV: abre "VYRON.exe --tv-player" (uma vez; reaproveita enquanto estiver aberto),
/// manda as ordens (tocar, guia, favorito, transmitindo…) e recebe os pedidos (trocar de canal, favoritar, transmitir,
/// volume). Um player para o app inteiro.
/// </summary>
internal sealed class TvPlayerHost
{
    public static TvPlayerHost Instance { get; } = new();

    Process? _proc;
    StreamWriter? _in;
    Control? _ui;
    public IntPtr WindowHandle { get; private set; }
    public bool IsOpen => _proc is { HasExited: false };

    /// <summary>O player pediu algo (na thread da janela principal).</summary>
    public event Action<JsonNode>? Event;
    /// <summary>O player fechou.</summary>
    public event Action? Closed;

    public void Attach(Control ui) => _ui = ui;

    bool EnsureStarted()
    {
        if (IsOpen && _in != null) return true;
        try
        {
            var exe = Environment.ProcessPath ?? Application.ExecutablePath;
            var psi = new ProcessStartInfo(exe, "--tv-player")
            {
                UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, CreateNoWindow = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = new UTF8Encoding(false),
                WorkingDirectory = AppContext.BaseDirectory
            };
            var p = Process.Start(psi);
            if (p == null) return false;
            _proc = p; _in = p.StandardInput; _in.AutoFlush = true;
            WindowHandle = IntPtr.Zero;
            var reader = p.StandardOutput;
            new Thread(() => ReadLoop(p, reader)) { IsBackground = true, Name = "tv-host" }.Start();
            return true;
        }
        catch (Exception ex) { ErrorReporter.Crumb("tv", "player não abriu: " + ex.Message); return false; }
    }

    void ReadLoop(Process p, StreamReader reader)
    {
        try
        {
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                JsonNode? n = null;
                try { n = JsonNode.Parse(line); } catch { }
                if (n == null) continue;
                if ((string?)n["ev"] == "ready" && (long?)n["hwnd"] is long h) WindowHandle = new IntPtr(h);
                Post(() => Event?.Invoke(n));
            }
        }
        catch { }
        Post(() =>
        {
            if (!ReferenceEquals(_proc, p)) return;
            _proc = null; _in = null; WindowHandle = IntPtr.Zero;
            Closed?.Invoke();
        });
    }

    void Post(Action a)
    {
        var ui = _ui;
        if (ui == null || ui.IsDisposed || !ui.IsHandleCreated) return;
        try { ui.BeginInvoke(a); } catch { }
    }

    public bool Send(object cmd, bool start = false)
    {
        if (start && !EnsureStarted()) return false;
        var w = _in; if (w == null) return false;
        try { w.WriteLine(JsonSerializer.Serialize(cmd)); return true; }
        catch { return false; }
    }

    /// <summary>Fecha o player (ex.: o VYRON vai fechar).</summary>
    public void Quit()
    {
        Send(new { cmd = "quit" });
        try { _in?.Close(); } catch { }
    }
}
