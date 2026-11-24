using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Vyron;

/// <summary>
/// v7.56 — Chave de transmissão do TikTok LIVE sem copiar do painel: a pessoa entra com a conta pelo serviço do Streamlabs
/// (o TikTok não tem API oficial para isso; outros programas fazem o mesmo) e o VYRON pede o endereço + chave de cada live.
///  • OPCIONAL e DESLIGADO por padrão (a pessoa liga e vê o aviso). Escrito do zero para o VYRON (não usa código de terceiros).
///  • O token de acesso fica só aqui, criptografado para o usuário do Windows (DPAPI); a página nunca o recebe — nem a chave.
///  • É um serviço de terceiros sem contrato com o VYRON: pode mudar ou sair do ar, e o TikTok pode não gostar. A conta
///    precisa ter o TikTok LIVE liberado. Se falhar, o jeito manual (colar a chave) continua valendo.
/// </summary>
internal sealed class StudioTikTokKey
{
    /// <summary>Endereço do serviço (os testes trocam por um servidor falso).</summary>
    public static string BaseUrl = "https://streamlabs.com";
    /// <summary>Como abrir o navegador (os testes trocam por uma função que "clica" no link).</summary>
    public static Action<string> OpenBrowser = url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("VYRON-studio-ttkey-v1");
    static string FilePath => Path.Combine(AppPaths.LocalAppData, "VYRON", "studio-ttkey.dat");
    static readonly HttpClient Http = Make();
    static HttpClient Make()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("VYRON-Studio/7.56");
        return h;
    }

    // ── o que fica guardado: se está ligado e o token ──
    sealed class Saved { public bool On { get; set; } public string Token { get; set; } = ""; }
    static Saved Load()
    {
        try { return System.Text.Json.JsonSerializer.Deserialize<Saved>(ProtectedData.Unprotect(File.ReadAllBytes(FilePath), Entropy, DataProtectionScope.CurrentUser)) ?? new(); }
        catch { return new(); }
    }
    static void Store(Saved s)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllBytes(FilePath, ProtectedData.Protect(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(s), Entropy, DataProtectionScope.CurrentUser));
        }
        catch { }
    }
    static Saved _mem = new();   // cópia na memória (se o Windows não deixar gravar, vale até fechar o programa)
    static bool _loaded;
    static Saved S { get { if (!_loaded) { _mem = Load(); _loaded = true; } return _mem; } }

    public static bool Enabled => S.On;
    public static bool LoggedIn => S.Token.Length > 0;
    public static void SetEnabled(bool on) { S.On = on; if (!on) S.Token = ""; Store(S); }   // desligar também esquece a conta
    public static void Logout() { S.Token = ""; Store(S); }
    /// <summary>Só para os testes: esquece tudo na memória.</summary>
    internal static void ResetForTests() { _mem = new(); _loaded = true; try { File.Delete(FilePath); } catch { } }

    string? _streamId;
    public bool HasOpenStream => _streamId != null;

    // ── entrar (PKCE: o segredo nunca sai daqui; o navegador só leva o "desafio") ──
    public static string NewVerifier() { var b = RandomNumberGenerator.GetBytes(64); return Convert.ToHexString(b).ToLowerInvariant(); }
    public static string Challenge(string verifier) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Abre o navegador para entrar; espera a volta em 127.0.0.1 (só este computador). Devolve null se deu certo, ou o erro.</summary>
    public async Task<string?> LoginAsync(CancellationToken ct = default)
    {
        if (!Enabled) return "Ligue primeiro a opção (e leia o aviso).";
        var verifier = NewVerifier();
        var state = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        HttpListener? l = null; int port = 0;
        for (int i = 0; i < 20 && l == null; i++)
        {
            port = 49152 + RandomNumberGenerator.GetInt32(0, 16000);
            var t = new HttpListener(); t.Prefixes.Add($"http://127.0.0.1:{port}/");
            try { t.Start(); l = t; } catch { try { t.Close(); } catch { } }
        }
        if (l == null) return "Não deu para abrir a porta local de retorno do login.";
        try
        {
            var url = $"{BaseUrl}/slobs/login?skip_splash=true&external=electron&tiktok&force_verify&origin=slobs&port={port}&code_challenge={Challenge(verifier)}&code_flow=true";
            try { OpenBrowser(url); } catch (Exception ex) { return "Não deu para abrir o navegador: " + ex.Message; }
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(TimeSpan.FromMinutes(3));
            string? code = null;
            while (code == null)
            {
                HttpListenerContext c;
                try { c = await l.GetContextAsync().WaitAsync(cts.Token); } catch (OperationCanceledException) { return "O login demorou demais e foi cancelado."; }
                var q = c.Request.QueryString;
                var ok = q["success"] == "true" && !string.IsNullOrEmpty(q["code"]) && q["code"]!.Length < 300;
                var body = Encoding.UTF8.GetBytes(ok ? "<meta charset=utf-8><body style='font:16px sans-serif;text-align:center;margin-top:20vh'>Pronto! Pode fechar esta aba e voltar ao VYRON." : "<meta charset=utf-8>Não era o retorno do login.");
                c.Response.ContentType = "text/html; charset=utf-8"; c.Response.StatusCode = ok ? 200 : 400;
                c.Response.Headers["Cache-Control"] = "no-store"; c.Response.Headers["Referrer-Policy"] = "no-referrer";
                await c.Response.OutputStream.WriteAsync(body); c.Response.Close();
                if (ok) code = q["code"];
            }
            using var r = await Http.GetAsync($"{BaseUrl}/api/v5/slobs/auth/data?code_verifier={Uri.EscapeDataString(verifier)}&code={Uri.EscapeDataString(code)}", ct);
            if (!r.IsSuccessStatusCode) return $"O serviço recusou o login (HTTP {(int)r.StatusCode}).";
            var tok = (string?)JsonNode.Parse(await r.Content.ReadAsStringAsync(ct))?["data"]?["oauth_token"];
            if (string.IsNullOrWhiteSpace(tok) || tok.Length > 2000) return "O serviço não devolveu o acesso. Tente de novo.";
            S.Token = tok; Store(S);
            return null;
        }
        catch (Exception ex) { return "Falha no login: " + ex.Message; }
        finally { try { l.Stop(); l.Close(); } catch { } }
    }

    HttpRequestMessage Req(HttpMethod m, string path, HttpContent? body = null)
    {
        var r = new HttpRequestMessage(m, BaseUrl + path) { Content = body };
        r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", S.Token);
        return r;
    }

    /// <summary>Procura categorias (jogos) para a live. Devolve (lista, erro).</summary>
    public async Task<(List<(string Id, string Name)> Items, string? Error)> CategoriesAsync(string query, CancellationToken ct = default)
    {
        var list = new List<(string, string)>();
        if (!LoggedIn) return (list, "Entre com a conta primeiro.");
        try
        {
            using var r = await Http.SendAsync(Req(HttpMethod.Get, "/api/v5/slobs/tiktok/info?category=" + Uri.EscapeDataString((query ?? "").Trim()[..Math.Min(25, (query ?? "").Trim().Length)])), ct);
            if (r.StatusCode == HttpStatusCode.Unauthorized) { Logout(); return (list, "O login venceu. Entre de novo."); }
            if (!r.IsSuccessStatusCode) return (list, $"O serviço respondeu HTTP {(int)r.StatusCode}.");
            var j = JsonNode.Parse(await r.Content.ReadAsStringAsync(ct));
            if (j?["categories"] is JsonArray a)
                foreach (var c in a.Take(30)) { var id = (string?)c?["game_mask_id"] ?? (string?)c?["id"] ?? ""; var nm = (string?)c?["full_category_name"] ?? (string?)c?["name"] ?? ""; if (id.Length > 0 && nm.Length > 0) list.Add((id, nm.Length > 80 ? nm[..80] : nm)); }
            return (list, null);
        }
        catch (Exception ex) { return (list, "Falha ao buscar categorias: " + ex.Message); }
    }

    /// <summary>Pede o endereço e a chave de uma live nova. Se havia uma aberta por nós, encerra antes.</summary>
    public async Task<(string? Server, string? Key, string? Error)> StartAsync(string title, string category, CancellationToken ct = default)
    {
        if (!LoggedIn) return (null, null, "Entre com a conta primeiro.");
        title = (title ?? "").Trim(); if (title.Length == 0) title = "Ao vivo no VYRON"; if (title.Length > 32) title = title[..32];
        category = (category ?? "").Trim(); if (category.Length > 25) category = category[..25];
        try
        {
            await EndAsync(ct);
            using var form = new MultipartFormDataContent { { new StringContent(title), "title" }, { new StringContent("win32"), "device_platform" }, { new StringContent(category), "category" }, { new StringContent("0"), "audience_type" } };
            using var r = await Http.SendAsync(Req(HttpMethod.Post, "/api/v5/slobs/tiktok/stream/start", form), ct);
            if (r.StatusCode == HttpStatusCode.Unauthorized) { Logout(); return (null, null, "O login venceu. Entre de novo."); }
            var txt = await r.Content.ReadAsStringAsync(ct);
            if (!r.IsSuccessStatusCode) return (null, null, "O TikTok não liberou a live para esta conta (ou o serviço mudou). Use o jeito manual. (HTTP " + (int)r.StatusCode + ")");
            var j = JsonNode.Parse(txt);
            string? id = j?["id"]?.ToString(), srv = (string?)j?["rtmp"], key = (string?)j?["key"];
            if (string.IsNullOrWhiteSpace(srv) || string.IsNullOrWhiteSpace(key)) return (null, null, "A resposta veio sem endereço/chave. Use o jeito manual.");
            if (!(Uri.TryCreate(srv, UriKind.Absolute, out var u) && (u.Scheme == "rtmp" || u.Scheme == "rtmps"))) return (null, null, "O endereço recebido não é RTMP.");
            _streamId = id != null && id.All(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_') && id.Length is > 0 and < 100 ? id : null;
            return (srv.Trim(), key.Trim(), null);
        }
        catch (Exception ex) { return (null, null, "Falha ao pedir a chave: " + ex.Message); }
    }

    /// <summary>Avisa o TikTok que a live acabou (se foi aberta por aqui). Nunca dá erro para quem chama.</summary>
    public async Task EndAsync(CancellationToken ct = default)
    {
        var id = _streamId; _streamId = null;
        if (id == null || !LoggedIn) return;
        try { using var r = await Http.SendAsync(Req(HttpMethod.Post, "/api/v5/slobs/tiktok/stream/" + id + "/end"), ct); } catch { }
    }
}
