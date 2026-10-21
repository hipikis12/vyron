using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Vyron.NativeShare;

/// <summary>
/// v6.44 — Laboratório da tela nativa (teste). Transmite o monitor na sala de voz atual (servidor próprio/LiveKit) SEM o
/// navegador interno: captura e H.264 pela placa de vídeo, enviados já codificados. Mostra, a cada segundo, o que está
/// saindo (quadros, Mbps), o que o LiveKit pede (taxa alvo, quadros-chave) e o uso do processador — para comparar com a
/// transmissão de hoje. Roda num processo separado ("VYRON.exe --native-share"): se algo nativo falhar, o VYRON continua.
/// Quem está na sala vê a tela como um participante "Nome (tela)".
/// </summary>
internal sealed class NativeShareLabForm : ModernModal
{
    public static NativeShareLabForm? Current { get; private set; }

    readonly int _channelId;
    readonly ModernCombo _encoder = new() { Width = 330 }, _monitor = new() { Width = 160 }, _fps = new() { Width = 90 }, _kbps = new() { Width = 120 },
        _onResize = new() { Width = 174 }, _quality = new() { Width = 160 };   // v6.50 (a opção "prioridade na placa" saiu na v6.53); v6.54 qualidade
    readonly Label _state = new() { AutoSize = false, Height = 22, ForeColor = ModernTheme.Text, Font = ModernTheme.Semibold(10.5f) };
    readonly Label _stats = new() { AutoSize = false, Height = 104, ForeColor = ModernTheme.TextNormal, Font = ModernTheme.F(10f) };
    readonly TextBox _log = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, Height = 150 };
    readonly ModernButton _start, _stop;
    readonly List<string> _logLines = new();
    readonly List<string> _statLines = new();
    Process? _proc;
    StreamWriter? _in;
    bool _closing;
    DateTime _startedAt;

    static string LogPath => Path.Combine(ErrorReporter.LogDir, "tela-nativa.log");

    NativeShareLabForm(int channelId, string channelName) : base("Laboratório: tela nativa (teste)", "Sala: " + channelName, 620)
    {
        _channelId = channelId;
        ShowInTaskbar = true;
        int y = 0;
        void Row(string label, Control c, int x, int w)
        {
            Body.Controls.Add(new Label { Text = label, AutoSize = false, Location = new Point(x, y), Size = new Size(w, 18), ForeColor = ModernTheme.Muted, Font = ModernTheme.Semibold(9f) });
            c.Location = new Point(x, y + 20); Body.Controls.Add(c);
        }
        Body.Controls.Add(new Label
        {
            Text = "Transmite o monitor sem o navegador interno: captura e H.264 pela placa de vídeo, enviados prontos para a sala. " +
                   "Quem está na sala vê \"(tela)\" ao lado do seu nome. É um teste — a transmissão normal continua igual.",
            AutoSize = false, Location = new Point(0, y), Size = new Size(580, 40), ForeColor = ModernTheme.Interactive, Font = ModernTheme.F(9.5f)
        });
        y += 48;
        foreach (var e in NativeShareProcess.Encoders(8000, 60)) _encoder.Items.Add(new Item(e.Id, e.Label));
        Row("Codificador", _encoder, 0, 330);
        for (int i = 0; i < Math.Max(1, Screen.AllScreens.Length); i++) _monitor.Items.Add(new Item(i.ToString(), "Monitor " + (i + 1)));
        Row("Monitor", _monitor, 342, 160);
        y += 58;
        foreach (var f in new[] { "60", "30" }) _fps.Items.Add(new Item(f, f + " fps"));
        Row("Quadros", _fps, 0, 90);
        foreach (var k in new[] { 4000, 6000, 8000, 12000, 16000 }) _kbps.Items.Add(new Item(k.ToString(), (k / 1000) + " Mbps"));
        Row("Taxa", _kbps, 102, 120);
        _onResize.Items.Add(new Item("fit", "Encaixar")); _onResize.Items.Add(new Item("reopen", "Refazer o codificador"));
        Row("Se a resolução mudar", _onResize, 234, 174);
        _quality.Items.Add(new Item("auto", "Automática")); _quality.Items.Add(new Item("fixed", "Fixa"));
        Row("Qualidade", _quality, 420, 160);
        y += 62;
        _state.Location = new Point(0, y); _state.Width = 580; Body.Controls.Add(_state); y += 24;
        _stats.Location = new Point(0, y); _stats.Width = 580; Body.Controls.Add(_stats); y += 108;
        _log.Location = new Point(0, y); _log.Width = 580; _log.BackColor = ModernTheme.InputDark; _log.ForeColor = ModernTheme.Muted; _log.Font = new Font("Consolas", 8.5f);
        Body.Controls.Add(_log); y += _log.Height;

        var s = AppSettings.Current;
        SelectId(_encoder, "mf-gpu");   // v6.48: começa pelo "direto na placa" (etapa 2b); com cópia e o FFmpeg ficam de reserva
        SelectId(_monitor, "0"); SelectId(_fps, "60"); SelectId(_kbps, "8000"); SelectId(_onResize, "fit"); SelectId(_quality, "auto");

        var save = AddFooterButton("Abrir o registro", ButtonKind.Secondary, DialogResult.None);
        save.Click += (_, _) => { SaveLog(); try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + LogPath + "\"") { UseShellExecute = true }); } catch { } };
        _stop = AddFooterButton("Parar", ButtonKind.Danger, DialogResult.None);
        _stop.Click += (_, _) => Stop();
        _start = AddFooterButton("Iniciar", ButtonKind.Primary, DialogResult.None);
        _start.Click += async (_, _) => await StartAsync();
        AcceptButton = null; CancelButton = null;
        SetBodyHeight(y);
        SetRunning(false);
        _state.Text = "Pronto para testar.";
        FormClosing += (_, _) => { _closing = true; Stop(); SaveLog(); };
        FormClosed += (_, _) => { if (ReferenceEquals(Current, this)) Current = null; };
    }

    /// <summary>Abre (ou traz para frente) o laboratório para a sala de voz atual.</summary>
    public static void Open(IWin32Window owner, int channelId, string channelName)
    {
        if (Current is { IsDisposed: false } f)
        {
            if (f._channelId == channelId) { f.Activate(); return; }
            f.Close();
        }
        Current = new NativeShareLabForm(channelId, channelName);
        Current.StartPosition = FormStartPosition.CenterScreen;
        Current.Show(owner);
    }

    /// <summary>Saiu da sala de voz: o teste para junto.</summary>
    public static void StopForVoiceLeave() { if (Current is { IsDisposed: false } f) { f.Stop(); f._state.Text = "Parado: você saiu da sala de voz."; } }

    sealed record Item(string Id, string Label) { public override string ToString() => Label; }
    static void SelectId(ModernCombo c, string id) { foreach (Item i in c.Items) if (i.Id == id) { c.SelectedItem = i; return; } if (c.Items.Count > 0) c.SelectedIndex = 0; }
    static string Sel(ModernCombo c) => (c.SelectedItem as Item)?.Id ?? "";

    /// <summary>Primeira sugestão pelo nome da placa de vídeo (o teste de verdade é o próprio FFmpeg abrir).</summary>
    static string GuessEncoder()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            foreach (var n in key?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                string d;
                try { using var k = key!.OpenSubKey(n); d = (k?.GetValue("DriverDesc") as string ?? "").ToLowerInvariant(); }
                catch { continue; }   // a subchave "Properties" não deixa ler
                if (d.Contains("nvidia")) return "nvenc";
                if (d.Contains("amd") || d.Contains("radeon")) return "amf";
            }
        }
        catch { }
        return "nvenc";
    }

    void SetRunning(bool on)
    {
        _start.Enabled = !on; _stop.Enabled = on;
        _encoder.Enabled = _monitor.Enabled = _fps.Enabled = _kbps.Enabled = _onResize.Enabled = _quality.Enabled = !on;
    }

    void AddLog(string line)
    {
        var l = $"{DateTime.Now:HH:mm:ss} {line}";
        _logLines.Add(l); if (_logLines.Count > 2000) _logLines.RemoveRange(0, 500);
        if (IsDisposed) return;
        _log.AppendText(l + Environment.NewLine);
        if (_log.TextLength > 60000) { _log.Text = string.Join(Environment.NewLine, _logLines.TakeLast(200)) + Environment.NewLine; _log.SelectionStart = _log.TextLength; _log.ScrollToCaret(); }
    }

    async Task StartAsync()
    {
        if (_proc != null) return;
        SetRunning(true); _start.Busy = true;
        try
        {
            AppSettings.Current.NativeLabEncoder = Sel(_encoder); AppSettings.Save(AppSettings.Current);
            // 1) FFmpeg (o mesmo do Estúdio)
            var ffmpeg = StudioLive.FfmpegPath();
            if (ffmpeg == null)
            {
                _state.Text = "Baixando o FFmpeg (uma vez só)…";
                using var studio = new StudioLive(_ => { });
                var err = await studio.Download(p => BeginInvoke(() => _state.Text = $"Baixando o FFmpeg… {p}%"));
                if (err != null) { Fail(err); return; }
                ffmpeg = StudioLive.FfmpegPath();
                if (ffmpeg == null) { Fail("O FFmpeg não ficou disponível."); return; }
            }
            // 2) LiveKit nativo (conferido pelo SHA-256)
            if (!NativeShareRuntime.Ready)
            {
                _state.Text = "Baixando o LiveKit nativo (uma vez só)…";
                var err = await NativeShareRuntime.EnsureAsync(p => BeginInvoke(() => _state.Text = $"Baixando o LiveKit nativo… {p}%"));
                if (err != null) { Fail(err); return; }
            }
            // 3) passe da sala (o servidor confere se você está nela e se a tela é liberada)
            _state.Text = "Pedindo o passe da sala…";
            var (url, token, problem) = await AskPass();
            if (problem != null) { Fail(problem); return; }
            // 4) processo da tela nativa
            var exe = Environment.ProcessPath ?? Application.ExecutablePath;
            var psi = new ProcessStartInfo(exe, "--native-share")
            {
                UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, CreateNoWindow = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = new UTF8Encoding(false),
                WorkingDirectory = AppContext.BaseDirectory
            };
            var p = Process.Start(psi) ?? throw new InvalidOperationException("O processo da tela nativa não abriu.");
            _proc = p; _in = p.StandardInput; _in.AutoFlush = true;
            _startedAt = DateTime.Now;
            _statLines.Add($"--- teste das {_startedAt:HH:mm:ss}: {Sel(_encoder)} monitor {Sel(_monitor)} {Sel(_fps)} fps {Sel(_kbps)} kbps • resolução {Sel(_onResize)} • qualidade {Sel(_quality)}");   // v6.45: cada teste com as suas medições
            AddLog($"--- início: {Sel(_encoder)} monitor {Sel(_monitor)} {Sel(_fps)} fps {Sel(_kbps)} kbps • resolução {Sel(_onResize)} • qualidade {Sel(_quality)} • VYRON {Application.ProductVersion} • LiveKit nativo {NativeShareRuntime.FfiVersion}");
            var reader = p.StandardOutput;
            new Thread(() => ReadLoop(p, reader)) { IsBackground = true, Name = "tela-nativa" }.Start();
            await _in.WriteLineAsync(JsonSerializer.Serialize(new
            {
                url, token, ffi = NativeShareRuntime.DllPath, ffmpeg, encoder = Sel(_encoder),
                monitor = int.TryParse(Sel(_monitor), out var m) ? m : 0, fps = int.TryParse(Sel(_fps), out var f) ? f : 60, kbps = int.TryParse(Sel(_kbps), out var k) ? k : 8000,
                onResize = Sel(_onResize), quality = Sel(_quality)
            }));
        }
        catch (Exception ex) { Fail(ex.Message); }
        finally { if (!IsDisposed) _start.Busy = false; }
    }

    async Task<(string Url, string Token, string? Problem)> AskPass()
    {
        try
        {
            using var http = NetFix.Client(TimeSpan.FromSeconds(15));
            using var req = new HttpRequestMessage(HttpMethod.Get, ClientSession.ServerUrl.TrimEnd('/') + $"/api/voice/channels/{_channelId}/native-screen");
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", ClientSession.Token);
            req.Headers.TryAddWithoutValidation("X-Vyron-Version", Application.ProductVersion);
            using var r = await http.SendAsync(req);
            var body = await r.Content.ReadAsStringAsync();
            if (!r.IsSuccessStatusCode)
                return ("", "", (int)r.StatusCode == 404 ? "O servidor ainda não tem a tela nativa (atualize o servidor para a v6.44)." : body.Length is > 0 and < 300 ? body.Trim('"') : $"O servidor respondeu {(int)r.StatusCode}.");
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
                Ui(() => OnMessage(n));
            }
        }
        catch { }
        Ui(() =>
        {
            if (!ReferenceEquals(_proc, p)) return;
            _proc = null; _in = null;
            SetRunning(false);
            AddLog("--- fim (" + (p.HasExited ? "código " + p.ExitCode : "fechado") + ")");
            SaveLog();
        });
    }

    void Ui(Action a) { try { if (!IsDisposed && IsHandleCreated) BeginInvoke(a); } catch { } }

    void OnMessage(JsonNode n)
    {
        switch ((string?)n["t"])
        {
            case "state": _state.Text = (string?)n["text"] ?? ""; AddLog((string?)n["text"] ?? ""); break;
            case "log": AddLog((string?)n["text"] ?? ""); break;
            case "error": _state.Text = "Erro — veja o registro abaixo."; AddLog("ERRO: " + (string?)n["text"]); break;
            case "warn": _state.Text = "Atenção: " + (string?)n["text"]; AddLog("ATENÇÃO: " + (string?)n["text"]); _statLines.Add("ATENÇÃO: " + (string?)n["text"]); break;   // v6.45
            case "stats":
                double? target = (double?)n["targetMbps"];
                string txt =
                    $"Saindo: {(int?)n["width"]}×{(int?)n["height"]} • {(double?)n["fps"]:0.#} quadros/s • {(double?)n["mbps"]:0.0#} Mbps" +
                    ((int?)n["qFps"] is int qf ? $" • qualidade automática: {qf}/{(int?)n["qTop"]} quadros/s" + ((int?)n["qDowns"] is int qd && qd > 0 ? $" (baixou {qd}x)" : "") : "") + "\n" +
                    $"O LiveKit pede: {(target is double t ? $"{t:0.0#} Mbps" : "—")}{((double?)n["targetFps"] is double tf ? $" a {tf:0} quadros/s" : "")}" +
                    ((double?)n["encMbps"] is double em ? $" • codificador em {em:0.0#} Mbps" : "") + ((long?)n["dropped"] is long dr && dr > 0 ? $" • {dr} quadros pulados" : "") + "\n" +
                    $"Quadros enviados {(long?)n["frames"]} • recusados {(long?)n["rejected"]} • quadros-chave {(long?)n["keys"]} (pedidos: {(long?)n["keyReq"]}{((long?)n["safetyKeys"] is long sk && sk > 0 ? $", segurança: {sk}" : "")}{((long?)n["keysSlowed"] is long ks && ks > 0 ? $", mais devagar por enxurrada: {ks}" : "")})\n" +
                    ((string?)n["encoder"] == "mf-gpu" ? $"Processador: {(double?)n["cpuSelf"]:0.#}% (sem FFmpeg) • entregues ao codificador {(double?)n["inFps"]:0.#}/s • conversão {(double?)n["convMs"]:0.##} ms" : $"Processador: FFmpeg {(double?)n["cpuFfmpeg"]:0.#}% • envio {(double?)n["cpuSelf"]:0.#}% (do total do PC)");
                _stats.Text = txt;
                _statLines.Add($"{(DateTime.Now - _startedAt).TotalSeconds:0} s | {n.ToJsonString()}");
                if (_statLines.Count > 20000) _statLines.RemoveRange(0, 5000);
                // v6.50: salva o registro a cada 15 s — se o PC travar, o que aconteceu até ali fica guardado
                if ((DateTime.Now - _lastAutoSave).TotalSeconds >= 15) { _lastAutoSave = DateTime.Now; SaveLog(); }
                break;
        }
    }

    void Fail(string text)
    {
        _state.Text = "Não deu: " + text.Split('\n')[0];
        AddLog("ERRO: " + text);
        SetRunning(_proc != null);
    }

    public void Stop()
    {
        var p = _proc;
        if (p == null) return;
        try { _in?.WriteLine("stop"); } catch { }
        _state.Text = "Parando…";
        _ = Task.Run(async () =>
        {
            for (int i = 0; i < 50 && !p.HasExited; i++) await Task.Delay(100);
            try { if (!p.HasExited) p.Kill(true); } catch { }
        });
        if (_closing) { _proc = null; _in = null; }
    }

    DateTime _lastAutoSave = DateTime.Now;

    void SaveLog()
    {
        try
        {
            Directory.CreateDirectory(ErrorReporter.LogDir);
            var sb = new StringBuilder();
            sb.AppendLine($"VYRON {Application.ProductVersion} — laboratório da tela nativa — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"Windows {Environment.OSVersion.Version} • {Environment.ProcessorCount} núcleos");
            foreach (var l in _logLines) sb.AppendLine(l);
            if (_statLines.Count > 0) { sb.AppendLine("--- medições (1 por segundo)"); foreach (var l in _statLines) sb.AppendLine(l); }
            File.WriteAllText(LogPath, sb.ToString(), new UTF8Encoding(false));
        }
        catch { }
    }
}
