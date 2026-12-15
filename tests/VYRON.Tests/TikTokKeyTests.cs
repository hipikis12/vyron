using System.Net;
using System.Text;
using Xunit;

namespace Vyron.Tests;

/// <summary>v7.56 — chave do TikTok LIVE pelo login: o serviço (Streamlabs) é trocado por um servidor falso em 127.0.0.1.</summary>
[Collection("ttk")]
public sealed class TikTokKeyTests : IDisposable
{
    readonly HttpListener _srv = new();
    readonly string _base;
    readonly List<string> _seen = new();
    string? _auth; string? _challenge; string? _verifier; string _startBody = "";
    int _startStatus = 200;

    public TikTokKeyTests()
    {
        int port = 0;
        for (int i = 0; i < 30; i++)
        {
            port = 41000 + Random.Shared.Next(0, 5000);
            try { _srv.Prefixes.Clear(); _srv.Prefixes.Add($"http://127.0.0.1:{port}/"); _srv.Start(); break; } catch { }
        }
        _base = $"http://127.0.0.1:{port}";
        StudioTikTokKey.BaseUrl = _base;
        StudioTikTokKey.ResetForTests();
        _ = Task.Run(Loop);
    }

    async Task Loop()
    {
        while (_srv.IsListening)
        {
            HttpListenerContext c;
            try { c = await _srv.GetContextAsync(); } catch { return; }
            var path = c.Request.Url!.AbsolutePath; _seen.Add(c.Request.HttpMethod + " " + path);
            _auth = c.Request.Headers["Authorization"];
            string body = "{}"; int status = 200;
            if (path == "/api/v5/slobs/auth/data")
            {
                _verifier = c.Request.QueryString["code_verifier"];
                body = StudioTikTokKey.Challenge(_verifier ?? "") == _challenge && c.Request.QueryString["code"] == "abc123" ? "{\"data\":{\"oauth_token\":\"TOKEN-1\"}}" : "{}";
                if (body == "{}") status = 403;
            }
            else if (path == "/api/v5/slobs/tiktok/info") body = "{\"categories\":[{\"game_mask_id\":\"g1\",\"full_category_name\":\"Just Chatting\"},{\"game_mask_id\":\"\",\"full_category_name\":\"sem id\"}]}";
            else if (path == "/api/v5/slobs/tiktok/stream/start")
            {
                using var r = new StreamReader(c.Request.InputStream); _startBody = await r.ReadToEndAsync();
                status = _startStatus; body = "{\"id\":\"s-77\",\"rtmp\":\"rtmps://push.example.net:443/live/\",\"key\":\"K-SECRET\"}";
            }
            c.Response.StatusCode = status; var b = Encoding.UTF8.GetBytes(body); await c.Response.OutputStream.WriteAsync(b); c.Response.Close();
        }
    }

    public void Dispose() { try { _srv.Stop(); _srv.Close(); } catch { } StudioTikTokKey.ResetForTests(); StudioTikTokKey.OpenBrowser = _ => { }; }

    [Fact]
    public void Challenge_e_o_do_exemplo_do_RFC7636()
        => Assert.Equal("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", StudioTikTokKey.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));

    [Fact]
    public async Task Login_precisa_estar_ligado()
    {
        var t = new StudioTikTokKey();
        Assert.False(StudioTikTokKey.Enabled);
        Assert.NotNull(await t.LoginAsync());
        Assert.False(StudioTikTokKey.LoggedIn);
    }

    async Task<string?> Login(StudioTikTokKey t)
    {
        StudioTikTokKey.SetEnabled(true);
        StudioTikTokKey.OpenBrowser = url =>
        {
            var q = System.Web.HttpUtility.ParseQueryString(new Uri(url).Query);
            Assert.StartsWith(_base, url);
            _challenge = q["code_challenge"];
            var port = q["port"];
            _ = Task.Run(async () => { using var h = new HttpClient(); await h.GetAsync($"http://127.0.0.1:{port}/?success=true&code=abc123"); });
        };
        return await t.LoginAsync();
    }

    [Fact]
    public async Task Fluxo_completo_login_categoria_chave_e_fim()
    {
        var t = new StudioTikTokKey();
        Assert.Null(await Login(t));
        Assert.True(StudioTikTokKey.LoggedIn);
        Assert.Equal(128, _verifier!.Length);   // 64 bytes em hexadecimal

        var (cats, e1) = await t.CategoriesAsync("just");
        Assert.Null(e1); Assert.Equal("Bearer TOKEN-1", _auth);
        Assert.Single(cats); Assert.Equal("Just Chatting", cats[0].Name);

        var (srv, key, e2) = await t.StartAsync(new string('x', 80), "Just Chatting");
        Assert.Null(e2); Assert.Equal("rtmps://push.example.net:443/live/", srv); Assert.Equal("K-SECRET", key);
        Assert.Contains("device_platform", _startBody); Assert.Contains("win32", _startBody);
        Assert.DoesNotContain(new string('x', 33), _startBody);   // título cortado em 32
        Assert.True(t.HasOpenStream);

        await t.EndAsync();
        Assert.False(t.HasOpenStream);
        Assert.Contains("POST /api/v5/slobs/tiktok/stream/s-77/end", _seen);
        await t.EndAsync();   // de novo não faz nada
        Assert.Equal(1, _seen.Count(x => x.EndsWith("/end")));
    }

    [Fact]
    public async Task Servico_recusa_a_live_vira_mensagem_sem_chave()
    {
        var t = new StudioTikTokKey(); Assert.Null(await Login(t));
        _startStatus = 403;
        var (srv, key, err) = await t.StartAsync("x", "");
        Assert.Null(srv); Assert.Null(key); Assert.Contains("jeito manual", err);
    }

    [Fact]
    public async Task Desligar_esquece_a_conta()
    {
        var t = new StudioTikTokKey(); Assert.Null(await Login(t));
        StudioTikTokKey.SetEnabled(false);
        Assert.False(StudioTikTokKey.LoggedIn);
        var (_, err) = await t.CategoriesAsync("a");
        Assert.NotNull(err);
    }
}
