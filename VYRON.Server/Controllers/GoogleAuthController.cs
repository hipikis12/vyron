using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Models;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v7.77 — "Entrar com Google" (só na versão web, por enquanto). OpenID Connect com código de autorização:
///  • O navegador pede POST /start (da nossa página, com o cabeçalho anti-CSRF) e recebe o endereço do Google. O pedido leva
///    state (amarrado a este navegador por um cookie cifrado), nonce e PKCE (S256). Escopo só "openid email profile".
///  • O Google volta em GET /callback: confere o state com o cookie (impede login forçado), troca o código pelo token direto no
///    Google (com o segredo e o verificador do PKCE) e confere o id_token (assinatura RS256 do Google, emissor, público, validade,
///    nonce e e-mail verificado) — ver GoogleIdToken.
///  • Quem entra: 1) conta já ligada a este Google ("sub", que nunca muda) → entra; 2) e-mail igual ao de uma conta do VYRON →
///    só junta se o e-mail estiver VERIFICADO NOS DOIS LADOS (Google e VYRON); a pessoa recebe um e-mail avisando; se o e-mail
///    do VYRON não foi confirmado, NÃO junta (evita que alguém que cadastrou o e-mail de outra pessoa tome a conta);
///    3) e-mail novo → completa o cadastro (nome de usuário, nascimento e termos) e a conta nasce com o e-mail confirmado.
///  • Ligar/desligar o Google numa conta logada: POST /link e POST /unlink (desligar pede a senha da conta).
/// Configuração: Google__ClientId e Google__ClientSecret no /etc/vyron.env (sem eles, o botão não aparece).
///
/// v7.79 — no APP ANDROID (o Google não deixa entrar pelo navegador embutido do app): o mesmo começo do app do Windows
/// (GET /app, aberto numa aba do Chrome, com o resumo do verificador que fica só na página do app), com target=android.
/// Na volta, o servidor NÃO cria sessão no Chrome: guarda um código de uso único (AppGrants) e abre o app por
/// intent://google…;package=… (só o app do VYRON abre). A página do app troca código + verificador pela sessão em
/// POST /app-exchange — a sessão nasce no app (cookie), nunca no Chrome. Sem o verificador, o código não vale.
/// </summary>
[ApiController, Route("api/auth/google"), EnableRateLimiting("google")]
public sealed class GoogleAuthController(AppDbContext db, JwtService jwt, IConfiguration cfg, SecretBox box, IHttpClientFactory http, Mailer mail,
    ILogger<GoogleAuthController> log) : ControllerBase
{
    const string Provider = "google", FlowCookie = "vy_gflow", SignupCookie = "vy_gnew";
    static readonly TimeSpan FlowLife = TimeSpan.FromMinutes(10), SignupLife = TimeSpan.FromMinutes(20);

    string ClientId => (cfg["Google:ClientId"] ?? "").Trim();
    string ClientSecret => (cfg["Google:ClientSecret"] ?? "").Trim();
    bool Enabled => ClientId.Length > 10 && ClientSecret.Length > 8 && (cfg.GetValue<bool?>("Google:Enabled") ?? true);
    string PublicBase => ((cfg["App:PublicUrl"] is { Length: > 0 } p ? p : $"{Request.Scheme}://{Request.Host}")).TrimEnd('/');
    string RedirectUri => PublicBase + "/api/auth/google/callback";
    int MinAge => Math.Clamp(cfg.GetValue<int?>("Security:MinAge") ?? 13, 0, 21);

    sealed record Flow(string State, string Nonce, string Verifier, bool Remember, int LinkUid, long Exp, int AppPort = 0, string AppChallenge = "", bool Android = false);   // v7.78: AppPort/AppChallenge = app do Windows • v7.79: Android
    sealed record LinkTicket(int Uid, long Exp);   // v7.79: "conectar o Google" pelo app Android (a aba do Chrome não tem a sessão)
    string AndroidPackage => (cfg["Android:Package"] is { Length: > 3 } pk ? pk : "br.com.vyronbr.app").Trim();
    /// <summary>v7.79: abre o app Android pelo Chrome (intent:// com o pacote: só o app do VYRON abre)</summary>
    RedirectResult AndroidBack(string what, string code = "") =>
        Redirect("intent://google?r=" + Uri.EscapeDataString(what) + (code.Length > 0 ? "&code=" + Uri.EscapeDataString(code) : "") +
                 "#Intent;scheme=vyron;package=" + AndroidPackage + ";end");
    public sealed record PendingSignup(string Sub, string Email, string Name, bool Remember, long Exp);

    static string Rand(int bytes) => Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    static string Challenge(string verifier) => Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    static bool SameText(string a, string b) => a.Length == b.Length && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    void PutCookie(string name, string value, TimeSpan life) =>
        Response.Cookies.Append(name, value, new CookieOptions
        {
            HttpOnly = true, Secure = Request.IsHttps, SameSite = SameSiteMode.Lax,   // Lax: precisa voltar na navegação vinda do Google
            Path = "/api/auth/google", IsEssential = true, MaxAge = life
        });
    void DropCookie(string name) => Response.Cookies.Delete(name, new CookieOptions { Path = "/api/auth/google", Secure = Request.IsHttps, SameSite = SameSiteMode.Lax });
    T? ReadCookie<T>(string name) where T : class
    {
        try { return Request.Cookies.TryGetValue(name, out var v) && box.Unprotect(v) is { Length: > 0 } json ? JsonSerializer.Deserialize<T>(json) : null; }
        catch { return null; }
    }
    Flow? _f;   // v7.78: fluxo da volta atual (app do Windows → resposta vai para o endereço local do app)
    IActionResult Back(string what) => _f is { Android: true } ? AndroidBack(what) : _f is { AppPort: > 0 } a
        ? Redirect($"http://127.0.0.1:{a.AppPort}/google?r={Uri.EscapeDataString(what)}")
        : Redirect("/app/#google=" + what);

    /// <summary>O botão "Entrar com Google" aparece? (página de entrar, sem login)</summary>
    [AllowAnonymous, HttpGet("enabled")]
    public IActionResult IsEnabled() { Response.Headers.CacheControl = "no-store"; return Ok(new { enabled = Enabled }); }

    public sealed record StartRequest(bool Remember = true, string? App = null, string? AppChallenge = null);

    /// <summary>Começa o login com o Google (devolve o endereço para onde a página vai).</summary>
    [AllowAnonymous, HttpPost("start")]
    public IActionResult Start(StartRequest r) => Begin(r.Remember, 0);

    /// <summary>Liga o Google à conta que já está logada (Configurações › Conta).</summary>
    [Authorize, HttpPost("link")]
    public IActionResult Link([FromBody] StartRequest? r = null)
    {
        int uid = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        if (r?.App == "android")   // v7.79: pelo app Android — devolve o começo (GET /app) com um bilhete de 2 minutos desta conta
        {
            if (!Enabled) return NotFound("O login com Google não está ligado neste VYRON.");
            if (!ValidChallenge(r.AppChallenge)) return BadRequest("Pedido do app inválido.");
            var lt = box.Protect(JsonSerializer.Serialize(new LinkTicket(uid, Now + 120)));
            return Ok(new { url = "/api/auth/google/app?target=android&ac=" + r.AppChallenge + "&lt=" + Uri.EscapeDataString(lt) });
        }
        return Begin(true, uid);
    }

    IActionResult Begin(bool remember, int linkUid)
    {
        if (!Enabled) return NotFound("O login com Google não está ligado neste VYRON.");
        var f = new Flow(Rand(32), Rand(32), Rand(48), remember, linkUid, Now + (long)FlowLife.TotalSeconds);
        PutCookie(FlowCookie, box.Protect(JsonSerializer.Serialize(f)), FlowLife);
        return Ok(new { url = GoogleUrl(f) });
    }

    string GoogleUrl(Flow f) => "https://accounts.google.com/o/oauth2/v2/auth?response_type=code" +
        "&client_id=" + Uri.EscapeDataString(ClientId) + "&redirect_uri=" + Uri.EscapeDataString(RedirectUri) +
        "&scope=" + Uri.EscapeDataString("openid email profile") + "&state=" + f.State + "&nonce=" + f.Nonce +
        "&code_challenge=" + Challenge(f.Verifier) + "&code_challenge_method=S256&prompt=select_account";

    /// <summary>Volta do Google (navegação; o cookie da sessão do VYRON não vem — vale o state + cookie do fluxo).</summary>
    [AllowAnonymous, HttpGet("callback")]
    public async Task<IActionResult> Callback([FromQuery] string? code, [FromQuery] string? state, [FromQuery] string? error, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        var f = ReadCookie<Flow>(FlowCookie);
        DropCookie(FlowCookie);   // o fluxo vale uma vez só
        _f = (f is { AppPort: > 0 } || f is { Android: true }) && f.Exp >= Now ? f : null;
        if (!Enabled) return Back("off");
        if (!string.IsNullOrEmpty(error)) return Back("cancel");
        if (f == null || f.Exp < Now || string.IsNullOrEmpty(state) || !SameText(state, f.State) || string.IsNullOrEmpty(code) || code.Length > 2048)
        {
            log.LogWarning("Google: volta recusada (state/cookie não conferem) de {Ip}", HttpContext.Connection.RemoteIpAddress);
            return Back("state");
        }

        // troca o código pelo token, direto no Google (HTTPS), com o segredo e o verificador do PKCE
        string? idToken = null;
        try
        {
            using var c = http.CreateClient("google");
            using var resp = await c.PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = RedirectUri,
                ["client_id"] = ClientId, ["client_secret"] = ClientSecret, ["code_verifier"] = f.Verifier
            }), ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (resp.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("id_token", out var it)) idToken = it.GetString();
            }
            else log.LogWarning("Google: troca do código recusada ({Status}) {Body}", (int)resp.StatusCode, body.Length > 300 ? body[..300] : body);
        }
        catch (Exception ex) { log.LogWarning("Google: troca do código falhou ({Erro})", ex.Message); }
        if (idToken == null) return Back("token");

        var keys = await GoogleKeys.Get(http, ct);
        var (claims, why) = GoogleIdToken.Validate(idToken, keys, ClientId, f.Nonce, DateTime.UtcNow);
        if (claims == null && why == "chave") { keys = await GoogleKeys.Get(http, ct, force: true); (claims, why) = GoogleIdToken.Validate(idToken, keys, ClientId, f.Nonce, DateTime.UtcNow); }
        if (claims == null) { log.LogWarning("Google: id_token recusado ({Motivo})", why); return Back("token"); }
        if (!claims.EmailVerified || claims.Email.Length == 0) return Back("unverified");

        var link = await db.ExternalLogins.FirstOrDefaultAsync(x => x.Provider == Provider && x.Subject == claims.Subject, ct);

        // ── ligar a uma conta já logada ──
        if (f.LinkUid > 0)
        {
            var me = await db.Users.FirstOrDefaultAsync(x => x.Id == f.LinkUid, ct);
            if (me == null || me.Disabled) return Back("disabled");
            if (link != null) return Back(link.UserId == me.Id ? "linked" : "taken");
            if (await db.ExternalLogins.AnyAsync(x => x.UserId == me.Id && x.Provider == Provider, ct)) return Back("already");
            db.ExternalLogins.Add(new ExternalLogin { UserId = me.Id, Provider = Provider, Subject = claims.Subject, Email = claims.Email });
            await db.SaveChangesAsync(ct);
            Notify(me, "Conta Google conectada ao VYRON", $"A conta Google {claims.Email} foi conectada à sua conta do VYRON (@{me.Username}). Agora dá para entrar com ela.");
            log.LogInformation("Google ligado à conta {User} (id {Id})", me.Username, me.Id);
            return Back("linked");
        }

        // ── 1) já ligada ──
        if (link != null)
        {
            var u = await db.Users.FirstOrDefaultAsync(x => x.Id == link.UserId, ct);
            if (u == null) { db.ExternalLogins.Remove(link); await db.SaveChangesAsync(ct); return Back("token"); }
            if (u.Disabled) return Back("disabled");
            link.LastUsedAt = DateTime.UtcNow; if (link.Email != claims.Email) link.Email = claims.Email;
            return await SignIn(u, f.Remember, ct);
        }

        // ── 2) mesmo e-mail de uma conta do VYRON: só junta com o e-mail confirmado nos DOIS lados ──
        var byEmail = await db.Users.FirstOrDefaultAsync(x => x.Email == claims.Email, ct);
        if (byEmail != null)
        {
            if (byEmail.Disabled) return Back("disabled");
            if (byEmail.EmailConfirmedAt == null)
            {
                log.LogWarning("Google: e-mail {Email} existe com a confirmação pendente — não juntou (conta {Id})", claims.Email, byEmail.Id);
                return Back("unconfirmed");
            }
            if (await db.ExternalLogins.AnyAsync(x => x.UserId == byEmail.Id && x.Provider == Provider, ct)) return Back("other");   // essa conta já tem OUTRO Google
            db.ExternalLogins.Add(new ExternalLogin { UserId = byEmail.Id, Provider = Provider, Subject = claims.Subject, Email = claims.Email, LastUsedAt = DateTime.UtcNow });
            await db.SaveChangesAsync(ct);
            Notify(byEmail, "Login com Google ligado à sua conta", $"Alguém entrou no VYRON com o Google usando o seu e-mail ({claims.Email}), e o login com Google foi ligado à sua conta @{byEmail.Username}. " +
                "Se não foi você, troque a senha da sua conta Google e, no VYRON, desligue o Google em Configurações › Conta e encerre as sessões.");
            log.LogInformation("Google juntado à conta existente {User} (id {Id}) pelo e-mail confirmado", byEmail.Username, byEmail.Id);
            return await SignIn(byEmail, f.Remember, ct);
        }

        // ── 3) conta nova: completa o cadastro (nome, nascimento e termos) ──
        if (!(cfg.GetValue<bool?>("Security:AllowRegistration") ?? true)) return Back("closed");
        var pend = new PendingSignup(claims.Subject, claims.Email, claims.Name, f.Remember, Now + (long)SignupLife.TotalSeconds);
        if (_f is { Android: true } and2)   // v7.79: app Android — a página do app busca o cadastro (com o verificador) e termina lá
            return AndroidBack("signup", AppGrants.Add(new AppGrants.Grant(0, pend, and2.AppChallenge, f.Remember, pend.Exp)));
        if (_f is { AppPort: > 0 } ap)   // v7.78: o app do Windows completa o cadastro na tela dele
            return Redirect($"http://127.0.0.1:{ap.AppPort}/google?signup=" + AppGrants.Add(new AppGrants.Grant(0, pend, ap.AppChallenge, f.Remember, pend.Exp)));
        PutCookie(SignupCookie, box.Protect(JsonSerializer.Serialize(pend)), SignupLife);
        return Back("signup");
    }

    async Task<IActionResult> SignIn(User u, bool remember, CancellationToken ct)
    {
        u.LastLoginAt = DateTime.UtcNow; u.FailedLogins = 0; u.LockoutUntil = null;
        await db.SaveChangesAsync(ct);
        if (_f is { Android: true } and1)   // v7.79: app Android — a sessão nasce na página do app (troca código + verificador)
        {
            log.LogInformation("Google: código para o app Android ({User}, id {Id})", u.Username, u.Id);
            return AndroidBack("ok", AppGrants.Add(new AppGrants.Grant(u.Id, null, and1.AppChallenge, remember, Now + 120)));
        }
        if (_f is { AppPort: > 0 } app)   // v7.78: app do Windows — o app troca o código (com o verificador dele) pelo token
        {
            var code = AppGrants.Add(new AppGrants.Grant(u.Id, null, app.AppChallenge, remember, Now + 120));
            log.LogInformation("Google: código para o app do Windows ({User}, id {Id})", u.Username, u.Id);
            return Redirect($"http://127.0.0.1:{app.AppPort}/google?code={code}");
        }
        var life = jwt.Lifetime(remember);
        var sid = (await Sessions.Create(db, u.Id, HttpContext, life)).Id;
        Sessions.SetCookie(HttpContext, jwt.Create(u, remember, sid), remember, DateTime.UtcNow + life);
        log.LogInformation("Entrou com Google: {User} (id {Id})", u.Username, u.Id);
        return Back("ok");
    }

    void Notify(User u, string subject, string text)
    {
        if (string.IsNullOrWhiteSpace(u.Email) || !mail.Configured) return;
        var (t, h) = Mailer.Template(subject, text, "Abrir o VYRON", PublicBase + "/app/", "Você recebeu este aviso de segurança porque a sua conta do VYRON usa este e-mail.");
        mail.SendInBackground(u.Email!, subject, t, h);
    }

    /// <summary>Dados do cadastro em andamento (para a página preencher): e-mail do Google e um nome de usuário sugerido.</summary>
    [AllowAnonymous, HttpGet("pending")]
    public async Task<IActionResult> GetPending()
    {
        Response.Headers.CacheControl = "no-store";
        var p = ReadCookie<PendingSignup>(SignupCookie);
        if (p == null || p.Exp < Now) return NotFound("O cadastro com Google venceu. Comece de novo.");
        return Ok(new { email = p.Email, name = p.Name, username = await SuggestUsername(p.Email) });
    }

    async Task<string> SuggestUsername(string email)
    {
        var baseName = new string(email.Split('@')[0].Where(ch => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '.').ToArray()).Trim('.');
        while (baseName.Contains("..")) baseName = baseName.Replace("..", ".");
        if (baseName.Length < 3) baseName = (baseName + "vyron").Trim('.');
        if (baseName.Length > 26) baseName = baseName[..26].TrimEnd('.');
        var name = baseName;
        for (int i = 0; i < 30; i++)
        {
            var lower = name.ToLower();
            if (SecurityPolicy.UsernameProblem(name) == null && !await db.Users.AnyAsync(x => x.Username.ToLower() == lower)) return name;
            name = baseName + RandomNumberGenerator.GetInt32(10, 9999).ToString(CultureInfo.InvariantCulture);
        }
        return "";
    }

    public sealed record CompleteRequest(string? Username, string? BirthDate, bool AcceptTerms);

    /// <summary>Termina o cadastro com Google: cria a conta (e-mail já confirmado pelo Google), liga o Google e entra.</summary>
    [AllowAnonymous, HttpPost("complete"), EnableRateLimiting("register")]
    public async Task<IActionResult> Complete(CompleteRequest r, CancellationToken ct)
    {
        if (!Enabled) return NotFound("O login com Google não está ligado neste VYRON.");
        if (!(cfg.GetValue<bool?>("Security:AllowRegistration") ?? true)) return StatusCode(403, "O cadastro de novas contas está fechado neste servidor.");
        var p = ReadCookie<PendingSignup>(SignupCookie);
        if (p == null || p.Exp < Now) return BadRequest("O cadastro com Google venceu. Toque em \"Entrar com Google\" de novo.");
        var (u, err) = await CreateFromPending(p, r, ct);
        if (u == null) return err!;
        DropCookie(SignupCookie);
        var life = jwt.Lifetime(p.Remember);
        var sid = (await Sessions.Create(db, u.Id, HttpContext, life)).Id;
        Sessions.SetCookie(HttpContext, jwt.Create(u, p.Remember, sid), p.Remember, DateTime.UtcNow + life);
        return Ok(new { userId = u.Id, username = u.Username, remember = p.Remember });
    }

    /// <summary>Cria a conta de quem entrou pela primeira vez com o Google (web e app do Windows).</summary>
    async Task<(User? User, IActionResult? Error)> CreateFromPending(PendingSignup p, CompleteRequest r, CancellationToken ct)
    {
        IActionResult? Bad(string m) => BadRequest(m);
        var name = (r.Username ?? "").Trim();
        if (SecurityPolicy.UsernameProblem(name) is string un) return (null, Bad(un));
        DateTime? birth = null;
        if ((cfg.GetValue<bool?>("Security:RequireBirthDate") ?? true) || !string.IsNullOrWhiteSpace(r.BirthDate))
        {
            if (string.IsNullOrWhiteSpace(r.BirthDate) || !DateTime.TryParseExact(r.BirthDate.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var bd))
                return (null, Bad("Informe a sua data de nascimento."));
            var today = DateTime.UtcNow.Date;
            if (bd > today || bd < today.AddYears(-120)) return (null, Bad("Data de nascimento inválida."));
            int age = today.Year - bd.Year - (bd.Date > today.AddYears(-(today.Year - bd.Year)) ? 1 : 0);
            if (age < MinAge) return (null, Bad($"Para criar uma conta no VYRON você precisa ter pelo menos {MinAge} anos."));
            birth = bd;
        }
        bool requireTerms = cfg.GetValue<bool?>("Security:RequireTerms") ?? true;
        if (requireTerms && !r.AcceptTerms) return (null, Bad("Para criar a conta, leia e aceite os Termos de uso."));
        var lower = name.ToLower();
        if (await db.Users.AnyAsync(x => x.Username.ToLower() == lower, ct)) return (null, Conflict("Esse nome de usuário já está em uso."));
        if (await db.Users.AnyAsync(x => x.Email == p.Email, ct)) return (null, Conflict("Esse e-mail já tem uma conta. Toque em \"Entrar com Google\" de novo para entrar nela."));
        if (await db.ExternalLogins.AnyAsync(x => x.Provider == Provider && x.Subject == p.Sub, ct)) return (null, Conflict("Essa conta Google já está ligada a uma conta do VYRON."));
        // senha aleatória que ninguém conhece: para usar senha também, "Esqueci a senha" cria uma
        var u = new User
        {
            Username = name, Email = p.Email, EmailConfirmedAt = DateTime.UtcNow, BirthDate = birth,
            TermsAcceptedAt = r.AcceptTerms ? DateTime.UtcNow : null, TermsVersion = r.AcceptTerms ? cfg["Legal:TermsVersion"] ?? "2026-10-11" : null,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(Rand(32), SecurityPolicy.BcryptWorkFactor), LastLoginAt = DateTime.UtcNow
        };
        db.Users.Add(u);
        await db.SaveChangesAsync(ct);
        db.ExternalLogins.Add(new ExternalLogin { UserId = u.Id, Provider = Provider, Subject = p.Sub, Email = p.Email, CreatedAccount = true, LastUsedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(ct);
        log.LogInformation("Conta criada com Google: {User} (id {Id})", u.Username, u.Id);
        return (u, null);
    }

    // ── v7.78: app do Windows ─────────────────────────────────────────────────────────────────────────
    // O app abre o NAVEGADOR do sistema em GET /app?port=P&ac=DESAFIO (o app guarda o verificador), recebe a volta num endereço
    // local só dele (http://127.0.0.1:P/google?code=...) e troca o código pelo token em POST /app-token mandando o verificador.
    // O código vale 2 minutos e uma vez só; sem o verificador do app (PKCE) ninguém que espie o endereço local consegue usá-lo.

    static bool ValidChallenge(string? ac) => ac is { Length: 43 } && ac.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_');

    /// <summary>Começo pelo app do Windows (abre no navegador): guarda o fluxo num cookie deste navegador e vai para o Google.</summary>
    [AllowAnonymous, HttpGet("app")]
    public IActionResult AppStart([FromQuery] int port, [FromQuery] string? ac, [FromQuery] bool remember = true, [FromQuery] string? target = null, [FromQuery] string? lt = null)
    {
        Response.Headers.CacheControl = "no-store";
        if (!Enabled) return Content("O login com Google não está ligado neste VYRON.", "text/plain; charset=utf-8");
        bool android = target == "android";   // v7.79: app Android (aba do Chrome; volta por intent://)
        if ((!android && (port < 1024 || port > 65535)) || !ValidChallenge(ac)) return BadRequest("Pedido inválido. Volte ao app do VYRON e tente de novo.");
        int linkUid = 0;
        if (android && !string.IsNullOrEmpty(lt))   // "conectar o Google" de uma conta logada no app
        {
            LinkTicket? t = null;
            try { t = lt.Length < 2048 && box.Unprotect(lt) is { Length: > 0 } js ? JsonSerializer.Deserialize<LinkTicket>(js) : null; } catch { t = null; }
            if (t == null || t.Exp < Now || t.Uid <= 0) return BadRequest("O pedido para conectar o Google venceu. Volte ao app do VYRON e tente de novo.");
            linkUid = t.Uid;
        }
        var f = new Flow(Rand(32), Rand(32), Rand(48), remember, linkUid, Now + (long)FlowLife.TotalSeconds, android ? 0 : port, ac!, android);
        PutCookie(FlowCookie, box.Protect(JsonSerializer.Serialize(f)), FlowLife);
        return Redirect(GoogleUrl(f));
    }

    public sealed record AppTokenRequest(string? Code, string? Verifier);

    /// <summary>O app troca o código da volta pelo token (com o verificador do PKCE dele).</summary>
    [AllowAnonymous, HttpPost("app-token")]
    public async Task<IActionResult> AppToken(AppTokenRequest r, CancellationToken ct)
    {
        var g = AppGrants.Take(r.Code, r.Verifier);
        if (g == null || g.UserId <= 0) return BadRequest("O login com Google venceu. Tente de novo.");
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == g.UserId, ct);
        if (u == null || u.Disabled) return StatusCode(403, "Esta conta foi desativada.");
        var life = jwt.Lifetime(g.Remember);
        var sid = (await Sessions.Create(db, u.Id, HttpContext, life)).Id;
        log.LogInformation("Entrou com Google pelo app do Windows: {User} (id {Id})", u.Username, u.Id);
        return Ok(new { token = jwt.Create(u, g.Remember, sid), userId = u.Id, username = u.Username });
    }

    /// <summary>
    /// v7.79: a página do app Android troca o código de uso único (veio pelo intent) + o verificador (nunca saiu do app) pela
    /// sessão (cookie, como no login normal da página). Cadastro novo: guarda o cadastro em andamento e a página mostra a tela
    /// de completar (o mesmo /pending + /complete da web).
    /// </summary>
    [AllowAnonymous, HttpPost("app-exchange")]
    public async Task<IActionResult> AppExchange(AppTokenRequest r, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        if (!Enabled) return NotFound("O login com Google não está ligado neste VYRON.");
        var g = AppGrants.Take(r.Code, r.Verifier);
        if (g == null) return BadRequest("O login com Google venceu. Toque em \"Entrar com Google\" de novo.");
        if (g.Pending != null)
        {
            PutCookie(SignupCookie, box.Protect(JsonSerializer.Serialize(g.Pending)), SignupLife);
            return Ok(new { result = "signup" });
        }
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == g.UserId, ct);
        if (u == null || u.Disabled) return Ok(new { result = "disabled" });
        var life = jwt.Lifetime(g.Remember);
        var sid = (await Sessions.Create(db, u.Id, HttpContext, life)).Id;
        Sessions.SetCookie(HttpContext, jwt.Create(u, g.Remember, sid), g.Remember, DateTime.UtcNow + life);
        log.LogInformation("Entrou com Google pelo app Android: {User} (id {Id})", u.Username, u.Id);
        return Ok(new { result = "ok" });
    }

    /// <summary>Dados do cadastro em andamento no app (e-mail do Google e nome sugerido). Não gasta o código.</summary>
    [AllowAnonymous, HttpGet("app-pending")]
    public async Task<IActionResult> AppPending([FromQuery] string? code)
    {
        var g = AppGrants.Peek(code);
        if (g?.Pending == null) return NotFound("O cadastro com Google venceu. Tente de novo.");
        return Ok(new { email = g.Pending.Email, name = g.Pending.Name, username = await SuggestUsername(g.Pending.Email) });
    }

    public sealed record AppCompleteRequest(string? Code, string? Verifier, string? Username, string? BirthDate, bool AcceptTerms);

    /// <summary>O app termina o cadastro com Google (nome, nascimento e termos) e recebe o token.</summary>
    [AllowAnonymous, HttpPost("app-complete"), EnableRateLimiting("register")]
    public async Task<IActionResult> AppComplete(AppCompleteRequest r, CancellationToken ct)
    {
        if (!Enabled) return NotFound("O login com Google não está ligado neste VYRON.");
        if (!(cfg.GetValue<bool?>("Security:AllowRegistration") ?? true)) return StatusCode(403, "O cadastro de novas contas está fechado neste servidor.");
        var g = AppGrants.Peek(r.Code);
        if (g?.Pending == null || !AppGrants.Matches(g, r.Verifier)) return BadRequest("O cadastro com Google venceu. Tente de novo.");
        var (u, err) = await CreateFromPending(g.Pending, new CompleteRequest(r.Username, r.BirthDate, r.AcceptTerms), ct);
        if (u == null) return err!;   // o código continua valendo (dá para corrigir o nome e tentar de novo)
        AppGrants.Take(r.Code, r.Verifier);
        var life = jwt.Lifetime(g.Remember);
        var sid = (await Sessions.Create(db, u.Id, HttpContext, life)).Id;
        return Ok(new { token = jwt.Create(u, g.Remember, sid), userId = u.Id, username = u.Username });
    }

    /// <summary>Situação do Google na conta logada (Configurações › Conta).</summary>
    [Authorize, HttpGet("status"), DisableRateLimiting]
    public async Task<IActionResult> Status()
    {
        int uid = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var l = await db.ExternalLogins.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == uid && x.Provider == Provider);
        return Ok(new { enabled = Enabled, linked = l != null, email = l?.Email ?? "", createdAccount = l?.CreatedAccount ?? false });
    }

    public sealed record UnlinkRequest(string? Password);

    /// <summary>Desliga o Google da conta (pede a senha — quem criou a conta pelo Google define uma em "Esqueci a senha" antes).</summary>
    [Authorize, HttpPost("unlink")]
    public async Task<IActionResult> Unlink(UnlinkRequest r)
    {
        int uid = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var u = await db.Users.FindAsync(uid); if (u == null) return Unauthorized();
        if (!BCrypt.Net.BCrypt.Verify(r.Password ?? "", u.PasswordHash))
            return BadRequest("Senha incorreta. Se você criou a conta pelo Google e não tem senha, use \"Esqueci a senha\" (saia da conta) para criar uma antes.");
        var n = await db.ExternalLogins.Where(x => x.UserId == uid && x.Provider == Provider).ExecuteDeleteAsync();
        if (n > 0) { Notify(u, "Google desligado da sua conta", $"O login com Google foi desligado da sua conta do VYRON (@{u.Username}). Para entrar, use o seu usuário ou e-mail e a senha."); log.LogInformation("Google desligado da conta {Id}", uid); }
        return NoContent();
    }
}

/// <summary>v7.77: chaves públicas do Google (JWKS), guardadas por até 6 h (o Google troca as chaves de tempos em tempos).</summary>
public static class GoogleKeys
{
    static List<GoogleIdToken.Jwk> _keys = new();
    static DateTime _at = DateTime.MinValue;
    static readonly SemaphoreSlim Gate = new(1, 1);

    public static async Task<IReadOnlyList<GoogleIdToken.Jwk>> Get(IHttpClientFactory http, CancellationToken ct, bool force = false)
    {
        if (!force && _keys.Count > 0 && DateTime.UtcNow - _at < TimeSpan.FromHours(6)) return _keys;
        await Gate.WaitAsync(ct);
        try
        {
            if (!force && _keys.Count > 0 && DateTime.UtcNow - _at < TimeSpan.FromHours(6)) return _keys;
            if (force && DateTime.UtcNow - _at < TimeSpan.FromMinutes(1)) return _keys;   // não martela o Google
            using var c = http.CreateClient("google");
            var json = await c.GetStringAsync("https://www.googleapis.com/oauth2/v3/certs", ct);
            var k = GoogleIdToken.ParseJwks(json);
            if (k.Count > 0) { _keys = k; _at = DateTime.UtcNow; }
        }
        catch { /* sem rede agora: usa as que já tinha */ }
        finally { Gate.Release(); }
        return _keys;
    }
}

/// <summary>v7.78: códigos de uso único do login com Google no app do Windows (guardados na memória por até 20 min).</summary>
public static class AppGrants
{
    public sealed record Grant(int UserId, GoogleAuthController.PendingSignup? Pending, string Challenge, bool Remember, long Exp);
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Grant> Items = new();
    static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    public static string Add(Grant g)
    {
        foreach (var (k, v) in Items) if (v.Exp < Now) Items.TryRemove(k, out _);
        if (Items.Count > 5000) throw new InvalidOperationException("Muitos logins em andamento. Tente de novo em instantes.");
        var code = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Items[code] = g;
        return code;
    }
    public static Grant? Peek(string? code) => code is { Length: > 20 and < 100 } && Items.TryGetValue(code, out var g) && g.Exp >= Now ? g : null;
    public static bool Matches(Grant g, string? verifier)
    {
        if (verifier is not { Length: >= 43 and <= 128 }) return false;
        var ch = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return ch.Length == g.Challenge.Length && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(ch), System.Text.Encoding.ASCII.GetBytes(g.Challenge));
    }
    /// <summary>Gasta o código (uma vez só) se o verificador do app conferir.</summary>
    public static Grant? Take(string? code, string? verifier)
    {
        var g = Peek(code);
        if (g == null || !Matches(g, verifier)) return null;
        return Items.TryRemove(code!, out var got) ? got : null;
    }
}
