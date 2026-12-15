using System.IO;

namespace Vyron;

/// <summary>
/// v5.0 — Bibliotecas das páginas de voz (LiveKit e a supressão de ruído com IA RNNoise).
/// Ficam no servidor VYRON (baixadas pelo server-setup.sh) e o app copia para a pasta local das páginas
/// (…\AppData\Local\VYRON\web\vendor) só quando a versão muda. A página nunca carrega nada da internet direto.
/// </summary>
internal static class WebVendor
{
    static readonly SemaphoreSlim Gate = new(1, 1);
    static readonly string[] Required = { "livekit-client.umd.js" };
    static readonly string[] Optional = { "rnnoise-worklet.js", "rnnoise.wasm", "rnnoise_simd.wasm" };

    public static string Dir => Path.Combine(MessageView.WebDir(), "vendor");

    /// <summary>Supressão de ruído com IA disponível neste computador?</summary>
    public static bool HasAi => File.Exists(Path.Combine(Dir, "rnnoise-worklet.js")) && File.Exists(Path.Combine(Dir, "rnnoise.wasm"));
    public static bool HasLiveKit => File.Exists(Path.Combine(Dir, "livekit-client.umd.js"));
    /// <summary>v7.37: supressão de ruído forte (DeepFilterNet) — só se o servidor tiver os arquivos (tools/deepfilternet).</summary>
    static readonly string[] DeepFilterFiles = { "deepfilter/df.js", "deepfilter/df_bg.wasm", "deepfilter/model.tar.gz" };
    public static bool HasDeepFilter => DeepFilterFiles.All(f => File.Exists(Path.Combine(Dir, f)));

    /// <summary>Garante as bibliotecas na versão do servidor. version null = pergunta ao servidor.</summary>
    public static async Task<bool> EnsureAsync(string? version = null, bool needLiveKit = true)
    {
        await Gate.WaitAsync();
        try
        {
            var api = new ApiClient();
            if (string.IsNullOrWhiteSpace(version))
            {
                try { version = System.Text.Encoding.UTF8.GetString(await api.VendorFile("VERSION")).Trim(); }
                catch { return needLiveKit ? HasLiveKit : HasAi; }   // servidor antigo ou fora do ar: usa o que já tem
            }
            Directory.CreateDirectory(Dir);
            var stamp = Path.Combine(Dir, "VERSION");
            bool current = File.Exists(stamp) && File.ReadAllText(stamp).Trim() == version && HasLiveKit;
            if (!current)
            {
                bool all = true;
                foreach (var f in Required.Concat(Optional))
                {
                    try { await Save(api, f); }
                    catch { all = false; }   // o que já existe continua valendo; tenta de novo na próxima vez
                }
                if (all) File.WriteAllText(stamp, version);
            }
            // v7.37: a IA forte é opcional e tem a própria versão (deepfilter/VERSION); servidor sem ela: segue sem
            try
            {
                var dfv = System.Text.Encoding.UTF8.GetString(await api.VendorFile("deepfilter/VERSION")).Trim();
                var dfStamp = Path.Combine(Dir, "deepfilter", "VERSION");
                if (dfv.Length > 0 && !(HasDeepFilter && File.Exists(dfStamp) && File.ReadAllText(dfStamp).Trim() == dfv))
                {
                    foreach (var f in DeepFilterFiles) await Save(api, f);
                    File.WriteAllText(dfStamp, dfv);
                }
            }
            catch { }
            return needLiveKit ? HasLiveKit : HasAi;
        }
        catch { return needLiveKit ? HasLiveKit : HasAi; }
        finally { Gate.Release(); }
    }

    /// <summary>v6.28: recorte do fundo da câmera no Estúdio (MediaPipe Selfie Segmentation, vem do servidor do VYRON).</summary>
    public static bool HasBlur => File.Exists(Path.Combine(Dir, "selfie_segmentation.js"));
    static readonly System.Text.RegularExpressions.Regex BlurFile = new("^selfie_segmentation[a-z0-9_.-]{0,60}$");

    public static async Task<bool> EnsureBlurAsync()
    {
        await Gate.WaitAsync();
        try
        {
            var api = new ApiClient();
            string version;
            try { version = System.Text.Encoding.UTF8.GetString(await api.VendorFile("mp-version")).Trim(); }
            catch { return HasBlur; }
            Directory.CreateDirectory(Dir);
            var stamp = Path.Combine(Dir, "mp-version");
            if (HasBlur && File.Exists(stamp) && File.ReadAllText(stamp).Trim() == version) return true;
            var names = System.Text.Encoding.UTF8.GetString(await api.VendorFile("mp-files"))
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(n => BlurFile.IsMatch(n)).Distinct().ToList();
            if (names.Count == 0) return HasBlur;
            foreach (var n in names) await Save(api, n);
            File.WriteAllText(stamp, version);
            return HasBlur;
        }
        catch { return HasBlur; }
        finally { Gate.Release(); }
    }

    static async Task Save(ApiClient api, string file)
    {
        var bytes = await api.VendorFile(file);
        if (bytes.Length == 0) throw new IOException("arquivo vazio");
        var path = Path.Combine(Dir, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);   // v7.37: deepfilter/
        var tmp = path + ".tmp";
        await File.WriteAllBytesAsync(tmp, bytes);
        File.Move(tmp, path, overwrite: true);
    }
}
