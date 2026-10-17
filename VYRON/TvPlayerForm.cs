using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LibVLCSharp.WinForms;
using Vlc = LibVLCSharp.Shared;

namespace Vyron;

/// <summary>
/// v6.24 — Player da TV em tela cheia, num processo próprio ("VYRON.exe --tv-player").
/// Por que separado: (1) dá para TRANSMITIR a janela na sala de voz com o som só do filme (a captura de som pega o
/// programa da janela — se fosse o próprio VYRON, a voz da sala voltaria); (2) um vídeo com defeito que derrube o
/// LibVLC não fecha o VYRON. Recebe ordens do VYRON pela entrada padrão (JSON por linha) e responde pela saída.
/// O endereço do vídeo (com o login da lista) chega por aí, nunca pela linha de comando.
/// </summary>
internal sealed class TvPlayerForm : Form
{
    // ── comunicação com o VYRON ────────────────────────────────
    readonly StreamWriter _out = new(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
    readonly object _outLock = new();

    void Send(object o)
    {
        try { var line = JsonSerializer.Serialize(o); lock (_outLock) _out.WriteLine(line); } catch { }
    }

    void ReadLoop()
    {
        try
        {
            using var r = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
            string? line;
            while ((line = r.ReadLine()) != null)
            {
                JsonNode? n = null;
                try { n = JsonNode.Parse(line); } catch { }
                if (n != null) Ui(() => OnCommand(n));
            }
        }
        catch { }
        Ui(() => { _quitting = true; Close(); });   // o VYRON fechou
    }

    // ── motor ─────────────────────────────────────────────────
    Vlc.LibVLC? _vlc;
    Vlc.MediaPlayer? _mp;
    int _engineBoost = -1;
    string? _engineError;

    static string[] Options(int boost)
    {
        var o = new List<string> { "--no-video-title-show", "--no-snapshot-preview", "--no-osd" };
        // reforço de áudio: compressor (puxa as falas baixas para cima sem estourar as explosões) + ganho
        if (boost == 1) o.AddRange(new[] { "--audio-filter=compressor", "--compressor-rms-peak=0.2", "--compressor-attack=25", "--compressor-release=100", "--compressor-threshold=-24", "--compressor-ratio=4", "--compressor-knee=5", "--compressor-makeup-gain=12" });
        if (boost >= 2) o.AddRange(new[] { "--audio-filter=compressor", "--compressor-rms-peak=0.2", "--compressor-attack=20", "--compressor-release=120", "--compressor-threshold=-30", "--compressor-ratio=6", "--compressor-knee=6", "--compressor-makeup-gain=18" });
        return o.ToArray();
    }

    Vlc.MediaPlayer? Player()
    {
        if (_mp != null && _engineBoost == _boost) return _mp;
        var old = Detach(); Release(old.Mp, old.Lib);
        try
        {
            Vlc.Core.Initialize();
            _vlc = new Vlc.LibVLC(Options(_boost));
            _engineBoost = _boost;
        }
        catch (Exception ex) { _engineError = ex.Message; return null; }
        var mp = new Vlc.MediaPlayer(_vlc) { EnableHardwareDecoding = true, EnableMouseInput = false, EnableKeyInput = false };
        mp.Playing += (_, _) => Ui(OnPlaying);
        mp.Paused += (_, _) => Ui(() => { _play.Glyph = ModernTheme.Glyph.Play; Send(new { ev = "state", playing = false }); });
        mp.Stopped += (_, _) => Ui(() => _play.Glyph = ModernTheme.Glyph.Play);
        mp.EndReached += (_, _) => Ui(OnEnded);
        mp.EncounteredError += (_, _) => Ui(OnFailed);
        mp.Buffering += (_, e) =>
        {
            var c = e.Cache; var now = Environment.TickCount64;
            if (c < 100 && now - _lastBuffer < 250) return;
            _lastBuffer = now;
            Ui(() => OnBuffering(c));
        };
        _video.MediaPlayer = mp;
        _mp = mp;
        return mp;
    }

    /// <summary>Solta o player da janela (na thread da janela); <see cref="Release"/> para e libera (pode ser em outra thread).</summary>
    (Vlc.MediaPlayer? Mp, Vlc.LibVLC? Lib) Detach()
    {
        var mp = _mp; var vlc = _vlc; _mp = null; _vlc = null; _engineBoost = -1;
        try { _video.MediaPlayer = null; } catch { }
        return (mp, vlc);
    }

    static void Release(Vlc.MediaPlayer? mp, Vlc.LibVLC? vlc)
    {
        try { mp?.Stop(); } catch { }
        try { mp?.Dispose(); } catch { }
        try { vlc?.Dispose(); } catch { }
    }

    // ── v6.33: transmitir na sala — qualidade e som escolhidos aqui, por cima da TV ──
    readonly Panel _sharePanel = new() { Visible = false, BackColor = ModernTheme.Bg, Padding = new Padding(18) };
    readonly List<OptionCard> _shareCards = new();
    readonly ToggleSwitch _shareAudioSw = new();
    readonly ModernButton _shareGo = new("Transmitir", ButtonKind.Primary) { AutoSize = false, Height = 38 };
    readonly ModernButton _shareStop = new("Parar a transmissão", ButtonKind.Danger) { AutoSize = false, Height = 38 };
    readonly ModernButton _shareCancel = new("Cancelar", ButtonKind.Secondary) { AutoSize = false, Height = 38 };
    readonly Label _shareTitle = new() { AutoSize = false, ForeColor = ModernTheme.Text, BackColor = Color.Transparent };
    readonly Label _shareSub = new() { AutoSize = false, ForeColor = ModernTheme.Muted, BackColor = Color.Transparent };
    readonly Label _shareAudioLbl = new() { AutoSize = false, ForeColor = ModernTheme.TextNormal, BackColor = Color.Transparent, Text = "Transmitir o som da TV", TextAlign = ContentAlignment.MiddleLeft };
    string _shareQ = ScreenQuality.DefaultId;
    bool _shareAudio = true, _sharePanelBuilt;

    void BuildSharePanel()
    {
        if (_sharePanelBuilt) return;
        _sharePanelBuilt = true;
        int w = 460, x = 18, y = 16;
        _shareTitle.Font = ModernTheme.Bold(14f); _shareTitle.SetBounds(x, y, w - 36, 28); y += 30;
        _shareSub.Font = ModernTheme.F(9.5f); _shareSub.SetBounds(x, y, w - 36, 36); y += 42;
        _sharePanel.Controls.AddRange(new Control[] { _shareTitle, _shareSub });
        foreach (var q in ScreenQuality.All)
        {
            var card = new OptionCard(ModernTheme.Glyph.Screen, q.Label, q.Hint) { Width = w - 36, Height = 54, Location = new Point(x, y), Tag = q.Id };
            card.Click += (_, _) => { _shareQ = (string)card.Tag!; foreach (var c in _shareCards) c.Selected = ReferenceEquals(c, card); };
            _shareCards.Add(card); _sharePanel.Controls.Add(card); y += 60;
        }
        y += 4;
        _shareAudioSw.Location = new Point(x, y + 4); _shareAudioLbl.Font = ModernTheme.F(10.5f); _shareAudioLbl.SetBounds(x + 50, y, w - 90, 32);
        _shareAudioLbl.Click += (_, _) => _shareAudioSw.Checked = !_shareAudioSw.Checked;
        _sharePanel.Controls.AddRange(new Control[] { _shareAudioSw, _shareAudioLbl }); y += 44;
        _shareCancel.SetBounds(x, y, 110, 38); _shareStop.SetBounds(x + 118, y, 170, 38); _shareGo.SetBounds(w - 18 - 150, y, 150, 38);
        _sharePanel.Controls.AddRange(new Control[] { _shareCancel, _shareStop, _shareGo }); y += 38 + 18;
        _sharePanel.Size = new Size(w, y);
        _shareGo.Click += (_, _) =>
        {
            _shareAudio = _shareAudioSw.Checked;
            HideSharePanel();
            Send(new { ev = "share", hwnd = Handle.ToInt64(), quality = _shareQ, audio = _shareAudio });
        };
        _shareStop.Click += (_, _) => { HideSharePanel(); Send(new { ev = "stopShare" }); };
        _shareCancel.Click += (_, _) => HideSharePanel();
        _sharePanel.Paint += (_, e) => { using var p = new Pen(ModernTheme.Separator); e.Graphics.DrawRectangle(p, 0, 0, _sharePanel.Width - 1, _sharePanel.Height - 1); };
        _screen.Controls.Add(_sharePanel);
        _screen.Resize += (_, _) => CenterSharePanel();
    }

    void ShowSharePanel()
    {
        BuildSharePanel();
        _shareTitle.Text = _sharing ? "Transmitindo na sala" : "Transmitir na sala";
        _shareSub.Text = _sharing ? "Escolha outra qualidade e clique em \"Trocar\", ou pare a transmissão." : "Escolha a qualidade. Mais qualidade usa mais internet de quem transmite e de quem assiste.";
        _shareGo.Text = _sharing ? "Trocar" : "Transmitir";
        _shareStop.Visible = _sharing;
        foreach (var c in _shareCards) c.Selected = (string)c.Tag! == _shareQ;
        _shareAudioSw.Checked = _shareAudio;
        CenterSharePanel();
        _sharePanel.Visible = true; _sharePanel.BringToFront();
        ShowChrome();
        _shareGo.Focus();
    }

    void HideSharePanel() { if (_sharePanel.Visible) _sharePanel.Visible = false; }

    void CenterSharePanel()
    {
        if (!_sharePanelBuilt) return;
        int h = Math.Min(_sharePanel.Height, Math.Max(200, _screen.ClientSize.Height - 20));
        _sharePanel.Location = new Point(Math.Max(0, (_screen.ClientSize.Width - _sharePanel.Width) / 2), Math.Max(0, (_screen.ClientSize.Height - h) / 2));
    }

    // ── controles ──────────────────────────────────────────────
    readonly Panel _screen = new() { Dock = DockStyle.Fill, BackColor = Color.Black };
    readonly VideoView _video = new() { Dock = DockStyle.Fill, BackColor = Color.Black };
    readonly Label _overlay = new() { Dock = DockStyle.Fill, BackColor = Color.Black, ForeColor = ModernTheme.Interactive, TextAlign = ContentAlignment.MiddleCenter, AutoSize = false };
    readonly Panel _top = new() { Dock = DockStyle.Top, Height = 54, BackColor = ModernTheme.Bg };
    readonly Panel _bar = new() { Dock = DockStyle.Bottom, Height = 54, BackColor = ModernTheme.Bg };
    readonly Label _title = new() { AutoSize = false, ForeColor = ModernTheme.Text, BackColor = Color.Transparent, AutoEllipsis = true };
    readonly Label _epg = new() { AutoSize = false, ForeColor = ModernTheme.Muted, BackColor = Color.Transparent, AutoEllipsis = true };
    readonly ModernButton _share = new("Transmitir na sala", ButtonKind.Secondary) { Height = 34, AutoSize = false, Width = 170 };
    readonly IconButton _favBtn = new(ModernTheme.Glyph.Star, "Favorito", 36);
    readonly IconButton _play = new(ModernTheme.Glyph.Play, "Tocar / pausar (Espaço)", 38);
    readonly IconButton _prev = new("", "Canal anterior (PageUp)", 38);
    readonly IconButton _next = new("", "Próximo canal (PageDown)", 38);
    readonly Label _time = new() { AutoSize = false, ForeColor = ModernTheme.Muted, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleLeft };
    readonly TvSlider _seek = new() { Enabled = false };
    readonly IconButton _mute = new(ModernTheme.Glyph.Volume, "Sem som (M)", 38);
    readonly TvSlider _vol = new() { Live = true, Maximum = 200 };
    readonly Label _volText = new() { AutoSize = false, ForeColor = ModernTheme.Muted, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleLeft };
    readonly IconButton _opts = new(ModernTheme.Glyph.More, "Som, áudio, legendas e imagem", 38);
    readonly IconButton _full = new(ModernTheme.Glyph.BackToWindow, "Sair da tela cheia (Esc)", 38);
    readonly System.Windows.Forms.Timer _ui = new() { Interval = 400 };
    readonly System.Windows.Forms.Timer _retryTimer = new() { Interval = 2500 };

    // ── estado ─────────────────────────────────────────────────
    string _url = "", _kind = "live", _name = "";
    int _buffer = 1500, _volume = 100, _boost = 1, _retries;
    long _resumeAt, _lastBuffer, _lastMove;
    bool _started, _fullscreen, _quitting, _shown, _sharing;
    DateTime _playingSince;
    Rectangle _restoreBounds;
    Point _lastMouse;

    public TvPlayerForm()
    {
        Text = "VYRON TV";
        BackColor = Color.Black; ForeColor = ModernTheme.TextNormal; Font = ModernTheme.F(10f); KeyPreview = true;
        StartPosition = FormStartPosition.Manual; Size = new Size(1280, 760); MinimumSize = new Size(640, 400);
        ShowInTaskbar = true; Opacity = 0;   // aparece no primeiro "tocar"
        DarkWindow.Apply(this);

        _title.Font = ModernTheme.Semibold(12.5f); _epg.Font = ModernTheme.F(9.5f);
        _top.Controls.AddRange(new Control[] { _title, _epg, _share, _favBtn });
        _top.Resize += (_, _) => LayoutTop();
        _time.Font = ModernTheme.Semibold(9.5f); _volText.Font = ModernTheme.F(9f);
        _bar.Controls.AddRange(new Control[] { _play, _prev, _next, _time, _seek, _mute, _vol, _volText, _opts, _full });
        _bar.Resize += (_, _) => LayoutBar();
        _overlay.Font = ModernTheme.F(12f);
        _screen.Controls.Add(_video); _screen.Controls.Add(_overlay);
        Controls.Add(_screen); Controls.Add(_bar); Controls.Add(_top);
        ShowOverlay("Carregando…");

        _play.Click += (_, _) => TogglePause();
        _prev.Click += (_, _) => Send(new { ev = "zap", delta = -1 });
        _next.Click += (_, _) => Send(new { ev = "zap", delta = 1 });
        _favBtn.Click += (_, _) => Send(new { ev = "fav" });
        _share.Click += (_, _) => ShowSharePanel();   // v6.33: a qualidade aparece aqui, por cima da TV
        _mute.Click += (_, _) => ToggleMute();
        _vol.UserChanged += (_, _) => SetVolume((int)_vol.Value, save: false);
        _vol.MouseUp += (_, _) => Send(new { ev = "volume", v = _volume });
        _seek.UserChanged += (_, _) => { var mp = _mp; if (mp != null && _kind != "live") { var t = _seek.Value; Task.Run(() => { try { mp.Time = t; } catch { } }); } };
        _opts.Click += (_, _) => OptionsMenu().Show(_opts, new Point(0, -4), ToolStripDropDownDirection.AboveLeft);
        _full.Click += (_, _) => SetFullscreen(!_fullscreen);
        _video.DoubleClick += (_, _) => SetFullscreen(!_fullscreen);
        _overlay.DoubleClick += (_, _) => SetFullscreen(!_fullscreen);
        _video.Click += (_, _) => ShowChrome();
        _ui.Tick += (_, _) => Tick();
        _retryTimer.Tick += (_, _) => { _retryTimer.Stop(); if (_url.Length > 0 && !_quitting) Start(retry: true); };

        HandleCreated += (_, _) =>
        {
            Send(new { ev = "ready", hwnd = Handle.ToInt64() });
            new Thread(ReadLoop) { IsBackground = true, Name = "tv-ipc" }.Start();
            _ui.Start();
        };
    }

    void Ui(Action a)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(a); } catch { }
    }

    // ── ordens do VYRON ────────────────────────────────────────
    void OnCommand(JsonNode n)
    {
        switch ((string?)n["cmd"])
        {
            case "play":
                _url = (string?)n["url"] ?? ""; _kind = (string?)n["kind"] ?? "live"; _name = (string?)n["title"] ?? "";
                _buffer = Math.Clamp((int?)n["buffer"] ?? 1500, 300, 10_000);
                _volume = Math.Clamp((int?)n["volume"] ?? 100, 0, 200);
                _boost = Math.Clamp((int?)n["boost"] ?? 1, 0, 2);
                _title.Text = _name; Text = "VYRON TV — " + _name;
                _epg.Text = (string?)n["sub"] ?? "";
                SetFav((bool?)n["fav"] == true, (bool?)n["canFav"] != false);
                _prev.Visible = _next.Visible = _kind == "live";
                _seek.Enabled = _kind != "live"; _seek.Value = 0;
                _time.Text = _kind == "live" ? "AO VIVO" : ""; _time.ForeColor = _kind == "live" ? ModernTheme.Red : ModernTheme.Muted;
                _vol.Value = _volume; _volText.Text = _volume + "%";
                if ((string?)n["shareQ"] is string sq) _shareQ = ScreenQuality.Normalize(sq);
                if (n["shareAudio"] is JsonNode sa) _shareAudio = (bool?)sa != false;
                _resumeAt = 0;
                LayoutBar();
                if (!_shown)
                {
                    _shown = true;
                    var at = new Point((int?)n["x"] ?? 0, (int?)n["y"] ?? 0);
                    var scr = Screen.FromPoint(at).WorkingArea;
                    _restoreBounds = new Rectangle(scr.X + (scr.Width - 1280) / 2, scr.Y + (scr.Height - 760) / 2, Math.Min(1280, scr.Width), Math.Min(760, scr.Height));
                    Bounds = _restoreBounds;
                    SetFullscreen(true);
                    Opacity = 1;
                }
                if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                Activate();
                Start();
                break;
            case "epg": _epg.Text = (string?)n["text"] ?? ""; break;
            case "fav": SetFav((bool?)n["on"] == true, true); break;
            case "sharing":
                _sharing = (bool?)n["on"] == true; _share.Text = _sharing ? "● Transmitindo" : "Transmitir na sala";
                if (n["q"] is JsonNode q) _shareQ = (string?)q ?? _shareQ;
                HideSharePanel();
                break;
            case "shareMenu": if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal; Activate(); ShowSharePanel(); break;
            case "behind": TopMost = false; HideSharePanel(); break;   // a escolha da janela abre no VYRON: a TV sai da frente um pouco
            case "toast": Toast((string?)n["text"] ?? ""); break;
            case "front": if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal; if (_fullscreen) TopMost = true; Activate(); break;
            case "stop": { _url = ""; var mp = _mp; ShowOverlay(""); if (mp != null) Task.Run(() => { try { mp.Stop(); } catch { } }); break; }
            case "quit": _quitting = true; Close(); break;
        }
    }

    void SetFav(bool on, bool can)
    {
        _favBtn.Visible = can;
        _favBtn.Glyph = on ? ModernTheme.Glyph.StarFilled : ModernTheme.Glyph.Star;
        _favBtn.GlyphColor = on ? Color.Gold : null;
        _favBtn.SetTooltip(on ? "Tirar dos favoritos" : "Guardar nos favoritos");
    }

    System.Windows.Forms.Timer? _toastTimer;
    void Toast(string text)
    {
        if (text.Length == 0) return;
        var old = _epg.Text;
        _epg.Text = text; _epg.ForeColor = ModernTheme.AccentLight;
        ShowChrome();
        _toastTimer?.Dispose();
        _toastTimer = new System.Windows.Forms.Timer { Interval = 6000 };
        _toastTimer.Tick += (_, _) => { _toastTimer?.Stop(); if (_epg.Text == text) { _epg.Text = old; } _epg.ForeColor = ModernTheme.Muted; };
        _toastTimer.Start();
    }

    // ── tocar ──────────────────────────────────────────────────
    void Start(bool retry = false)
    {
        if (!Uri.TryCreate(_url, UriKind.Absolute, out var uri)) { ShowOverlay("Endereço do vídeo inválido."); return; }
        var mp = Player();
        if (mp == null) { ShowOverlay("O tocador de TV não abriu neste computador.\nReinstale o VYRON pela página de download." + (_engineError != null ? $"\n\n({_engineError})" : "")); return; }
        if (!retry) _retries = 0;
        _retryTimer.Stop();
        _started = false; _playingSince = DateTime.UtcNow;
        if (!retry) ShowOverlay("Carregando…");
        var vlc = _vlc!; var buffer = _buffer;
        Task.Run(() =>
        {
            try
            {
                using var media = new Vlc.Media(vlc, uri, $":network-caching={buffer}", ":http-reconnect");
                mp.Play(media);
            }
            catch (Exception ex) { Ui(() => ShowOverlay("Não deu para abrir: " + ex.Message)); }
        });
    }

    void OnPlaying()
    {
        _started = true;
        HideOverlay();
        _play.Glyph = ModernTheme.Glyph.Pause;
        Send(new { ev = "state", playing = true });
        var mp = _mp; if (mp == null) return;
        var vol = _volume; var resume = _resumeAt; _resumeAt = 0;
        Task.Run(() => { try { mp.Volume = vol; if (resume > 0) mp.Time = resume; } catch { } });
    }

    void OnBuffering(float cache)
    {
        if (_started || _url.Length == 0) return;
        if (cache < 100) ShowOverlay($"Carregando… {cache:0}%");
    }

    void OnFailed()
    {
        if (_url.Length == 0) return;
        if (_kind == "live" && _retries < 5)
        {
            _retries++;
            ShowOverlay($"O sinal caiu. Reconectando ({_retries}/5)…");
            _retryTimer.Stop(); _retryTimer.Start();
            return;
        }
        _play.Glyph = ModernTheme.Glyph.Play;
        ShowOverlay(_kind == "live"
            ? "Não deu para abrir este canal agora.\nEle pode estar fora do ar, ou a sua assinatura já está no limite de telas ao mesmo tempo."
            : "Não deu para abrir este vídeo agora.");
    }

    void OnEnded()
    {
        if (_kind == "live") { OnFailed(); return; }
        _play.Glyph = ModernTheme.Glyph.Play;
        ShowOverlay("Fim.");
    }

    void TogglePause()
    {
        var mp = _mp; if (mp == null || _url.Length == 0) return;
        var st = mp.State;
        if (st == Vlc.VLCState.Playing) Task.Run(() => { try { mp.SetPause(true); } catch { } });
        else if (st == Vlc.VLCState.Paused) Task.Run(() => { try { mp.SetPause(false); } catch { } });
        else Start();
    }

    void ToggleMute()
    {
        var mp = _mp; if (mp == null) return;
        var muted = !mp.Mute;
        Task.Run(() => { try { mp.Mute = muted; } catch { } });
        _mute.Glyph = muted ? ModernTheme.Glyph.Mute : ModernTheme.Glyph.Volume; _mute.Strike = muted;
    }

    void SetVolume(int v, bool save = true)
    {
        _volume = Math.Clamp(v, 0, 200);
        _vol.Value = _volume; _volText.Text = _volume + "%";
        var mp = _mp;
        if (mp != null) { var vv = _volume; Task.Run(() => { try { mp.Volume = vv; if (mp.Mute && vv > 0) mp.Mute = false; } catch { } }); }
        if (_mute.Strike && _volume > 0) { _mute.Strike = false; _mute.Glyph = ModernTheme.Glyph.Volume; }
        if (save) Send(new { ev = "volume", v = _volume });
    }

    void SetBoost(int level)
    {
        if (level == _boost) return;
        _boost = level;
        Send(new { ev = "boost", v = level });
        if (_url.Length == 0) return;
        // o reforço é do motor: recria e continua de onde estava
        long at = 0; try { if (_mp != null && _kind != "live") at = _mp.Time; } catch { }
        var url = _url;
        var old = Detach();
        Task.Run(() => Release(old.Mp, old.Lib)).ContinueWith(_ => Ui(() => { if (_url != url) return; Start(); _resumeAt = at; }));
    }

    void Tick()
    {
        var mp = _mp;
        if (mp != null && _started && _kind != "live")
        {
            long len = 0, t = 0;
            try { len = mp.Length; t = mp.Time; } catch { }
            if (len > 0)
            {
                _seek.Maximum = len;
                if (!_seek.Dragging) _seek.Value = Math.Max(0, t);
                _time.Text = $"{Fmt(_seek.Dragging ? _seek.Value : t)} / {Fmt(len)}";
            }
        }
        if (_retries > 0 && _started && DateTime.UtcNow - _playingSince > TimeSpan.FromSeconds(30)) _retries = 0;
        if (_fullscreen)
        {
            var p = Cursor.Position;
            if (p != _lastMouse) { _lastMouse = p; ShowChrome(); }
            else if (_bar.Visible && Environment.TickCount64 - _lastMove > 3000 && !_bar.Bounds.Contains(PointToClient(p)) && !_top.Bounds.Contains(PointToClient(p)) && !ContextOpen)
            { _bar.Visible = false; _top.Visible = false; }
        }
    }

    bool ContextOpen => _menu is { Visible: true };

    void ShowChrome()
    {
        _lastMove = Environment.TickCount64;
        if (!_bar.Visible) { _bar.Visible = true; _top.Visible = true; }
    }

    static string Fmt(long ms)
    {
        var t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }

    void ShowOverlay(string text) { _overlay.Text = text; _overlay.Visible = true; _overlay.BringToFront(); if (_sharePanel.Visible) _sharePanel.BringToFront(); }
    void HideOverlay() => _overlay.Visible = false;

    // ── menu: som, faixas, imagem ──────────────────────────────
    ContextMenuStrip? _menu;
    ContextMenuStrip OptionsMenu()
    {
        var m = ModernTheme.Menu(); m.MinimumSize = new Size(240, 0);
        _menu = m;
        var boost = new ToolStripMenuItem("Reforço de áudio") { Padding = new Padding(2, 5, 2, 5) };
        foreach (var (lvl, label) in new[] { (0, "Normal (como vem)"), (1, "Alto — falas e efeitos no mesmo volume"), (2, "Máximo — para filme muito baixo") })
        {
            var l = lvl;
            var it = ModernTheme.MakeItem(label, (_, _) => SetBoost(l));
            it.Checked = _boost == lvl;
            boost.DropDownItems.Add(it);
        }
        m.Items.Add(boost);
        var mp = _mp;
        if (mp != null && _started)
        {
            void tracks(string title, Vlc.Structures.TrackDescription[] list, int current, Action<int> set)
            {
                var root = new ToolStripMenuItem(title) { Padding = new Padding(2, 5, 2, 5) };
                foreach (var t in list)
                {
                    var id = t.Id;
                    var name = id < 0 ? "Desligado" : string.IsNullOrWhiteSpace(t.Name) ? $"Faixa {id}" : t.Name!;
                    var it = ModernTheme.MakeItem(name, (_, _) => set(id));
                    it.Checked = id == current;
                    root.DropDownItems.Add(it);
                }
                root.Enabled = root.DropDownItems.Count > 0;
                m.Items.Add(root);
            }
            try
            {
                tracks("Áudio (idioma)", mp.AudioTrackDescription, mp.AudioTrack, id => Task.Run(() => { try { mp.SetAudioTrack(id); } catch { } }));
                tracks("Legendas", mp.SpuDescription, mp.Spu, id => Task.Run(() => { try { mp.SetSpu(id); } catch { } }));
            }
            catch { }
            var ar = new ToolStripMenuItem("Proporção da imagem") { Padding = new Padding(2, 5, 2, 5) };
            foreach (var (val, label) in new[] { ("", "Automática"), ("16:9", "16:9"), ("4:3", "4:3"), ("fill", "Esticar na tela") })
            {
                var v = val;
                ar.DropDownItems.Add(ModernTheme.MakeItem(label, (_, _) =>
                {
                    var aspect = v == "fill" ? $"{Math.Max(1, _video.Width)}:{Math.Max(1, _video.Height)}" : v.Length == 0 ? null : v;
                    Task.Run(() => { try { mp.AspectRatio = aspect; } catch { } });
                }));
            }
            m.Items.Add(ar);
        }
        return m;
    }

    // ── janela ─────────────────────────────────────────────────
    void LayoutTop()
    {
        int w = _top.ClientSize.Width, right = w - 12;
        _favBtn.Location = new Point(right - 36, 9); if (_favBtn.Visible) right -= 42;
        _share.Location = new Point(right - _share.Width, 10); right -= _share.Width + 12;
        _title.SetBounds(18, 7, Math.Max(40, right - 26), 24);
        _epg.SetBounds(18, 31, Math.Max(40, right - 26), 18);
    }

    void LayoutBar()
    {
        int w = _bar.ClientSize.Width, y = (_bar.Height - 38) / 2, x = 10;
        _play.Location = new Point(x, y); x += 42;
        if (_prev.Visible) { _prev.Location = new Point(x, y); x += 40; _next.Location = new Point(x, y); x += 44; }
        _time.SetBounds(x, 0, 120, _bar.Height); x += 124;
        int right = w - 10;
        _full.Location = new Point(right - 38, y); right -= 42;
        _opts.Location = new Point(right - 38, y); right -= 46;
        _volText.SetBounds(right - 44, 0, 44, _bar.Height); right -= 46;
        _vol.SetBounds(right - 120, (_bar.Height - 20) / 2, 120, 20); right -= 124;
        _mute.Location = new Point(right - 38, y); right -= 48;
        _seek.SetBounds(x, (_bar.Height - 20) / 2, Math.Max(40, right - x), 20);
    }

    void SetFullscreen(bool on)
    {
        if (on == _fullscreen) return;
        if (on)
        {
            if (WindowState == FormWindowState.Normal) _restoreBounds = Bounds;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Normal;
            Bounds = Screen.FromRectangle(Bounds).Bounds;
            _fullscreen = true; TopMost = true;
            _full.Glyph = ModernTheme.Glyph.BackToWindow; _full.SetTooltip("Sair da tela cheia (Esc)");
            _lastMouse = Cursor.Position; ShowChrome();
        }
        else
        {
            _fullscreen = false; TopMost = false;
            FormBorderStyle = FormBorderStyle.Sizable;
            Bounds = _restoreBounds.Width > 0 ? _restoreBounds : new Rectangle(100, 100, 1280, 760);
            _bar.Visible = true; _top.Visible = true;
            _full.Glyph = ModernTheme.Glyph.FullScreen; _full.SetTooltip("Tela cheia (F)");
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Escape: if (_sharePanel.Visible) { HideSharePanel(); return true; } if (_fullscreen) SetFullscreen(false); return true;
            case Keys.F11: case Keys.F: case Keys.Enter: SetFullscreen(!_fullscreen); return true;
            case Keys.Space: if (_sharePanel.Visible) break; TogglePause(); return true;
            case Keys.M: ToggleMute(); return true;
            case Keys.Up: case Keys.Add: case Keys.Oemplus: SetVolume(_volume + 5); return true;
            case Keys.Down: case Keys.Subtract: case Keys.OemMinus: SetVolume(_volume - 5); return true;
            case Keys.PageUp: Send(new { ev = "zap", delta = -1 }); return true;
            case Keys.PageDown: Send(new { ev = "zap", delta = 1 }); return true;
            case Keys.Right: Seek(10_000); return true;
            case Keys.Left: Seek(-10_000); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    void Seek(long delta)
    {
        var mp = _mp; if (mp == null || _kind == "live") return;
        Task.Run(() => { try { var len = mp.Length; mp.Time = Math.Clamp(mp.Time + delta, 0, len > 0 ? len - 1000 : long.MaxValue); } catch { } });
        ShowChrome();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _ui.Stop(); _retryTimer.Stop();
        Send(new { ev = "closed" });
        Hide();
        // o vídeo para antes de a janela sumir (o LibVLC desenha nela até parar)
        var old = Detach();
        Task.Run(() => Release(old.Mp, old.Lib)).Wait(TimeSpan.FromSeconds(3));
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        Environment.Exit(0);   // processo próprio: sai de vez
    }

    /// <summary>Entrada do processo do player ("VYRON.exe --tv-player").</summary>
    public static void RunProcess()
    {
        Application.Run(new TvPlayerForm());
    }
}
