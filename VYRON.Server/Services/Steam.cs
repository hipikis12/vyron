using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Models;

namespace Vyron.Server.Services;

/// <summary>
/// v7.15 — Steam (fase 1): o admin liga ou desliga (Data/steam.json). A chave da Steam Web API fica SÓ no servidor
/// (Steam__ApiKey no /etc/vyron.env) — nunca vai para o app nem para a página.
/// </summary>
public sealed class SteamConfig
{
    /// <param name="Enabled">mostra "Conectar a Steam" e o cartão Steam no perfil. Desligado: ninguém vê nada da Steam (os dados ficam guardados).</param>
    /// <param name="RefreshHours">de quanto em quanto tempo os jogos/horas/conquistas de cada pessoa são lidos de novo (só quando alguém abre o perfil)</param>
    /// <param name="DailyCallCap">limite de pedidos à Steam por dia (a Steam permite 100.000)</param>
    /// <param name="Finder">v7.16 (fase 2): "quem joga o quê" em cada servidor</param>
    /// <param name="Ranking">v7.16 (fase 3): ranking de cada servidor, por temporada (mês)</param>
    /// <param name="RankingMinPlayers">prêmios da temporada só em servidores com pelo menos esse número de pessoas pontuando</param>
    /// <param name="Prize1">pérolas do 1º lugar (2º e 3º em Prize2/Prize3). Cada pessoa ganha prêmio de no máximo 1 servidor por temporada.</param>
    /// <param name="Challenges">v7.16 (fase 4): desafios da semana</param>
    /// <param name="ChallengeWeeklyCap">máximo de pérolas por pessoa por semana nos desafios</param>
    public sealed record Values(bool Enabled = false, int RefreshHours = 3, int DailyCallCap = 90000,
        bool Finder = true, bool Ranking = true, int RankingMinPlayers = 10, int Prize1 = 1500, int Prize2 = 800, int Prize3 = 400,
        bool Challenges = true, int ChallengeWeeklyCap = 300);

    static string FilePath => Path.Combine("Data", "steam.json");
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    readonly object _gate = new();
    Values _v = Clean(new Values());

    public SteamConfig(ILogger<SteamConfig> log)
    {
        try { if (File.Exists(FilePath) && JsonSerializer.Deserialize<Values>(File.ReadAllText(FilePath), Json) is { } v) _v = Clean(v); }
        catch (Exception ex) { log.LogWarning("Steam: configuração ignorada (arquivo inválido): {Error}", ex.Message); }
    }

    public Values Current { get { lock (_gate) return _v; } }

    public static Values Clean(Values v) => v with
    {
        RefreshHours = Math.Clamp(v.RefreshHours, 1, 48), DailyCallCap = Math.Clamp(v.DailyCallCap, 100, 100_000), RankingMinPlayers = Math.Clamp(v.RankingMinPlayers, 2, 1000),
        Prize1 = Math.Clamp(v.Prize1, 0, 100_000), Prize2 = Math.Clamp(v.Prize2, 0, 100_000), Prize3 = Math.Clamp(v.Prize3, 0, 100_000), ChallengeWeeklyCap = Math.Clamp(v.ChallengeWeeklyCap, 0, 10_000)
    };

    public Values Save(Values v)
    {
        v = Clean(v);
        lock (_gate)
        {
            Directory.CreateDirectory("Data");
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(v, Json));
            File.Move(tmp, FilePath, overwrite: true);
            _v = v;
        }
        return v;
    }
}

/// <summary>
/// v7.15 — Steam: entrar pela Steam (OpenID 2.0 — a pessoa digita a senha no site da Steam; aqui só chega o SteamID
/// público, conferido com a própria Steam) e leitura dos dados públicos (nível, jogos, horas, conquistas, jogando agora).
/// Os dados só são buscados de quem conectou e só quando alguém abre o perfil (cache de RefreshHours; "jogando agora" de 5 min).
/// </summary>
public sealed class SteamService(IHttpClientFactory http, IConfiguration cfg, SteamConfig conf, IServiceScopeFactory scopes, ILogger<SteamService> log)
{
    public const string OpenIdEndpoint = "https://steamcommunity.com/openid/login";
    // v7.16: só para o teste automático (Steam falsa em 127.0.0.1) — em produção ficam os endereços da Steam
    string OpenId => cfg["Steam:TestOpenIdUrl"] is { Length: > 0 } t && t.StartsWith("http://127.0.0.1:") ? t : OpenIdEndpoint;
    string ApiBase => cfg["Steam:TestApiBase"] is { Length: > 0 } t && t.StartsWith("http://127.0.0.1:") ? t.TrimEnd('/') + "/" : "https://api.steampowered.com/";
    public const int PCard = 1, PGames = 2, PAch = 4, PNow = 8, PHours = 16;
    /// <summary>v7.16: 32 = fora dos rankings (desligado = participa).</summary>
    public const int POptOutRanking = 32;
    public const int DefaultPrefs = PCard | PGames | PAch | PNow;
    static readonly Regex ClaimedId = new(@"^https://steamcommunity\.com/openid/id/(7656119\d{10})$", RegexOptions.CultureInvariant);

    public sealed record GameRow(int AppId, string Name, long Min, long Min2w, int Got, int Total);
    public sealed record RareRow(string Name, string Game, int AppId, double Percent);

    string Key => (cfg["Steam:ApiKey"] ?? "").Trim();
    public bool HasKey => Regex.IsMatch(Key, "^[A-Fa-f0-9]{32}$");
    /// <summary>Ligado no painel E com a chave configurada.</summary>
    public bool Active => conf.Current.Enabled && HasKey;

    // ── entrar pela Steam: código de uso único (10 min) que liga a volta da Steam à conta que pediu ──
    readonly ConcurrentDictionary<string, (int Uid, DateTime Exp)> _nonces = new();
    public string NewNonce(int uid)
    {
        var now = DateTime.UtcNow;
        foreach (var kv in _nonces) if (kv.Value.Exp < now) _nonces.TryRemove(kv.Key, out _);
        foreach (var kv in _nonces) if (kv.Value.Uid == uid) _nonces.TryRemove(kv.Key, out _);   // um pedido aberto por pessoa
        var n = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        _nonces[n] = (uid, now.AddMinutes(10));
        return n;
    }
    public int? TakeNonce(string? n)
    {
        if (string.IsNullOrEmpty(n) || n.Length != 48) return null;
        return _nonces.TryRemove(n, out var v) && v.Exp > DateTime.UtcNow ? v.Uid : null;
    }

    public string LoginUrl(string returnTo, string realm) =>
        OpenId + "?openid.ns=" + Uri.EscapeDataString("http://specs.openid.net/auth/2.0") + "&openid.mode=checkid_setup" +
        "&openid.return_to=" + Uri.EscapeDataString(returnTo) + "&openid.realm=" + Uri.EscapeDataString(realm) +
        "&openid.identity=" + Uri.EscapeDataString("http://specs.openid.net/auth/2.0/identifier_select") +
        "&openid.claimed_id=" + Uri.EscapeDataString("http://specs.openid.net/auth/2.0/identifier_select");

    /// <summary>Confere a resposta da Steam (assinatura conferida pela própria Steam) e devolve o SteamID64, ou null.</summary>
    public async Task<string?> VerifyAsync(IQueryCollection q, string expectedReturnTo)
    {
        string V(string k) => q[k].ToString();
        if (V("openid.mode") != "id_res" || V("openid.ns") != "http://specs.openid.net/auth/2.0") return null;
        if (V("openid.op_endpoint") != OpenId || V("openid.return_to") != expectedReturnTo) return null;
        var m = ClaimedId.Match(V("openid.claimed_id"));
        if (!m.Success || V("openid.identity") != V("openid.claimed_id")) return null;
        var form = new List<KeyValuePair<string, string>>();
        foreach (var kv in q) if (kv.Key.StartsWith("openid.", StringComparison.Ordinal) && kv.Key != "openid.mode") form.Add(new(kv.Key, kv.Value.ToString()));
        form.Add(new("openid.mode", "check_authentication"));
        try
        {
            using var res = await http.CreateClient("steam").PostAsync(OpenId, new FormUrlEncodedContent(form));
            var body = await res.Content.ReadAsStringAsync();
            return res.IsSuccessStatusCode && Regex.IsMatch(body, @"(^|\n)is_valid\s*:\s*true\s*(\n|$)") ? m.Groups[1].Value : null;
        }
        catch (Exception ex) { log.LogWarning("Steam: não deu para conferir a entrada: {Erro}", ex.Message); return null; }
    }

    // ── limite de pedidos por dia (a Steam permite 100.000/dia por chave) ──
    readonly object _cnt = new();
    int _calls; string _day = "";
    public string LastError { get; private set; } = "";
    public int CallsToday { get { lock (_cnt) return _day == Today ? _calls : 0; } }
    static string Today => DateTime.UtcNow.ToString("yyyy-MM-dd");
    bool Spend()
    {
        lock (_cnt)
        {
            if (_day != Today) { _day = Today; _calls = 0; }
            if (_calls >= conf.Current.DailyCallCap) return false;
            _calls++; return true;
        }
    }

    /// <summary>GET na Steam Web API. A chave nunca aparece em log nem em erro.</summary>
    async Task<JsonElement?> Api(string path, string query)
    {
        if (!HasKey) return null;
        if (!Spend()) { LastError = "limite de pedidos do dia"; return null; }
        try
        {
            using var res = await http.CreateClient("steam").GetAsync(ApiBase + path + "?key=" + Key + "&format=json&" + query);
            if (!res.IsSuccessStatusCode) { if ((int)res.StatusCode is 401 or 403 && path.StartsWith("ISteamUser")) LastError = "chave recusada pela Steam (" + (int)res.StatusCode + ")"; return null; }
            using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync());
            return doc.RootElement.Clone();
        }
        catch (Exception ex) { LastError = ex.GetType().Name; log.LogDebug("Steam {Path}: {Erro}", path, ex.Message); return null; }
    }

    static string Str(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    static long Num(JsonElement e, string k) => e.TryGetProperty(k, out var v) ? v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), out var s) ? s : 0 : 0;
    static double Dbl(JsonElement e, string k) => e.TryGetProperty(k, out var v) ? v.ValueKind == JsonValueKind.Number ? v.GetDouble() : v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 100 : 100;
    static string Clip(string s, int n) { s = new string((s ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim(); return s.Length > n ? s[..n] : s; }

    /// <summary>Só endereços da Steam (imagens e perfil) — a página só carrega imagens desses endereços.</summary>
    public static string SafeUrl(string u, params string[] hostSuffix)
    {
        if (!Uri.TryCreate(u, UriKind.Absolute, out var x) || x.Scheme != "https") return "";
        return hostSuffix.Any(h => x.Host.Equals(h, StringComparison.OrdinalIgnoreCase) || x.Host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase)) ? x.AbsoluteUri : "";
    }

    /// <summary>Lê o resumo (nome, avatar, perfil público, jogando agora). 1 pedido.</summary>
    public async Task<bool> RefreshSummary(SteamLink l)
    {
        var r = await Api("ISteamUser/GetPlayerSummaries/v2/", "steamids=" + l.SteamId);
        if (r is not { } root || !root.TryGetProperty("response", out var resp) || !resp.TryGetProperty("players", out var ps) || ps.ValueKind != JsonValueKind.Array || ps.GetArrayLength() == 0) return false;
        var p = ps[0];
        l.PersonaName = Clip(Str(p, "personaname"), 64);
        l.AvatarUrl = SafeUrl(Str(p, "avatarfull"), "steamstatic.com");
        l.ProfileUrl = SafeUrl(Str(p, "profileurl"), "steamcommunity.com");
        l.IsPublic = Num(p, "communityvisibilitystate") == 3;
        l.NowPlaying = Clip(Str(p, "gameextrainfo"), 80);
        l.NowAppId = (int)Math.Clamp(Num(p, "gameid"), 0, int.MaxValue);
        l.SummaryAt = DateTime.UtcNow;
        return true;
    }

    /// <summary>Uma conquista desbloqueada (para o ranking e os desafios): jogo, id, quando, % de jogadores no mundo.</summary>
    public sealed record Unlock(int AppId, string Api, DateTime At, double Percent);

    // % de cada conquista no mundo (muda devagar: guardado por 24 h por jogo, economiza pedidos)
    readonly ConcurrentDictionary<int, (Dictionary<string, double> Pct, DateTime At)> _globalPct = new();
    async Task<Dictionary<string, double>> GlobalPercents(int appId)
    {
        if (_globalPct.TryGetValue(appId, out var c) && DateTime.UtcNow - c.At < TimeSpan.FromHours(24)) return c.Pct;
        var d = new Dictionary<string, double>(StringComparer.Ordinal);
        if (await Api("ISteamUserStats/GetGlobalAchievementPercentagesForApp/v2/", "gameid=" + appId) is { } gp && gp.TryGetProperty("achievementpercentages", out var ap) && ap.TryGetProperty("achievements", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var a in list.EnumerateArray()) d[Str(a, "name")] = Dbl(a, "percent");
        if (_globalPct.Count > 5000) _globalPct.Clear();
        _globalPct[appId] = (d, DateTime.UtcNow);
        return d;
    }

    /// <summary>
    /// Leitura completa: resumo, nível, jogos e horas, conquistas dos 3 mais jogados e dos 3 jogados nas últimas 2 semanas
    /// (e a mais rara entre elas). Com db: atualiza também a temporada do mês e a semana (ranking e desafios — v7.16).
    /// </summary>
    public async Task RefreshFull(SteamLink l, AppDbContext? db = null)
    {
        LastError = "";
        bool ok = await RefreshSummary(l);
        if (await Api("IPlayerService/GetSteamLevel/v1/", "steamid=" + l.SteamId) is { } lv && lv.TryGetProperty("response", out var lr)) l.Level = (int)Math.Clamp(Num(lr, "player_level"), 0, 100000);
        var games = new List<GameRow>();
        if (await Api("IPlayerService/GetOwnedGames/v1/", "steamid=" + l.SteamId + "&include_appinfo=1&include_played_free_games=1") is { } og && og.TryGetProperty("response", out var or))
        {
            l.GameCount = (int)Math.Clamp(Num(or, "game_count"), 0, 1_000_000);
            if (or.TryGetProperty("games", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                long tot = 0, two = 0;
                foreach (var g in arr.EnumerateArray())
                {
                    long m = Math.Max(0, Num(g, "playtime_forever")), m2 = Math.Max(0, Num(g, "playtime_2weeks"));
                    tot += m; two += m2;
                    games.Add(new GameRow((int)Math.Clamp(Num(g, "appid"), 0, int.MaxValue), Clip(Str(g, "name"), 80), m, m2, 0, 0));
                }
                l.TotalMinutes = tot; l.TwoWeekMinutes = two;
            }
        }
        // guardados: os 8 mais jogados + os jogados nas últimas 2 semanas (até 12) — o cartão mostra os 3 primeiros
        var named = games.Where(g => g.Min > 0 && g.Name.Length > 0).ToList();
        var top = named.OrderByDescending(g => g.Min).Take(8).Concat(named.Where(g => g.Min2w > 0).OrderByDescending(g => g.Min2w).Take(4))
            .DistinctBy(g => g.AppId).OrderByDescending(g => g.Min).Take(12).ToList();
        // conquistas: dos 3 mais jogados e dos 3 mais jogados nas 2 semanas
        var check = top.Take(3).Select(g => g.AppId).Concat(top.Where(g => g.Min2w > 0).OrderByDescending(g => g.Min2w).Take(3).Select(g => g.AppId)).Distinct().ToList();
        RareRow? rare = null;
        var unlocks = new List<Unlock>();
        foreach (var app in check)
        {
            int i = top.FindIndex(x => x.AppId == app); var g = top[i];
            if (await Api("ISteamUserStats/GetPlayerAchievements/v1/", "steamid=" + l.SteamId + "&appid=" + g.AppId + "&l=brazilian") is not { } pa ||
                !pa.TryGetProperty("playerstats", out var st) || !st.TryGetProperty("achievements", out var achs) || achs.ValueKind != JsonValueKind.Array) continue;
            var got = new Dictionary<string, (string Name, long At)>(StringComparer.Ordinal);
            int total = 0;
            foreach (var a in achs.EnumerateArray()) { total++; if (Num(a, "achieved") == 1) got[Str(a, "apiname")] = (Str(a, "name"), Num(a, "unlocktime")); }
            top[i] = g with { Got = got.Count, Total = total };
            if (got.Count == 0) continue;
            var pct = await GlobalPercents(g.AppId);
            foreach (var (api, (display, at)) in got)
            {
                var p = pct.TryGetValue(api, out var v) ? v : 100;
                if (rare == null || p < rare.Percent) rare = new RareRow(Clip(display.Length > 0 ? display : api, 80), g.Name, g.AppId, Math.Round(p, 1));
                if (at > 0) unlocks.Add(new Unlock(g.AppId, api, DateTimeOffset.FromUnixTimeSeconds(Math.Clamp(at, 0, 253402300799)).UtcDateTime, p));
            }
        }
        l.GamesJson = JsonSerializer.Serialize(top);
        l.RareJson = rare == null ? "" : JsonSerializer.Serialize(rare);
        l.RefreshedAt = DateTime.UtcNow;
        l.LastError = ok ? (games.Count == 0 && !l.IsPublic ? "perfil privado" : games.Count == 0 ? "detalhes de jogos privados" : "") : (LastError.Length > 0 ? LastError : "a Steam não respondeu");
        if (db != null && games.Count > 0) await SteamPlay.Track(db, l, games, unlocks);
    }

    // ── atualização em segundo plano (quando alguém abre o perfil e os dados estão velhos) ──
    readonly ConcurrentDictionary<int, byte> _busy = new();
    public void RefreshLater(int uid, bool full)
    {
        if (!Active || !_busy.TryAdd(uid, 0)) return;
        _ = Task.Run(async () =>
        {
            try
            {
                using var s = scopes.CreateScope();
                var db = s.ServiceProvider.GetRequiredService<AppDbContext>();
                var l = await db.SteamLinks.FirstOrDefaultAsync(x => x.UserId == uid);
                if (l == null) return;
                if (full) await RefreshFull(l, db); else await RefreshSummary(l);
                await db.SaveChangesAsync();
            }
            catch (Exception ex) { log.LogDebug("Steam: atualização de {Uid} falhou: {Erro}", uid, ex.Message); }
            finally { _busy.TryRemove(uid, out _); }
        });
    }

    /// <summary>O cartão Steam que os outros veem (respeita o que a pessoa escolheu mostrar). null = nada para mostrar.</summary>
    public object? Card(SteamLink? l, bool self = false)
    {
        if (l == null || !Active) return null;
        if (!self && (l.Prefs & PCard) == 0) return null;
        var now = DateTime.UtcNow;
        if (l.RefreshedAt == null || now - l.RefreshedAt > TimeSpan.FromHours(conf.Current.RefreshHours)) RefreshLater(l.UserId, true);
        else if ((l.Prefs & PNow) != 0 && (l.SummaryAt == null || now - l.SummaryAt > TimeSpan.FromMinutes(5))) RefreshLater(l.UserId, false);
        bool hours = (l.Prefs & PHours) != 0, games = (l.Prefs & PGames) != 0, ach = (l.Prefs & PAch) != 0, playing = (l.Prefs & PNow) != 0;
        List<GameRow> rows; try { rows = JsonSerializer.Deserialize<List<GameRow>>(l.GamesJson) ?? new(); } catch { rows = new(); }
        RareRow? rare = null; try { if (l.RareJson.Length > 0) rare = JsonSerializer.Deserialize<RareRow>(l.RareJson); } catch { }
        return new
        {
            persona = l.PersonaName, avatar = l.AvatarUrl, profileUrl = l.ProfileUrl, level = l.Level, isPublic = l.IsPublic, gameCount = l.GameCount,
            totalHours = hours ? (int)(l.TotalMinutes / 60) : (int?)null, twoWeeksHours = hours ? (int)Math.Round(l.TwoWeekMinutes / 60.0) : (int?)null,
            achievements = ach ? rows.Take(3).Sum(g => g.Got) : (int?)null,
            games = games ? rows.Take(3).Select(g => new { appId = g.AppId, name = g.Name, hours = hours ? (int)(g.Min / 60) : (int?)null, recent = g.Min2w > 0, got = ach ? g.Got : 0, total = ach ? g.Total : 0 }) : null,
            rare = ach ? rare : null,
            nowPlaying = playing && l.NowPlaying.Length > 0 ? new { name = l.NowPlaying, appId = l.NowAppId } : null,
            refreshedAt = l.RefreshedAt
        };
    }
}
