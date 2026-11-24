using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Vyron;

/// <summary>
/// v6.26 — Estúdio do VYRON: grava (e transmite na sala) a tela com a câmera numa telinha, cenas, texto e mistura de áudio
/// (microfone + som do PC de tudo ou de um programa só). A montagem e o gravador rodam na página (Web/studio.html);
/// aqui ficam o som do PC (captura por programa), o arquivo no disco, a pasta, os atalhos de qualquer programa
/// (Ctrl+Shift+R/P/1/2/3) e o "Transmitir na sala". Uma janela para o app inteiro.
/// </summary>
internal sealed class StudioForm : Form
{
    const string PageHost = "studio.vyron.example";
    static StudioForm? _open;

    readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(17, 18, 22) };
    readonly Label _fallback = new() { Dock = DockStyle.Fill, Visible = false, ForeColor = ModernTheme.Interactive, BackColor = ModernTheme.Bg, TextAlign = ContentAlignment.MiddleCenter };
    ScreenAudioCapture? _pc;
    long _fileBytes;
    bool _recording, _closing, _hotkeys, _living;
    readonly StudioLive _live;   // v6.27: ao vivo (FFmpeg)
    readonly PhoneCamLink _phone;   // v6.30: câmera do celular (QR Code)
    ScreenInk? _ink;                 // v6.32: caneta na tela
    CountdownOverlay? _countdown;    // v6.32: contagem antes de gravar
    string? _pendingMarks;           // v6.32: capítulos da gravação (gravados ao fechar o arquivo)
    TikTokChatWindow? _tt;           // v6.61: chat da live do TikTok
    StudioChatSource? _twitch, _youtube, _kick;   // v7.48: chat da Twitch e do YouTube; v7.49: Kick
    StudioVoice? _voice;             // v6.61: voz que lê o chat

    /// <summary>Transmitir uma janela na sala de voz (janela, só o vídeo?). Devolve o aviso (null = começou).</summary>
    public static Func<IntPtr, bool, string?>? ShareHandler { get; set; }

    /// <param name="quick">v6.34: abre o cartão "Tela + câmera na sala" (vindo da sala de voz).</param>
    public static void Open(IWin32Window? owner, bool quick = false)
    {
        if (_open != null && !_open.IsDisposed)
        {
            if (_open.WindowState == FormWindowState.Minimized) _open.WindowState = FormWindowState.Normal;
            _open.Activate();
            if (quick) _open.Post(new { type = "quick" });
            return;
        }
        if (!StudioPack.Installed) { _ = InstallThenOpen(owner, quick); return; }   // v6.72: o Estúdio é baixado à parte
        _open = new StudioForm { _quick = quick };
        _open.Show();
    }

    static bool _installing;

    /// <summary>v6.72: pergunta (na primeira vez) e baixa o complemento do Estúdio; depois abre.</summary>
    static async Task InstallThenOpen(IWin32Window? owner, bool quick)
    {
        if (_installing) return;
        bool update = StudioPack.HadBefore || StudioPack.UsedBefore;
        if (!update && !StudioPack.LocalAvailable && !ModernDialog.Confirm(owner, "Estúdio",
                "O Estúdio (gravar a tela, ao vivo, chat do TikTok, voz, IA, personagem 3D e Cidade 3D) é um complemento do VYRON: " +
                "fica de fora para o VYRON ficar mais leve para quem não usa.\n\nQuer baixar agora? É pequeno (uns 2 MB) e fica neste PC.", "Baixar o Estúdio"))
            return;
        _installing = true;
        try
        {
            string? err;
            using (var dlg = new StudioPackDialog(update)) err = await dlg.Run(owner);
            if (err == null) Open(owner, quick);
            else if (err.Length > 0) ModernDialog.ShowError(owner, "Estúdio", err);
        }
        catch (Exception ex) { ErrorReporter.Capture("erro", "estudio:baixar", ex); ModernDialog.ShowError(owner, "Estúdio", "Não deu para baixar o Estúdio: " + ex.Message); }
        finally { _installing = false; }
    }

    bool _quick;
    StudioOutputForm? _out;   // v6.34: janela que mostra só o vídeo (é ela que vai para a sala)

    StudioForm()
    {
        Text = "Estúdio — VYRON";
        StartPosition = FormStartPosition.CenterScreen; Size = new Size(1400, 860); MinimumSize = new Size(1000, 640);
        BackColor = ModernTheme.Bg; ShowInTaskbar = true;
        DarkWindow.Apply(this);
        _fallback.Font = ModernTheme.F(11f);
        Controls.Add(_web); Controls.Add(_fallback);
        _live = new StudioLive(PostAny);
        _phone = new PhoneCamLink(PostAny);
        HandleCreated += async (_, _) => { RegisterHotkeys(); await InitAsync(); };
    }

    // ── página ─────────────────────────────────────────────────
    static string PageDir()
    {
        var dir = MessageView.WebDir();
        // v6.72: a página e os arquivos dela vêm do complemento do Estúdio (baixado à parte; conferido pelo SHA-256)
        var raw = StudioPack.ReadText("studio.html") ?? throw new InvalidOperationException("O Estúdio não está instalado. Feche e abra o Estúdio de novo para baixar.");
        var html = MessageView.Themed(raw);
        var path = Path.Combine(dir, "studio.html");
        try { if (!File.Exists(path) || File.ReadAllText(path, Encoding.UTF8) != html) File.WriteAllText(path, html, Encoding.UTF8); }
        catch (IOException) { }
        // o pacote 3D (three.js + three-vrm) e as peças da cidade 3D (Kenney, CC0), ao lado da página
        try { var v = StudioPack.FilePath("vendor3d.js"); if (v != null) SyncFile(v, Path.Combine(dir, "vendor3d.js")); } catch (IOException) { }
        // v7.46: e o jogo do chat (boom/: VYRON BOOM, edição TikTok)
        foreach (var folder in new[] { "city", "boom" })
        {
            try
            {
                var src = Path.Combine(StudioPack.Dir, folder);
                if (!Directory.Exists(src)) continue;
                var subDir = Path.GetFullPath(Path.Combine(dir, folder)) + Path.DirectorySeparatorChar;
                foreach (var f in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(src, f);
                    if (rel.Contains("..") || rel.Length > 200) continue;
                    var target = Path.GetFullPath(Path.Combine(subDir, rel));
                    if (!target.StartsWith(subDir, StringComparison.OrdinalIgnoreCase)) continue;
                    SyncFile(f, target);
                }
            }
            catch (IOException) { }
        }
        return dir;
    }

    /// <summary>Copia só quando mudou (o arquivo pode estar aberto pela página).</summary>
    static void SyncFile(string src, string dst)
    {
        var bytes = File.ReadAllBytes(src);
        if (File.Exists(dst) && new FileInfo(dst).Length == bytes.Length && File.ReadAllBytes(dst).AsSpan().SequenceEqual(bytes)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
        File.WriteAllBytes(dst, bytes);
    }

    async Task InitAsync()
    {
        try
        {
            var env = await MessageView.SharedEnvironment();
            await _web.EnsureCoreWebView2Async(env);
            if (_closing) return;
            var core = _web.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = Debugger.IsAttached;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.SetVirtualHostNameToFolderMapping(PageHost, PageDir(), CoreWebView2HostResourceAccessKind.Deny);
            core.PermissionRequested += (_, e) =>
            {
                bool ours = e.Uri.StartsWith($"https://{PageHost}/", StringComparison.OrdinalIgnoreCase);
                bool allowed = e.PermissionKind is CoreWebView2PermissionKind.Microphone or CoreWebView2PermissionKind.Camera or CoreWebView2PermissionKind.Autoplay;
                e.State = ours && allowed ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
                e.Handled = true;
            };
            core.NewWindowRequested += OnNewWindow;   // v6.34: só a janela de saída (o resto é bloqueado)
            core.NavigationStarting += (_, e) =>
            {
                if (e.Uri.StartsWith($"https://{PageHost}/", StringComparison.OrdinalIgnoreCase) || (_closing && e.Uri == "about:blank")) return;
                e.Cancel = true;
            };
            // v7.46: o jogo do chat abre num quadro (iframe) da própria página — só endereços do Estúdio
            core.FrameNavigationStarting += (_, e) =>
            {
                if (e.Uri.StartsWith($"https://{PageHost}/", StringComparison.OrdinalIgnoreCase) || e.Uri == "about:blank") return;
                e.Cancel = true;
            };
            core.WebMessageReceived += OnWebMessage;
            core.Navigate($"https://{PageHost}/studio.html");
        }
        catch (Exception ex)
        {
            ErrorReporter.Capture("erro", "estudio:abrir", ex);
            _web.Visible = false;
            _fallback.Text = "Não foi possível abrir o Estúdio.\n\n" + ex.Message;
            _fallback.Visible = true;
        }
    }

    /// <summary>Manda uma mensagem JSON para a página do Estúdio ({type: "...", ...}); só da thread da tela. Do que chega de volta, veja <see cref="OnWebMessage"/>.</summary>
    readonly StudioTikTokKey _ttk = new();   // v7.56
    void PostTtk(string? error = null, string? ok = null) => Post(new { type = "ttk", on = StudioTikTokKey.Enabled, logged = StudioTikTokKey.LoggedIn, open = _ttk.HasOpenStream, error = error ?? "", ok = ok ?? "" });
    void Post(object message)
    {
        try { _web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(message)); } catch { }
    }

    /// <summary>Post de qualquer thread (o ao vivo avisa de threads de fundo).</summary>
    void PostAny(object message)
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (InvokeRequired) { try { BeginInvoke(new Action(() => Post(message))); } catch { } }
        else Post(message);
    }

    async void OnLive(JsonNode d)
    {
        switch ((string?)d["type"])
        {
            case "destSave":
                {
                    var id = (string?)d["id"] ?? "";
                    var dest = StudioDestinations.Current.Dests.FirstOrDefault(x => x.Id == id); if (dest == null) return;
                    var server = ((string?)d["server"] ?? "").Trim();
                    if (server.Length > 0 && !(Uri.TryCreate(server, UriKind.Absolute, out var u) && (u.Scheme == "rtmp" || u.Scheme == "rtmps")))
                    { Post(new { type = "destError", id, error = "O endereço do servidor precisa começar com rtmp:// ou rtmps://" }); return; }
                    dest.Server = server.Length > 600 ? server[..600] : server;
                    var key = ((string?)d["key"] ?? "").Trim();
                    if (key.Length > 0) dest.Key = key.Length > 500 ? key[..500] : key;
                    if ((bool?)d["clearKey"] == true) dest.Key = "";
                    dest.Enabled = (bool?)d["enabled"] == true && dest.Key.Length > 0;
                    StudioDestinations.Save();
                    Post(new { type = "dests", items = StudioDestinations.ForPage() });
                    break;
                }
            case "destToggle":
                {
                    var dest = StudioDestinations.Current.Dests.FirstOrDefault(x => x.Id == (string?)d["id"]); if (dest == null) return;
                    dest.Enabled = (bool?)d["enabled"] == true && dest.Key.Length > 0;
                    StudioDestinations.Save();
                    Post(new { type = "dests", items = StudioDestinations.ForPage() });
                    break;
                }
            case "liveStart":
                {
                    var err = await _live.Start((bool?)d["h264"] == true, (int?)d["kbps"] ?? 4500, (int?)d["fps"] ?? 30);
                    if (err == "need-ffmpeg") Post(new { type = "liveNeedFfmpeg" });
                    else if (err != null) Post(new { type = "liveFailed", error = err });
                    else { _living = true; Post(new { type = "liveStarted", gen = _live.Gen }); }
                    break;
                }
            case "liveChunk":
                {
                    var b64 = (string?)d["d"];
                    if (!string.IsNullOrEmpty(b64)) try { _live.Push(Convert.FromBase64String(b64)); } catch { }
                    break;
                }
            case "liveStop": _living = false; _live.Stop(); break;
            case "ffmpegDownload":
                {
                    var err = await _live.Download(pct => PostAny(new { type = "ffmpegProgress", pct }));
                    Post(err == null ? new { type = "ffmpegReady", error = "" } : new { type = "ffmpegFailed", error = err });
                    break;
                }
            case "ffmpegPick":
                {
                    using var dlg = new OpenFileDialog { Title = "Escolha o ffmpeg.exe", Filter = "ffmpeg.exe|ffmpeg.exe", CheckFileExists = true };
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    StudioDestinations.Current.FfmpegPath = dlg.FileName; StudioDestinations.Current.Encoder = ""; StudioDestinations.Save();
                    Post(new { type = "ffmpegReady", error = "" });
                    break;
                }
        }
    }

    /// <summary>
    /// Tudo o que a página do Estúdio (studio.html) pede ao app chega aqui como {type: "...", ...}: gravar, ao vivo,
    /// chat (ttConnect/srcConnect), IA (ask, aiKey), voz (tts), arquivos (charPick, musicAdd…), configuração (save).
    /// A página nunca recebe de volta as chaves (IA, YouTube, ElevenLabs, Azure): elas ficam criptografadas (DPAPI) só aqui.
    /// O mapa completo das mensagens está em docs/ESTUDIO.md.
    /// </summary>
    async void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        JsonNode? d;
        try { d = JsonNode.Parse(e.WebMessageAsJson); } catch { return; }
        try
        {
            switch ((string?)d?["type"])
            {
                case "ready":
                    Post(new { type = "init", cfg = StudioSettings.Load(), logo = StudioSettings.Logo, folder = StudioSettings.Folder, pcAudio = ScreenAudioCapture.IsSupported, dests = StudioDestinations.ForPage(), ffmpeg = StudioLive.FfmpegPath() != null, quick = _quick, aiKey = StudioAI.HasKey, aiToday = StudioAI.Today(), ytKey = StudioYouTubeKey.HasKey });
                    _quick = false;
                    SendBgVideo();   // v6.61
                    SendFile("charModel", "charNoHandle", StudioSettings.CharModel, false);   // v6.62
                    SendCharAnims();   // v6.65
                    SendMusic();   // v6.75
                    if (StudioSettings.CityFolder.Length > 0) SendCityPieces();   // v6.67
                    break;
                case "bgPick": PickBgVideo(); break;
                case "bgClear": StudioSettings.BgVideo = ""; break;
                case "charPick": PickCharModel(); break;   // v6.62
                case "aiKey":   // v6.63: a chave só entra (criptografada); nunca volta para a página
                    {
                        var err = StudioAI.SaveKey((string?)d!["key"] ?? "");
                        Post(new { type = "aiKey", has = StudioAI.HasKey, error = err ?? "" });
                        break;
                    }
                case "ask":
                    {
                        int id = (int?)d!["id"] ?? 0;
                        StudioHost? host = null;
                        if (d["host"] is JsonObject h)
                        {
                            static string[] Arr(JsonNode? n) => n is JsonArray a ? a.Select(x => (string?)x ?? "").Take(6).ToArray() : Array.Empty<string>();
                            host = new StudioHost((string?)h["kind"] ?? "q", Arr(h["names"]), (string?)h["style"] ?? "normal", (string?)h["channel"] ?? "", (string?)h["extra"] ?? "",
                                (string?)h["topic"] ?? "", Arr(h["recent"]), (string?)h["what"] ?? "");
                        }
                        var (text, error, mood) = await StudioAI.Ask((string?)d["model"] ?? "", (string?)d["persona"] ?? "", (string?)d["name"] ?? "", (string?)d["q"] ?? "", (int?)d["daily"] ?? 300, host);
                        Post(new { type = "aiAnswer", id, text = text ?? "", error = error ?? "", emotion = mood, today = StudioAI.Today() });
                        break;
                    }
                case "charClear": StudioSettings.CharModel = ""; break;
                case "studioRemove":   // v6.72: tirar o complemento do Estúdio deste PC
                    if (ModernDialog.Confirm(this, "Tirar o Estúdio", "O Estúdio sai deste PC e fecha agora. Suas configurações, chaves e vídeos ficam; dá para baixar de novo quando quiser.", "Tirar o Estúdio", danger: true))
                    {
                        _removeOnClose = true;
                        Close();
                    }
                    break;
                case "giftIcon":   // v6.71: figurinha do presente (só dos servidores de imagem do TikTok; baixada aqui)
                    {
                        var url = (string?)d!["url"] ?? "";
                        if (!StudioGiftIcons.Allowed(url)) break;
                        var img = await StudioGiftIcons.Get(url);
                        if (img != null) Post(new { type = "giftIcon", url, data = Convert.ToBase64String(img) });
                        break;
                    }
                case "animAdd": AddCharAnims(); break;   // v6.65: movimentos .vrma
                case "musicAdd": AddMusic(); break;   // v6.75: músicas do PC
                case "musicRemove":
                    {
                        var name = (string?)d!["name"] ?? "";
                        StudioSettings.Music = name == "*" ? new List<string>() : StudioSettings.Music.Where(x => !string.Equals(Path.GetFileName(x), name, StringComparison.OrdinalIgnoreCase)).ToList();
                        SendMusic();
                        break;
                    }
                case "cityFolder":   // v6.67: Minhas peças (modelos .glb para a cidade)
                    {
                        using var dlg = new FolderBrowserDialog { Description = "Pasta com os seus modelos .glb para a cidade (prédios, veículos, enfeites)", UseDescriptionForTitle = true, ShowNewFolderButton = false };
                        var cur = StudioSettings.CityFolder; if (cur.Length > 0 && Directory.Exists(cur)) dlg.SelectedPath = cur;
                        if (dlg.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(dlg.SelectedPath)) break;
                        StudioSettings.CityFolder = dlg.SelectedPath;
                        SendCityPieces();
                        break;
                    }
                case "cityFolderClear": StudioSettings.CityFolder = ""; SendCityPieces(); break;
                case "animRemove":
                    {
                        var name = (string?)d!["name"] ?? "";
                        StudioSettings.CharAnims = StudioSettings.CharAnims.Where(x => !string.Equals(Path.GetFileName(x), name, StringComparison.OrdinalIgnoreCase)).ToList();
                        SendCharAnims();
                        break;
                    }
                case "voices": Post(new { type = "voices", items = StudioVoice.Voices() }); SendTtsInfo(); break;
                case "piperDownload":   // v6.66: o Piper só é baixado quando a pessoa pede
                    {
                        var err = await StudioPiper.Download(pct => PostAny(new { type = "piperProgress", pct }));
                        if (err != null) Post(new { type = "toast", text = err });
                        SendTtsInfo();
                        break;
                    }
                case "piperVoice":
                    {
                        using var dlg = new OpenFileDialog { Title = "Escolha a voz do Piper (.onnx — o .onnx.json precisa estar na mesma pasta)", Filter = "Voz do Piper (*.onnx)|*.onnx", CheckFileExists = true };
                        if (dlg.ShowDialog(this) != DialogResult.OK) break;
                        var err = StudioPiper.CheckVoice(dlg.FileName);
                        if (err != null) { Post(new { type = "toast", text = err }); break; }
                        StudioSettings.PiperVoice = dlg.FileName;
                        SendTtsInfo();
                        break;
                    }
                case "elevenKey":   // v6.69
                    {
                        var err = StudioEleven.Save((string?)d!["key"] ?? "");
                        if (err != null) Post(new { type = "toast", text = err });
                        SendTtsInfo();
                        break;
                    }
                case "elevenVoices":
                    {
                        var (list, err) = await StudioEleven.Voices();
                        Post(new { type = "elevenVoices", items = list ?? Array.Empty<object>(), error = err ?? "" });
                        break;
                    }
                case "azureKey":
                    {
                        var err = StudioAzureTts.Save((string?)d!["key"] ?? "", (string?)d["region"] ?? "");
                        if (err != null) Post(new { type = "toast", text = err });
                        SendTtsInfo();
                        break;
                    }
                case "tts":
                    {
                        int id = (int?)d!["id"] ?? 0;
                        _voice ??= new StudioVoice((vid, wav, warn) => PostAny(new { type = "ttsAudio", id = vid, wav = wav == null ? "" : Convert.ToBase64String(wav), warn = warn ?? "", elevenToday = StudioEleven.Today() }));
                        // v6.66: motor da voz; o caminho da voz do Piper fica só aqui (a página não manda caminho de arquivo)
                        var engine = (string?)d["engine"] ?? "windows";
                        var extra = engine == "piper" ? StudioSettings.PiperVoice : engine == "azure" ? (string?)d["azureVoice"] ?? "" :
                            engine == "eleven" ? $"{(string?)d["elevenVoice"] ?? ""}|{(string?)d["elevenModel"] ?? ""}|{(int?)d["elevenDaily"] ?? 20000}" : "";   // v6.69
                        if (!_voice.Speak(id, (string?)d["text"] ?? "", (string?)d["voice"] ?? "", (int?)d["rate"] ?? 0, engine, extra)) Post(new { type = "ttsAudio", id, wav = "", warn = "" });
                        break;
                    }
                case "ttConnect": TikTokConnect((string?)d!["user"]); break;
                // v7.56: chave do TikTok LIVE pelo login (opcional, desligado por padrão); token e chave nunca vão para a página
                case "ttkInfo": PostTtk(); break;
                case "ttkEnable": StudioTikTokKey.SetEnabled((bool?)d!["on"] == true); PostTtk(); break;
                case "ttkLogout": StudioTikTokKey.Logout(); PostTtk(); break;
                case "ttkLogin": { var err = await _ttk.LoginAsync(); PostTtk(err); break; }
                case "ttkCats": { var (items, err) = await _ttk.CategoriesAsync((string?)d!["q"] ?? ""); Post(new { type = "ttkCats", items = items.Select(x => new { id = x.Id, name = x.Name }).ToArray(), error = err ?? "" }); if (err != null && !StudioTikTokKey.LoggedIn) PostTtk(); break; }
                case "ttkStart":
                    {
                        var (srv, key, err) = await _ttk.StartAsync((string?)d!["title"] ?? "", (string?)d["category"] ?? "");
                        if (err == null)
                        {
                            var dest = StudioDestinations.Current.Dests.First(x => x.Id == "tiktok");
                            dest.Server = srv!; dest.Key = key!; dest.Enabled = true; StudioDestinations.Save();
                            Post(new { type = "dests", items = StudioDestinations.ForPage() });
                        }
                        PostTtk(err, err == null ? "Chave nova pronta e o destino TikTok já está marcado." : null);
                        break;
                    }
                case "ttkEnd": await _ttk.EndAsync(); break;
                // v7.48: chat de outras plataformas
                case "srcConnect": SourceConnect((string?)d!["src"] ?? "", (string?)d["input"]); break;
                case "srcDisconnect": SourceStop((string?)d!["src"] ?? ""); break;
                case "ytKey":   // a chave só entra (criptografada); nunca volta para a página
                    {
                        var err = StudioYouTubeKey.SaveKey((string?)d!["key"] ?? "");
                        Post(new { type = "ytKey", has = StudioYouTubeKey.HasKey, error = err ?? "" });
                        break;
                    }
                case "srcLog":
                    if (File.Exists(StudioChatSource.LogPath)) try { Process.Start(new ProcessStartInfo("notepad.exe", $"\"{StudioChatSource.LogPath}\"") { UseShellExecute = true }); } catch { }
                    else Post(new { type = "toast", text = "Ainda não há registro do chat da Twitch/YouTube neste computador." });
                    break;
                case "ttDisconnect": try { _tt?.Close(); } catch { } break;
                case "ttWindow":
                    if (_tt != null && !_tt.IsDisposed) { if (_tt.WindowState == FormWindowState.Minimized) _tt.WindowState = FormWindowState.Normal; _tt.Activate(); }
                    break;
                case "ttLog":
                    if (File.Exists(TikTokChatWindow.LogPath)) try { Process.Start(new ProcessStartInfo("notepad.exe", $"\"{TikTokChatWindow.LogPath}\"") { UseShellExecute = true }); } catch { }
                    else Post(new { type = "toast", text = "Ainda não há registro do chat do TikTok neste computador." });
                    break;
                case "destSave": case "destToggle": case "liveStart": case "liveChunk": case "liveStop": case "ffmpegDownload": case "ffmpegPick":
                    OnLive(d!); break;
                case "living": _living = (bool?)d!["on"] == true; UpdateTitle(); break;
                case "trackCursor": TrackCursor(d!); break;
                case "screenPicked": ScreenAudioSources.HideShareBarSoon(); break;   // v6.35: sem a barrinha "Parar compartilhamento / Ocultar"
                case "liveLog":
                    if (File.Exists(StudioLive.LogPath)) try { Process.Start(new ProcessStartInfo("notepad.exe", $"\"{StudioLive.LogPath}\"") { UseShellExecute = true }); } catch { }
                    else Post(new { type = "toast", text = "Ainda não há registro: o ao vivo não caiu neste computador." });
                    break;
                case "inkStart": Ink().Start(); break;
                case "inkStop": _ink?.Stop(); break;
                case "inkClear": _ink?.Clear(); break;
                case "inkCfg":
                    {
                        var ink = Ink();
                        ink.CurrentColor = ScreenInk.Colors[Math.Clamp((int?)d!["color"] ?? 0, 0, ScreenInk.Colors.Length - 1)].Color;
                        ink.SizeLevel = Math.Clamp((int?)d["size"] ?? 1, 0, 2);
                        ink.KeepOnExit = (bool?)d["keep"] == true;
                        break;
                    }
                case "countdown":
                    {
                        int n = (int?)d!["n"] ?? 0;
                        if (n <= 0) _countdown?.HideNow();
                        else (_countdown ??= new CountdownOverlay()).ShowNumber(n, (string?)d["label"] ?? "");
                        break;
                    }
                case "marks": SaveMarks((string?)d!["kind"], (string?)d["text"]); break;
                case "phoneStart": await _phone.StartAsync(); break;
                case "phoneStop": _phone.Stop(); break;
                case "phoneAnswer": await _phone.AnswerAsync((int?)d!["seq"] ?? 0, (string?)d!["sdp"] ?? ""); break;
                case "phoneState": _phone.SetConnected((bool?)d!["connected"] == true); break;
                case "save": StudioSettings.Save(d!["cfg"]?.ToJsonString() ?? "{}"); break;
                case "programs": Post(new { type = "programs", items = Programs() }); break;
                case "pcAudio": StartPcAudio(d!); break;
                case "recStart": OpenFile((string?)d!["ext"] == "mp4" ? "mp4" : "webm", (d!["extras"] as JsonArray)?.Select(x => (string?)x ?? "").ToArray() ?? Array.Empty<string>()); break;
                case "recChunk": WriteChunk((int?)d!["f"] ?? 0, (string?)d!["d"]); break;
                case "logo": StudioSettings.Logo = (string?)d!["data"] ?? ""; break;
                case "needBlur": { var ok = await WebVendor.EnsureBlurAsync(); Post(new { type = "blurReady", ok }); break; }
                case "recStop": CloseFile(true); break;
                case "recAbort": CloseFile(false); break;
                case "recording": _recording = (bool?)d!["on"] == true; UpdateTitle(); break;
                case "chooseFolder": ChooseFolder(); break;
                case "openFolder": try { Directory.CreateDirectory(StudioSettings.Folder); Process.Start(new ProcessStartInfo("explorer.exe", $"\"{StudioSettings.Folder}\"") { UseShellExecute = true }); } catch { } break;
                case "shareRoom":
                    {
                        bool video = (string?)d!["mode"] != "window";
                        IntPtr target = Handle;
                        if (video)
                        {
                            if (_out == null || _out.IsDisposed) { Post(new { type = "toast", text = "A janela de saída não abriu. Tente de novo." }); break; }
                            if (_out.WindowState == FormWindowState.Minimized) _out.WindowState = FormWindowState.Normal;
                            target = _out.Handle;
                        }
                        var msg = ShareHandler?.Invoke(target, video) ?? "Abra o VYRON e entre numa sala de voz para transmitir.";
                        Post(new { type = "toast", text = msg ?? (video
                            ? "Transmitindo só o vídeo na sala. Pode deixar a janela \"Saída\" atrás do Estúdio — só não minimize."
                            : "Transmitindo a janela inteira do Estúdio na sala.") });
                        Activate();
                        break;
                    }
            }
        }
        catch (Exception ex) { ErrorReporter.Crumb("estudio", "mensagem: " + ex.Message); }
    }

    // ── v6.61: vídeo de fundo (o arquivo vai para a página só para leitura, sem copiar) ──
    void PickBgVideo()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Escolha o vídeo de fundo",
            Filter = "Vídeos (MP4, WebM, MOV, MKV)|*.mp4;*.m4v;*.webm;*.mov;*.mkv|Todos os arquivos|*.*",
            CheckFileExists = true,
        };
        try { var cur = StudioSettings.BgVideo; if (cur.Length > 0 && Directory.Exists(Path.GetDirectoryName(cur))) dlg.InitialDirectory = Path.GetDirectoryName(cur); } catch { }
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        StudioSettings.BgVideo = dlg.FileName;
        SendBgVideo(true);
    }

    void SendBgVideo(bool picked = false) => SendFile("bgVideo", "bgNoHandle", StudioSettings.BgVideo, picked);

    // ── v6.62: personagem 3D (arquivo .vrm do VRoid Studio) ──
    void PickCharModel()
    {
        using var dlg = new OpenFileDialog { Title = "Escolha o personagem (.vrm ou mascote .glb — o .vrma é movimento, vai em \"Adicionar movimentos\")", Filter = "Personagem (*.vrm;*.glb)|*.vrm;*.glb|VRM (*.vrm)|*.vrm|Mascote 3D (*.glb)|*.glb", CheckFileExists = true };
        try { var cur = StudioSettings.CharModel; if (cur.Length > 0 && Directory.Exists(Path.GetDirectoryName(cur))) dlg.InitialDirectory = Path.GetDirectoryName(cur); } catch { }
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        StudioSettings.CharModel = dlg.FileName;
        SendFile("charModel", "charNoHandle", dlg.FileName, true);
    }

    // ── v6.67: Minhas peças — os .glb e as texturas da pasta (só leitura; até 80 modelos e 60 imagens, 25 MB cada) ──
    void SendCityPieces()
    {
        var core = _web.CoreWebView2;
        if (core == null || !core.Source.StartsWith($"https://{PageHost}/", StringComparison.OrdinalIgnoreCase)) return;
        var dir = StudioSettings.CityFolder;
        var names = new List<string>(); var handles = new List<object>(); int skipped = 0;
        if (dir.Length > 0 && Directory.Exists(dir))
        {
            int glb = 0, img = 0; long total = 0;
            var opts = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 5, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint };
            foreach (var f in Directory.EnumerateFiles(dir, "*", opts).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                var ext = Path.GetExtension(f).ToLowerInvariant();
                bool isGlb = ext == ".glb", isImg = ext is ".png" or ".jpg" or ".jpeg" or ".webp";
                if (!isGlb && !isImg) continue;
                long len; try { len = new FileInfo(f).Length; } catch { continue; }
                if (len > 25 * 1024 * 1024 || (isGlb && glb >= 80) || (isImg && img >= 60) || total + len > 300L * 1024 * 1024) { skipped++; continue; }
                try { handles.Add(core.Environment.CreateWebFileSystemFileHandle(f, CoreWebView2FileSystemHandlePermission.ReadOnly)); }
                catch { skipped++; continue; }
                names.Add(Path.GetRelativePath(dir, f).Replace('\\', '/'));
                total += len; if (isGlb) glb++; else img++;
            }
        }
        var folder = dir.Length > 0 && Directory.Exists(dir) ? Path.GetFileName(dir.TrimEnd('\\', '/')) : "";
        try { core.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "cityPieces", folder, names, skipped }), handles); }
        catch (Exception ex) { ErrorReporter.Crumb("estudio", "minhas peças: " + ex.Message); }
    }

    // ── v6.66: o que a página mostra sobre os motores de voz (nunca a chave) ──
    void SendTtsInfo()
    {
        var v = StudioSettings.PiperVoice;
        Post(new
        {
            type = "ttsInfo",
            piper = new { installed = StudioPiper.Installed, voice = v.Length > 0 && File.Exists(v) ? Path.GetFileNameWithoutExtension(v) : "" },
            azure = new { hasKey = StudioAzureTts.HasKey, region = StudioAzureTts.Region },
            eleven = new { hasKey = StudioEleven.HasKey, today = StudioEleven.Today() },   // v6.69
        });
    }

    // ── v6.65: movimentos prontos (.vrma) ──
    void AddCharAnims()
    {
        using var dlg = new OpenFileDialog { Title = "Escolha os movimentos (.vrma)", Filter = "Movimentos VRM (*.vrma)|*.vrma", CheckFileExists = true, Multiselect = true };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var list = StudioSettings.CharAnims;
        foreach (var f in dlg.FileNames)
            if (!list.Any(x => string.Equals(Path.GetFileName(x), Path.GetFileName(f), StringComparison.OrdinalIgnoreCase))) list.Add(f);
        if (list.Count > 16) { list = list.Take(16).ToList(); Post(new { type = "toast", text = "No máximo 16 movimentos." }); }
        StudioSettings.CharAnims = list;
        SendCharAnims();
    }

    void SendCharAnims()
    {
        var core = _web.CoreWebView2;
        if (core == null || !core.Source.StartsWith($"https://{PageHost}/", StringComparison.OrdinalIgnoreCase)) return;
        var names = new List<string>(); var missing = new List<string>(); var handles = new List<object>();
        foreach (var p in StudioSettings.CharAnims)
        {
            if (!File.Exists(p)) { missing.Add(Path.GetFileName(p)); continue; }
            try { handles.Add(core.Environment.CreateWebFileSystemFileHandle(p, CoreWebView2FileSystemHandlePermission.ReadOnly)); names.Add(Path.GetFileName(p)); }
            catch (Exception ex) { ErrorReporter.Crumb("estudio", "movimento: " + ex.Message); missing.Add(Path.GetFileName(p)); }
        }
        try { core.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "charAnims", names, missing }), handles); }
        catch (Exception ex) { ErrorReporter.Crumb("estudio", "movimentos: " + ex.Message); }
    }

    // ── v6.75: música de fundo (arquivos do PC, entregues só para leitura; a lista fica salva) ──
    const int MaxMusic = 200;
    void AddMusic()
    {
        using var dlg = new OpenFileDialog { Title = "Escolha as músicas", Filter = "Músicas (*.mp3;*.m4a;*.aac;*.ogg;*.opus;*.wav;*.flac;*.webm)|*.mp3;*.m4a;*.aac;*.ogg;*.opus;*.wav;*.flac;*.webm", CheckFileExists = true, Multiselect = true };
        try { var cur = StudioSettings.Music.LastOrDefault(); if (cur != null && Directory.Exists(Path.GetDirectoryName(cur))) dlg.InitialDirectory = Path.GetDirectoryName(cur); } catch { }
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var list = StudioSettings.Music;
        foreach (var f in dlg.FileNames)
            if (!list.Any(x => string.Equals(Path.GetFileName(x), Path.GetFileName(f), StringComparison.OrdinalIgnoreCase))) list.Add(f);
        if (list.Count > MaxMusic) { list = list.Take(MaxMusic).ToList(); Post(new { type = "toast", text = $"No máximo {MaxMusic} músicas." }); }
        StudioSettings.Music = list;
        SendMusic(true);
    }

    void SendMusic(bool added = false)
    {
        var core = _web.CoreWebView2;
        if (core == null || !core.Source.StartsWith($"https://{PageHost}/", StringComparison.OrdinalIgnoreCase)) return;
        var names = new List<string>(); var missing = new List<string>(); var handles = new List<object>();
        foreach (var p in StudioSettings.Music)
        {
            if (!File.Exists(p)) { missing.Add(Path.GetFileName(p)); continue; }
            try { handles.Add(core.Environment.CreateWebFileSystemFileHandle(p, CoreWebView2FileSystemHandlePermission.ReadOnly)); names.Add(Path.GetFileName(p)); }
            catch (Exception ex) { ErrorReporter.Crumb("estudio", "música: " + ex.Message); missing.Add(Path.GetFileName(p)); }
        }
        try { core.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "music", names, missing, added }), handles); }
        catch (Exception ex) { ErrorReporter.Crumb("estudio", "músicas: " + ex.Message); }
    }

    /// <summary>Entrega um arquivo do PC à página só para leitura (sem copiar).</summary>
    void SendFile(string type, string noHandleType, string path, bool picked)
    {
        if (path.Length == 0) return;
        var name = Path.GetFileName(path);
        if (!File.Exists(path)) { Post(new { type, name, missing = true }); return; }
        try
        {
            var core = _web.CoreWebView2;
            if (core == null || !core.Source.StartsWith($"https://{PageHost}/", StringComparison.OrdinalIgnoreCase)) return;
            var handle = core.Environment.CreateWebFileSystemFileHandle(path, CoreWebView2FileSystemHandlePermission.ReadOnly);
            core.PostWebMessageAsJson(JsonSerializer.Serialize(new { type, name, picked }), new List<object> { handle });
        }
        catch (Exception ex)
        {
            // WebView2 antigo: a página pede o arquivo ela mesma
            ErrorReporter.Crumb("estudio", type + ": " + ex.Message);
            Post(new { type = noHandleType, name });
        }
    }

    // ── v6.61: chat da live do TikTok ─────────────────────────
    void TikTokConnect(string? raw)
    {
        var user = TikTokChatWindow.CleanUser(raw);
        if (user == null) { Post(new { type = "ttStatus", on = false, mode = "erro", text = "Escreva o seu @ do TikTok (só letras, números, ponto e _)." }); return; }
        try { _tt?.Close(); } catch { }
        var w = new TikTokChatWindow(user);
        _tt = w;
        w.ChatEvent += ev => { if (ReferenceEquals(_tt, w)) PostAny(new { type = "tt", ev }); };
        w.StatusChanged += (mode, text) => { if (ReferenceEquals(_tt, w)) PostAny(new { type = "ttStatus", on = mode != "fechado" && mode != "erro", mode, text }); };
        w.FormClosed += (_, _) => { if (ReferenceEquals(_tt, w)) _tt = null; };
        w.Show();
        BeginInvoke(new Action(() => { if (!IsDisposed) Activate(); }));   // o Estúdio fica na frente; o chat atrás
    }

    // ── v7.48: chat da Twitch e do YouTube (v7.49: e da Kick) ─────────────────────
    /// <summary>
    /// Liga a leitura do chat de uma plataforma ("twitch", "youtube" ou "kick") e troca a anterior, se houver.
    /// Os eventos viram {type: "tt", ev} para a página (o mesmo formato do chat do TikTok) e a situação vira {type: "srcStatus"}.
    /// </summary>
    /// <param name="src">Qual plataforma.</param>
    /// <param name="input">O que a pessoa escreveu (canal, link ou @); é limpo por CleanChannel/Parse de cada fonte.</param>
    void SourceConnect(string src, string? input)
    {
        StudioChatSource? s = null;
        if (src == "twitch")
        {
            var ch = TwitchChatSource.CleanChannel(input);
            if (ch == null) { Post(new { type = "srcStatus", src, on = false, mode = "erro", text = "Escreva o nome do canal da Twitch (ou o link twitch.tv/...)." }); return; }
            s = new TwitchChatSource(ch);
        }
        else if (src == "youtube")
        {
            var (video, handle) = YouTubeChatSource.Parse(input);
            if (video == null && handle == null) { Post(new { type = "srcStatus", src, on = false, mode = "erro", text = "Cole o link da sua live do YouTube (ou o @ do canal)." }); return; }
            s = new YouTubeChatSource((input ?? "").Trim());
        }
        else if (src == "kick")
        {
            var ch = KickChatSource.CleanChannel(input);
            if (ch == null) { Post(new { type = "srcStatus", src, on = false, mode = "erro", text = "Escreva o nome do canal da Kick (ou o link kick.com/...)." }); return; }
            s = new KickChatSource(ch, url => (Task<string?>)Invoke(new Func<Task<string?>>(() => KickBrowserFetch(url))));
        }
        else return;
        SourceStop(src);
        SetSource(src, s);
        s.ChatEvent += ev => { if (ReferenceEquals(GetSource(src), s)) PostAny(new { type = "tt", ev }); };
        s.StatusChanged += (mode, text) => { if (ReferenceEquals(GetSource(src), s)) PostAny(new { type = "srcStatus", src, on = mode != "fechado" && mode != "erro", mode, text }); };
        s.Start();
    }

    StudioChatSource? GetSource(string src) => src switch { "twitch" => _twitch, "youtube" => _youtube, "kick" => _kick, _ => null };
    void SetSource(string src, StudioChatSource? s) { if (src == "twitch") _twitch = s; else if (src == "youtube") _youtube = s; else if (src == "kick") _kick = s; }

    /// <summary>
    /// v7.49 — a Kick às vezes barra pedidos que não vêm de um navegador: abre a página pedida (só kick.com) num navegador
    /// escondido com perfil próprio, lê o texto (o JSON do canal) e fecha. No máximo 20 s.
    /// </summary>
    async Task<string?> KickBrowserFetch(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != "https" || !u.Host.Equals("kick.com", StringComparison.OrdinalIgnoreCase)) return null;
        using var f = new Form { ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000), Size = new Size(400, 300), Opacity = 0 };
        using var web = new WebView2 { Dock = DockStyle.Fill };
        f.Controls.Add(web);
        f.Show();
        try
        {
            var dir = Path.Combine(AppPaths.LocalAppData, "VYRON", "WebView2-kick");
            Directory.CreateDirectory(dir);
            var env = await CoreWebView2Environment.CreateAsync(null, dir);
            await web.EnsureCoreWebView2Async(env);
            var core = web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false; core.Settings.AreHostObjectsAllowed = false; core.IsMuted = true;
            core.PermissionRequested += (_, e) => { e.State = CoreWebView2PermissionState.Deny; e.Handled = true; };
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.DownloadStarting += (_, e) => { e.Cancel = true; e.Handled = true; };
            core.NavigationStarting += (_, e) => { if (!(Uri.TryCreate(e.Uri, UriKind.Absolute, out var n) && n.Scheme == "https" && (n.Host == "kick.com" || n.Host.EndsWith(".kick.com", StringComparison.OrdinalIgnoreCase)))) e.Cancel = true; };
            var done = new TaskCompletionSource<bool>();
            core.NavigationCompleted += (_, e) => done.TrySetResult(e.IsSuccess);
            core.Navigate(url);
            var deadline = DateTime.UtcNow.AddSeconds(20);
            if (await Task.WhenAny(done.Task, Task.Delay(20000)) != done.Task) return null;
            // a página de proteção da Cloudflare pode passar sozinha em alguns segundos: tenta ler até achar o JSON
            while (DateTime.UtcNow < deadline)
            {
                var raw = await core.ExecuteScriptAsync("document.body ? document.body.innerText : ''");
                var text = JsonSerializer.Deserialize<string>(raw) ?? "";
                if (text.Contains("\"chatroom\"", StringComparison.Ordinal)) return text.Length > 2_000_000 ? null : text;
                await Task.Delay(1500);
            }
            return null;
        }
        catch { return null; }
        finally { try { f.Close(); } catch { } }
    }

    /// <summary>Desliga a leitura do chat de uma plataforma e avisa a página ("Desligado.").</summary>
    void SourceStop(string src)
    {
        var s = GetSource(src);
        if (s == null) return;
        SetSource(src, null);
        s.Dispose();
        Post(new { type = "srcStatus", src, on = false, mode = "fechado", text = "Desligado." });
    }

    // ── v6.29: onde está o mouse (para o zoom que segue o mouse) ──
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO mi);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
    System.Windows.Forms.Timer? _cursorTimer;
    IntPtr _cursorHwnd, _cursorMon;
    int _lastCx = -1, _lastCy = -1;

    void TrackCursor(JsonNode d)
    {
        _cursorTimer?.Stop();
        if ((bool?)d["on"] != true) return;
        string surface = (string?)d["surface"] ?? "", label = (string?)d["label"] ?? "";
        int w = (int?)d["width"] ?? 0, h = (int?)d["height"] ?? 0;
        _cursorHwnd = IntPtr.Zero; _cursorMon = IntPtr.Zero;
        if (surface == "window" || label.StartsWith("window:", StringComparison.Ordinal)) _cursorHwnd = ScreenAudioSources.WindowForDisplayMedia(label);
        else _cursorMon = ScreenAudioSources.MonitorForDisplayMedia(label, w, h);
        if (_cursorTimer == null)
        {
            _cursorTimer = new System.Windows.Forms.Timer { Interval = 33 };
            _cursorTimer.Tick += (_, _) => CursorTick();
        }
        _lastCx = _lastCy = -1;
        _cursorTimer.Start();
    }

    void CursorTick()
    {
        if (!GetCursorPos(out var p)) return;
        Rectangle area;
        if (_cursorHwnd != IntPtr.Zero && IsWindow(_cursorHwnd))
        {
            if (DwmGetWindowAttribute(_cursorHwnd, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out var r, Marshal.SizeOf<RECT>()) != 0 && !GetWindowRect(_cursorHwnd, out r)) return;
            area = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
        }
        else if (_cursorMon != IntPtr.Zero)
        {
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(_cursorMon, ref mi)) return;
            area = Rectangle.FromLTRB(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Right, mi.rcMonitor.Bottom);
        }
        else area = Screen.PrimaryScreen?.Bounds ?? Rectangle.Empty;
        if (area.Width <= 0 || area.Height <= 0) return;
        if (p.X == _lastCx && p.Y == _lastCy) return;
        _lastCx = p.X; _lastCy = p.Y;
        bool inside = area.Contains(p.X, p.Y);
        double x = Math.Clamp((p.X - area.Left) / (double)area.Width, 0, 1), y = Math.Clamp((p.Y - area.Top) / (double)area.Height, 0, 1);
        Post(new { type = "cursor", x, y, inside });
    }

    void UpdateTitle() => Text = (_living ? "● AO VIVO — " : "") + (_recording ? "● Gravando — " : "") + "Estúdio — VYRON";

    // ── som do PC ──────────────────────────────────────────────
    static object[] Programs()
    {
        var me = Environment.ProcessId;
        var list = new List<object>();
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.Id == me || p.MainWindowHandle == IntPtr.Zero || string.IsNullOrWhiteSpace(p.MainWindowTitle)) continue;
                var title = p.MainWindowTitle.Length > 70 ? p.MainWindowTitle[..70] + "…" : p.MainWindowTitle;
                list.Add(new { hwnd = p.MainWindowHandle.ToInt64().ToString(), title = $"{title} ({p.ProcessName})" });
            }
            catch { }
            finally { p.Dispose(); }
        }
        return list.ToArray();
    }

    void StopPcAudio()
    {
        var cap = _pc; _pc = null;
        if (cap != null) try { cap.Dispose(); } catch { }
    }

    void StartPcAudio(JsonNode d)
    {
        StopPcAudio();
        var mode = (string?)d["mode"] ?? "off";
        if (mode == "off" || !ScreenAudioCapture.IsSupported) return;
        var cap = new ScreenAudioCapture();
        cap.PcmReady += (data, len, rate) => { if (!_closing && ReferenceEquals(_pc, cap)) WebPcm.Send(_web.CoreWebView2, data, len, rate, Post); };
        cap.Failed += msg => { if (!ReferenceEquals(_pc, cap)) return; StopPcAudio(); Post(new { type = "pcAudioFailed", message = "Não deu para capturar o som do PC: " + msg }); };
        _pc = cap;
        switch (mode)
        {
            case "window":
                if (long.TryParse((string?)d["hwnd"], out var h) && h != 0) cap.StartWindow(new IntPtr(h)); else cap.StartEverythingButSelf();
                break;
            case "captured":
                {
                    string surface = (string?)d["surface"] ?? "", label = (string?)d["label"] ?? "";
                    int w = (int?)d["width"] ?? 0, hh = (int?)d["height"] ?? 0;
                    if (surface == "window" || label.StartsWith("window:", StringComparison.Ordinal))
                    {
                        var hwnd = ScreenAudioSources.WindowForDisplayMedia(label);
                        if (hwnd != IntPtr.Zero) cap.StartWindow(hwnd); else cap.StartEverythingButSelf();
                    }
                    else
                    {
                        var mon = ScreenAudioSources.MonitorForDisplayMedia(label, w, hh);
                        if (mon != IntPtr.Zero) cap.StartMonitor(() => ScreenAudioSources.ForMonitorHandle(mon)); else cap.StartEverythingButSelf();
                    }
                    break;
                }
            default: cap.StartEverythingButSelf(); break;
        }
        ErrorReporter.Crumb("estudio", "som do PC: " + cap.Description);
    }

    // ── arquivos (vídeo + áudio separado opcional) ────────────
    readonly List<(FileStream Stream, string Path)> _files = new();

    void OpenFile(string ext, string[] extras)
    {
        CloseFile(true);
        try
        {
            Directory.CreateDirectory(StudioSettings.Folder);
            var baseName = $"VYRON {DateTime.Now:yyyy-MM-dd HH-mm-ss}";
            var path = Path.Combine(StudioSettings.Folder, baseName + "." + ext);
            _files.Add((new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 1 << 20), path));
            foreach (var x in extras.Take(2))
            {
                var safe = string.Concat(x.Where(ch => char.IsLetterOrDigit(ch) || ch == ' ')).Trim();
                if (safe.Length == 0) safe = "audio";
                var pa = Path.Combine(StudioSettings.Folder, $"{baseName} - {safe}.webm");
                _files.Add((new FileStream(pa, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 1 << 18), pa));
            }
            _fileBytes = 0;
            Post(new { type = "recOpened", ok = true, name = Path.GetFileName(path) });
        }
        catch (Exception ex)
        {
            foreach (var f in _files) { try { f.Stream.Dispose(); File.Delete(f.Path); } catch { } }
            _files.Clear();
            Post(new { type = "recOpened", ok = false, error = "Não deu para criar o arquivo na pasta escolhida: " + ex.Message });
        }
    }

    void WriteChunk(int index, string? b64)
    {
        if (index < 0 || index >= _files.Count || string.IsNullOrEmpty(b64)) return;
        try { var bytes = Convert.FromBase64String(b64); _files[index].Stream.Write(bytes, 0, bytes.Length); _fileBytes += bytes.Length; }
        catch (Exception ex)
        {
            Post(new { type = "toast", text = "Erro ao gravar no disco (" + ex.Message + "). O disco pode estar cheio." });
            CloseFile(true);
        }
    }

    void CloseFile(bool keep)
    {
        if (_files.Count == 0) return;
        var files = _files.ToList(); _files.Clear();
        var main = files[0];
        foreach (var f in files)
        {
            long len = 0;
            try { f.Stream.Flush(true); len = f.Stream.Length; f.Stream.Dispose(); } catch { }
            if (!keep || len == 0) { try { File.Delete(f.Path); } catch { } }
        }
        if (keep && File.Exists(main.Path))
        {
            Post(new { type = "recSaved", name = Path.GetFileName(main.Path) + (files.Count > 1 ? $" (+ {files.Count - 1} de áudio)" : ""), size = _fileBytes });
            if (_pendingMarks is string marks)   // v6.32: capítulos ao lado do vídeo
                try { File.WriteAllText(Path.Combine(Path.GetDirectoryName(main.Path)!, Path.GetFileNameWithoutExtension(main.Path) + " - capítulos.txt"), marks, new UTF8Encoding(true)); } catch { }
        }
        _pendingMarks = null;
    }

    // ── v6.32: caneta, contagem e marcadores ──────────────────
    ScreenInk Ink()
    {
        if (_ink != null) return _ink;
        _ink = new ScreenInk();
        _ink.DrawingChanged += on => Post(new { type = "ink", on });
        return _ink;
    }

    void SaveMarks(string? kind, string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 200_000) return;
        if (kind == "rec") { _pendingMarks = text; return; }
        try
        {
            Directory.CreateDirectory(StudioSettings.Folder);
            var path = Path.Combine(StudioSettings.Folder, $"VYRON ao vivo {DateTime.Now:yyyy-MM-dd HH-mm} - capítulos.txt");
            File.WriteAllText(path, text, new UTF8Encoding(true));
            Post(new { type = "toast", text = "Capítulos do ao vivo salvos: " + Path.GetFileName(path) });
        }
        catch (Exception ex) { Post(new { type = "toast", text = "Não deu para salvar os capítulos: " + ex.Message }); }
    }

    // ── v6.34: janela de saída (a página abre com window.open("", "vyron-out")) ──
    async void OnNewWindow(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        if (e.Name != "vyron-out" || (e.Uri.Length > 0 && e.Uri != "about:blank") || _closing) { e.Handled = true; return; }
        var def = e.GetDeferral();
        try
        {
            _out?.Close();
            var f = new StudioOutputForm(this);
            _out = f;
            f.FormClosed += (_, _) => { if (ReferenceEquals(_out, f)) _out = null; };
            f.Show();
            await f.Web.EnsureCoreWebView2Async(_web.CoreWebView2.Environment);
            f.Prepare();
            e.NewWindow = f.Web.CoreWebView2;
            e.Handled = true;
            BeginInvoke(new Action(() => { if (!IsDisposed) Activate(); }));   // o Estúdio fica na frente; a saída atrás
        }
        catch (Exception ex) { ErrorReporter.Crumb("estudio", "saída: " + ex.Message); e.Handled = true; }
        finally { def.Complete(); }
    }

    void ChooseFolder()
    {
        using var d = new FolderBrowserDialog { Description = "Pasta onde os vídeos do Estúdio são salvos", UseDescriptionForTitle = true, SelectedPath = StudioSettings.Folder, ShowNewFolderButton = true };
        if (d.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(d.SelectedPath)) return;
        StudioSettings.Folder = d.SelectedPath;
        Post(new { type = "folder", folder = StudioSettings.Folder });
    }

    // ── atalhos de qualquer programa ───────────────────────────
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    const int WM_HOTKEY = 0x0312;
    const uint MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_NOREPEAT = 0x4000;
    static readonly (int Id, uint Vk, string Key)[] HotKeys = { (1, 0x52, "rec"), (2, 0x50, "pause"), (3, 0x31, "s1"), (4, 0x32, "s2"), (5, 0x33, "s3"), (6, 0x4C, "live"), (7, 0x5A, "zoom"), (8, 0x34, "s4"), (9, 0x44, "draw"), (10, 0x58, "inkClear"), (11, 0x4D, "mark"), (12, 0x35, "s5"), (13, 0x36, "s6") };

    void RegisterHotkeys()
    {
        foreach (var k in HotKeys) if (RegisterHotKey(Handle, k.Id, MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, k.Vk)) _hotkeys = true;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY)
        {
            int id = m.WParam.ToInt32();
            foreach (var k in HotKeys)
            {
                if (k.Id != id) continue;
                if (k.Key == "draw") Ink().Toggle();           // v6.32: a caneta é toda do app
                else if (k.Key == "inkClear") _ink?.Clear();
                else Post(new { type = "hotkey", k = k.Key });
            }
            return;
        }
        base.WndProc(ref m);
    }

    // ── fechar ─────────────────────────────────────────────────
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if ((_recording || _living) && e.CloseReason == CloseReason.UserClosing && !_closing &&
            !ModernDialog.Confirm(this, "Estúdio", _living ? "Você está AO VIVO" + (_recording ? " e gravando" : "") + ". Encerrar e fechar o Estúdio?" : "Você está gravando. Parar a gravação e fechar o Estúdio?", "Encerrar e fechar", danger: true))
        { e.Cancel = true; return; }
        if (_recording && !_closing)
        {
            // termina o arquivo antes de fechar: a página manda os últimos pedaços e o "recStop"
            _closing = true; e.Cancel = true;
            Post(new { type = "closing" });
            var t = new System.Windows.Forms.Timer { Interval = 2500 };
            t.Tick += (_, _) => { t.Stop(); t.Dispose(); _recording = false; Close(); };
            t.Start();
            return;
        }
        _closing = true;
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        try { _out?.Close(); } catch { }
        try { _tt?.Close(); } catch { }
        try { _twitch?.Dispose(); _youtube?.Dispose(); _kick?.Dispose(); } catch { }
        try { _voice?.Dispose(); } catch { }
        if (_hotkeys) foreach (var k in HotKeys) try { UnregisterHotKey(Handle, k.Id); } catch { }
        StopPcAudio();
        CloseFile(true);
        _live.Dispose();
        _phone.Dispose();
        try { _ink?.Dispose(); } catch { }
        try { _countdown?.Dispose(); } catch { }
        _cursorTimer?.Dispose();
        try { _web.Dispose(); } catch { }
        if (ReferenceEquals(_open, this)) _open = null;
        try { _ = _ttk.EndAsync(); } catch { }   // v7.56: avisa o TikTok se a live foi aberta por aqui
        base.OnFormClosed(e);
        if (_removeOnClose) StudioPack.Remove();   // v6.72
    }

    bool _removeOnClose;
}

/// <summary>v6.26 — Configurações do Estúdio (layout, câmera, áudio, qualidade) e a pasta dos vídeos.</summary>
internal static class StudioSettings
{
    static string Dir => Path.Combine(AppPaths.LocalAppData, "VYRON");
    static string CfgPath => Path.Combine(Dir, "studio.json");
    static string FolderPath => Path.Combine(Dir, "studio-folder.txt");

    public static string Load()
    {
        try { if (!File.Exists(CfgPath)) return "{}"; var s = File.ReadAllText(CfgPath, Encoding.UTF8); JsonNode.Parse(s); return s; } catch { return "{}"; }
    }

    public static void Save(string json)
    {
        if (json.Length > 20_000) return;
        try { Directory.CreateDirectory(Dir); File.WriteAllText(CfgPath, json, Encoding.UTF8); } catch { }
    }

    /// <summary>v6.28: logo do Estúdio (imagem em data URL, até 1,5 MB).</summary>
    public static string Logo
    {
        get { try { var p = Path.Combine(Dir, "studio-logo.txt"); if (!File.Exists(p)) return ""; var s = File.ReadAllText(p, Encoding.UTF8); return s.StartsWith("data:image/") ? s : ""; } catch { return ""; } }
        set
        {
            try
            {
                var path = Path.Combine(Dir, "studio-logo.txt");
                if (string.IsNullOrEmpty(value) || !value.StartsWith("data:image/") || value.Length > 2_200_000) { File.Delete(path); return; }
                Directory.CreateDirectory(Dir); File.WriteAllText(path, value, Encoding.UTF8);
            }
            catch { }
        }
    }

    /// <summary>v6.61: o vídeo de fundo escolhido (caminho no PC).</summary>
    public static string BgVideo
    {
        get { try { var p = Path.Combine(Dir, "studio-bgvideo.txt"); if (!File.Exists(p)) return ""; var f = File.ReadAllText(p, Encoding.UTF8).Trim(); return f.Length < 1000 ? f : ""; } catch { return ""; } }
        set { try { Directory.CreateDirectory(Dir); File.WriteAllText(Path.Combine(Dir, "studio-bgvideo.txt"), value ?? "", Encoding.UTF8); } catch { } }
    }

    /// <summary>v6.62: o personagem 3D escolhido (arquivo .vrm no PC).</summary>
    public static string CharModel
    {
        get { try { var p = Path.Combine(Dir, "studio-char.txt"); if (!File.Exists(p)) return ""; var f = File.ReadAllText(p, Encoding.UTF8).Trim(); return f.Length < 1000 ? f : ""; } catch { return ""; } }
        set { try { Directory.CreateDirectory(Dir); File.WriteAllText(Path.Combine(Dir, "studio-char.txt"), value ?? "", Encoding.UTF8); } catch { } }
    }

    /// <summary>v6.67: a pasta de "Minhas peças" (modelos .glb para a cidade).</summary>
    public static string CityFolder
    {
        get { try { var p = Path.Combine(Dir, "studio-city-folder.txt"); if (!File.Exists(p)) return ""; var f = File.ReadAllText(p, Encoding.UTF8).Trim(); return f.Length < 1000 ? f : ""; } catch { return ""; } }
        set { try { Directory.CreateDirectory(Dir); File.WriteAllText(Path.Combine(Dir, "studio-city-folder.txt"), value ?? "", Encoding.UTF8); } catch { } }
    }

    /// <summary>v6.66: a voz do Piper escolhida (arquivo .onnx no PC).</summary>
    public static string PiperVoice
    {
        get { try { var p = Path.Combine(Dir, "studio-piper-voice.txt"); if (!File.Exists(p)) return ""; var f = File.ReadAllText(p, Encoding.UTF8).Trim(); return f.Length < 1000 ? f : ""; } catch { return ""; } }
        set { try { Directory.CreateDirectory(Dir); File.WriteAllText(Path.Combine(Dir, "studio-piper-voice.txt"), value ?? "", Encoding.UTF8); } catch { } }
    }

    /// <summary>v6.65: movimentos prontos do personagem (arquivos .vrma no PC), um por linha.</summary>
    public static List<string> CharAnims
    {
        get { try { var p = Path.Combine(Dir, "studio-anims.txt"); return File.Exists(p) ? File.ReadAllLines(p, Encoding.UTF8).Select(x => x.Trim()).Where(x => x.Length is > 0 and < 1000).Take(16).ToList() : new List<string>(); } catch { return new List<string>(); } }
        set { try { Directory.CreateDirectory(Dir); File.WriteAllLines(Path.Combine(Dir, "studio-anims.txt"), (value ?? new List<string>()).Take(16), Encoding.UTF8); } catch { } }
    }

    /// <summary>v6.75: as músicas de fundo (arquivos no PC), uma por linha.</summary>
    public static List<string> Music
    {
        get { try { var p = Path.Combine(Dir, "studio-music.txt"); return File.Exists(p) ? File.ReadAllLines(p, Encoding.UTF8).Select(x => x.Trim()).Where(x => x.Length is > 0 and < 1000).Take(200).ToList() : new List<string>(); } catch { return new List<string>(); } }
        set { try { Directory.CreateDirectory(Dir); File.WriteAllLines(Path.Combine(Dir, "studio-music.txt"), (value ?? new List<string>()).Take(200), Encoding.UTF8); } catch { } }
    }

    public static string Folder
    {
        get
        {
            try { if (File.Exists(FolderPath)) { var f = File.ReadAllText(FolderPath, Encoding.UTF8).Trim(); if (f.Length > 0) return f; } } catch { }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "VYRON");
        }
        set { try { Directory.CreateDirectory(Dir); File.WriteAllText(FolderPath, value, Encoding.UTF8); } catch { } }
    }
}

/// <summary>
/// v6.34 — "VYRON Estúdio — Saída": mostra só o vídeo montado (a página do Estúdio abre e preenche esta janela).
/// É esta janela que vai para a sala no "Só o vídeo": ninguém vê as configurações. Pode ficar atrás do Estúdio.
/// </summary>
internal sealed class StudioOutputForm : Form
{
    public readonly WebView2 Web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.Black };

    public StudioOutputForm(Form studio)
    {
        Text = "VYRON Estúdio — Saída (o que a sala vê)";
        BackColor = Color.Black; ShowInTaskbar = true; MinimumSize = new Size(480, 300);
        DarkWindow.Apply(this);
        var area = Screen.FromControl(studio).WorkingArea;
        var size = new Size(1280, 720);
        if (size.Width > area.Width * 0.8 || size.Height > area.Height * 0.8) size = new Size((int)(area.Width * 0.6), (int)(area.Width * 0.6 * 9 / 16));
        StartPosition = FormStartPosition.Manual;
        ClientSize = size;
        Location = new Point(area.Right - Width - 20, area.Bottom - Height - 20);
        Controls.Add(Web);
    }

    public void Prepare()
    {
        var core = Web.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.NavigationStarting += (_, e) => { if (e.Uri != "about:blank") e.Cancel = true; };
        core.DocumentTitleChanged += (_, _) => { var t = core.DocumentTitle; if (!string.IsNullOrWhiteSpace(t) && t != "about:blank") Text = t; };
        core.WindowCloseRequested += (_, _) => Close();
    }

    protected override void Dispose(bool disposing) { if (disposing) Web.Dispose(); base.Dispose(disposing); }
}
