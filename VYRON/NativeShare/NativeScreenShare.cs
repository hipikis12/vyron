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
    /// <summary>v6.57: transmitindo só esta janela (0 = o monitor inteiro).</summary>
    public IntPtr Window { get; private set; }
    int _nativeMax = 1440;

    /// <summary>Entrou no ar (texto para mostrar).</summary>
    public event Action<string>? Live;
    /// <summary>Não começou (motivo) — quem chamou usa o jeito anterior.</summary>
    public event Action<string>? Failed;
    /// <summary>Estava no ar e acabou (null = você parou).</summary>
    public event Action<string?>? Ended;

    NativeScreenShare(int channelId, Action<string> status) { _channelId = channelId; _status = status; }

    static string LogPath => Path.Combine(ErrorReporter.LogDir, "tela-nativa-sala.log");

    /// <summary>v6.60: Windows 11 (lá a janela sai sem a borda amarela sem precisar recortar).</summary>
    public static bool Win11 => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);

    /// <summary>A tela nativa pode ser usada neste PC (Windows 10 2004+, 64 bits) e está ligada nas Configurações.</summary>
    public static bool Available =>
        Environment.Is64BitProcess && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041) && AppSettings.Current.ScreenEngine != "browser";

    /// <summary>
    /// Limite do plano para a tela nativa. Planos desligados ou o maior da lista ("1080p60") = o máximo do PC (resolução do
    /// monitor, 60 quadros/s). Senão, o "até" do plano (ex.: Grátis "720p60" = até 720p, 60 quadros/s).
    /// </summary>
    /// <param name="nativeMax">v6.58: limite do painel para o "máximo" (1080, 1440 ou 2160).</param>
    public static (int MaxHeight, int Fps) Caps(bool plansOn, string? maxQuality, int nativeMax = 1440)
    {
        if (nativeMax is not (1080 or 1440 or 2160)) nativeMax = 1440;
        if (!plansOn || string.IsNullOrEmpty(maxQuality) || maxQuality == "1080p60") return (nativeMax, 60);
        var m = System.Text.RegularExpressions.Regex.Match(maxQuality, @"^(\d{3,4})p(\d{2})$");
        if (!m.Success) return (720, 30);
        return (int.Parse(m.Groups[1].Value), Math.Clamp(int.Parse(m.Groups[2].Value), 15, 60));
    }

    /// <summary>Começa (depois de escolher o monitor). Só uma por vez.</summary>
    /// <param name="window">v6.57: só esta janela (o monitor dela escolhe a placa de vídeo).</param>
    public static NativeScreenShare Start(int channelId, Screen screen, bool audio, bool plansOn, string? maxQuality, Action<string> status, IntPtr window = default, int nativeMax = 1440)
    {
        Current?.Stop();
        var s = new NativeScreenShare(channelId, status) { Window = window, _nativeMax = nativeMax };
        Current = s;
        _ = s.RunAsync(screen, audio, plansOn, maxQuality);
        return s;
    }

    /// <summary>Saiu da sala de voz (ou fechou o app): a tela para junto.</summary>
    public static void StopCurrent() => Current?.Stop();

    void Log(string line)
    {
        lock (_log) { _log.Add($"{DateTime.Now:HH:mm:ss.fff} {line}"); if (_log.Count > 3000) _log.RemoveRange(0, 1000); }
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
            // v7.87: o passe da sala (pedido ao servidor, ida e volta pela internet) começa já, enquanto o PC é classificado e o
            // monitor é conferido — antes ele só era pedido depois disso e a tela demorava mais para aparecer para os outros.
            var startedAt = System.Diagnostics.Stopwatch.StartNew();
            var passTask = AskPass(_channelId);
            ShareAudio = audio;
            MonitorHandle = MonitorFromPoint(new POINT { X = screen.Bounds.Left + screen.Bounds.Width / 2, Y = screen.Bounds.Top + screen.Bounds.Height / 2 }, 2);
            int idx = -1;
            try { idx = GpuCapture.OutputIndexOf(screen.DeviceName); } catch { }
            if (idx < 0) idx = Array.IndexOf(Screen.AllScreens, screen);
            MonitorIndex = Math.Max(0, idx);
            var (maxH, fps) = Caps(plansOn, maxQuality, _nativeMax);
            // v7.17: PC fraco começa leve (720p/30 ou 540p/20, sem camada extra); PC forte vai até o limite do plano
            var tier = await Task.Run(() => PcTier.ForScreen(screen.DeviceName, AppSettings.Current.ScreenLight));
            if (tier.MaxHeight > 0) maxH = maxH > 0 ? Math.Min(maxH, tier.MaxHeight) : tier.MaxHeight;
            fps = Math.Min(fps, tier.Fps);
            int kbps = tier.Kbps;
            // v7.17.1: o processador JÁ está no limite (jogo pesado aberto) → começa em 30 quadros/s e o codificador no modo rápido
            bool hot = VoiceGuard.IsHot;
            if (hot) fps = Math.Min(fps, 30);
            int speed = tier.Level >= PcTier.Level.Fraco || hot ? (PcTier.HasHardwareEncoder() ? 33 : 0) : -1;
            Log($"PC: {tier.Label} ({tier.Why}) → começa em até {(maxH > 0 ? maxH + "p" : "o limite")} {fps} quadros/s" + (kbps > 0 ? $", {kbps / 1000.0:0.#} Mbps" : "") + (tier.LowLayer ? "" : ", sem camada extra") + (hot ? ", processador já no limite" : "") + (speed >= 0 ? $", codificador rápido ({speed})" : ""));
            if (tier.Level >= PcTier.Level.Fraco) _status($"{tier.Label}: transmitindo mais leve ({maxH}p, {fps} quadros/s) para não travar o jogo nem a voz.");
            Log($"--- início: {(Window != IntPtr.Zero ? "janela • " : "")}monitor {MonitorIndex} ({screen.DeviceName} {screen.Bounds.Width}×{screen.Bounds.Height}) • limite {(maxH > 0 ? maxH + "p" : "do PC")} {fps} fps • som {(audio ? "sim" : "não")} • cursor {(AppSettings.Current.ScreenShowCursor ? "sim" : "não")}");
            // 1) LiveKit nativo (conferido pelo SHA-256; baixa uma vez só)
            if (!NativeShareRuntime.Ready)
            {
                _status("Preparando a transmissão (uma vez só)…");
                var err = await NativeShareRuntime.EnsureAsync(_ => { });
                if (err != null) { Fail(err); return; }
            }
            if (_stopping) { Finish(); return; }
            // 2) passe da sala
            var (url, token, problem) = await passTask;
            Log($"tempo: passe da sala pronto em {startedAt.ElapsedMilliseconds} ms");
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
            Log($"tempo: processo da tela aberto em {startedAt.ElapsedMilliseconds} ms");
            _proc = p; _in = p.StandardInput; _in.AutoFlush = true;
            var reader = p.StandardOutput;
            new Thread(() => ReadLoop(p, reader)) { IsBackground = true, Name = "tela-nativa-sala" }.Start();
            await _in.WriteLineAsync(JsonSerializer.Serialize(new
            {
                url, token, ffi = NativeShareRuntime.DllPath, ffmpeg = StudioLive.FfmpegPath() ?? "",
                encoder = "mf-gpu", monitor = MonitorIndex, fps, kbps, maxHeight = maxH, maxWidth = 0, lowLayer = tier.LowLayer, speed,
                onResize = "fit", quality = "auto", cursor = AppSettings.Current.ScreenShowCursor, window = Window.ToInt64(),
                cropWindow = Window != IntPtr.Zero && AppSettings.Current.ScreenWindowCrop && !Win11   // v6.60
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
                    case "relief":   // v7.17.1: degrau da escada do processador no limite
                        { int lv = (int?)n["level"] ?? 0; ReliefLevel = lv; if (text.Contains("pausei")) Quality = "imagem pausada"; if (text.Length > 0) Log("escada: " + text); OnUi(() => ReliefChanged?.Invoke(lv, text)); }
                        break;
                    case "error": _lastError = text; Log("ERRO: " + text); break;
                    case "warn": Log("ATENÇÃO: " + text); break;
                    case "log": case "state":
                        Log(text);
                        { var m = System.Text.RegularExpressions.Regex.Match(text, @"^Ao vivo: (\d+)×(\d+) (\d+) fps"); if (m.Success) Quality = m.Groups[2].Value + "p" + m.Groups[3].Value; }   // v7.21: a qualidade de verdade agora
                        break;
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

    /// <summary>v7.17.1: escada do processador no limite — "down" (um degrau mais leve), "up" (volta um) ou "restore" (volta tudo).</summary>
    public void Relief(string dir)
    {
        if (!IsLive || _stopping) return;
        try { _in?.WriteLine(JsonSerializer.Serialize(new { t = "relief", dir })); } catch { }
    }
    /// <summary>v7.21: a qualidade que está saindo agora (ex.: "540p15") e o degrau da escada — vão nos relatórios.</summary>
    public string Quality { get; private set; } = "";
    public int ReliefLevel { get; private set; }

    /// <summary>v7.17.1: (degrau atual, o que mudou — vazio = nada a fazer).</summary>
    public event Action<int, string>? ReliefChanged;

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

/// <summary>v6.55 — Escolha do monitor (v6.57: ou de uma janela) para a tela nativa. A qualidade é automática.</summary>
internal sealed class NativeScreenPicker : ModernModal
{
    public Screen? Selected { get; private set; }
    /// <summary>v6.57: a janela escolhida (0 = um monitor).</summary>
    public IntPtr SelectedWindow { get; private set; }
    public bool ShareAudio => _audio.Checked && _audio.Enabled;
    readonly CheckBox _audio = new() { Text = "Compartilhar o som do PC", AutoSize = true, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
    readonly List<Bitmap> _thumbs = new();
    readonly ToolTip _tip = new();

    public NativeScreenPicker(string limitText) : base("Compartilhar tela", "Qualidade automática: " + limitText, 700)
    {
        int y = 0;
        // abas "Telas" / "Janelas"
        var tabScreens = new ModernButton("Telas", ButtonKind.Primary) { AutoSize = true, Height = 32, Location = new Point(0, y) };
        var tabWindows = new ModernButton("Janelas", ButtonKind.Secondary) { AutoSize = true, Height = 32, Location = new Point(92, y) };
        Body.Controls.Add(tabScreens); Body.Controls.Add(tabWindows);
        y += 42;
        // v6.80: duas miniaturas lado a lado (antes a barra de rolagem roubava o espaço e ficava uma embaixo da outra)
        // e altura para duas fileiras (menos em telas baixas)
        int gridH = Math.Clamp(Screen.FromPoint(Cursor.Position).WorkingArea.Height - 400, 210, 2 * (CardH + Gap));
        var screensFlow = new FlowLayoutPanel { Location = new Point(0, y), Size = new Size(GridW, gridH), AutoScroll = true, BackColor = ModernTheme.Bg, WrapContents = true };
        var windowsFlow = new FlowLayoutPanel { Location = new Point(0, y), Size = new Size(GridW, gridH), AutoScroll = true, BackColor = ModernTheme.Bg, WrapContents = true, Visible = false };
        void show(bool screens)
        {
            screensFlow.Visible = screens; windowsFlow.Visible = !screens;
            tabScreens.Kind = screens ? ButtonKind.Primary : ButtonKind.Secondary;
            tabWindows.Kind = screens ? ButtonKind.Secondary : ButtonKind.Primary;
        }
        tabScreens.Click += (_, _) => show(true);
        tabWindows.Click += (_, _) => show(false);

        var screens = Screen.AllScreens;
        for (int i = 0; i < screens.Length; i++)
        {
            var sc = screens[i];
            var (card, pic) = NewCard();
            try
            {
                var bmp = new Bitmap(sc.Bounds.Width, sc.Bounds.Height);
                using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(sc.Bounds.Location, Point.Empty, sc.Bounds.Size);
                var small = new Bitmap(bmp, new Size(ThumbW, Math.Max(1, ThumbW * sc.Bounds.Height / Math.Max(1, sc.Bounds.Width))));
                bmp.Dispose(); _thumbs.Add(small); pic.Image = small;
            }
            catch { }
            var lbl = new Label { Text = $"Monitor {i + 1}{(sc.Primary ? " (principal)" : "")} • {sc.Bounds.Width}×{sc.Bounds.Height}", Location = new Point(10, PicH + 16), Size = new Size(pic.Width, 22), AutoEllipsis = true, ForeColor = ModernTheme.TextNormal, Font = ModernTheme.Semibold(9.5f), Cursor = Cursors.Hand };
            card.Controls.Add(pic); card.Controls.Add(lbl);
            void pick(object? _, EventArgs __) { Selected = sc; DialogResult = DialogResult.OK; Close(); }
            card.Click += pick; pic.Click += pick; lbl.Click += pick;
            screensFlow.Controls.Add(card);
        }
        // v6.57: janelas abertas (a transmissão pega só a janela, mesmo com outra por cima)
        // v6.57: janelas abertas (a transmissão pega só a janela, mesmo com outra por cima). v6.58.1: com miniatura;
        // pastas/arquivos do Explorador e o Gerenciador de Tarefas ficam fora (para isso, transmita a tela inteira)
        foreach (var (hwnd, title) in Windows())
        {
            var (card, pic) = NewCard();
            try { var th = WindowThumb(hwnd) ?? WindowIcon(hwnd); if (th != null) { _thumbs.Add(th); pic.Image = th; if (th.Width < 100) pic.SizeMode = PictureBoxSizeMode.CenterImage; } } catch { }   // v6.80: ícone (minimizada) no meio, sem esticar
            var lbl = new Label { Text = title, Location = new Point(10, PicH + 16), Size = new Size(pic.Width, 22), ForeColor = ModernTheme.TextNormal, Font = ModernTheme.Semibold(9.5f), AutoEllipsis = true, Cursor = Cursors.Hand };
            card.Controls.Add(pic); card.Controls.Add(lbl);
            _tip.SetToolTip(lbl, title);   // v6.80: o título inteiro ao passar o mouse
            void pick(object? _, EventArgs __) { SelectedWindow = hwnd; Selected = Screen.FromHandle(hwnd); DialogResult = DialogResult.OK; Close(); }
            card.Click += pick; pic.Click += pick; lbl.Click += pick;
            windowsFlow.Controls.Add(card);
        }
        if (windowsFlow.Controls.Count == 0) windowsFlow.Controls.Add(new Label { Text = "Nenhuma janela aberta para transmitir.", AutoSize = true, ForeColor = ModernTheme.Muted });
        Body.Controls.Add(screensFlow); Body.Controls.Add(windowsFlow); y += gridH + 6;
        _audio.Font = ModernTheme.F(10f); _audio.ForeColor = ModernTheme.TextNormal; _audio.BackColor = ModernTheme.Bg;
        _audio.FlatAppearance.BorderColor = ModernTheme.Separator; _audio.FlatAppearance.CheckedBackColor = ModernTheme.Accent;
        _audio.Location = new Point(0, y);
        _audio.Enabled = ScreenAudioCapture.IsSupported;
        _audio.Checked = _audio.Enabled && AppSettings.Current.ShareScreenAudio;
        _audio.CheckedChanged += (_, _) => { AppSettings.Current.ShareScreenAudio = _audio.Checked; AppSettings.Save(AppSettings.Current); };
        Body.Controls.Add(_audio); y += 30;
        Body.Controls.Add(new Label
        {
            Text = "Clique no monitor ou na janela para começar. Janela: o som é só desse programa (minimizada, ela volta a aparecer). Se o PC não aguentar, a transmissão baixa os quadros por segundo sozinha para não travar.",
            Location = new Point(0, y), Size = new Size(GridW, 36), ForeColor = ModernTheme.Muted, Font = ModernTheme.F(9f)
        });
        y += 40;
        SetBodyHeight(y);
        AddFooterButton("Cancelar", ButtonKind.Secondary, DialogResult.Cancel);
    }

    // ── v6.80: grade de 2 colunas: a largura do cartão já desconta a barra de rolagem (que aparece com 3 ou mais) ──
    const int GridW = 660, Gap = 12;
    static readonly int CardW = (GridW - SystemInformation.VerticalScrollBarWidth - 4 - 2 * Gap) / 2;
    static int ThumbW => CardW - 20;
    static int PicH => ThumbW * 9 / 16;
    static int CardH => PicH + 46;
    static (Panel, PictureBox) NewCard()
    {
        var card = new Panel { Size = new Size(CardW, CardH), Margin = new Padding(0, 0, Gap, Gap), BackColor = ModernTheme.Panel, Cursor = Cursors.Hand };
        var pic = new PictureBox { Location = new Point(10, 10), Size = new Size(ThumbW, PicH), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black, Cursor = Cursors.Hand };
        // contorno ao passar o mouse (fica claro qual vai ser escolhida)
        void hover(bool on) => card.BackColor = on ? ModernTheme.Selected : ModernTheme.Panel;
        foreach (Control c in new Control[] { card, pic }) { c.MouseEnter += (_, _) => hover(true); c.MouseLeave += (_, _) => { if (!card.ClientRectangle.Contains(card.PointToClient(Cursor.Position))) hover(false); }; }
        card.ControlAdded += (_, e) => { if (e.Control is Label l) { l.MouseEnter += (_, _) => hover(true); l.MouseLeave += (_, _) => { if (!card.ClientRectangle.Contains(card.PointToClient(Cursor.Position))) hover(false); }; } };
        return (card, pic);
    }

    // ── janelas abertas: visíveis, com título, não ferramentas, não "fantasmas" (cloaked), não do próprio VYRON ──
    delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")] static extern IntPtr GetClassLongPtr(IntPtr hwnd, int index);

    /// <summary>v6.58.1: fora da lista (Explorador de arquivos/pastas e Gerenciador de Tarefas).</summary>
    static readonly HashSet<string> Hidden = new(StringComparer.OrdinalIgnoreCase) { "explorer", "Taskmgr" };

    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }

    /// <summary>Miniatura da janela (o Windows desenha a janela num bitmap, mesmo coberta). Minimizada: null (fica o ícone).</summary>
    static Bitmap? WindowThumb(IntPtr h)
    {
        if (IsIconic(h) || !GetWindowRect(h, out var r)) return null;
        int w = r.R - r.L, hh = r.B - r.T;
        if (w < 16 || hh < 16 || w > 10000 || hh > 10000) return null;
        using var full = new Bitmap(w, hh);
        using (var g = Graphics.FromImage(full))
        {
            var dc = g.GetHdc();
            bool ok;
            try { ok = PrintWindow(h, dc, 2 /* PW_RENDERFULLCONTENT */); } finally { g.ReleaseHdc(dc); }
            if (!ok) return null;
        }
        return new Bitmap(full, new Size(ThumbW, Math.Max(1, ThumbW * hh / w)));
    }

    /// <summary>v6.58.1: janela minimizada não tem imagem para capturar: volta a aparecer (sem roubar o foco).</summary>
    public static async Task RestoreIfMinimized(IntPtr h)
    {
        if (h == IntPtr.Zero || !IsIconic(h)) return;
        ShowWindow(h, 4 /* SW_SHOWNOACTIVATE */);
        await Task.Delay(600);   // o Windows desenha a janela de novo
    }

    static List<(IntPtr, string)> Windows()
    {
        var list = new List<(IntPtr, string)>();
        uint me = (uint)Environment.ProcessId;
        var names = new Dictionary<uint, string>();
        EnumWindows((h, _) =>
        {
            try
            {
                if (!IsWindowVisible(h) || GetWindow(h, 4 /* GW_OWNER */) != IntPtr.Zero) return true;
                long ex = GetWindowLongPtr(h, -20 /* GWL_EXSTYLE */).ToInt64();
                if ((ex & 0x80 /* WS_EX_TOOLWINDOW */) != 0) return true;
                if (DwmGetWindowAttribute(h, 14 /* DWMWA_CLOAKED */, out var cloaked, 4) == 0 && cloaked != 0) return true;
                GetWindowThreadProcessId(h, out var pid);
                if (pid == me) return true;
                if (!names.TryGetValue(pid, out var pname)) { try { pname = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; } catch { pname = ""; } names[pid] = pname; }
                if (Hidden.Contains(pname)) return true;   // pastas/arquivos e o Gerenciador de Tarefas
                int len = GetWindowTextLength(h); if (len <= 0) return true;
                var sb = new StringBuilder(len + 1); GetWindowText(h, sb, sb.Capacity);
                var t = sb.ToString().Trim();
                if (t.Length == 0 || t == "Program Manager") return true;
                list.Add((h, t));
            }
            catch { }
            return true;
        }, IntPtr.Zero);
        return list;
    }

    static Bitmap? WindowIcon(IntPtr h)
    {
        var hi = SendMessage(h, 0x7F /* WM_GETICON */, (IntPtr)1 /* ICON_BIG */, IntPtr.Zero);
        if (hi == IntPtr.Zero) hi = SendMessage(h, 0x7F, (IntPtr)2 /* ICON_SMALL2 */, IntPtr.Zero);
        if (hi == IntPtr.Zero) hi = GetClassLongPtr(h, -14 /* GCLP_HICON */);
        if (hi == IntPtr.Zero) return null;
        using var icon = Icon.FromHandle(hi);
        return icon.ToBitmap();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { foreach (var b in _thumbs) b.Dispose(); _tip.Dispose(); }
        base.Dispose(disposing);
    }
}
