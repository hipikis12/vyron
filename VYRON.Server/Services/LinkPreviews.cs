using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using SkiaSharp;

namespace Vyron.Server.Services;

/// <summary>
/// v7.01 — Prévia de links nos canais de texto e nas DMs (como no Discord): título, descrição, site, cor e imagem.
/// Quem busca a página é o SERVIDOR (o IP de quem lê nunca vai para o site do link) e com as regras anti-SSRF:
/// só http/https nas portas 80/443, sem usuário/senha na URL, só IP público (conferido na hora de conectar, então um
/// DNS que "troca" para 127.0.0.1/10.x depois da conferência também não passa), no máximo 4 redirecionamentos (cada um
/// conferido de novo), 6 s por pedido, só HTML (lê até achar o fim do &lt;head&gt;, no máximo 768 KB) ou imagem (até 10 MB).
/// A imagem é sempre decodificada e regravada como WebP pequeno (nunca repassa o arquivo original: sem SVG/HTML disfarçado,
/// sem EXIF/GPS) e só sai por /api/embeds/img com assinatura do servidor — não serve de proxy aberto para qualquer URL.
/// Fica guardado: prévia em memória (6 h; falha 30 min) e imagem em Data/embeds (3 dias, até 300 MB).
/// </summary>
public sealed class LinkPreviews
{
    public sealed record ImageInfo(string Src, int W, int H);
    public sealed record Preview(string Url, string Kind, string? Site, string? Title, string? Description, string? Color, ImageInfo? Image, bool Large, bool Video);

    const int MaxHtml = 768 * 1024, MaxImage = 10 * 1024 * 1024, MaxSide = 800, MaxCache = 4000;
    static readonly TimeSpan Ok = TimeSpan.FromHours(6), Fail = TimeSpan.FromMinutes(30);
    readonly ConcurrentDictionary<string, (DateTime At, Task<Preview?> Task)> _cache = new();
    readonly SemaphoreSlim _fetch = new(6), _decode = new(2);
    readonly string _dir = Path.Combine("Data", "embeds");
    readonly int _testPort;   // só para o teste automático (CI): libera 127.0.0.1 NESSA porta — nunca use em produção
    readonly ILogger<LinkPreviews> _log;
    readonly HttpClient _http;
    readonly byte[] _signKey;
    DateTime _nextSweep = DateTime.MinValue;

    public LinkPreviews(IConfiguration cfg, ILogger<LinkPreviews> log)
    {
        _log = log;
        _testPort = cfg.GetValue<int?>("LinkPreview:AllowLoopbackPort") ?? 0;
        if (_testPort > 0) log.LogWarning("Prévia de links: 127.0.0.1:{Port} liberado (LinkPreview:AllowLoopbackPort) — só para teste automático.", _testPort);
        try { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); } catch { }   // sites em windows-1252/iso-8859-x
        _signKey = HMACSHA256.HashData(Encoding.UTF8.GetBytes(JwtService.SigningKey ?? "vyron"), Encoding.UTF8.GetBytes("vyron-embed-img-v1"));
        _http = CreateClient();
    }

    // ── endereço ───────────────────────────────────────────────
    /// <summary>A URL que pode ter prévia (null = não). Tira o "#..." do fim.</summary>
    public Uri? Normalize(string? url)
    {
        url = (url ?? "").Trim();
        if (url.Length is < 10 or > 2048) return null;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return null;
        if (!Allowed(u)) return null;
        var b = new UriBuilder(u) { Fragment = "" };
        return b.Uri;
    }

    bool Allowed(Uri u)
    {
        if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps) return false;
        if (!string.IsNullOrEmpty(u.UserInfo)) return false;
        if (u.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6)) return false;
        var host = u.IdnHost.TrimEnd('.');
        if (TestLoopback(u)) return true;
        if (u.Port != 80 && u.Port != 443) return false;
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase)) return false;
        if (u.HostNameType == UriHostNameType.Dns && !host.Contains('.')) return false;   // "http://banco/" (nome da rede interna)
        if (IPAddress.TryParse(u.Host.Trim('[', ']'), out var ip) && OutgoingBots.IsPrivate(ip)) return false;
        return true;
    }

    bool TestLoopback(Uri u) => _testPort > 0 && u.Port == _testPort && u.Host == "127.0.0.1";

    HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            ConnectTimeout = TimeSpan.FromSeconds(4),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            MaxConnectionsPerServer = 4,
            UseCookies = false,
            UseProxy = false,
            // a conferência do IP é feita AQUI, na hora de conectar (vale também para os redirecionamentos)
            ConnectCallback = async (ctx, ct) =>
            {
                var host = ctx.DnsEndPoint.Host;
                IPAddress[] addresses = IPAddress.TryParse(host.Trim('[', ']'), out var lit) ? new[] { lit } : await Dns.GetHostAddressesAsync(host, ct);
                bool test = _testPort > 0 && ctx.DnsEndPoint.Port == _testPort;
                var ip = addresses.FirstOrDefault(a => !OutgoingBots.IsPrivate(a) || (test && IPAddress.IsLoopback(a) && a.AddressFamily == AddressFamily.InterNetwork))
                    ?? throw new HttpRequestException("Endereço de rede interna (não permitido).");
                var socket = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try { await socket.ConnectAsync(new IPEndPoint(ip, ctx.DnsEndPoint.Port), ct); return new NetworkStream(socket, ownsSocket: true); }
                catch { socket.Dispose(); throw; }
            }
        };
        var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; VyronBot/1.0; +https://vyronbr.com.br)");
        http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("pt-BR,pt;q=0.9,en;q=0.6");
        return http;
    }

    // ── prévia ─────────────────────────────────────────────────
    /// <summary>Prévia do link (null = sem prévia). Pedidos iguais ao mesmo tempo esperam a mesma busca.</summary>
    public Task<Preview?> Get(Uri url)
    {
        var key = url.AbsoluteUri;
        var now = DateTime.UtcNow;
        if (_cache.TryGetValue(key, out var hit))
        {
            var age = now - hit.At;
            var done = hit.Task.IsCompleted;
            var good = done && hit.Task.Status == TaskStatus.RanToCompletion && hit.Task.Result != null;
            if (!done || age < (good ? Ok : Fail)) return hit.Task;
        }
        Trim(now);
        var task = Fetch(url);
        _cache[key] = (now, task);
        return task;
    }

    /// <summary>Esquenta o cache com os links de uma mensagem nova (quem receber já vê a prévia pronta).</summary>
    public void Warm(string? text)
    {
        foreach (var u in UrlsIn(text).Take(3))
            if (Normalize(u) is Uri n) _ = Get(n);   // Fetch nunca lança
    }

    static readonly Regex UrlRe = new(@"(?<![<\w])https?://[^\s<>]+[^\s<>.,:;""')\]!?]", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex CodeRe = new(@"```[\s\S]*?```|`[^`\n]+`", RegexOptions.Compiled);
    /// <summary>Links da mensagem que ganham prévia (fora de código; "&lt;link&gt;" não ganha, como no Discord).</summary>
    public static IEnumerable<string> UrlsIn(string? text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains("http", StringComparison.OrdinalIgnoreCase)) yield break;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in UrlRe.Matches(CodeRe.Replace(text, " ")))
            if (seen.Add(m.Value)) yield return m.Value;
    }

    void Trim(DateTime now)
    {
        if (_cache.Count < MaxCache) return;
        foreach (var kv in _cache)
            if (kv.Value.Task.IsCompleted && now - kv.Value.At > Fail) _cache.TryRemove(kv.Key, out _);
        if (_cache.Count < MaxCache) return;
        foreach (var kv in _cache.OrderBy(x => x.Value.At).Take(_cache.Count / 2)) _cache.TryRemove(kv.Key, out _);
    }

    async Task<Preview?> Fetch(Uri url)
    {
        await Task.Yield();
        await _fetch.WaitAsync();
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var resp = await Send(url, "text/html,application/xhtml+xml;q=0.9,image/*;q=0.8,*/*;q=0.1", cts.Token);
            if (resp == null || !resp.IsSuccessStatusCode) return null;
            var final = resp.RequestMessage?.RequestUri ?? url;
            var type = resp.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? "";
            if (type.StartsWith("image/"))
            {
                var img = await StoreImage(final, resp, cts.Token);
                return img == null ? null : new Preview(url.AbsoluteUri, "image", null, null, null, null, img, true, false);
            }
            if (type is not ("text/html" or "application/xhtml+xml")) return null;
            var head = await ReadHead(resp, cts.Token);
            var meta = ParseHead(head);
            string? M(params string[] keys) { foreach (var k in keys) if (meta.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v)) return v; return null; }

            var title = Clean(M("og:title", "twitter:title") ?? meta.GetValueOrDefault("<title>"), 256);
            var desc = Clean(M("og:description", "twitter:description", "description"), 350);
            var site = Clean(M("og:site_name", "application-name"), 100) ?? HostLabel(final);
            var color = Color(M("theme-color"));
            var card = (M("twitter:card") ?? "").ToLowerInvariant();
            var ogType = (M("og:type") ?? "").ToLowerInvariant();
            bool video = ogType.StartsWith("video") || M("og:video", "og:video:url", "og:video:secure_url") != null || card == "player";
            ImageInfo? image = null;
            var imgRaw = M("og:image:secure_url", "og:image", "og:image:url", "twitter:image", "twitter:image:src");
            if (imgRaw != null && Uri.TryCreate(final, WebUtility.HtmlDecode(imgRaw).Trim(), out var imgUrl) && Normalize(imgUrl.AbsoluteUri) is Uri safeImg)
            {
                try
                {
                    using var ir = await Send(safeImg, "image/avif,image/webp,image/png,image/jpeg,image/gif,image/*;q=0.8", cts.Token);
                    if (ir != null && ir.IsSuccessStatusCode && (ir.Content.Headers.ContentType?.MediaType ?? "").StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                        image = await StoreImage(safeImg, ir, cts.Token);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException) { }
            }
            if (title == null && desc == null && image == null) return null;
            bool large = image != null && (card == "summary_large_image" || video || (card.Length == 0 && image.W >= 400 && image.W >= image.H * 1.3));
            return new Preview(url.AbsoluteUri, "link", site, title, desc, color, image, large, video);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or IOException or InvalidOperationException or UriFormatException)
        {
            return null;
        }
        catch (Exception ex)
        {
            _log.LogWarning("Prévia de link falhou ({Host}): {Error}", url.Host, ex.Message);
            return null;
        }
        finally { _fetch.Release(); }
    }

    /// <summary>GET seguindo até 4 redirecionamentos, cada um conferido pelas mesmas regras.</summary>
    async Task<HttpResponseMessage?> Send(Uri url, string accept, CancellationToken ct)
    {
        var cur = url;
        for (int hop = 0; hop <= 4; hop++)
        {
            var req = new HttpRequestMessage(HttpMethod.Get, cur);
            req.Headers.TryAddWithoutValidation("Accept", accept);
            var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            var code = (int)resp.StatusCode;
            if (code is >= 300 and < 400 && resp.Headers.Location is Uri loc)
            {
                resp.Dispose();
                var next = loc.IsAbsoluteUri ? loc : new Uri(cur, loc);
                if (Normalize(next.AbsoluteUri) is not Uri ok) return null;
                cur = ok; continue;
            }
            return resp;
        }
        return null;
    }

    static async Task<string> ReadHead(HttpResponseMessage resp, CancellationToken ct)
    {
        if (resp.Content.Headers.ContentLength is long len && len > 50L * 1024 * 1024) return "";
        await using var s = await resp.Content.ReadAsStreamAsync(ct);
        var buf = new byte[MaxHtml];
        int n = 0;
        while (n < buf.Length)
        {
            var r = await s.ReadAsync(buf.AsMemory(n, Math.Min(16384, buf.Length - n)), ct);
            if (r <= 0) break;
            var from = Math.Max(0, n - 8); n += r;
            // achou o fim do <head> (ou o começo do <body>): o resto não interessa
            if (IndexOfAscii(buf, from, n, "</head") >= 0 || IndexOfAscii(buf, from, n, "<body") >= 0) break;
        }
        var enc = Charset(resp.Content.Headers.ContentType?.CharSet) ?? SniffCharset(buf, n) ?? Encoding.UTF8;
        return enc.GetString(buf, 0, n);
    }

    static int IndexOfAscii(byte[] buf, int from, int to, string needle)
    {
        for (int i = from; i <= to - needle.Length; i++)
        {
            int j = 0;
            for (; j < needle.Length; j++) { var c = buf[i + j]; if (c >= 'A' && c <= 'Z') c = (byte)(c + 32); if (c != needle[j]) break; }
            if (j == needle.Length) return i;
        }
        return -1;
    }

    static Encoding? Charset(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        try { return Encoding.GetEncoding(name.Trim().Trim('"', '\'')); } catch { return null; }
    }

    static readonly Regex MetaCharset = new(@"<meta[^>]+charset\s*=\s*[""']?\s*([\w-]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static Encoding? SniffCharset(byte[] buf, int n)
    {
        var ascii = Encoding.ASCII.GetString(buf, 0, Math.Min(n, 4096));
        var m = MetaCharset.Match(ascii);
        return m.Success ? Charset(m.Groups[1].Value) : null;
    }

    static readonly Regex MetaRe = new(@"<meta\b([^>]*)>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex AttrRe = new(@"([a-zA-Z_:][-a-zA-Z0-9_:.]*)\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s""'>]+))", RegexOptions.Compiled);
    static readonly Regex TitleRe = new(@"<title\b[^>]*>([\s\S]{0,2000}?)</title>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex CommentRe = new(@"<!--[\s\S]*?-->|<script\b[\s\S]*?</script>|<style\b[\s\S]*?</style>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>As &lt;meta&gt; do &lt;head&gt; (property/name → content) e o &lt;title&gt;. A primeira de cada nome vale.</summary>
    public static Dictionary<string, string> ParseHead(string html)
    {
        var res = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        html = CommentRe.Replace(html, " ");
        foreach (Match m in MetaRe.Matches(html))
        {
            string? key = null, content = null;
            foreach (Match a in AttrRe.Matches(m.Groups[1].Value))
            {
                var name = a.Groups[1].Value.ToLowerInvariant();
                var val = a.Groups[2].Success ? a.Groups[2].Value : a.Groups[3].Success ? a.Groups[3].Value : a.Groups[4].Value;
                if (name is "property" or "name" or "itemprop") key ??= val.Trim().ToLowerInvariant();
                else if (name == "content") content = val;
            }
            if (key != null && content != null && !res.ContainsKey(key)) res[key] = content;
            if (res.Count > 300) break;
        }
        var t = TitleRe.Match(html);
        if (t.Success) res["<title>"] = t.Groups[1].Value;
        return res;
    }

    static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);
    static string? Clean(string? s, int max)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = WebUtility.HtmlDecode(WebUtility.HtmlDecode(s));   // muitos sites escapam duas vezes ("&amp;amp;")
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) if (!char.IsControl(c) || c == '\n') sb.Append(c);
        s = Spaces.Replace(sb.ToString().Replace("\n", " "), " ").Trim();
        if (s.Length == 0) return null;
        if (s.Length > max) s = s[..(max - 1)].TrimEnd() + "…";
        return s;
    }

    static string HostLabel(Uri u) { var h = u.IdnHost; return h.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? h[4..] : h; }

    static readonly Regex ColorRe = new(@"^#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{6})$", RegexOptions.Compiled);
    static string? Color(string? c) { c = c?.Trim(); return c != null && ColorRe.IsMatch(c) ? c.ToLowerInvariant() : null; }

    // ── imagem ─────────────────────────────────────────────────
    public string Sign(string url) => Convert.ToHexString(HMACSHA256.HashData(_signKey, Encoding.UTF8.GetBytes(url)))[..32].ToLowerInvariant();
    public bool Verify(string url, string? sig) => sig != null && sig.Length == 32 && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sign(url)), Encoding.ASCII.GetBytes(sig.ToLowerInvariant()));
    string FileOf(string url) => Path.Combine(_dir, Sign(url) + ".webp");
    string Src(string url) => "/api/embeds/img?u=" + Uri.EscapeDataString(url) + "&s=" + Sign(url);

    async Task<ImageInfo?> StoreImage(Uri url, HttpResponseMessage resp, CancellationToken ct)
    {
        var key = url.AbsoluteUri;
        var path = FileOf(key);
        if (File.Exists(path) && Dims(path) is { } d0) return new ImageInfo(Src(key), d0.Item1, d0.Item2);
        if (resp.Content.Headers.ContentLength is long len && len > MaxImage) return null;
        var data = await ReadAll(resp, MaxImage, ct);
        if (data == null || data.Length == 0) return null;
        await _decode.WaitAsync(ct);
        try
        {
            var r = Reencode(data);
            if (r == null) return null;
            Directory.CreateDirectory(_dir);
            var tmp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
            await File.WriteAllBytesAsync(tmp, r.Value.Bytes, ct);
            File.Move(tmp, path, true);
            Sweep();
            return new ImageInfo(Src(key), r.Value.W, r.Value.H);
        }
        finally { _decode.Release(); }
    }

    static async Task<byte[]?> ReadAll(HttpResponseMessage resp, int max, CancellationToken ct)
    {
        await using var s = await resp.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        var buf = new byte[81920];
        int r;
        while ((r = await s.ReadAsync(buf, ct)) > 0)
        {
            if (ms.Length + r > max) return null;
            ms.Write(buf, 0, r);
        }
        return ms.ToArray();
    }

    /// <summary>Decodifica e regrava como WebP de até 800 px (só o 1º quadro de GIF). null = não é imagem que abre.</summary>
    static (byte[] Bytes, int W, int H)? Reencode(byte[] data)
    {
        using var codec = SKCodec.Create(new SKMemoryStream(data));
        if (codec == null) return null;
        int w = codec.Info.Width, h = codec.Info.Height;
        if (w < 16 || h < 16 || (long)w * h > 40_000_000) return null;   // ícone minúsculo (pixel de rastreio) ou gigante
        var scale = Math.Min(1f, (float)MaxSide / Math.Max(w, h));
        var sd = codec.GetScaledDimensions(scale);
        var info = new SKImageInfo(sd.Width, sd.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var decoded = new SKBitmap(info);
        var res = codec.GetPixels(info, decoded.GetPixels());
        if (res != SKCodecResult.Success && res != SKCodecResult.IncompleteInput) return null;
        int tw = Math.Max(1, (int)Math.Round(w * scale)), th = Math.Max(1, (int)Math.Round(h * scale));
        using var resized = (sd.Width == tw && sd.Height == th) ? decoded.Copy() : decoded.Resize(new SKImageInfo(tw, th, SKColorType.Rgba8888, SKAlphaType.Premul), new SKSamplingOptions(SKCubicResampler.Mitchell));
        if (resized == null) return null;
        using var img = SKImage.FromBitmap(resized);
        using var webp = img.Encode(SKEncodedImageFormat.Webp, 80);
        return webp == null ? null : (webp.ToArray(), tw, th);
    }

    static (int, int)? Dims(string path)
    {
        try { using var codec = SKCodec.Create(path); return codec == null ? null : (codec.Info.Width, codec.Info.Height); }
        catch { return null; }
    }

    /// <summary>Arquivo da imagem da prévia (busca de novo se o servidor reiniciou e a limpeza apagou). null = não tem.</summary>
    public async Task<string?> ImageFile(string url, CancellationToken ct)
    {
        var path = FileOf(url);
        if (File.Exists(path)) return path;
        if (Normalize(url) is not Uri u || u.AbsoluteUri != url) return null;
        await _fetch.WaitAsync(ct);
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(TimeSpan.FromSeconds(10));
            using var resp = await Send(u, "image/*", cts.Token);
            if (resp == null || !resp.IsSuccessStatusCode || !(resp.Content.Headers.ContentType?.MediaType ?? "").StartsWith("image/", StringComparison.OrdinalIgnoreCase)) return null;
            return await StoreImage(u, resp, cts.Token) != null && File.Exists(path) ? path : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or IOException) { return null; }
        finally { _fetch.Release(); }
    }

    /// <summary>De meia em meia hora: apaga imagens com mais de 3 dias e mantém a pasta abaixo de 300 MB.</summary>
    void Sweep()
    {
        var now = DateTime.UtcNow;
        if (now < _nextSweep) return;
        _nextSweep = now.AddMinutes(30);
        _ = Task.Run(() =>
        {
            try
            {
                var files = new DirectoryInfo(_dir).GetFiles("*.webp").OrderByDescending(f => f.LastWriteTimeUtc).ToList();
                long total = 0;
                foreach (var f in files)
                {
                    total += f.Length;
                    if (now - f.LastWriteTimeUtc > TimeSpan.FromDays(3) || total > 300L * 1024 * 1024) { try { f.Delete(); } catch { } }
                }
                foreach (var t in new DirectoryInfo(_dir).GetFiles("*.tmp")) if (now - t.LastWriteTimeUtc > TimeSpan.FromMinutes(10)) { try { t.Delete(); } catch { } }
            }
            catch { }
        });
    }
}
