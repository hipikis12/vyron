using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Vyron.NativeShare;

/// <summary>
/// v6.55 — Transmissão de tela NATIVA da sala de voz (a do laboratório, agora no botão normal "Compartilhar tela").
/// Captura, conversão e H.264 pela placa de vídeo (ou pelo processador, se o PC não tiver codificador na placa), num
/// processo separado ("VYRON.exe --native-share") — se algo nativo falhar, o VYRON e a voz continuam.
/// Qualidade automática: até o limite do plano (Grátis 720p, Premium/sem planos o máximo do PC) e baixando os quadros/s
/// sozinha se o PC não aguentar. Se não der para começar, quem chamou volta para o jeito anterior (navegador interno).
/// Nenhuma chave/segredo vai para o registro.
/// </summary>
internal sealed class NativeScreenShare
{
    public static NativeScreenShare? Current { get; private set; }

    readonly int _channelId;
    readonly Action<string> _status;
    Process? _proc;
    StreamWriter? _in;
    string? _lastError;
    bool _stopping;
    readonly List<string> _log = new();

    public bool IsLive { get; private set; }
    public int MonitorIndex { get; private set; }
    public IntPtr MonitorHandle { get; private set; }
    public bool ShareAudio { get; private set; }

    /// <summary>Entrou no ar (texto para mostrar).</summary>
    public event Action<string>? Live;
    /// <summary>Não começou (motivo) — quem chamou usa o jeito anterior.</summary>
    public event Action<string>? Failed;
    /// <summary>Estava no ar e acabou (null = você parou).</summary>
    public event Action<string?>? Ended;

    NativeScreenShare(int channelId, Action<string> status) { _channelId = channelId; _status = status; }

    static string LogPath => Path.Combine(ErrorReporter.LogDir, "tela-nativa-sala.log");

    /// <summary>A tela nativa pode ser usada neste PC (Windows 10 2004+, 64 bits) e está ligada nas Configurações.</summary>
    public static bool Available =>
        Environment.Is64BitProcess && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041) && AppSettings.Current.ScreenEngine != "browser";

    /// <summary>
    /// Limite do plano para a tela nativa. Planos desligados ou o maior da lista ("1080p60") = o máximo do PC (resolução do
    /// monitor, 60 quadros/s). Senão, o "até" do plano (ex.: Grátis "720p60" = até 720p, 60 quadros/s).
    /// </summary>
    public static (int MaxHeight, int Fps) Caps(bool plansOn, string? maxQuality)
    {
        if (!plansOn || string.IsNullOrEmpty(maxQuality) || maxQuality == "1080p60") return (0, 60);
        var m = System.Text.RegularExpressions.Regex.Match(maxQuality, @"^(\d{3,4})p(\d{2})$");
        if (!m.Success) return (720, 30);
        return (int.Parse(m.Groups[1].Value), Math.Clamp(int.Parse(m.Groups[2].Value), 15, 60));
    }

    /// <summary>Começa (depois de escolher o monitor). Só uma por vez.</summary>
    public static NativeScreenShare Start(int channelId, Screen screen, bool audio, bool plansOn, string? maxQuality, Action<string> status)
    {
        Current?.Stop();
        var s = new NativeScreenShare(channelId, status);
        Current = s;
        _ = s.RunAsync(screen, audio, plansOn, maxQuality);
        return s;
    }

    /// <summary>Saiu da sala de voz (ou fechou o app): a tela para junto.</summary>
    public static void StopCurrent() => Current?.Stop();

    void Log(string line)
    {
        lock (_log) { _log.Add($"{DateTime.Now:HH:mm:ss} {line}"); if (_log.Count > 3000) _log.RemoveRange(0, 1000); }
    }

    void SaveLog()
    {
        try
        {
            Directory.CreateDirectory(ErrorReporter.LogDir);
            var sb = new StringBuilder();
            sb.AppendLine($"VYRON {Application.ProductVersion} — tela nativa na sala — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"Windows {Environment.OSVersion.Version} • {Environment.ProcessorCount} núcleos");
            lock (_log) foreach (var l in _log) sb.AppendLine(l);
            File.WriteAllText(LogPath, sb.ToString(), new UTF8Encoding(false));
        }
        catch { }
    }

    async Task RunAsync(Screen screen, bool audio, bool plansOn, string? maxQuality)
    {
        try
        {
            ShareAudio = audio;
            MonitorHandle = MonitorFromPoint(new POINT { X = screen.Bounds.Left + screen.Bounds.Width / 2, Y = screen.Bounds.Top + screen.Bounds.Height / 2 }, 2);
            int idx = -1;
            try { idx = GpuCapture.OutputIndexOf(screen.DeviceName); } catch { }
            if (idx < 0) idx = Array.IndexOf(Screen.AllScreens, screen);
            MonitorIndex = Math.Max(0, idx);
            var (maxH, fps) = Caps(plansOn, maxQuality);
            Log($"--- início: monitor {MonitorIndex} ({screen.DeviceName} {screen.Bounds.Width}×{screen.Bounds.Height}) • limite {(maxH > 0 ? maxH + "p" : "do PC")} {fps} fps • som {(audio ? "sim" : "não")}");
            // 1) LiveKit nativo (conferido pelo SHA-256; baixa uma vez só)
            if (!NativeShareRuntime.Ready)
            {
                _status("Preparando a transmissão (uma vez só)…");
                var err = await NativeShareRuntime.EnsureAsync(_ => { });
                if (err != null) { Fail(err); return; }
            }
            if (_stopping) { Finish(); return; }
            // 2) passe da sala
            var (url, token, problem) = await AskPass(_channelId);
            if (problem != null) { Fail(problem); return; }
            if (_stopping) { Finish(); return; }
            // 3) processo
            var exe = Environment.ProcessPath ?? Application.ExecutablePath;
            var psi = new ProcessStartInfo(exe, "--native-share")
            {
                UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, CreateNoWindow = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = new UTF8Encoding(false),
                WorkingDirectory = AppContext.BaseDirectory
            };
            var p = Process.Start(psi) ?? throw new InvalidOperationException("O processo da tela nativa não abriu.");
            _proc = p; _in = p.StandardInput; _in.AutoFlush = true;
            var reader = p.StandardOutput;
            new Thread(() => ReadLoop(p, reader)) { IsBackground = true, Name = "tela-nativa-sala" }.Start();
            await _in.WriteLineAsync(JsonSerializer.Serialize(new
            {
                url, token, ffi = NativeShareRuntime.DllPath, ffmpeg = StudioLive.FfmpegPath() ?? "",
                encoder = "mf-gpu", monitor = MonitorIndex, fps, kbps = 0, maxHeight = maxH, maxWidth = 0,
                onResize = "fit", quality = "auto", cursor = AppSettings.Current.ScreenShowCursor
            }));
            if (_stopping) { try { await _in.WriteLineAsync("stop"); } catch { } }
        }
        catch (Exception ex) { Fail(ex.Message); }
    }

    static async Task<(string Url, string Token, string? Problem)> AskPass(int channelId)
    {
        try
        {
            using var http = NetFix.Client(TimeSpan.FromSeconds(15));
            using var req = new HttpRequestMessage(HttpMethod.Get, ClientSession.ServerUrl.TrimEnd('/') + $"/api/voice/channels/{channelId}/native-screen");
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", ClientSession.Token);
            req.Headers.TryAddWithoutValidation("X-Vyron-Version", Application.ProductVersion);
            using var r = await http.SendAsync(req);
            var body = await r.Content.ReadAsStringAsync();
            if (!r.IsSuccessStatusCode)
                return ("", "", (int)r.StatusCode == 404 ? "O servidor ainda não tem a tela nativa." : body.Length is > 0 and < 300 ? body.Trim('"') : $"O servidor respondeu {(int)r.StatusCode}.");
            var n = JsonNode.Parse(body)!;
            return ((string?)n["url"] ?? "", (string?)n["token"] ?? "", null);
        }
        catch (Exception ex) { return ("", "", "Sem resposta do servidor: " + ex.Message); }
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
                var t = (string?)n["t"];
                var text = (string?)n["text"] ?? "";
                switch (t)
                {
                    case "live":
                        if (!IsLive)
                        {
                            IsLive = true;
                            var msg = $"Transmitindo: {(int?)n["width"]}×{(int?)n["height"]}, até {(int?)n["fps"]} quadros/s";
                            Log(msg); SaveLog();
                            OnUi(() => Live?.Invoke(msg));
                        }
                        break;
                    case "error": _lastError = text; Log("ERRO: " + text); break;
                    case "warn": Log("ATENÇÃO: " + text); break;
                    case "log": case "state": Log(text); break;
                    case "stats": break;   // as medições por segundo ficam só no laboratório
                }
            }
        }
        catch { }
        try { p.WaitForExit(3000); } catch { }
        Log("--- fim (" + (p.HasExited ? "código " + p.ExitCode : "fechado") + ")");
        SaveLog();
        OnUi(() =>
        {
            if (!ReferenceEquals(_proc, p)) return;
            _proc = null; _in = null;
            Finish();
        });
    }

    void Fail(string why)
    {
        _lastError = why;
        Log("ERRO: " + why); SaveLog();
        Finish();
    }

    bool _finished;
    void Finish()
    {
        if (_finished) return;
        _finished = true;
        if (ReferenceEquals(Current, this)) Current = null;
        if (IsLive) Ended?.Invoke(_stopping ? null : _lastError ?? "A transmissão parou.");
        else if (!_stopping) Failed?.Invoke(_lastError ?? "A tela nativa não começou.");
        else Ended?.Invoke(null);
    }

    /// <summary>Para a transmissão (o processo fecha a sala dele e sai; se não sair em 5 s, é fechado).</summary>
    public void Stop()
    {
        if (_stopping) return;
        _stopping = true;
        var p = _proc;
        if (p == null) { if (_in == null && !IsLive) OnUi(Finish); return; }
        try { _in?.WriteLine("stop"); } catch { }
        _ = Task.Run(async () =>
        {
            for (int i = 0; i < 50 && !p.HasExited; i++) await Task.Delay(100);
            try { if (!p.HasExited) p.Kill(true); } catch { }
        });
    }

    static void OnUi(Action a)
    {
        var f = Application.OpenForms.Count > 0 ? Application.OpenForms[0] : null;
        if (f != null && f.IsHandleCreated && !f.IsDisposed) { try { f.BeginInvoke(a); return; } catch { } }
        try { a(); } catch { }
    }

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
}

/// <summary>v6.55 — Escolha do monitor para a tela nativa (a qualidade é automática; janela vai pelo navegador interno).</summary>
internal sealed class NativeScreenPicker : ModernModal
{
    public Screen? Selected { get; private set; }
    public bool ShareAudio => _audio.Checked && _audio.Enabled;
    /// <summary>A pessoa escolheu transmitir uma janela (vai pelo jeito anterior, por enquanto).</summary>
    public bool WantsWindow { get; private set; }
    readonly CheckBox _audio = new() { Text = "Compartilhar o som do PC", AutoSize = true, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
    readonly List<Bitmap> _thumbs = new();

    public NativeScreenPicker(string limitText) : base("Compartilhar tela", "Qualidade automática: " + limitText, 640)
    {
        int y = 0;
        var screens = Screen.AllScreens;
        var flow = new FlowLayoutPanel { Location = new Point(0, y), Size = new Size(600, 190), AutoScroll = true, BackColor = ModernTheme.Bg, WrapContents = true };
        for (int i = 0; i < screens.Length; i++)
        {
            var sc = screens[i];
            var card = new Panel { Size = new Size(280, 176), Margin = new Padding(0, 0, 12, 12), BackColor = ModernTheme.Panel, Cursor = Cursors.Hand };
            var pic = new PictureBox { Location = new Point(10, 10), Size = new Size(260, 130), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black, Cursor = Cursors.Hand };
            try
            {
                var bmp = new Bitmap(sc.Bounds.Width, sc.Bounds.Height);
                using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(sc.Bounds.Location, Point.Empty, sc.Bounds.Size);
                var small = new Bitmap(bmp, new Size(260, Math.Max(1, 260 * sc.Bounds.Height / Math.Max(1, sc.Bounds.Width))));
                bmp.Dispose(); _thumbs.Add(small); pic.Image = small;
            }
            catch { }
            var lbl = new Label { Text = $"Monitor {i + 1}{(sc.Primary ? " (principal)" : "")} • {sc.Bounds.Width}×{sc.Bounds.Height}", Location = new Point(10, 146), Size = new Size(260, 22), ForeColor = ModernTheme.TextNormal, Font = ModernTheme.Semibold(9.5f), Cursor = Cursors.Hand };
            card.Controls.Add(pic); card.Controls.Add(lbl);
            void pick(object? _, EventArgs __) { Selected = sc; DialogResult = DialogResult.OK; Close(); }
            card.Click += pick; pic.Click += pick; lbl.Click += pick;
            flow.Controls.Add(card);
        }
        Body.Controls.Add(flow); y += 196;
        _audio.Font = ModernTheme.F(10f); _audio.ForeColor = ModernTheme.TextNormal; _audio.BackColor = ModernTheme.Bg;
        _audio.FlatAppearance.BorderColor = ModernTheme.Separator; _audio.FlatAppearance.CheckedBackColor = ModernTheme.Accent;
        _audio.Location = new Point(0, y);
        _audio.Enabled = ScreenAudioCapture.IsSupported;
        _audio.Checked = _audio.Enabled && AppSettings.Current.ShareScreenAudio;
        _audio.CheckedChanged += (_, _) => { AppSettings.Current.ShareScreenAudio = _audio.Checked; AppSettings.Save(AppSettings.Current); };
        Body.Controls.Add(_audio); y += 30;
        Body.Controls.Add(new Label
        {
            Text = "Clique no monitor para começar. Se o PC não aguentar, a transmissão baixa os quadros por segundo sozinha para não travar.",
            Location = new Point(0, y), Size = new Size(600, 36), ForeColor = ModernTheme.Muted, Font = ModernTheme.F(9f)
        });
        y += 40;
        SetBodyHeight(y);
        var win = AddFooterButton("Transmitir uma janela", ButtonKind.Secondary, DialogResult.None);
        win.Click += (_, _) => { WantsWindow = true; DialogResult = DialogResult.OK; Close(); };
        AddFooterButton("Cancelar", ButtonKind.Secondary, DialogResult.Cancel);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) foreach (var b in _thumbs) b.Dispose();
        base.Dispose(disposing);
    }
}
