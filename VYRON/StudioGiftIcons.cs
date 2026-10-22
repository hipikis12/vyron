using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

namespace Vyron;

/// <summary>
/// v6.71 — Figurinha dos presentes na "tabela de presentes" do Estúdio. A imagem vem do próprio TikTok (o endereço que
/// chega junto com o presente), mas é baixada aqui, nunca pela página: assim o vídeo não fica "sujo" para o navegador
/// e a página não consegue pedir nada fora do TikTok.
/// • Só https, só os servidores de imagem do TikTok (lista fixa), sem seguir redirecionamento.
/// • No máximo 256 KB, e precisa ser imagem de verdade (PNG, JPEG, GIF ou WebP pelo começo do arquivo).
/// • Guardada em %LocalAppData%\VYRON\gift-icons (o nome do arquivo é o SHA-256 do endereço).
/// • No máximo 4 downloads ao mesmo tempo e 60 por hora.
/// </summary>
internal static class StudioGiftIcons
{
    const int MaxBytes = 256 * 1024;
    static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(10) };
    static readonly string[] Hosts = { ".tiktokcdn.com", ".tiktokcdn-us.com", ".tiktokcdn-eu.com", ".ibyteimg.com", ".byteimg.com" };
    static readonly SemaphoreSlim Gate = new(4);
    static readonly object Lock = new();
    static readonly Queue<long> Recent = new();
    static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VYRON", "gift-icons");

    /// <summary>O endereço pode ser baixado? (https, porta padrão, servidor de imagem do TikTok, sem usuário/senha.)</summary>
    public static bool Allowed(string? url)
    {
        if (string.IsNullOrEmpty(url) || url.Length > 600) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return false;
        if (u.Scheme != Uri.UriSchemeHttps || !u.IsDefaultPort || u.UserInfo.Length > 0 || u.HostNameType != UriHostNameType.Dns) return false;
        var host = u.IdnHost.ToLowerInvariant();
        return Hosts.Any(h => host.EndsWith(h, StringComparison.Ordinal) && host.Length > h.Length);
    }

    static bool IsImage(byte[] b) =>
        b.Length > 12 && (
            (b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) ||                       // PNG
            (b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) ||                                         // JPEG
            (b[0] == 0x47 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x38) ||                       // GIF
            (b[0] == 0x52 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x46 && b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50));   // WebP

    static string CachePath(string url) => Path.Combine(Dir, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..32].ToLowerInvariant() + ".img");

    /// <summary>A imagem (do disco ou baixada agora), ou null.</summary>
    public static async Task<byte[]?> Get(string? url)
    {
        if (!Allowed(url)) return null;
        var path = CachePath(url!);
        try
        {
            if (File.Exists(path) && new FileInfo(path).Length <= MaxBytes)
            {
                var b = await File.ReadAllBytesAsync(path);
                if (IsImage(b)) return b;
            }
        }
        catch { }
        lock (Lock)
        {
            var now = Environment.TickCount64;
            while (Recent.Count > 0 && now - Recent.Peek() > 3_600_000) Recent.Dequeue();
            if (Recent.Count >= 60) return null;
            Recent.Enqueue(now);
        }
        if (!await Gate.WaitAsync(TimeSpan.FromSeconds(15))) return null;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            using var res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
            if ((int)res.StatusCode != 200) return null;
            if (res.Content.Headers.ContentLength is long len && len > MaxBytes) return null;
            await using var s = await res.Content.ReadAsStreamAsync();
            using var ms = new MemoryStream();
            var buf = new byte[16 * 1024];
            int n;
            while ((n = await s.ReadAsync(buf)) > 0)
            {
                if (ms.Length + n > MaxBytes) return null;
                ms.Write(buf, 0, n);
            }
            var bytes = ms.ToArray();
            if (!IsImage(bytes)) return null;
            try { Directory.CreateDirectory(Dir); await File.WriteAllBytesAsync(path, bytes); } catch { }
            return bytes;
        }
        catch { return null; }
        finally { Gate.Release(); }
    }
}
