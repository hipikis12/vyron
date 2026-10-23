using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;

namespace Vyron;

/// <summary>
/// v6.27 — Destinos do ao vivo (YouTube, Twitch, Kick, TikTok, Facebook, personalizado): endereço + chave de
/// transmissão. Ficam só neste computador, criptografados pelo Windows (DPAPI). A página do Estúdio nunca recebe a chave.
/// </summary>
internal static class StudioDestinations
{
    [System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
    public sealed class Dest
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Server { get; set; } = "";
        public string Key { get; set; } = "";
        public bool Enabled { get; set; }
    }

    [System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
    public sealed class Data
    {
        public List<Dest> Dests { get; set; } = new();
        public string FfmpegPath { get; set; } = "";
        public string Encoder { get; set; } = "";
    }

    /// <summary>Endereços que já vêm preenchidos (Kick e TikTok mostram o endereço de cada conta no painel deles).</summary>
    public static readonly (string Id, string Name, string Server, string Hint)[] Known =
    {
        ("youtube", "YouTube", "rtmp://a.rtmp.youtube.com/live2", "YouTube Studio › Transmitir ao vivo › Chave da transmissão."),
        ("twitch", "Twitch", "rtmp://live.twitch.tv/app", "Painel do criador › Configurações › Transmissão › Chave de transmissão principal."),
        ("kick", "Kick", "", "Kick › Configurações › Chave de transmissão: copie o URL do servidor e a chave."),
        ("tiktok", "TikTok", "", "TikTok LIVE Producer: URL do servidor + chave. Só aparece para contas que o TikTok liberou."),
        ("facebook", "Facebook", "rtmps://live-api-s.facebook.com:443/rtmp/", "Facebook › Criar transmissão ao vivo › Software de transmissão › Chave."),
        ("custom", "Personalizado (RTMP)", "", "Qualquer servidor RTMP/RTMPS (ex.: outro site ou o seu próprio servidor)."),
    };

    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("VYRON.studio.live.v1");
    static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VYRON", "studio-live.dat");
    static Data? _data;

    public static Data Current
    {
        get
        {
            if (_data != null) return _data;
            try
            {
                if (File.Exists(FilePath))
                    _data = JsonSerializer.Deserialize<Data>(ProtectedData.Unprotect(File.ReadAllBytes(FilePath), Entropy, DataProtectionScope.CurrentUser));
            }
            catch { _data = null; }
            _data ??= new Data();
            foreach (var k in Known)
                if (_data.Dests.All(d => d.Id != k.Id)) _data.Dests.Add(new Dest { Id = k.Id, Name = k.Name, Server = k.Server });
            return _data;
        }
    }

    public static void Save()
    {
        try
        {
            var bytes = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(Current), Entropy, DataProtectionScope.CurrentUser);
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllBytes(FilePath, bytes);
        }
        catch { }
    }

    /// <summary>O que a página pode ver (sem a chave).</summary>
    public static object[] ForPage() => Current.Dests.Select(d =>
    {
        var k = Known.FirstOrDefault(x => x.Id == d.Id);
        return (object)new { id = d.Id, name = d.Name, server = d.Server, hasKey = d.Key.Length > 0, enabled = d.Enabled, hint = k.Hint ?? "" };
    }).ToArray();

    /// <summary>rtmp(s)://servidor/… + chave → endereço final. Null se o endereço não for RTMP.</summary>
    public static string? UrlOf(Dest d)
    {
        var server = d.Server.Trim();
        if (!Uri.TryCreate(server, UriKind.Absolute, out var u) || (u.Scheme != "rtmp" && u.Scheme != "rtmps") || u.Host.Length == 0) return null;
        var key = d.Key.Trim();
        if (key.Length == 0) return null;
        // v6.37: a Kick (Amazon IVS, *.live-video.net) mostra só o servidor, sem caminho; o IVS espera ":443/app/<chave>".
        // Sem o "/app" a chave virava o nome do aplicativo e o servidor fechava a conexão ("Error opening output … I/O error").
        if (u.AbsolutePath.Trim('/').Length == 0 && u.Host.EndsWith(".live-video.net", StringComparison.OrdinalIgnoreCase))
            server = $"{u.Scheme}://{u.Host}:{(u.Port > 0 ? u.Port : u.Scheme == "rtmps" ? 443 : 1935)}/app";
        return server.TrimEnd('/') + "/" + key;
    }
}

/// <summary>
/// v6.27 — Transmissão ao vivo do Estúdio. A página grava a montagem em pedaços (WebM H.264 + Opus, ~0,5 s) e manda;
/// aqui eles vão para o FFmpeg, que manda para o(s) destino(s) em RTMP/RTMPS (vídeo copiado quando já vem em H.264 —
/// quase sem uso do processador —, senão codificado pela placa de vídeo: NVIDIA/Intel/AMD, ou x264). O som vira AAC.
/// O FFmpeg é baixado na primeira vez (BtbN/FFmpeg-Builds, GitHub) para %LocalAppData%\VYRON\tools.
/// </summary>
internal sealed class StudioLive : IDisposable
{
    const string DownloadUrl = "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip";
    static string ToolsDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VYRON", "tools");
    static string BundledPath => Path.Combine(ToolsDir, "ffmpeg.exe");

    readonly Action<object> _post;
    Process? _proc;
    Channel<byte[]>? _queue;
    Task? _writer;
    bool _stopping;
    string _lastError = "";
    // v6.35: registro do FFmpeg para os diagnósticos (sem as chaves)
    readonly List<string> _log = new();
    readonly List<string> _secrets = new();
    string _cmd = "", _encoder = "";
    bool _h264, _gotFrames;
    public static string LogPath => Path.Combine(ErrorReporter.LogDir, "studio-ao-vivo.log");
    readonly List<string> _names = new();
    long _sentBytes, _pending;
    DateTime _startedAt;

    public bool Running => _proc is { HasExited: false };
    /// <summary>v6.74: número da conexão (a página ignora o fim de uma conexão anterior ao reconectar mais leve).</summary>
    public int Gen => _gen;
    int _gen;

    public StudioLive(Action<object> post) { _post = post; }

    // ── FFmpeg ────────────────────────────────────────────────
    public static string? FfmpegPath()
    {
        var custom = StudioDestinations.Current.FfmpegPath;
        if (custom.Length > 0 && File.Exists(custom)) return custom;
        return File.Exists(BundledPath) ? BundledPath : null;
    }

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(20) };
    static bool _downloading;

    /// <summary>Baixa o FFmpeg (≈ 130 MB) com progresso. Devolve o erro, ou null.</summary>
    public async Task<string?> Download(Action<int> progress)
    {
        if (_downloading) return "Já está baixando.";
        _downloading = true;
        var tmp = Path.Combine(ToolsDir, "ffmpeg-download.zip");
        try
        {
            Directory.CreateDirectory(ToolsDir);
            using (var r = await Http.GetAsync(DownloadUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                if (!r.IsSuccessStatusCode) return $"O download respondeu {(int)r.StatusCode}.";
                var total = r.Content.Headers.ContentLength ?? 140L * 1024 * 1024;
                if (total > 400L * 1024 * 1024) return "O arquivo do FFmpeg veio grande demais.";
                await using var src = await r.Content.ReadAsStreamAsync();
                await using var dst = File.Create(tmp);
                var buf = new byte[1 << 16]; long got = 0; int n, last = -1;
                while ((n = await src.ReadAsync(buf)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n)); got += n;
                    if (got > 400L * 1024 * 1024) return "O arquivo do FFmpeg veio grande demais.";
                    int pct = (int)Math.Min(99, got * 100 / Math.Max(1, total));
                    if (pct != last) { last = pct; progress(pct); }
                }
            }
            using (var zip = ZipFile.OpenRead(tmp))
            {
                var entry = zip.Entries.FirstOrDefault(e => e.FullName.EndsWith("/bin/ffmpeg.exe", StringComparison.OrdinalIgnoreCase));
                if (entry == null) return "O arquivo baixado não tem o ffmpeg.exe.";
                var part = BundledPath + ".part";
                entry.ExtractToFile(part, true);
                using (var f = File.OpenRead(part)) { if (f.ReadByte() != 'M' || f.ReadByte() != 'Z') return "O ffmpeg.exe baixado não é um programa do Windows."; }
                File.Move(part, BundledPath, true);
            }
            var ver = await RunQuick(BundledPath, "-hide_banner -version", 15000);
            if (!ver.StartsWith("ffmpeg version", StringComparison.OrdinalIgnoreCase)) return "O FFmpeg baixado não abriu.";
            StudioDestinations.Current.Encoder = ""; StudioDestinations.Save();
            progress(100);
            return null;
        }
        catch (Exception ex) { return "Não deu para baixar o FFmpeg: " + ex.Message; }
        finally { _downloading = false; try { File.Delete(tmp); } catch { } }
    }

    static async Task<string> RunQuick(string exe, string args, int timeoutMs)
    {
        try
        {
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            using var p = Process.Start(psi)!;
            var outTask = p.StandardOutput.ReadToEndAsync(); var errTask = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch { } return ""; }
            return (await outTask) + (await errTask);
        }
        catch { return ""; }
    }

    /// <summary>Codificador de vídeo para quando precisa recodificar: placa de vídeo primeiro (testada de verdade), senão x264.</summary>
    static async Task<string> PickEncoder(string exe)
    {
        var cached = StudioDestinations.Current.Encoder;
        if (cached.Length > 0) return cached;
        foreach (var enc in new[] { "h264_nvenc", "h264_qsv", "h264_amf" })
        {
            var r = await RunQuick(exe, $"-hide_banner -loglevel error -f lavfi -i color=c=black:s=1280x720:r=30 -t 0.3 -c:v {enc} -f null -", 15000);
            if (r.Trim().Length == 0) { StudioDestinations.Current.Encoder = enc; StudioDestinations.Save(); return enc; }
        }
        StudioDestinations.Current.Encoder = "libx264"; StudioDestinations.Save();
        return "libx264";
    }

    // ── transmitir ─────────────────────────────────────────────
    /// <summary>Começa. codec = "h264" quando a página já manda H.264 (só copia). Devolve o erro, ou null.</summary>
    public async Task<string?> Start(bool h264, int kbps, int fps)
    {
        // v6.74: reconectando logo depois de parar: espera o FFmpeg anterior terminar (o Stop encerra à força em 6 s)
        if (Running && _stopping) { var old = _proc; try { await Task.Run(() => old?.WaitForExit(7000)); } catch { } }
        if (Running) return null;
        var exe = FfmpegPath();
        if (exe == null) return "need-ffmpeg";
        var dests = StudioDestinations.Current.Dests.Where(d => d.Enabled).ToList();
        if (dests.Count == 0) return "Escolha pelo menos um destino (YouTube, Twitch…) e coloque a chave de transmissão.";
        var urls = new List<string>(); _names.Clear();
        foreach (var d in dests)
        {
            var u = StudioDestinations.UrlOf(d);
            if (u == null) return $"{d.Name}: falta o endereço (rtmp:// ou rtmps://) ou a chave de transmissão.";
            urls.Add(u); _names.Add(d.Name);
        }
        _secrets.Clear();
        // v6.37: só a chave some do registro (o servidor fica visível, para dar para conferir o endereço)
        foreach (var d in dests) if (d.Key.Trim().Length >= 6) _secrets.Add(d.Key.Trim());
        kbps = Math.Clamp(kbps, 1000, 12000); fps = fps >= 50 ? 60 : 30;

        // v6.36: sem -thread_queue_size (o FFmpeg mais novo só aceita na saída e recusava o comando inteiro)
        var a = new List<string> { "-hide_banner", "-loglevel", "warning", "-stats", "-fflags", "+genpts", "-f", "matroska", "-i", "pipe:0", "-map", "0:v:0", "-map", "0:a:0?" };
        _h264 = h264; _encoder = h264 ? "copy" : "";
        if (h264) a.AddRange(new[] { "-c:v", "copy" });
        else
        {
            var enc = await PickEncoder(exe); _encoder = enc;
            a.AddRange(new[] { "-c:v", enc, "-b:v", kbps + "k", "-maxrate", kbps + "k", "-bufsize", (kbps * 2) + "k", "-g", (fps * 2).ToString(), "-pix_fmt", "yuv420p" });
            if (enc == "libx264") a.AddRange(new[] { "-preset", "veryfast", "-tune", "zerolatency" });
            else if (enc == "h264_nvenc") a.AddRange(new[] { "-preset", "p4", "-tune", "ll", "-rc", "cbr" });
        }
        a.AddRange(new[] { "-c:a", "aac", "-b:a", "160k", "-ar", "48000", "-ac", "2", "-flags:a", "+global_header" });
        if (urls.Count == 1) a.AddRange(new[] { "-f", "flv", urls[0] });
        else
        {
            static string Esc(string s) => Regex.Replace(s, @"([\\|\[\]'])", @"\$1");
            a.AddRange(new[] { "-f", "tee", string.Join("|", urls.Select(u => "[f=flv:onfail=ignore]" + Esc(u))) });
        }

        try
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardError = true, CreateNoWindow = true };
            foreach (var x in a) psi.ArgumentList.Add(x);
            lock (_log) _log.Clear();
            _gotFrames = false;
            _cmd = Redact("ffmpeg " + string.Join(" ", a));
            var p = Process.Start(psi);
            if (p == null) return "O FFmpeg não abriu.";
            _proc = p; _stopping = false; _lastError = ""; _sentBytes = 0; _startedAt = DateTime.UtcNow;
            var gen = Interlocked.Increment(ref _gen);
            // sem jogar pedaços fora (o vídeo quebraria): se a internet não der conta e acumular demais, para com aviso
            var q = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true });
            _pending = 0;
            _queue = q;
            var stdin = p.StandardInput.BaseStream;
            _writer = Task.Run(async () =>
            {
                try { await foreach (var chunk in q.Reader.ReadAllAsync()) { await stdin.WriteAsync(chunk); await stdin.FlushAsync(); Interlocked.Add(ref _pending, -chunk.Length); } }
                catch { }
                try { stdin.Close(); } catch { }
            });
            _ = Task.Run(() => ReadStatus(p));
            _ = Task.Run(async () =>
            {
                try { await p.WaitForExitAsync(); } catch { }
                var expected = _stopping || !ReferenceEquals(_proc, p);   // v6.74: já trocou por uma conexão nova
                int code = -1; try { code = p.ExitCode; } catch { }
                bool early = !expected && !_gotFrames && (DateTime.UtcNow - _startedAt).TotalSeconds < 30;
                string why = _lastError;   // a linha que explica (o FFmpeg termina com uma genérica: "Error opening input files")
                lock (_log) why = _log.FirstOrDefault(l => Regex.IsMatch(l, "Error parsing options|Unrecognized option|cannot be applied|Server returned|Server error|Connection refused|Connection timed out|Error opening output [^f]|Invalid data found|Could not write header", RegexOptions.IgnoreCase)) ?? why;
                var friendly = expected ? "" : Friendly(why, code);
                if (!expected) SaveDiag(friendly, code, early);
                bool codec;   // o erro foi com o vídeo de entrada (formato), não com a plataforma/chave
                lock (_log) codec = _log.Any(l => Regex.IsMatch(l, "Invalid data found|EBML|Could not write header|incorrect codec parameters|extradata", RegexOptions.IgnoreCase))
                                    && !_log.Any(l => Regex.IsMatch(l, "Error parsing options|Unrecognized option|Server returned|Connection refused|Connection timed out|Forbidden|Unauthorized|403|401", RegexOptions.IgnoreCase));
                _post(new { type = "liveEnded", error = friendly, early, h264 = _h264, codec, gen });
            });
            return null;
        }
        catch (Exception ex) { return "O FFmpeg não abriu: " + ex.Message; }
    }

    public void Push(byte[] chunk)
    {
        if (_queue == null || !Running) return;
        _sentBytes += chunk.Length;
        if (Interlocked.Add(ref _pending, chunk.Length) > 48L * 1024 * 1024)
        {
            _lastError = "A internet não está dando conta de mandar o vídeo (acumulou demais). Baixe a qualidade do ao vivo e tente de novo.";
            _post(new { type = "liveWarn", text = _lastError });
            try { _proc?.Kill(true); } catch { }
            return;
        }
        _queue.Writer.TryWrite(chunk);
    }

    /// <summary>Para: fecha a entrada (o FFmpeg termina de mandar e sai); se travar, encerra em 6 s.</summary>
    public void Stop()
    {
        var p = _proc; if (p == null) return;
        _stopping = true;
        _queue?.Writer.TryComplete();
        _ = Task.Run(async () =>
        {
            try { if (!p.WaitForExit(6000)) p.Kill(true); } catch { }
            await Task.CompletedTask;
        });
    }

    void ReadStatus(Process p)
    {
        try
        {
            var r = p.StandardError;
            var sb = new StringBuilder();
            int c; long lastPost = 0;
            while ((c = r.Read()) >= 0)
            {
                if (c != '\r' && c != '\n') { sb.Append((char)c); continue; }
                var line = sb.ToString().Trim(); sb.Clear();
                if (line.Length == 0) continue;
                if (!line.StartsWith("frame=")) lock (_log) { _log.Add(Redact(line)); if (_log.Count > 120) _log.RemoveAt(0); }
                if (line.StartsWith("frame=") || line.Contains("bitrate="))
                {
                    if (!line.Contains("size=       0") && !line.Contains("size=N/A")) _gotFrames = true;
                    var now = Environment.TickCount64;
                    if (now - lastPost < 1000) continue;
                    lastPost = now;
                    var br = Regex.Match(line, @"bitrate=\s*([\d.]+)kbits/s"); var sp = Regex.Match(line, @"speed=\s*([\d.]+)x");
                    double kb = br.Success ? double.Parse(br.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
                    double speed = sp.Success ? double.Parse(sp.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 1;
                    bool ok = speed >= 0.9 || (DateTime.UtcNow - _startedAt).TotalSeconds < 8;
                    _post(new { type = "liveStatus", ok, backlog = Interlocked.Read(ref _pending), text = $"{string.Join(" + ", _names)} • {(kb / 1000).ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))} Mbps" + (ok ? "" : " • a internet não está dando conta (baixe a qualidade do ao vivo)") });
                }
                else
                {
                    _lastError = line;
                    if (Regex.IsMatch(line, "Slave muxer #\\d+ failed|Connection refused|Input/output error|Broken pipe|Server returned|Failed to|Unable to|error", RegexOptions.IgnoreCase))
                        _post(new { type = "liveWarn", text = Friendly(line, 0) });
                }
            }
        }
        catch { }
    }

    /// <summary>Tira endereços e chaves de transmissão do texto (o registro vai para os diagnósticos).</summary>
    string Redact(string text)
    {
        foreach (var x in _secrets.OrderByDescending(x => x.Length)) if (x.Length >= 6) text = text.Replace(x, "***");
        // endereços: servidor e caminho aparecem; o último pedaço (onde fica a chave) vira ***
        return Regex.Replace(text, @"(rtmps?://[^\s'""|\]/]+(?:/[^\s'""|\]/]+)*?)/[^\s'""|\]/:]+(?=$|[\s'""|\]:])", m => m.Groups[1].Value + "/***");
    }

    /// <summary>v6.35: o ao vivo caiu — guarda o registro do FFmpeg (no PC e nos diagnósticos do servidor), sem as chaves.</summary>
    void SaveDiag(string friendly, int code, bool early)
    {
        string[] lines; lock (_log) lines = _log.ToArray();
        var text = new StringBuilder()
            .AppendLine($"=== {DateTime.Now:yyyy-MM-dd HH:mm:ss} — ao vivo caiu ({string.Join(" + ", _names)}) ===")
            .AppendLine($"Erro: {friendly}")
            .AppendLine($"Código de saída: {code} • começou há {(DateTime.UtcNow - _startedAt).TotalSeconds:0} s • vídeo {(_h264 ? "H.264 copiado" : "recodificado (" + _encoder + ")")} • {(early ? "caiu antes de mandar o vídeo" : "caiu durante o ao vivo")}")
            .AppendLine($"Comando: {_cmd}")
            .AppendLine("Saída do FFmpeg:")
            .AppendLine(string.Join(Environment.NewLine, lines))
            .ToString();
        try
        {
            Directory.CreateDirectory(ErrorReporter.LogDir);
            if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 512 * 1024) File.Delete(LogPath);
            File.AppendAllText(LogPath, text + Environment.NewLine, new UTF8Encoding(false));
        }
        catch { }
        try { ErrorReporter.Report("estudio:ao-vivo", $"Ao vivo caiu ({string.Join(" + ", _names)}): {friendly}", text); } catch { }
    }

    static string Friendly(string line, int code)
    {
        if (line.Length == 0) return code == 0 ? "" : $"O FFmpeg parou (código {code}).";
        if (line.StartsWith("A internet", StringComparison.Ordinal)) return line;
        if (Regex.IsMatch(line, "Connection refused|Connection timed out|No route|Network is unreachable", RegexOptions.IgnoreCase)) return "Não deu para conectar no servidor da plataforma. Confira a internet e o endereço do servidor.";
        if (Regex.IsMatch(line, "Error opening output", RegexOptions.IgnoreCase)) return "O servidor da plataforma fechou a conexão. Confira o endereço do servidor e a chave de transmissão (copie de novo no painel da plataforma) e se a live está liberada na sua conta.";
        if (Regex.IsMatch(line, "Server returned 4|403|401|Forbidden|Unauthorized", RegexOptions.IgnoreCase)) return "A plataforma recusou a transmissão. Confira a chave de transmissão (e se a live está liberada na sua conta).";
        if (Regex.IsMatch(line, "Slave muxer #(\\d+) failed", RegexOptions.IgnoreCase)) return "Um dos destinos caiu (os outros continuam). " + line;
        if (Regex.IsMatch(line, "Broken pipe|Input/output error", RegexOptions.IgnoreCase)) return "A conexão com a plataforma caiu.";
        if (Regex.IsMatch(line, "Error parsing options|Unrecognized option|Option .* cannot be applied", RegexOptions.IgnoreCase))
            return "Esta versão do FFmpeg não aceitou o comando do VYRON. Atualize o VYRON ou use outro ffmpeg.exe (\"Já tenho o ffmpeg.exe\").";
        if (Regex.IsMatch(line, "Invalid data found|EBML header|Could not write header|incorrect codec parameters", RegexOptions.IgnoreCase))
            return "O FFmpeg não aceitou o vídeo do Estúdio (" + (line.Length > 120 ? line[..120] : line) + ").";
        return line.Length > 200 ? line[..200] : line;
    }

    public void Dispose()
    {
        try { _queue?.Writer.TryComplete(); } catch { }
        var p = _proc; _proc = null;
        if (p != null) try { if (!p.HasExited) { _stopping = true; if (!p.WaitForExit(3000)) p.Kill(true); } } catch { }
    }
}
