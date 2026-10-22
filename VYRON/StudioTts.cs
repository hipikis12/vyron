using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Vyron;

/// <summary>
/// v6.66 — Piper: voz neural de código aberto que roda no PC, sem internet (bem mais natural que a voz do Windows).
/// • O programa (MIT) é baixado do GitHub oficial só quando a pessoa pede, com SHA-256 fixo, para %LOCALAPPDATA%\VYRON\piper.
/// • A VOZ (.onnx + .onnx.json) é escolhida pela pessoa: cada voz tem a sua licença (o VYRON não baixa nenhuma sozinho).
/// • Um processo do Piper fica aberto com a voz carregada; cada frase vira um WAV numa pasta temporária (o Piper responde
///   o caminho do arquivo numa linha). Trocar a voz ou a velocidade reinicia o processo.
/// Usado só da linha de fundo da voz do Estúdio (uma frase por vez).
/// </summary>
internal sealed class StudioPiper : IDisposable
{
    public const string ZipUrl = "https://github.com/rhasspy/piper/releases/download/2023.11.14-2/piper_windows_amd64.zip";
    public const string ZipSha256 = "f3c58906402b24f3a96d92145f58acba6d86c9b5db896d207f78dc80811efcea";
    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VYRON", "piper");
    public static string ExePath => Path.Combine(Dir, "piper", "piper.exe");
    public static bool Installed => File.Exists(ExePath);

    Process? _p;
    /// <summary>Por que a última frase não saiu (para o registro e o teste).</summary>
    public string LastError { get; private set; } = "";
    string _model = "";
    double _len = 1;
    readonly string _outDir = Path.Combine(Path.GetTempPath(), "vyron-piper-" + Environment.ProcessId);

    /// <summary>Baixa e confere o Piper. Devolve null quando deu certo, ou o erro para a pessoa.</summary>
    public static async Task<string?> Download(Action<int> progress, string? exeDir = null)
    {
        var dir = exeDir ?? Dir;
        var tmp = Path.Combine(Path.GetTempPath(), "vyron-piper-" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            using (var res = await http.GetAsync(ZipUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                if (!res.IsSuccessStatusCode) return $"O GitHub não entregou o Piper (erro {(int)res.StatusCode}).";
                long total = res.Content.Headers.ContentLength ?? 22_500_000, got = 0; int last = -1;
                await using var src = await res.Content.ReadAsStreamAsync();
                await using var dst = File.Create(tmp);
                var buf = new byte[1 << 16]; int n;
                while ((n = await src.ReadAsync(buf)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n)); got += n;
                    if (got > 60_000_000) return "O arquivo do Piper veio grande demais.";
                    int pct = (int)(got * 100 / Math.Max(1, total)); if (pct != last) { last = pct; progress(Math.Min(100, pct)); }
                }
            }
            string sha;
            using (var f = File.OpenRead(tmp)) sha = Convert.ToHexString(SHA256.HashData(f)).ToLowerInvariant();
            if (sha != ZipSha256) return "O Piper baixado não confere (SHA-256 diferente). Nada foi instalado.";
            Directory.CreateDirectory(dir);
            var root = Path.GetFullPath(dir) + Path.DirectorySeparatorChar;
            using (var zip = ZipFile.OpenRead(tmp))
            {
                foreach (var e in zip.Entries)
                {
                    var target = Path.GetFullPath(Path.Combine(dir, e.FullName));
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;   // nada fora da pasta
                    if (e.FullName.EndsWith('/')) { Directory.CreateDirectory(target); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    e.ExtractToFile(target, true);
                }
            }
            return File.Exists(Path.Combine(dir, "piper", "piper.exe")) ? null : "O Piper não veio completo.";
        }
        catch (Exception ex) { return "Não deu para baixar o Piper: " + ex.Message; }
        finally { try { File.Delete(tmp); } catch { } }
    }

    /// <summary>Confere a voz escolhida (o .onnx precisa do .onnx.json do lado). Devolve o erro ou null.</summary>
    public static string? CheckVoice(string model)
    {
        if (!File.Exists(model) || !model.EndsWith(".onnx", StringComparison.OrdinalIgnoreCase)) return "Escolha o arquivo .onnx da voz.";
        if (!File.Exists(model + ".json")) return $"Falta o arquivo \"{Path.GetFileName(model)}.json\" na mesma pasta da voz (baixe os dois).";
        try { using var j = JsonDocument.Parse(File.ReadAllText(model + ".json")); if (!j.RootElement.TryGetProperty("audio", out _)) return "O .onnx.json da voz não parece do Piper."; }
        catch { return "O .onnx.json da voz não abriu."; }
        return null;
    }

    /// <summary>Fala uma frase com a voz (rate de −10 a 10, como a voz do Windows). WAV ou null.</summary>
    public byte[]? Speak(string text, string model, int rate, string? exe = null)
    {
        text = Regex.Replace(text ?? "", @"[\r\n\u0000-\u001f]+", " ").Trim();
        if (text.Length == 0) return null;
        double len = Math.Round(1.0 - Math.Clamp(rate, -10, 10) * 0.035, 2);   // 1,35 (devagar) … 0,65 (rápido)
        if (_p == null || _p.HasExited || _model != model || Math.Abs(_len - len) > 0.001) Start(model, len, exe ?? ExePath);
        var p = _p!;
        LastError = "";
        p.StandardInput.WriteLine(text);
        p.StandardInput.Flush();
        // o Piper responde o caminho do .wav numa linha; outra linha qualquer (aviso) é pulada
        var until = DateTime.UtcNow.AddSeconds(20);
        string? path = null;
        while (path == null)
        {
            var left = until - DateTime.UtcNow;
            if (left <= TimeSpan.Zero) { LastError = "o Piper não respondeu em 20 s"; Stop(); return null; }
            var line = p.StandardOutput.ReadLineAsync();
            if (!line.Wait(left)) { LastError = "o Piper não respondeu em 20 s"; Stop(); return null; }
            if (line.Result == null) { LastError = "o Piper fechou" + (p.HasExited ? $" (código {p.ExitCode})" : ""); Stop(); return null; }
            var l = line.Result.Trim();
            if (l.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) path = l;
        }
        try
        {
            var full = Path.GetFullPath(path);
            if (!full.StartsWith(Path.GetFullPath(_outDir), StringComparison.OrdinalIgnoreCase)) { LastError = "caminho fora da pasta: " + path; return null; }
            // espera o arquivo terminar de ser gravado (tamanho parado e maior que o cabeçalho)
            byte[]? wav = null; long lastLen = -1;
            for (int i = 0; i < 40; i++)
            {
                if (File.Exists(full))
                {
                    long size = new FileInfo(full).Length;
                    if (size > 44 && size == lastLen) { try { wav = File.ReadAllBytes(full); break; } catch (IOException) { } }
                    lastLen = size;
                }
                Thread.Sleep(50);
            }
            try { File.Delete(full); } catch { }
            if (wav == null) LastError = File.Exists(full) ? "o arquivo ficou vazio" : "o arquivo não apareceu: " + full;
            return wav;
        }
        catch (Exception ex) { LastError = ex.Message; return null; }
    }

    void Start(string model, double len, string exe)
    {
        Stop();
        Directory.CreateDirectory(_outDir);
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
        };
        psi.ArgumentList.Add("--model"); psi.ArgumentList.Add(model);
        psi.ArgumentList.Add("--output_dir"); psi.ArgumentList.Add(_outDir);
        psi.ArgumentList.Add("--length_scale"); psi.ArgumentList.Add(len.ToString(System.Globalization.CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("--sentence_silence"); psi.ArgumentList.Add("0.1");
        psi.ArgumentList.Add("-q");
        var p = Process.Start(psi) ?? throw new InvalidOperationException("o Piper não abriu");
        p.ErrorDataReceived += (_, _) => { };   // o Piper escreve avisos aqui; ler evita travar
        p.BeginErrorReadLine();
        _p = p; _model = model; _len = len;
    }

    void Stop()
    {
        var p = _p; _p = null;
        if (p == null) return;
        try { if (!p.HasExited) { p.StandardInput.Close(); if (!p.WaitForExit(1500)) p.Kill(true); } } catch { }
        try { p.Dispose(); } catch { }
    }

    public void Dispose()
    {
        Stop();
        try { if (Directory.Exists(_outDir)) Directory.Delete(_outDir, true); } catch { }
    }
}

/// <summary>
/// v6.66 — Voz paga pela internet: Azure (vozes neurais em português, ex.: Francisca e Antonio).
/// A chave e a região ficam só aqui, criptografadas para o usuário do Windows (DPAPI). O texto vai escapado no SSML.
/// </summary>
internal static class StudioAzureTts
{
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("VYRON-studio-azure-tts-v1");
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    static string KeyPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VYRON", "studio-azure.dat");

    record Cfg(string Key, string Region);

    public static string Region => Load()?.Region ?? "";
    public static bool HasKey => File.Exists(KeyPath);

    static Cfg? Load()
    {
        try { return File.Exists(KeyPath) ? JsonSerializer.Deserialize<Cfg>(ProtectedData.Unprotect(File.ReadAllBytes(KeyPath), Entropy, DataProtectionScope.CurrentUser)) : null; }
        catch { return null; }
    }

    public static string? Save(string key, string region)
    {
        key = (key ?? "").Trim(); region = (region ?? "").Trim().ToLowerInvariant();
        try
        {
            if (key.Length == 0) { File.Delete(KeyPath); return null; }
            if (key.Length > 200 || key.Any(char.IsWhiteSpace)) return "Essa chave não parece certa (cole só a chave).";
            if (!Regex.IsMatch(region, "^[a-z0-9]{3,30}$")) return "Região inválida (ex.: brazilsouth, eastus).";
            Directory.CreateDirectory(Path.GetDirectoryName(KeyPath)!);
            File.WriteAllBytes(KeyPath, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(new Cfg(key, region)), Entropy, DataProtectionScope.CurrentUser));
            return null;
        }
        catch (Exception ex) { return "Não deu para salvar a chave: " + ex.Message; }
    }

    /// <summary>Fala uma frase (rate −10 a 10). Devolve (WAV, null) ou (null, erro).</summary>
    public static (byte[]? Wav, string? Error) Speak(string text, string voice, int rate)
    {
        var c = Load();
        if (c == null) return (null, "Coloque a chave do Azure em \"Voz que lê o chat\".");
        voice = Regex.IsMatch(voice ?? "", "^[A-Za-z]{2,3}-[A-Za-z]{2,4}-[A-Za-z0-9]{2,40}Neural$") ? voice! : "pt-BR-FranciscaNeural";
        var lang = string.Join("-", voice.Split('-').Take(2));
        var pct = Math.Clamp(rate, -10, 10) * 5;
        var ssml = $"<speak version=\"1.0\" xmlns=\"http://www.w3.org/2001/10/synthesis\" xml:lang=\"{lang}\"><voice name=\"{voice}\"><prosody rate=\"{(pct >= 0 ? "+" : "")}{pct}%\">{SecurityElement.Escape(text)}</prosody></voice></speak>";
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"https://{c.Region}.tts.speech.microsoft.com/cognitiveservices/v1")
            { Content = new StringContent(ssml, Encoding.UTF8, "application/ssml+xml") };
            req.Headers.Add("Ocp-Apim-Subscription-Key", c.Key);
            req.Headers.Add("X-Microsoft-OutputFormat", "riff-24khz-16bit-mono-pcm");
            req.Headers.Add("User-Agent", "VYRON-Estudio");
            using var res = Http.Send(req);
            if (!res.IsSuccessStatusCode)
                return (null, (int)res.StatusCode switch
                {
                    401 or 403 => "A chave do Azure não foi aceita (confira a chave e a região).",
                    400 => $"O Azure não aceitou a voz \"{voice}\".",
                    429 => "O Azure pediu para ir mais devagar (ou acabou a cota grátis do mês).",
                    _ => $"O Azure não respondeu (erro {(int)res.StatusCode}).",
                });
            using var ms = new MemoryStream(); res.Content.ReadAsStream().CopyTo(ms);
            var wav = ms.ToArray();
            return wav.Length > 44 && wav.Length < 8 * 1024 * 1024 ? (wav, null) : (null, "O Azure mandou um áudio vazio.");
        }
        catch (Exception ex) { return (null, "Não deu para falar com o Azure: " + ex.Message); }
    }
}

/// <summary>
/// v6.69 — ElevenLabs: vozes muito naturais pela internet (pagas por letra). A chave fica só aqui (DPAPI); a página nunca
/// recebe a chave. Conta as letras mandadas no dia e respeita o limite por dia escolhido (sem surpresa na conta).
/// </summary>
internal static class StudioEleven
{
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("VYRON-studio-eleven-v1");
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };
    static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VYRON");
    static string KeyPath => Path.Combine(Dir, "studio-eleven.dat");
    static string CountPath => Path.Combine(Dir, "studio-eleven-count.txt");
    public const string DefaultModel = "eleven_flash_v2_5";
    public static bool HasKey => File.Exists(KeyPath);
    public static bool ValidVoice(string? v) => v != null && Regex.IsMatch(v, "^[A-Za-z0-9]{10,40}$");
    static bool ValidModel(string? m) => m != null && Regex.IsMatch(m, "^[a-z0-9_]{3,40}$");

    public static string? Save(string key)
    {
        key = (key ?? "").Trim();
        try
        {
            if (key.Length == 0) { File.Delete(KeyPath); return null; }
            if (key.Length > 200 || key.Any(char.IsWhiteSpace)) return "Essa chave não parece certa (cole só a chave).";
            Directory.CreateDirectory(Dir);
            File.WriteAllBytes(KeyPath, ProtectedData.Protect(Encoding.UTF8.GetBytes(key), Entropy, DataProtectionScope.CurrentUser));
            return null;
        }
        catch (Exception ex) { return "Não deu para salvar a chave: " + ex.Message; }
    }

    static string? Key()
    {
        try { return File.Exists(KeyPath) ? Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(KeyPath), Entropy, DataProtectionScope.CurrentUser)) : null; }
        catch { return null; }
    }

    /// <summary>Letras mandadas hoje.</summary>
    public static int Today()
    {
        try { if (!File.Exists(CountPath)) return 0; var p = File.ReadAllText(CountPath).Split(' '); return p.Length == 2 && p[0] == DateTime.Now.ToString("yyyy-MM-dd") && int.TryParse(p[1], out var n) ? n : 0; }
        catch { return 0; }
    }
    static void Count(int chars) { try { Directory.CreateDirectory(Dir); File.WriteAllText(CountPath, DateTime.Now.ToString("yyyy-MM-dd") + " " + (Today() + chars)); } catch { } }

    /// <summary>As vozes da conta (nome e id). Devolve (lista, null) ou (null, erro).</summary>
    public static async Task<(object[]? Voices, string? Error)> Voices()
    {
        var key = Key();
        if (string.IsNullOrEmpty(key)) return (null, "Coloque a chave do ElevenLabs primeiro.");
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.elevenlabs.io/v2/voices?page_size=100");
            req.Headers.Add("xi-api-key", key);
            using var res = await Http.SendAsync(req);
            if (!res.IsSuccessStatusCode) return (null, (int)res.StatusCode is 401 or 403 ? "A chave do ElevenLabs não foi aceita." : $"O ElevenLabs não respondeu (erro {(int)res.StatusCode}).");
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            var list = new List<object>();
            foreach (var v in doc.RootElement.GetProperty("voices").EnumerateArray())
            {
                var id = v.TryGetProperty("voice_id", out var i) ? i.GetString() : null;
                if (!ValidVoice(id)) continue;
                var name = v.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                list.Add(new { id, name = name.Length > 60 ? name[..60] : name });
                if (list.Count >= 100) break;
            }
            return (list.ToArray(), null);
        }
        catch (Exception ex) { return (null, "Não deu para falar com o ElevenLabs: " + ex.Message); }
    }

    /// <summary>Fala uma frase (rate −10 a 10). Devolve (MP3, null) ou (null, erro).</summary>
    public static (byte[]? Audio, string? Error) Speak(string text, string voiceAndModel, int rate, int dailyLimit)
    {
        var key = Key();
        if (string.IsNullOrEmpty(key)) return (null, "Coloque a chave do ElevenLabs em \"Voz que lê o chat\".");
        var parts = (voiceAndModel ?? "").Split('|');
        var voice = parts[0]; var model = parts.Length > 1 && ValidModel(parts[1]) ? parts[1] : DefaultModel;
        if (!ValidVoice(voice)) return (null, "Escolha a voz do ElevenLabs (\"Carregar minhas vozes\").");
        if (Today() + text.Length > Math.Clamp(dailyLimit, 1000, 10_000_000)) return (null, "Chegou no limite de letras de hoje do ElevenLabs (mude em \"Letras por dia\").");
        var speed = Math.Round(Math.Clamp(1.0 + Math.Clamp(rate, -10, 10) * 0.025, 0.75, 1.2), 2);
        var body = JsonSerializer.Serialize(new { text, model_id = model, voice_settings = new { stability = 0.5, similarity_boost = 0.75, speed } });
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"https://api.elevenlabs.io/v1/text-to-speech/{voice}?output_format=mp3_44100_128")
            { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            req.Headers.Add("xi-api-key", key);
            using var res = Http.Send(req);
            if (!res.IsSuccessStatusCode)
                return (null, (int)res.StatusCode switch
                {
                    401 or 403 => "A chave do ElevenLabs não foi aceita (ou acabaram os créditos).",
                    404 => "Essa voz não existe na sua conta do ElevenLabs.",
                    422 => $"O ElevenLabs não aceitou o pedido (modelo \"{model}\"?).",
                    429 => "O ElevenLabs pediu para ir mais devagar (muitas frases ao mesmo tempo).",
                    _ => $"O ElevenLabs não respondeu (erro {(int)res.StatusCode}).",
                });
            using var ms = new MemoryStream(); res.Content.ReadAsStream().CopyTo(ms);
            var audio = ms.ToArray();
            if (audio.Length < 200 || audio.Length > 8 * 1024 * 1024) return (null, "O ElevenLabs mandou um áudio vazio.");
            Count(text.Length);
            return (audio, null);
        }
        catch (Exception ex) { return (null, "Não deu para falar com o ElevenLabs: " + ex.Message); }
    }
}
