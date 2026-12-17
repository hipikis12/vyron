using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;

namespace Vyron.NativeVoice;

/// <summary>
/// v7.92 (teste) — Laboratório da voz nativa. Entra na sala de voz com o motor em Rust (vyron_core.dll) no lugar da página
/// da sala, para comparar memória, processador e tempo de entrada com a sala de hoje. O microfone começa MUDO.
/// Enquanto o teste roda, a página da sala fica fechada (a LiveKit não aceita a mesma pessoa entrando duas vezes).
/// </summary>
internal sealed class NativeVoiceLabForm : ModernModal
{
    public static NativeVoiceLabForm? Current { get; private set; }

    readonly int _channelId;
    readonly Func<Task> _leavePage;
    readonly Func<int, Task<VoiceConnectInfo>> _pass;
    readonly Func<int, Task> _hubJoin;
    readonly Func<Task> _hubLeave;
    readonly Label _state = new() { AutoSize = false, Height = 22, ForeColor = ModernTheme.Text, Font = ModernTheme.Semibold(10.5f) };
    readonly Label _stats = new() { AutoSize = false, Height = 92, ForeColor = ModernTheme.TextNormal, Font = ModernTheme.F(10f) };
    readonly TextBox _log = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, Height = 170 };
    readonly ModernButton _start, _stop, _mic, _deaf;
    readonly System.Windows.Forms.Timer _tick = new() { Interval = 1000 };
    readonly Dictionary<string, string> _names = new();
    readonly HashSet<string> _speaking = new();
    readonly List<string> _logLines = new();
    bool _running, _micMuted = true, _deafOn, _closing;
    TimeSpan _lastCpu; DateTime _lastCpuAt;
    long _peakMb;
    string _me = "";

    static string LogPath => Path.Combine(ErrorReporter.LogDir, "voz-nativa.log");

    NativeVoiceLabForm(int channelId, string channelName, Func<Task> leavePage, Func<int, Task<VoiceConnectInfo>> pass, Func<int, Task> hubJoin, Func<Task> hubLeave)
        : base("Laboratório: voz nativa (teste)", "Sala: " + channelName, 620)
    {
        _channelId = channelId; _leavePage = leavePage; _pass = pass; _hubJoin = hubJoin; _hubLeave = hubLeave;
        ShowInTaskbar = true;
        int y = 0;
        Body.Controls.Add(new Label
        {
            Text = "Entra nesta sala com o motor nativo (Rust) no lugar da página da sala: microfone e som pelo áudio do WebRTC, " +
                   "sem o navegador interno. O microfone começa mudo. A página da sala fecha enquanto o teste roda.",
            AutoSize = false, Location = new Point(0, y), Size = new Size(580, 56), ForeColor = ModernTheme.Interactive, Font = ModernTheme.F(9.5f)
        });
        y += 62;
        _state.Location = new Point(0, y); _state.Width = 580; Body.Controls.Add(_state); y += 24;
        _stats.Location = new Point(0, y); _stats.Width = 580; Body.Controls.Add(_stats); y += 96;
        _log.Location = new Point(0, y); _log.Width = 580; _log.BackColor = ModernTheme.InputDark; _log.ForeColor = ModernTheme.Muted; _log.Font = new Font("Consolas", 8.5f);
        Body.Controls.Add(_log); y += _log.Height;

        var open = AddFooterButton("Abrir o registro", ButtonKind.Secondary, DialogResult.None);
        open.Click += (_, _) => { SaveLog(); try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + LogPath + "\"") { UseShellExecute = true }); } catch { } };
        _deaf = AddFooterButton("Ensurdecer", ButtonKind.Secondary, DialogResult.None);
        _deaf.Click += (_, _) => { _deafOn = !_deafOn; VyronCore.SetDeaf(_deafOn); _deaf.Text = _deafOn ? "Ouvir" : "Ensurdecer"; Log(_deafOn ? "ensurdecido" : "ouvindo de novo"); };
        _mic = AddFooterButton("Abrir microfone", ButtonKind.Secondary, DialogResult.None);
        _mic.Click += (_, _) => { _micMuted = !_micMuted; VyronCore.SetMicMuted(_micMuted); _mic.Text = _micMuted ? "Abrir microfone" : "Mutar microfone"; Log(_micMuted ? "microfone mudo" : "microfone aberto"); };
        _stop = AddFooterButton("Sair", ButtonKind.Danger, DialogResult.None);
        _stop.Click += async (_, _) => await StopAsync("saiu pelo laboratório");
        _start = AddFooterButton("Entrar", ButtonKind.Primary, DialogResult.None);
        _start.Click += async (_, _) => await StartAsync();
        AcceptButton = null; CancelButton = null;
        SetBodyHeight(y);
        SetRunning(false);
        _state.Text = VyronCore.Available ? "Pronto. Motor nativo " + VyronCore.Version + "." : "Falta o vyron_core.dll ao lado do VYRON.exe.";
        _start.Enabled = VyronCore.Available;
        VyronCore.Event += OnEvent;
        _tick.Tick += async (_, _) => await Sample();
        _tick.Start();
        FormClosing += async (_, _) => { _closing = true; if (_running) await StopAsync("fechou o laboratório"); SaveLog(); };
        FormClosed += (_, _) => { VyronCore.Event -= OnEvent; _tick.Dispose(); if (ReferenceEquals(Current, this)) Current = null; };
        _ = Sample();
    }

    public static void Open(IWin32Window owner, int channelId, string channelName, Func<Task> leavePage, Func<int, Task<VoiceConnectInfo>> pass, Func<int, Task> hubJoin, Func<Task> hubLeave)
    {
        if (Current is { IsDisposed: false } f)
        {
            if (f._channelId == channelId) { f.Activate(); return; }
            f.Close();
        }
        Current = new NativeVoiceLabForm(channelId, channelName, leavePage, pass, hubJoin, hubLeave) { StartPosition = FormStartPosition.CenterScreen };
        Current.Show(owner);
    }

    /// <summary>O app vai entrar numa sala pela página: o teste sai antes (a mesma pessoa não pode estar duas vezes).</summary>
    public static async Task StopForPageJoin() { if (Current is { IsDisposed: false, _running: true } f) await f.StopAsync("a sala normal vai abrir"); }

    void SetRunning(bool on)
    {
        _running = on;
        _start.Enabled = !on && VyronCore.Available; _stop.Enabled = on; _mic.Enabled = on; _deaf.Enabled = on;
    }

    async Task StartAsync()
    {
        SetRunning(true);
        _micMuted = true; _deafOn = false; _mic.Text = "Abrir microfone"; _deaf.Text = "Ensurdecer";
        _names.Clear(); _speaking.Clear(); _peakMb = 0;
        try
        {
            _state.Text = "Fechando a página da sala…";
            await _leavePage();
            await Task.Delay(800);   // a LiveKit solta a conexão da página antes de o motor entrar com a mesma pessoa
            var sw = Stopwatch.StartNew();
            _state.Text = "Pedindo o passe da sala…";
            var info = await _pass(_channelId);
            if (!info.IsLiveKit) { _state.Text = "Esta sala não está no servidor próprio agora (modo " + info.Mode + ")."; SetRunning(false); return; }
            Log($"passe pronto em {sw.ElapsedMilliseconds} ms ({info.Url})");
            _state.Text = "Entrando com o motor nativo…";
            if (!await VyronCore.ConnectAsync(this, info.Url!, info.Token!, micMuted: true)) { _state.Text = "O motor já está numa sala."; SetRunning(false); return; }
            try { await _hubJoin(_channelId); } catch (Exception ex) { Log("lugar na sala (tempo real): " + ex.Message); }
        }
        catch (Exception ex)
        {
            _state.Text = "Não entrou: " + ex.Message; Log("falhou: " + ex.Message);
            SetRunning(false);
        }
    }

    async Task StopAsync(string why)
    {
        if (!_running) return;
        SetRunning(false);
        if (!_closing) _state.Text = "Saindo…";
        var sw = Stopwatch.StartNew();
        await VyronCore.DisconnectAsync();
        Log($"saiu em {sw.ElapsedMilliseconds} ms ({why})");
        try { await _hubLeave(); } catch { }
        if (!_closing && !IsDisposed) _state.Text = "Fora da sala. Pico de memória no teste: " + _peakMb + " MB.";
    }

    void OnEvent(JsonNode n)
    {
        if (_closing || IsDisposed || !ReferenceEquals(VyronCore.Owner, this)) return;   // v7.92: a sala também usa o motor
        try { BeginInvoke(() => Handle(n)); } catch { }
    }

    void Handle(JsonNode n)
    {
        switch ((string?)n["t"])
        {
            case "connected":
                _me = (string?)n["me"] ?? "";
                _state.Text = $"Na sala pelo motor nativo (entrou em {(long?)n["ms"]} ms). Microfone mudo.";
                Log($"conectado em {(long?)n["ms"]} ms como {_me}");
                break;
            case "error":
                _state.Text = "Não entrou: " + (string?)n["msg"]; Log("erro: " + (string?)n["msg"]);
                SetRunning(false);
                _ = _hubLeave();
                break;
            case "join":
                _names[(string?)n["id"] ?? ""] = (string?)n["name"] ?? ""; Log("entrou: " + (string?)n["name"]);
                break;
            case "leave":
                var id = (string?)n["id"] ?? ""; Log("saiu: " + (_names.TryGetValue(id, out var nm) ? nm : id)); _names.Remove(id);
                break;
            case "mic":
                Log((bool?)n["capturing"] == true ? "captura do microfone LIGADA" : "captura do microfone parada (mudo)");
                break;
            case "fault":
                Log("ERRO INTERNO do motor (o app continua): " + (string?)n["msg"]);
                break;
            case "warn":
                Log("aviso: " + (string?)n["msg"]);
                break;
            case "speakers":
                _speaking.Clear();
                foreach (var s in n["ids"]?.AsArray() ?? new JsonArray()) _speaking.Add((string?)s ?? "");
                break;
            case "disconnected":
                Log("desconectado: " + (string?)n["reason"]);
                if (_running && (string?)n["reason"] != "saiu") { _state.Text = "Caiu da sala: " + (string?)n["reason"]; SetRunning(false); _ = _hubLeave(); }
                break;
        }
    }

    /// <summary>Memória e processador do VYRON + do WebView2 dele (a cada segundo), para comparar com a sala da página.</summary>
    async Task Sample()
    {
        if (IsDisposed) return;
        var (mb, webMb, webCount, threads) = await Task.Run(Measure);
        var me = Process.GetCurrentProcess();
        var cpu = me.TotalProcessorTime; var now = DateTime.UtcNow;
        double pct = _lastCpuAt == default ? 0 : (cpu - _lastCpu).TotalMilliseconds / (now - _lastCpuAt).TotalMilliseconds / Environment.ProcessorCount * 100;
        _lastCpu = cpu; _lastCpuAt = now;
        long total = mb + webMb;
        if (_running) _peakMb = Math.Max(_peakMb, total);
        var who = _names.Count == 0 ? "ninguém" : string.Join(", ", _names.Select(kv => (_speaking.Contains(kv.Key) ? "🔊 " : "") + kv.Value));
        if (IsDisposed) return;
        _stats.Text = $"VYRON: {mb} MB • processador {pct:0.0}% do PC • {threads} threads\n" +
                      $"WebView2 do VYRON: {webMb} MB em {webCount} processos\n" +
                      $"Total: {total} MB{(_running ? $" • pico no teste {_peakMb} MB" : "")}\n" +
                      $"Na sala: {who}{(_speaking.Contains(_me) ? " • você falando" : "")}";
        if (_running) Log($"medida: VYRON {mb} MB, {pct:0.0}% • WebView2 {webMb} MB/{webCount} • total {total} MB", quiet: true);
    }

    static (long Mb, long WebMb, int WebCount, int Threads) Measure()
    {
        var me = Process.GetCurrentProcess(); me.Refresh();
        long mb = me.PrivateMemorySize64 / 1048576; int threads = me.Threads.Count;
        long web = 0; int count = 0;
        try
        {
            // processos do WebView2 que são filhos (ou netos) do VYRON
            var parent = WebViewParents();
            bool Mine(int pid, int depth) => depth < 4 && parent.TryGetValue(pid, out var pp) && (pp == me.Id || Mine(pp, depth + 1));
            foreach (var pid in parent.Keys.Where(p => Mine(p, 0)))
            {
                try { using var p = Process.GetProcessById(pid); web += p.PrivateMemorySize64; count++; } catch { }
            }
        }
        catch { }
        return (mb, web / 1048576, count, threads);
    }

    // lista de processos do Windows (Toolhelp): processo → pai, só os msedgewebview2.exe
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    struct PROCESSENTRY32W
    {
        public uint dwSize, cntUsage, th32ProcessID; public IntPtr th32DefaultHeapID; public uint th32ModuleID, cntThreads, th32ParentProcessID; public int pcPriClassBase; public uint dwFlags;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern bool Process32FirstW(IntPtr snap, ref PROCESSENTRY32W e);
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern bool Process32NextW(IntPtr snap, ref PROCESSENTRY32W e);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    static Dictionary<int, int> WebViewParents()
    {
        var all = new Dictionary<int, (int Parent, bool Web)>();
        var snap = CreateToolhelp32Snapshot(2 /* TH32CS_SNAPPROCESS */, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return new();
        try
        {
            var e = new PROCESSENTRY32W { dwSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<PROCESSENTRY32W>() };
            for (bool ok = Process32FirstW(snap, ref e); ok; ok = Process32NextW(snap, ref e))
                all[(int)e.th32ProcessID] = ((int)e.th32ParentProcessID, e.szExeFile.Equals("msedgewebview2.exe", StringComparison.OrdinalIgnoreCase));
        }
        finally { CloseHandle(snap); }
        return all.Where(kv => kv.Value.Web).ToDictionary(kv => kv.Key, kv => kv.Value.Parent);
    }

    void Log(string line, bool quiet = false)
    {
        var l = $"{DateTime.Now:HH:mm:ss.fff} {line}";
        _logLines.Add(l); if (_logLines.Count > 4000) _logLines.RemoveRange(0, 1000);
        if (quiet || IsDisposed) return;
        ErrorReporter.Crumb("voz-nativa", line);
        _log.AppendText(l + Environment.NewLine);
    }

    void SaveLog()
    {
        try { File.AppendAllLines(LogPath, _logLines); _logLines.Clear(); } catch { }
    }
}
