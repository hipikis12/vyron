using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Vyron;

/// <summary>v6.23 — Um canal, filme, série ou episódio de uma lista de TV.</summary>
internal sealed class TvItem
{
    public string Kind = "live";          // live | movie | series | episode
    public string Id = "";
    public string Name = "";
    public string CategoryId = "";
    public string Ext = "";
    public string Url = "";               // listas M3U: endereço do canal
    public string Num = "";
    public string Icon = "";              // v6.24: capa (filmes/séries) ou logo (canais)
}

internal sealed record TvCategory(string Id, string Name);

/// <summary>
/// v6.23 — De onde vêm os canais: a assinatura da pessoa (servidor IPTV no padrão Xtream: endereço + porta + usuário +
/// senha) ou uma lista M3U (dela, ou uma lista pública que os admins deixaram no canal). Quem baixa é este computador;
/// nada passa pelo servidor do VYRON.
/// </summary>
internal abstract class TvProvider
{
    public abstract string Key { get; }
    public bool HideAdult { get; set; } = true;
    public virtual bool HasSeries => false;
    public abstract Task<string> Login(CancellationToken ct);
    public abstract Task<(List<TvCategory> Cats, List<TvItem> Items)> Load(string kind, CancellationToken ct);
    public virtual Task<List<TvItem>> Episodes(TvItem series, CancellationToken ct) => Task.FromResult(new List<TvItem>());
    public abstract string? StreamUrl(TvItem it);
    public virtual Task<string?> Epg(TvItem it, CancellationToken ct) => Task.FromResult<string?>(null);

    // ── comum ──────────────────────────────────────────────────
    internal static readonly HttpClient Http = MakeHttp();
    static HttpClient MakeHttp()
    {
        var h = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All, AllowAutoRedirect = true, MaxAutomaticRedirections = 5 };
        var c = new HttpClient(h) { Timeout = TimeSpan.FromSeconds(90) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("VLC/3.0.21 LibVLC/3.0.21");   // o mesmo que o tocador usa
        return c;
    }

    /// <summary>Categorias +18 (esconde a categoria inteira e o que estiver nela).</summary>
    internal static readonly Regex Adult = new(@"(\badult|\badulto|\bxxx|\+\s?18\b|\b18\s?\+|\bporn|\berotic|\ber[oó]tic|\bhentai|\bsexy?\b|\bplayboy|\bbrazzers|\bhustler|\bpenthouse|\bprivate\s?tv)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    internal static string Str(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return "";
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? "",
            JsonValueKind.Number => v.GetRawText(),
            JsonValueKind.True => "1",
            JsonValueKind.False => "0",
            _ => ""
        };
    }

    /// <summary>Baixa um texto com limite de tamanho (listas gigantes ou endereço errado não travam o app).</summary>
    internal static async Task<byte[]> GetBytes(string url, int maxBytes, CancellationToken ct)
    {
        using var r = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (r.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new TvException("O servidor recusou o acesso (usuário, senha ou assinatura).");
        if (!r.IsSuccessStatusCode) throw new TvException($"O servidor da lista respondeu {(int)r.StatusCode}.");
        await using var s = await r.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        var buf = new byte[81920]; int n;
        while ((n = await s.ReadAsync(buf, ct)) > 0)
        {
            ms.Write(buf, 0, n);
            if (ms.Length > maxBytes) throw new TvException("A lista é grande demais.");
        }
        return ms.ToArray();
    }

    internal static string Friendly(Exception ex) => ex switch
    {
        TvException t => t.Message,
        TaskCanceledException => "O servidor da lista demorou demais para responder.",
        HttpRequestException h when h.InnerException is System.Security.Authentication.AuthenticationException => "Não deu para abrir uma conexão segura com o servidor da lista.",
        HttpRequestException => "Não deu para falar com o servidor da lista. Confira o endereço, a porta e a internet.",
        JsonException => "O servidor não respondeu como um servidor IPTV. Confira o endereço e a porta.",
        _ => ex.Message
    };
}

internal sealed class TvException(string message) : Exception(message);

/// <summary>Servidor IPTV no padrão Xtream (player_api.php).</summary>
internal sealed class XtreamProvider(TvStore.Account acc) : TvProvider
{
    public override string Key => "acc:" + acc.Id;
    public override bool HasSeries => true;
    readonly Dictionary<string, (List<TvCategory>, List<TvItem>)> _cache = new();

    /// <summary>"http://host" + porta → endereço base. Aceita "host", "host:8080", "http(s)://host[:porta][/caminho]".</summary>
    public static Uri? BaseOf(string server, int port)
    {
        server = (server ?? "").Trim().TrimEnd('/');
        if (server.Length == 0) return null;
        if (!server.Contains("://")) server = "http://" + server;
        if (!Uri.TryCreate(server, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https") || u.Host.Length == 0) return null;
        var b = new UriBuilder(u) { Query = "", Fragment = "", UserName = "", Password = "" };
        if (port is > 0 and < 65536) b.Port = port;
        b.Path = b.Path.TrimEnd('/');
        return b.Uri;
    }

    string Base => (BaseOf(acc.Server, acc.Port) ?? throw new TvException("Endereço do servidor inválido.")).ToString().TrimEnd('/');
    static string E(string s) => Uri.EscapeDataString(s ?? "");
    string Api(string? action, string extra = "") =>
        $"{Base}/player_api.php?username={E(acc.User)}&password={E(acc.Pass)}" + (action != null ? "&action=" + action : "") + extra;

    async Task<JsonDocument> Json(string url, CancellationToken ct, int max = 96 * 1024 * 1024)
    {
        var bytes = await GetBytes(url, max, ct);
        try { return JsonDocument.Parse(bytes); }
        catch (JsonException) { throw new TvException("O servidor não respondeu como um servidor IPTV. Confira o endereço e a porta."); }
    }

    public override async Task<string> Login(CancellationToken ct)
    {
        using var doc = await Json(Api(null), ct, 2 * 1024 * 1024);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("user_info", out var ui) || ui.ValueKind != JsonValueKind.Object)
            throw new TvException("Usuário ou senha incorretos (ou o endereço não é de um servidor IPTV).");
        if (Str(ui, "auth") != "1") throw new TvException("Usuário ou senha incorretos.");
        var status = Str(ui, "status");
        if (status.Length > 0 && !status.Equals("Active", StringComparison.OrdinalIgnoreCase))
            throw new TvException(status.Equals("Expired", StringComparison.OrdinalIgnoreCase) ? "A assinatura venceu." : $"A assinatura não está ativa ({status}).");
        var parts = new List<string> { "Assinatura ativa" };
        if (long.TryParse(Str(ui, "exp_date"), out var exp) && exp > 0)
            parts.Add("vence em " + DateTimeOffset.FromUnixTimeSeconds(exp).LocalDateTime.ToString("dd/MM/yyyy"));
        var max = Str(ui, "max_connections");
        if (max.Length > 0) parts.Add(max == "1" ? "1 tela" : $"{max} telas");
        return string.Join(" • ", parts);
    }

    public override async Task<(List<TvCategory> Cats, List<TvItem> Items)> Load(string kind, CancellationToken ct)
    {
        if (_cache.TryGetValue(kind, out var hit)) return hit;
        var (catAction, listAction) = kind switch
        {
            "movie" => ("get_vod_categories", "get_vod_streams"),
            "series" => ("get_series_categories", "get_series"),
            _ => ("get_live_categories", "get_live_streams")
        };
        var cats = new List<TvCategory>();
        using (var doc = await Json(Api(catAction), ct, 8 * 1024 * 1024))
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
                foreach (var c in doc.RootElement.EnumerateArray())
                {
                    var id = Str(c, "category_id"); var name = Str(c, "category_name").Trim();
                    if (id.Length > 0) cats.Add(new TvCategory(id, name.Length > 0 ? name : "Sem nome"));
                }
        var hidden = HideAdult ? cats.Where(c => Adult.IsMatch(c.Name)).Select(c => c.Id).ToHashSet() : new HashSet<string>();
        if (hidden.Count > 0) cats.RemoveAll(c => hidden.Contains(c.Id));

        var items = new List<TvItem>();
        using (var doc = await Json(Api(listAction), ct))
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
                foreach (var s in doc.RootElement.EnumerateArray())
                {
                    var it = new TvItem
                    {
                        Kind = kind,
                        Id = kind == "series" ? Str(s, "series_id") : Str(s, "stream_id"),
                        Name = Str(s, "name").Trim(),
                        CategoryId = Str(s, "category_id"),
                        Ext = Str(s, "container_extension"),
                        Num = Str(s, "num"),
                        Icon = kind == "series" ? Str(s, "cover") : Str(s, "stream_icon")
                    };
                    if (it.Id.Length == 0 || it.Name.Length == 0) continue;
                    if (hidden.Contains(it.CategoryId) || (HideAdult && Adult.IsMatch(it.Name))) continue;
                    items.Add(it);
                }
        var result = (cats, items);
        _cache[kind] = result;
        return result;
    }

    public override async Task<List<TvItem>> Episodes(TvItem series, CancellationToken ct)
    {
        var list = new List<TvItem>();
        using var doc = await Json(Api("get_series_info", "&series_id=" + E(series.Id)), ct, 16 * 1024 * 1024);
        if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("episodes", out var eps)) return list;
        void add(string season, JsonElement arr)
        {
            if (arr.ValueKind != JsonValueKind.Array) return;
            foreach (var e in arr.EnumerateArray())
            {
                var id = Str(e, "id"); if (id.Length == 0) continue;
                var s = Str(e, "season"); if (s.Length == 0) s = season;
                var n = Str(e, "episode_num");
                var title = Str(e, "title").Trim();
                var label = $"T{s}E{(int.TryParse(n, out var ni) ? ni.ToString("00") : n)}";
                var info = e.TryGetProperty("info", out var inf) ? inf : default;
                var img = info.ValueKind == JsonValueKind.Object ? Str(info, "movie_image") : "";
                list.Add(new TvItem { Kind = "episode", Id = id, Ext = Str(e, "container_extension"), Icon = img.Length > 0 ? img : series.Icon, Name = title.Length > 0 && !title.Contains(series.Name, StringComparison.OrdinalIgnoreCase) ? $"{label} · {title}" : $"{label} · {series.Name}", CategoryId = s });
            }
        }
        if (eps.ValueKind == JsonValueKind.Object) foreach (var p in eps.EnumerateObject()) add(p.Name, p.Value);
        else if (eps.ValueKind == JsonValueKind.Array) { int i = 1; foreach (var a in eps.EnumerateArray()) add((i++).ToString(), a); }
        return list;
    }

    public override string? StreamUrl(TvItem it)
    {
        string u = E(acc.User), p = E(acc.Pass), id = E(it.Id);
        static string Ext(string e, string def) => Regex.IsMatch(e ?? "", "^[A-Za-z0-9]{2,5}$") ? e : def;
        return it.Kind switch
        {
            "live" => $"{Base}/live/{u}/{p}/{id}.{(acc.LiveFormat == "m3u8" ? "m3u8" : "ts")}",
            "movie" => $"{Base}/movie/{u}/{p}/{id}.{Ext(it.Ext, "mp4")}",
            "episode" => $"{Base}/series/{u}/{p}/{id}.{Ext(it.Ext, "mp4")}",
            _ => null
        };
    }

    /// <summary>"Agora: … • Depois: …" do guia de programação (quando o servidor tem).</summary>
    public override async Task<string?> Epg(TvItem it, CancellationToken ct)
    {
        if (it.Kind != "live") return null;
        using var doc = await Json(Api("get_short_epg", "&stream_id=" + E(it.Id) + "&limit=4"), ct, 1024 * 1024);
        if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("epg_listings", out var l) || l.ValueKind != JsonValueKind.Array) return null;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var progs = new List<(long Start, long End, string Title)>();
        foreach (var e in l.EnumerateArray())
        {
            long.TryParse(Str(e, "start_timestamp"), out var st); long.TryParse(Str(e, "stop_timestamp"), out var en);
            var t = B64(Str(e, "title"));
            if (st > 0 && en > st && t.Length > 0) progs.Add((st, en, t));
        }
        progs.Sort((a, b) => a.Start.CompareTo(b.Start));
        var cur = progs.FirstOrDefault(x => x.Start <= now && now < x.End);
        var next = progs.FirstOrDefault(x => x.Start >= (cur.End > 0 ? cur.End : now));
        static string Hm(long t) => DateTimeOffset.FromUnixTimeSeconds(t).LocalDateTime.ToString("HH:mm");
        var parts = new List<string>();
        if (cur.Title != null) parts.Add($"Agora: {cur.Title} ({Hm(cur.Start)}–{Hm(cur.End)})");
        if (next.Title != null) parts.Add($"Depois: {next.Title} ({Hm(next.Start)})");
        return parts.Count > 0 ? string.Join("   •   ", parts) : null;
    }

    static string B64(string s)
    {
        if (s.Length == 0) return "";
        try { return Encoding.UTF8.GetString(Convert.FromBase64String(s)).Trim(); } catch { return s.Trim(); }
    }
}

/// <summary>Lista M3U (#EXTINF). Canais ao vivo; arquivos .mp4/.mkv viram "Filmes".</summary>
internal sealed class M3uProvider(string key, string url, bool fromServer) : TvProvider
{
    public override string Key => key;
    (List<TvCategory>, List<TvItem>, List<TvCategory>, List<TvItem>)? _all;

    static readonly Regex Attr = new("([A-Za-z0-9_-]+)=\"([^\"]*)\"", RegexOptions.Compiled);
    static readonly string[] UserSchemes = ["http", "https", "rtmp", "rtmps", "rtsp", "rtp", "udp", "mms", "mmsh"];
    static readonly string[] ServerSchemes = ["http", "https"];   // lista dos admins: só web

    public override async Task<string> Login(CancellationToken ct) { await Parse(ct); return fromServer ? "Lista do servidor" : "Lista M3U"; }

    async Task Parse(CancellationToken ct)
    {
        if (_all != null) return;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) throw new TvException("Endereço da lista inválido.");
        var text = Encoding.UTF8.GetString(await GetBytes(url, 64 * 1024 * 1024, ct));
        if (!text.TrimStart('﻿', ' ', '\r', '\n', '\t').StartsWith("#EXTM3U", StringComparison.OrdinalIgnoreCase) && !text.Contains("#EXTINF", StringComparison.OrdinalIgnoreCase))
            throw new TvException("Esse endereço não é uma lista M3U.");
        var allowed = fromServer ? ServerSchemes : UserSchemes;
        var live = new List<TvItem>(); var vod = new List<TvItem>();
        var liveCats = new Dictionary<string, TvCategory>(); var vodCats = new Dictionary<string, TvCategory>();
        string? name = null, group = null, groupLine = null, logo = null;
        int n = 0;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("#EXTINF", StringComparison.OrdinalIgnoreCase))
            {
                group = null; name = null; logo = null;
                foreach (Match m in Attr.Matches(line))
                {
                    if (m.Groups[1].Value.Equals("group-title", StringComparison.OrdinalIgnoreCase)) group = m.Groups[2].Value.Trim();
                    else if (m.Groups[1].Value.Equals("tvg-logo", StringComparison.OrdinalIgnoreCase)) logo = m.Groups[2].Value.Trim();
                }
                var stripped = Attr.Replace(line, "");
                var comma = stripped.IndexOf(',');
                name = comma >= 0 ? stripped[(comma + 1)..].Trim() : "";
                continue;
            }
            if (line.StartsWith("#EXTGRP:", StringComparison.OrdinalIgnoreCase)) { groupLine = line[8..].Trim(); continue; }
            if (line.StartsWith('#')) continue;
            if (name == null) continue;                       // endereço sem #EXTINF antes
            var itemName = name.Length > 0 ? name : "Canal " + (n + 1);
            var g = (group ?? groupLine ?? "").Trim(); if (g.Length == 0) g = "Sem categoria";
            name = null; group = null; var itemLogo = logo; logo = null;
            if (!Uri.TryCreate(line, UriKind.Absolute, out var iu) || !allowed.Contains(iu.Scheme)) continue;
            if (HideAdult && (Adult.IsMatch(g) || Adult.IsMatch(itemName))) continue;
            var path = iu.AbsolutePath.ToLowerInvariant();
            bool isVod = path.EndsWith(".mp4") || path.EndsWith(".mkv") || path.EndsWith(".avi") || path.Contains("/movie/") || path.Contains("/series/");
            var cats = isVod ? vodCats : liveCats;
            if (!cats.TryGetValue(g, out var cat)) cats[g] = cat = new TvCategory("g" + cats.Count, g);
            n++;
            var it = new TvItem { Kind = isVod ? "movie" : "live", Id = StableId(line), Name = itemName, CategoryId = cat.Id, Url = line, Icon = itemLogo ?? "" };   // id pelo endereço: favorito continua certo se a lista mudar de ordem
            (isVod ? vod : live).Add(it);
            if (n > 300_000) break;
        }
        if (live.Count == 0 && vod.Count == 0) throw new TvException(HideAdult ? "A lista não tem canais (ou só tem canais +18, que estão escondidos)." : "A lista não tem canais.");
        _all = (liveCats.Values.ToList(), live, vodCats.Values.ToList(), vod);
    }

    public override async Task<(List<TvCategory> Cats, List<TvItem> Items)> Load(string kind, CancellationToken ct)
    {
        await Parse(ct);
        var a = _all!.Value;
        return kind switch
        {
            "live" => (a.Item1, a.Item2),
            "movie" => (a.Item3, a.Item4),
            _ => (new List<TvCategory>(), new List<TvItem>())
        };
    }

    public override string? StreamUrl(TvItem it) => it.Url.Length > 0 ? it.Url : null;

    static string StableId(string url) => "u" + Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(Encoding.UTF8.GetBytes(url)), 0, 8);
}
