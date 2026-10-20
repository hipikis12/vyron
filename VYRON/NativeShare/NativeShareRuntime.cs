using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;

namespace Vyron.NativeShare;

/// <summary>
/// v6.44 — O livekit_ffi.dll (núcleo nativo oficial do LiveKit, ~25 MB) só é baixado quando alguém usa o laboratório da
/// tela nativa: vem do GitHub do LiveKit (release livekit-ffi/v0.12.83) e só é usado se o arquivo baixado tiver
/// exatamente o SHA-256 conferido aqui. Fica em %LocalAppData%\VYRON\tools\livekit-ffi-0.12.83.
/// A versão precisa ser a mesma do protocolo em NativeShare\Protocol.
/// </summary>
internal static class NativeShareRuntime
{
    public const string FfiVersion = "0.12.83";
    const string ZipUrl = "https://github.com/livekit/rust-sdks/releases/download/livekit-ffi/v" + FfiVersion + "/ffi-windows-x86_64.zip";
    const string ZipSha256 = "518b6f6952b440f11f6c1c5e36e5dad68de249e29a76b77c81eda82579634308";

    static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VYRON", "tools", "livekit-ffi-" + FfiVersion);
    public static string DllPath => Path.Combine(Dir, "livekit_ffi.dll");
    static string OkMark => Path.Combine(Dir, "ok.sha256");

    /// <summary>Já baixado e conferido.</summary>
    public static bool Ready => File.Exists(DllPath) && File.Exists(OkMark) && SafeRead(OkMark) == ZipSha256;

    static string SafeRead(string f) { try { return File.ReadAllText(f).Trim(); } catch { return ""; } }

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };

    /// <summary>Baixa e confere. Devolve o erro, ou null.</summary>
    public static async Task<string?> EnsureAsync(Action<int> progress)
    {
        if (Ready) return null;
        var tmp = Path.Combine(Path.GetTempPath(), "vyron-livekit-ffi-" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            Directory.CreateDirectory(Dir);
            using (var r = await Http.GetAsync(ZipUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                if (!r.IsSuccessStatusCode) return $"O download do LiveKit respondeu {(int)r.StatusCode}.";
                var total = r.Content.Headers.ContentLength ?? 11L * 1024 * 1024;
                await using var src = await r.Content.ReadAsStreamAsync();
                await using var dst = File.Create(tmp);
                var buf = new byte[1 << 16]; long got = 0; int n, last = -1;
                while ((n = await src.ReadAsync(buf)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n)); got += n;
                    if (got > 64L * 1024 * 1024) return "O arquivo do LiveKit veio grande demais.";
                    int pct = (int)Math.Min(99, got * 100 / Math.Max(1, total));
                    if (pct != last) { last = pct; progress(pct); }
                }
            }
            string hash;
            await using (var f = File.OpenRead(tmp)) hash = Convert.ToHexString(await SHA256.HashDataAsync(f)).ToLowerInvariant();
            if (hash != ZipSha256) return "O arquivo do LiveKit baixado não confere (SHA-256 diferente) — não foi usado.";
            using (var zip = ZipFile.OpenRead(tmp))
            {
                var entry = zip.Entries.FirstOrDefault(e => e.Name.Equals("livekit_ffi.dll", StringComparison.OrdinalIgnoreCase));
                if (entry == null) return "O arquivo do LiveKit não tem o livekit_ffi.dll.";
                var part = DllPath + ".part";
                entry.ExtractToFile(part, true);
                File.Move(part, DllPath, true);
                var lic = zip.Entries.FirstOrDefault(e => e.Name.Equals("LICENSE.md", StringComparison.OrdinalIgnoreCase));
                lic?.ExtractToFile(Path.Combine(Dir, "LICENSE.md"), true);
            }
            File.WriteAllText(OkMark, ZipSha256);
            progress(100);
            return null;
        }
        catch (Exception ex) { return "Não deu para baixar o LiveKit: " + ex.Message; }
        finally { try { File.Delete(tmp); } catch { } }
    }
}
