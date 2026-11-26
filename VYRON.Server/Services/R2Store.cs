using System.Net;
using System.Net.Http.Headers;
using System.Xml.Linq;

namespace Vyron.Server.Services;

/// <summary>
/// v7.57 — anexos do chat no Cloudflare R2 (bucket PRIVADO). DESLIGADO por padrão: só liga com R2:AccountId, R2:Bucket,
/// R2:AccessKeyId e R2:SecretAccessKey (as chaves ficam só no servidor, em /etc/vyron.env — nunca vão ao app ou à página).
/// O arquivo chega pelo servidor, fica no disco por um tempo e depois é movido para o R2 (R2Offload). Quem pode ver o arquivo
/// continua sendo decidido AQUI (CanReadAttachment etc.); só o transporte sai do servidor, por um link assinado que vale poucos minutos.
/// Não é o bucket de cópias de segurança (vyron-backup).
/// </summary>
public sealed class R2Store
{
    public static R2Store? Instance { get; private set; }
    public static bool On => Instance != null;
    /// <summary>Endereço (origem) do R2 — entra na regra de segurança (CSP) do app para o app poder baixar pelo link assinado.</summary>
    public static string? Origin => Instance?._origin;

    readonly string _scheme, _host, _bucket, _ak, _sk, _origin;
    public int LinkSeconds { get; }
    /// <summary>v7.58: a partir de quantos bytes o app envia direto para o R2 (0 = desligado) e o tamanho de cada parte.</summary>
    public long DirectMin { get; }
    public int PartBytes { get; }
    public int PartLinkSeconds { get; }
    public long MinBytes { get; }
    public int AfterSeconds { get; }
    public int EverySeconds { get; }
    static readonly HttpClient Http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromMinutes(30) };

    R2Store(IConfiguration c)
    {
        var acc = (c["R2:AccountId"] ?? "").Trim();
        _bucket = (c["R2:Bucket"] ?? "").Trim(); _ak = (c["R2:AccessKeyId"] ?? "").Trim(); _sk = (c["R2:SecretAccessKey"] ?? "").Trim();
        var ep = (c["R2:Endpoint"] ?? "").Trim().TrimEnd('/');   // só para testes (servidor falso); em produção fica vazio
        if (ep.Length == 0) ep = $"https://{acc}.r2.cloudflarestorage.com";
        var u = new Uri(ep); _scheme = u.Scheme; _host = u.IsDefaultPort ? u.Host : $"{u.Host}:{u.Port}"; _origin = $"{u.Scheme}://{_host}";
        LinkSeconds = Math.Clamp(c.GetValue("R2:LinkSeconds", 600), 60, 3600);
        DirectMin = Math.Max(0, c.GetValue("R2:DirectMinBytes", 8L * 1024 * 1024));   // 0 desliga o envio direto
        PartBytes = Math.Clamp(c.GetValue("R2:PartBytes", 16 * 1024 * 1024), 5 * 1024 * 1024, 256 * 1024 * 1024);   // o mínimo do S3/R2 é 5 MiB
        PartLinkSeconds = Math.Clamp(c.GetValue("R2:PartLinkSeconds", 7200), 600, 86400);
        MinBytes = Math.Max(0, c.GetValue("R2:OffloadMinBytes", 262144L));
        AfterSeconds = Math.Max(0, c.GetValue("R2:OffloadAfterSeconds", 3600));
        EverySeconds = Math.Clamp(c.GetValue("R2:OffloadEverySeconds", 120), 1, 3600);
    }

    /// <summary>Liga se estiver tudo configurado (bucket com nome válido). Chamado uma vez na partida.</summary>
    public static void Init(IConfiguration c)
    {
        bool ok = new[] { "AccountId", "Bucket", "AccessKeyId", "SecretAccessKey" }.All(k => !string.IsNullOrWhiteSpace(c["R2:" + k]) || (k == "AccountId" && !string.IsNullOrWhiteSpace(c["R2:Endpoint"])))
            && System.Text.RegularExpressions.Regex.IsMatch((c["R2:Bucket"] ?? "").Trim(), "^[a-z0-9][a-z0-9-]{2,62}$");
        Instance = ok ? new R2Store(c) : null;
    }

    static bool SafeKey(string k) => k.Length is > 0 and < 200 && !k.Contains('/') && !k.Contains('\\') && !k.Contains("..") && !k.Contains('?') && !k.Contains('#');
    string PathOf(string key) => "/" + _bucket + "/" + key;

    /// <summary>Link assinado para baixar (vale LinkSeconds). O nome e o tipo do arquivo vão no próprio link.</summary>
    public string PresignGet(string key, string fileName, string contentType, bool noStore = false)
    {
        var name = new string(fileName.Where(ch => ch >= ' ' && ch != '"' && ch != '\\' && ch != '\u007f').ToArray()); if (name.Length == 0) name = "arquivo";
        var extra = new Dictionary<string, string>
        {
            ["response-content-disposition"] = "attachment; filename*=UTF-8''" + R2Sign.Enc(name),
            ["response-content-type"] = contentType,
        };
        if (noStore) extra["response-cache-control"] = "no-store";   // v7.70: arquivo de mensagem temporária não fica no cache do aparelho
        return R2Sign.PresignGet(_scheme, _host, PathOf(key), extra, _ak, _sk, "auto", DateTime.UtcNow, LinkSeconds);
    }

    HttpRequestMessage Req(HttpMethod m, string key, IEnumerable<KeyValuePair<string, string>>? query = null, HttpContent? body = null, bool bucketRoot = false)
    {
        var path = bucketRoot ? "/" + _bucket : PathOf(key);
        var (auth, amz) = R2Sign.Authorize(m.Method, _host, path, query, _ak, _sk, "auto", DateTime.UtcNow);
        var qs = query == null ? "" : "?" + string.Join("&", query.Select(p => R2Sign.Enc(p.Key) + "=" + R2Sign.Enc(p.Value)));
        var r = new HttpRequestMessage(m, $"{_scheme}://{_host}{R2Sign.Enc(path, true)}{qs}") { Content = body };
        r.Headers.TryAddWithoutValidation("Authorization", auth); r.Headers.TryAddWithoutValidation("x-amz-date", amz); r.Headers.TryAddWithoutValidation("x-amz-content-sha256", R2Sign.Unsigned);
        return r;
    }

    public async Task<bool> PutFileAsync(string key, string filePath, string contentType, CancellationToken ct)
    {
        if (!SafeKey(key)) return false;
        await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        using var body = new StreamContent(fs); body.Headers.ContentType = MediaTypeHeaderValue.TryParse(contentType, out var ctp) ? ctp : new MediaTypeHeaderValue("application/octet-stream");
        body.Headers.ContentLength = fs.Length;
        using var r = await Http.SendAsync(Req(HttpMethod.Put, key, null, body), ct);
        return r.IsSuccessStatusCode;
    }

    /// <summary>Tamanho do objeto no R2, ou null se não existe (ou deu erro).</summary>
    public async Task<long?> HeadAsync(string key, CancellationToken ct = default)
    {
        if (!SafeKey(key)) return null;
        try { using var r = await Http.SendAsync(Req(HttpMethod.Head, key), ct); return r.IsSuccessStatusCode ? r.Content.Headers.ContentLength : null; }
        catch { return null; }
    }

    public async Task<bool> DeleteAsync(string key, CancellationToken ct = default)
    {
        if (!SafeKey(key)) return false;
        try { using var r = await Http.SendAsync(Req(HttpMethod.Delete, key), ct); return r.IsSuccessStatusCode || r.StatusCode == HttpStatusCode.NotFound; }
        catch { return false; }
    }

    /// <summary>Lê o objeto inteiro (só para textos pequenos, como a prévia de código). null = não achou.</summary>
    public async Task<byte[]?> GetBytesAsync(string key, long maxBytes, CancellationToken ct = default)
    {
        if (!SafeKey(key)) return null;
        try
        {
            using var r = await Http.SendAsync(Req(HttpMethod.Get, key), HttpCompletionOption.ResponseHeadersRead, ct);
            if (!r.IsSuccessStatusCode || r.Content.Headers.ContentLength is not long len || len > maxBytes) return null;
            return await r.Content.ReadAsByteArrayAsync(ct);
        }
        catch { return null; }
    }

    /// <summary>Uma página da lista de objetos (até 1000). Devolve (chave, última alteração) e o marcador da próxima página.</summary>
    public async Task<(List<(string Key, DateTime Modified)> Items, string? Next)> ListAsync(string? token, CancellationToken ct)
    {
        var q = new List<KeyValuePair<string, string>> { new("list-type", "2"), new("max-keys", "1000") };
        if (token != null) q.Add(new("continuation-token", token));
        using var r = await Http.SendAsync(Req(HttpMethod.Get, "", q, null, bucketRoot: true), ct);
        r.EnsureSuccessStatusCode();
        var x = XDocument.Parse(await r.Content.ReadAsStringAsync(ct)); var ns = x.Root!.Name.Namespace;
        var items = x.Root.Elements(ns + "Contents").Select(e => ((string)e.Element(ns + "Key")!, DateTime.Parse((string)e.Element(ns + "LastModified")!, null, System.Globalization.DateTimeStyles.AdjustToUniversal))).ToList();
        return (items, (string?)x.Root.Element(ns + "NextContinuationToken"));
    }

    // ── v7.58: envio em partes (multipart) — o app manda cada parte direto para o R2; o servidor só abre, confere e fecha ──
    public async Task<string?> CreateMultipartAsync(string key, string contentType, CancellationToken ct = default)
    {
        if (!SafeKey(key)) return null;
        using var rq = Req(HttpMethod.Post, key, new[] { new KeyValuePair<string, string>("uploads", "") });
        rq.Content = new ByteArrayContent(Array.Empty<byte>()); rq.Content.Headers.ContentType = MediaTypeHeaderValue.TryParse(contentType, out var c) ? c : new MediaTypeHeaderValue("application/octet-stream");
        using var r = await Http.SendAsync(rq, ct);
        if (!r.IsSuccessStatusCode) return null;
        var x = XDocument.Parse(await r.Content.ReadAsStringAsync(ct));
        return x.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "UploadId")?.Value;
    }

    /// <summary>Link assinado para o app enviar a parte "n" direto ao R2 (vale PartLinkSeconds).</summary>
    public string PresignPart(string key, string uploadId, int n)
        => R2Sign.Presign("PUT", _scheme, _host, PathOf(key), new Dictionary<string, string> { ["partNumber"] = n.ToString(), ["uploadId"] = uploadId }, _ak, _sk, "auto", DateTime.UtcNow, PartLinkSeconds);

    /// <summary>Partes que já chegaram: (número, tamanho, etag). null = o envio não existe mais.</summary>
    public async Task<List<(int N, long Size, string ETag)>?> ListPartsAsync(string key, string uploadId, CancellationToken ct = default)
    {
        var all = new List<(int, long, string)>(); int marker = 0;
        for (int page = 0; page < 20; page++)
        {
            var q = new List<KeyValuePair<string, string>> { new("uploadId", uploadId) };
            if (marker > 0) q.Add(new("part-number-marker", marker.ToString()));
            using var r = await Http.SendAsync(Req(HttpMethod.Get, key, q), ct);
            if (r.StatusCode == HttpStatusCode.NotFound) return null;
            r.EnsureSuccessStatusCode();
            var x = XDocument.Parse(await r.Content.ReadAsStringAsync(ct)); var root = x.Root!;
            foreach (var p in root.Elements().Where(e => e.Name.LocalName == "Part"))
                all.Add((int.Parse(p.Elements().First(e => e.Name.LocalName == "PartNumber").Value), long.Parse(p.Elements().First(e => e.Name.LocalName == "Size").Value), p.Elements().First(e => e.Name.LocalName == "ETag").Value));
            var trunc = root.Elements().FirstOrDefault(e => e.Name.LocalName == "IsTruncated")?.Value;
            if (!string.Equals(trunc, "true", StringComparison.OrdinalIgnoreCase)) break;
            marker = int.Parse(root.Elements().First(e => e.Name.LocalName == "NextPartNumberMarker").Value);
        }
        return all;
    }

    public async Task<bool> CompleteMultipartAsync(string key, string uploadId, List<(int N, long Size, string ETag)> parts, CancellationToken ct = default)
    {
        var xml = "<CompleteMultipartUpload>" + string.Concat(parts.OrderBy(p => p.N).Select(p => $"<Part><PartNumber>{p.N}</PartNumber><ETag>{System.Security.SecurityElement.Escape(p.ETag)}</ETag></Part>")) + "</CompleteMultipartUpload>";
        using var rq = Req(HttpMethod.Post, key, new[] { new KeyValuePair<string, string>("uploadId", uploadId) });
        rq.Content = new StringContent(xml, System.Text.Encoding.UTF8, "application/xml");
        using var r = await Http.SendAsync(rq, ct);
        return r.IsSuccessStatusCode;   // (o S3 pode dar 200 com erro no corpo; quem chama confere o tamanho com HEAD depois)
    }

    public async Task AbortMultipartAsync(string key, string uploadId)
    {
        try { using var r = await Http.SendAsync(Req(HttpMethod.Delete, key, new[] { new KeyValuePair<string, string>("uploadId", uploadId) })); } catch { }
    }

    public static void QueueAbort(string key, string uploadId)
    {
        var s = Instance; if (s == null || string.IsNullOrEmpty(uploadId)) return;
        _ = Task.Run(() => s.AbortMultipartAsync(key, uploadId));
    }

    /// <summary>Apaga no R2 sem esperar (o que ficar para trás a limpeza diária acha). Sem R2 ligado não faz nada.</summary>
    public static void QueueDelete(string storedName)
    {
        var s = Instance; if (s == null || string.IsNullOrWhiteSpace(storedName)) return;
        _ = Task.Run(async () => { try { await s.DeleteAsync(storedName); } catch { } });
    }
}
