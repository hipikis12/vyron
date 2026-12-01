using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Vyron.Server.Hubs;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Dtos;
using Vyron.Server.Models;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v3.5 — Login e cadastro com proteções: limite de tentativas por IP (rate limit "auth"), bloqueio da conta
/// por 15 min após 5 senhas erradas, mesma demora quando o usuário não existe, nomes sem diferenciar
/// maiúsculas, política de senha, troca de senha e "sair de todos os dispositivos".
/// v6.2 — Sessões por aparelho (lista e "encerrar"), cookie HttpOnly na versão web, data de nascimento com idade mínima,
/// limite de contas novas por IP, e os direitos da LGPD: baixar os meus dados e excluir a conta.
/// </summary>
[ApiController, Route("api/auth"), EnableRateLimiting("auth")]
public class AuthController(AppDbContext db, JwtService jwt, IConfiguration cfg, ILogger<AuthController> log, IHubContext<ChatHub> hub, Membership membership, EmailChecker emailCheck, EmailConfirmations emailConf) : ControllerBase
{
    string Ip => HttpContext.Connection.RemoteIpAddress?.ToString() ?? "?";
    int MinAge => Math.Clamp(cfg.GetValue<int?>("Security:MinAge") ?? 13, 0, 21);

    /// <summary>Cria (ou renova) a sessão e entrega o token: no corpo para o app, num cookie HttpOnly para a versão web.</summary>
    async Task<IActionResult> Issue(User u, bool remember, string? keepSid = null)
    {
        var life = jwt.Lifetime(remember);
        string sid;
        if (keepSid != null && await db.UserSessions.AnyAsync(x => x.Id == keepSid && x.UserId == u.Id && x.RevokedAt == null))
        {
            sid = keepSid;
            await db.UserSessions.Where(x => x.Id == sid).ExecuteUpdateAsync(s => s.SetProperty(x => x.ExpiresAt, DateTime.UtcNow + life).SetProperty(x => x.LastSeenAt, DateTime.UtcNow));
            Sessions.Forget(sid);
        }
        else sid = (await Sessions.Create(db, u.Id, HttpContext, life)).Id;
        var token = jwt.Create(u, remember, sid);
        if (Sessions.IsWeb(Request))
        {
            Sessions.SetCookie(HttpContext, token, remember, DateTime.UtcNow + life);
            return Ok(new AuthResponse("", u.Id, u.Username));   // o JavaScript da página nunca vê o token
        }
        return Ok(new AuthResponse(token, u.Id, u.Username));
    }

    /// <summary>v6.2: data de nascimento válida e idade mínima (Security:MinAge, padrão 13).</summary>
    string? BirthProblem(string? text, out DateTime birth)
    {
        birth = default;
        if (string.IsNullOrWhiteSpace(text)) return "Informe a sua data de nascimento. Se o app não mostra esse campo, atualize o app.";
        if (!DateTime.TryParseExact(text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out birth)) return "Data de nascimento inválida.";
        var today = DateTime.UtcNow.Date;
        if (birth > today || birth < today.AddYears(-120)) return "Data de nascimento inválida.";
        int age = today.Year - birth.Year - (birth.Date > today.AddYears(-(today.Year - birth.Year)) ? 1 : 0);
        if (age < MinAge) return $"Para criar uma conta no VYRON você precisa ter pelo menos {MinAge} anos.";
        return null;
    }

    /// <summary>v6.98: desafio anti-robô do cadastro (ver PowChallenge). bits = 0: desligado.</summary>
    [HttpGet("challenge"), EnableRateLimiting("challenge")]
    public IActionResult RegisterChallenge()
    {
        var bits = PowChallenge.Bits(cfg);
        Response.Headers.CacheControl = "no-store";
        return Ok(new { bits, challenge = bits > 0 ? PowChallenge.Issue(bits) : "" });
    }

    [HttpPost("register"), EnableRateLimiting("register")]
    public async Task<IActionResult> Register(AuthRequest r)
    {
        if (!(cfg.GetValue<bool?>("Security:AllowRegistration") ?? true)) return StatusCode(403, "O cadastro de novas contas está fechado neste servidor.");
        // v6.98: campo-isca (invisível para pessoas) e o desafio anti-robô
        if (!string.IsNullOrEmpty(r.Website)) { log.LogWarning("Cadastro recusado (campo-isca preenchido) de {Ip}", Ip); return BadRequest("Não foi possível criar a conta agora."); }
        var bits = PowChallenge.Bits(cfg);
        if (bits > 0 && !PowChallenge.Verify(r.Pow, bits))
            return BadRequest("Confirmação anti-robô inválida ou vencida. Tente de novo (se o app não fizer isso sozinho, atualize o app ou recarregue a página).");
        var name = (r.Username ?? "").Trim();
        if (SecurityPolicy.UsernameProblem(name) is string un) return BadRequest(un);
        if (SecurityPolicy.PasswordProblem(r.Password, name) is string pw) return BadRequest(pw);
        // v5.8: e-mail obrigatório no cadastro (Security:RequireEmail = false desliga)
        string? email = null;
        bool requireEmail = cfg.GetValue<bool?>("Security:RequireEmail") ?? true;
        if (requireEmail || !string.IsNullOrWhiteSpace(r.Email))
        {
            if (string.IsNullOrWhiteSpace(r.Email) && requireEmail) return BadRequest("Informe o seu e-mail. Se o app não mostra o campo de e-mail, atualize o app.");
            if (SecurityPolicy.EmailProblem(r.Email, out var normalized) is string ep) return BadRequest(ep);
            var chk = await emailCheck.Check(normalized);   // v7.16: digitação (gmial.com), descartável e domínio que não recebe e-mail
            if (chk.Problem != null) return BadRequest(chk.Problem);
            email = normalized;
        }
        // v6.2: data de nascimento (Security:RequireBirthDate = false desliga)
        DateTime? birthDate = null;
        if ((cfg.GetValue<bool?>("Security:RequireBirthDate") ?? true) || !string.IsNullOrWhiteSpace(r.BirthDate))
        {
            if (BirthProblem(r.BirthDate, out var bd) is string bp) return BadRequest(bp);
            birthDate = bd;
        }
        // v5.9: aceitar os Termos de uso (Security:RequireTerms = false desliga)
        bool requireTerms = cfg.GetValue<bool?>("Security:RequireTerms") ?? true;
        if (requireTerms && !r.AcceptTerms) return BadRequest("Para criar a conta, leia e aceite os Termos de uso. Se o app não mostra essa opção, atualize o app.");
        var lower = name.ToLower();
        if (await db.Users.AnyAsync(x => x.Username.ToLower() == lower)) return Conflict("Esse nome de usuário já está em uso.");
        if (email != null && await db.Users.AnyAsync(x => x.Email == email)) return Conflict("Esse e-mail já está cadastrado em outra conta.");
        var u = new User { Username = name, Email = email, BirthDate = birthDate, TermsAcceptedAt = r.AcceptTerms ? DateTime.UtcNow : null, TermsVersion = r.AcceptTerms ? cfg["Legal:TermsVersion"] ?? "2026-10-11" : null, PasswordHash = BCrypt.Net.BCrypt.HashPassword(r.Password, SecurityPolicy.BcryptWorkFactor), PasswordChangedAt = DateTime.UtcNow, LastLoginAt = DateTime.UtcNow };
        db.Users.Add(u); await db.SaveChangesAsync();
        log.LogInformation("Conta criada: {User} (id {Id}) de {Ip}", u.Username, u.Id, Ip);
        try { await emailConf.Send(u, emailConf.PublicUrl(Request)); } catch (Exception ex) { log.LogWarning("Confirmação de e-mail não enviada: {Erro}", ex.Message); }   // v7.16
        return await Issue(u, r.Remember);
    }

    [HttpPost("login")]
    public async Task<IActionResult> Login(AuthRequest r)
    {
        var name = (r.Username ?? "").Trim();
        var password = r.Password ?? "";
        var lower = name.ToLower();
        // nome exato primeiro (contas antigas podem diferir só em maiúsculas), depois sem diferenciar
        // v5.8: dá para entrar com o e-mail também
        var u = name.Contains('@')
            ? await db.Users.FirstOrDefaultAsync(x => x.Email == lower)
            : await db.Users.FirstOrDefaultAsync(x => x.Username == name) ?? await db.Users.FirstOrDefaultAsync(x => x.Username.ToLower() == lower);
        if (u == null)
        {
            BCrypt.Net.BCrypt.Verify(password, SecurityPolicy.DummyHash);   // mesma demora: não revela se a conta existe
            return Unauthorized("Usuário ou senha incorretos.");
        }
        // bloqueada: responde igual a "usuário ou senha incorretos" (não revela que a conta existe)
        if (u.LockoutUntil is DateTime until && until > DateTime.UtcNow)
        {
            BCrypt.Net.BCrypt.Verify(password, SecurityPolicy.DummyHash);
            return Unauthorized("Usuário ou senha incorretos. Se errou várias vezes, espere 15 minutos.");
        }
        bool ok = BCrypt.Net.BCrypt.Verify(password, u.PasswordHash);
        if (ok && u.Disabled) return StatusCode(403, "Esta conta foi desativada.");   // só diz isso para quem sabe a senha
        if (!ok || u.Disabled)
        {
            u.FailedLogins++;
            if (u.FailedLogins >= SecurityPolicy.MaxFailedLogins) { u.LockoutUntil = DateTime.UtcNow + SecurityPolicy.Lockout; u.FailedLogins = 0; log.LogWarning("Conta {User} bloqueada por tentativas (IP {Ip})", u.Username, Ip); }
            await db.SaveChangesAsync();
            return Unauthorized("Usuário ou senha incorretos.");
        }
        u.FailedLogins = 0; u.LockoutUntil = null; u.LastLoginAt = DateTime.UtcNow;
        // contas antigas com hash mais fraco ganham o fator novo no primeiro login
        try { if (BCrypt.Net.BCrypt.PasswordNeedsRehash(u.PasswordHash, SecurityPolicy.BcryptWorkFactor)) u.PasswordHash = BCrypt.Net.BCrypt.HashPassword(password, SecurityPolicy.BcryptWorkFactor); } catch { }
        await db.SaveChangesAsync();
        return await Issue(u, r.Remember);
    }

    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    string? Sid => Sessions.Sid(User);

    async Task KickEverywhere(User u)
    {
        SecurityPolicy.Forget(u.Id);
        await hub.Clients.Group($"user:{u.Id}").SendAsync("SessionRevoked");
        ChatHub.AbortUser(u.Id);   // fecha as conexões em tempo real ainda abertas com o token antigo
    }

    /// <summary>Troca a senha e derruba todas as outras sessões (devolve um token novo para este app).</summary>
    [Authorize, HttpPost("password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest r)
    {
        var u = await db.Users.FindAsync(Uid); if (u == null) return Unauthorized();
        if (!BCrypt.Net.BCrypt.Verify(r.CurrentPassword ?? "", u.PasswordHash)) return BadRequest("A senha atual está errada.");
        if (SecurityPolicy.PasswordProblem(r.NewPassword, u.Username) is string pw) return BadRequest(pw);
        if (BCrypt.Net.BCrypt.Verify(r.NewPassword, u.PasswordHash)) return BadRequest("A nova senha precisa ser diferente da atual.");
        u.PasswordHash = BCrypt.Net.BCrypt.HashPassword(r.NewPassword, SecurityPolicy.BcryptWorkFactor);
        u.PasswordChangedAt = DateTime.UtcNow; u.TokenVersion++;
        await db.SaveChangesAsync();
        await Sessions.RevokeAll(db, u.Id, exceptSid: Sid);   // v6.2: só esta sessão continua
        await KickEverywhere(u);
        log.LogInformation("Senha trocada: {User} de {Ip}", u.Username, Ip);
        return await Issue(u, User.FindFirstValue("rm") == "1", Sid);
    }

    /// <summary>
    /// v4.0: renova o token de quem marcou "manter conectado" (o app chama ao abrir).
    /// O token atual precisa ser válido — "sair de todos", troca de senha e conta desativada continuam derrubando.
    /// v6.2: a versão web chama ao abrir com o token antigo (de antes da 6.2) e passa a usar o cookie.
    /// </summary>
    [Authorize, HttpPost("refresh")]
    public async Task<IActionResult> Refresh()
    {
        var u = await db.Users.FindAsync(Uid);
        if (u == null || u.Disabled) return Unauthorized();
        bool remember = User.FindFirstValue("rm") == "1";
        u.LastLoginAt = DateTime.UtcNow; await db.SaveChangesAsync();
        return await Issue(u, remember, Sid);
    }

    /// <summary>v6.2: sair (encerra esta sessão e apaga o cookie da versão web).</summary>
    [AllowAnonymous, HttpPost("logout"), DisableRateLimiting]
    public async Task<IActionResult> Logout()
    {
        if (User.Identity?.IsAuthenticated == true && Sid is string sid)
        {
            await Sessions.Revoke(db, sid);
            ChatHub.AbortSession(Uid, sid);
        }
        Sessions.ClearCookie(HttpContext);
        return NoContent();
    }

    /// <summary>v5.8: dados da conta (e-mail e se é administrador do site).</summary>
    [Authorize, HttpGet("me"), DisableRateLimiting]
    public async Task<IActionResult> Me()
    {
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == Uid);
        if (u == null || u.Disabled) return Unauthorized();
        return Ok(new { UserId = u.Id, u.Username, Email = u.Email ?? "", IsAdmin = await SiteAdmins.IsAsync(db, cfg, u.Id), u.CreatedAt, BirthDate = u.BirthDate?.ToString("yyyy-MM-dd"), Session = Sid,
            EmailConfirmed = u.EmailConfirmedAt != null, EmailIssue = u.EmailIssue, EmailIssueLabel = EmailChecker.Labels.GetValueOrDefault(u.EmailIssue, ""), EmailCanConfirm = emailConf.CanSend });   // v7.16
    }

    /// <summary>v5.8: coloca ou troca o e-mail da conta (pede a senha).</summary>
    [Authorize, HttpPost("email")]
    public async Task<IActionResult> ChangeEmail(EmailChangeRequest r)
    {
        var u = await db.Users.FindAsync(Uid); if (u == null) return Unauthorized();
        if (!BCrypt.Net.BCrypt.Verify(r.Password ?? "", u.PasswordHash)) return BadRequest("Senha incorreta.");
        if (SecurityPolicy.EmailProblem(r.Email, out var email) is string ep) return BadRequest(ep);
        if (email == u.Email) return Ok(new { Email = email });
        var chk = await emailCheck.Check(email);   // v7.16
        if (chk.Problem != null) return BadRequest(chk.Problem);
        if (await db.Users.AnyAsync(x => x.Email == email && x.Id != u.Id)) return Conflict("Esse e-mail já está cadastrado em outra conta.");
        u.Email = email; u.EmailConfirmedAt = null; u.EmailIssue = chk.Issue;   // v7.16: e-mail novo precisa ser confirmado de novo
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { return Conflict("Esse e-mail já está cadastrado em outra conta."); }
        log.LogInformation("E-mail da conta {User} atualizado", u.Username);
        bool sent = false; try { sent = await emailConf.Send(u, emailConf.PublicUrl(Request)); } catch { }
        return Ok(new { Email = email, ConfirmSent = sent });
    }

    // ── v6.2: sessões (aparelhos conectados) ───────────────────
    [Authorize, HttpGet("sessions"), DisableRateLimiting]
    public async Task<IActionResult> MySessions()
    {
        var now = DateTime.UtcNow; var me = Sid;
        var rows = await db.UserSessions.AsNoTracking().Where(x => x.UserId == Uid && x.RevokedAt == null && x.ExpiresAt > now)
            .OrderByDescending(x => x.LastSeenAt).Take(50).ToListAsync();
        return Ok(rows.Select(x => new { x.Id, x.Client, x.Device, x.IpPrefix, x.CreatedAt, x.LastSeenAt, Current = x.Id == me }));
    }

    [Authorize, HttpDelete("sessions/{id}")]
    public async Task<IActionResult> EndSession(string id)
    {
        if (!await db.UserSessions.AnyAsync(x => x.Id == id && x.UserId == Uid && x.RevokedAt == null)) return NotFound();
        await Sessions.Revoke(db, id);
        ChatHub.AbortSession(Uid, id);
        if (id == Sid) Sessions.ClearCookie(HttpContext);
        log.LogInformation("Usuário {Uid} encerrou uma sessão", Uid);
        return NoContent();
    }

    /// <summary>Encerra todas as sessões (inclusive esta).</summary>
    [Authorize, HttpPost("logout-all")]
    public async Task<IActionResult> LogoutAll()
    {
        var u = await db.Users.FindAsync(Uid); if (u == null) return Unauthorized();
        u.TokenVersion++; await db.SaveChangesAsync();
        await Sessions.RevokeAll(db, u.Id);
        await KickEverywhere(u);
        Sessions.ClearCookie(HttpContext);
        return NoContent();
    }

    /// <summary>Desativa a própria conta (pede a senha). Os dados ficam, mas ninguém mais entra nela.</summary>
    [Authorize, HttpPost("deactivate")]
    public async Task<IActionResult> Deactivate(PasswordConfirmRequest r)
    {
        var u = await db.Users.FindAsync(Uid); if (u == null) return Unauthorized();
        if (!BCrypt.Net.BCrypt.Verify(r.Password ?? "", u.PasswordHash)) return BadRequest("Senha incorreta.");
        if (await db.ServerMembers.AnyAsync(m => m.UserId == u.Id && m.Role == "Owner")) return BadRequest("Você é dono de servidor. Exclua os seus servidores antes de desativar a conta.");
        u.Disabled = true; u.TokenVersion++; await db.SaveChangesAsync();
        await Sessions.RevokeAll(db, u.Id);
        await KickEverywhere(u);
        Sessions.ClearCookie(HttpContext);
        log.LogInformation("Conta desativada: {User}", u.Username);
        return NoContent();
    }

    // ── v6.2: LGPD (art. 18) — acesso/portabilidade e eliminação ──
    /// <summary>Baixar os meus dados: tudo o que o VYRON guarda sobre a conta, num arquivo JSON.</summary>
    [Authorize, HttpGet("my-data"), EnableRateLimiting("export")]
    public async Task<IActionResult> MyData()
    {
        var uid = Uid;
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == uid); if (u == null) return Unauthorized();
        var profile = await db.UserProfiles.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == uid);
        var names = await db.Users.AsNoTracking().Select(x => new { x.Id, x.Username }).ToDictionaryAsync(x => x.Id, x => x.Username);
        string N(int id) => names.TryGetValue(id, out var n) ? n : "#" + id;
        var servers = await (from m in db.ServerMembers.AsNoTracking() join s in db.Servers.AsNoTracking() on m.ServerId equals s.Id where m.UserId == uid select new { s.Id, s.Name, m.Role }).ToListAsync();
        var channels = await db.Channels.AsNoTracking().Select(c => new { c.Id, c.Name, c.ServerId }).ToDictionaryAsync(c => c.Id);
        const int Max = 50_000;
        var msgs = await db.Messages.AsNoTracking().Where(m => m.UserId == uid).OrderBy(m => m.Id).Take(Max).Select(m => new { m.Id, m.ChannelId, m.Type, m.Content, m.CreatedAt, m.EditedAt }).ToListAsync();
        var convs = await db.DirectConversations.AsNoTracking().Where(c => c.User1Id == uid || c.User2Id == uid).ToListAsync();
        var convWith = convs.ToDictionary(c => c.Id, c => N(c.User1Id == uid ? c.User2Id : c.User1Id));
        var dms = await db.DirectMessages.AsNoTracking().Where(m => m.SenderUserId == uid).OrderBy(m => m.Id).Take(Max).Select(m => new { m.Id, m.ConversationId, m.Type, m.Content, m.CreatedAt, m.EditedAt }).ToListAsync();
        var friends = await db.Friendships.AsNoTracking().Where(f => f.RequesterUserId == uid || f.AddresseeUserId == uid).ToListAsync();
        var blocks = await db.UserBlocks.AsNoTracking().Where(b => b.BlockerUserId == uid).ToListAsync();
        var payments = await db.Payments.AsNoTracking().Where(p => p.UserId == uid).OrderBy(p => p.Id).ToListAsync();
        var sessions = await db.UserSessions.AsNoTracking().Where(s => s.UserId == uid).OrderByDescending(s => s.CreatedAt).Take(200).ToListAsync();
        var access = await db.AccessLog.AsNoTracking().Where(a => a.UserId == uid).OrderByDescending(a => a.Id).Take(500).ToListAsync();
        var feedback = await db.FeedbackMessages.AsNoTracking().Where(f => f.UserId == uid).OrderBy(f => f.Id).Take(Max).ToListAsync();   // v6.18
        var items = await db.UserItems.AsNoTracking().Where(x => x.UserId == uid).Select(x => new { x.ItemId, x.Serial, x.Source, x.AcquiredAt }).ToListAsync();   // v7.04
        var steamLink = await db.SteamLinks.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == uid);   // v7.15
        var pearlLog = await db.PearlEntries.AsNoTracking().Where(x => x.UserId == uid).OrderBy(x => x.Id).Take(Max).Select(x => new { x.Delta, x.Balance, x.Reason, x.At }).ToListAsync();
        var data = new
        {
            geradoEm = DateTime.UtcNow,
            aviso = "Dados pessoais da sua conta no VYRON (LGPD, art. 18). Senha e chaves não aparecem: são guardadas só em forma criptografada.",
            conta = new { u.Id, u.Username, u.Email, dataNascimento = u.BirthDate?.ToString("yyyy-MM-dd"), u.CreatedAt, u.LastLoginAt, u.PasswordChangedAt, termosAceitosEm = u.TermsAcceptedAt, versaoDosTermos = u.TermsVersion, premiumAte = u.PremiumUntil, planoPremium = u.PremiumPlan, verificacaoEmDuasEtapas = u.TotpEnabled },
            perfil = profile == null ? null : new { profile.DisplayName, profile.Bio, profile.AvatarUrl, profile.Status, profile.UpdatedAt },
            visual = u.ThemeJson == null ? null : (object)JsonDocument.Parse(u.ThemeJson).RootElement,
            servidores = servers,
            amizades = friends.Select(f => new { com = N(f.RequesterUserId == uid ? f.AddresseeUserId : f.RequesterUserId), f.Status, enviadaPorVoce = f.RequesterUserId == uid, f.CreatedAt }),
            bloqueados = blocks.Select(b => new { usuario = N(b.BlockedUserId), b.CreatedAt }),
            mensagens = msgs.Select(m => new { m.Id, servidor = channels.TryGetValue(m.ChannelId, out var c) ? servers.FirstOrDefault(s => s.Id == c.ServerId)?.Name : null, canal = channels.TryGetValue(m.ChannelId, out var c2) ? c2.Name : null, m.Type, m.Content, m.CreatedAt, m.EditedAt }),
            mensagensDiretas = dms.Select(m => new { m.Id, com = convWith.TryGetValue(m.ConversationId, out var w) ? w : null, m.Type, m.Content, m.CreatedAt, m.EditedAt }),
            faleComOVyron = feedback.Select(f => new { f.Id, deQuem = f.FromStaff ? "equipe do VYRON" : "você", tipo = f.Kind, texto = f.Text, f.CreatedAt }),   // v6.18
            pagamentos = payments.Select(p => new { p.Id, p.Plan, p.Amount, p.Days, p.Status, p.Method, p.CreatedAt, p.ApprovedAt }),
            steam = steamLink == null ? null : new { steamLink.SteamId, steamLink.PersonaName, steamLink.ProfileUrl, steamLink.Level, steamLink.GameCount, steamLink.TotalMinutes, steamLink.TwoWeekMinutes, jogos = steamLink.GamesJson, conquistaRara = steamLink.RareJson, steamLink.LinkedAt, steamLink.RefreshedAt },   // v7.15
            itens = items, perolas = new { saldo = profile?.Pearls ?? 0, extrato = pearlLog },   // v7.04
            sessoes = sessions.Select(s => new { s.Client, s.Device, s.IpPrefix, s.CreatedAt, s.LastSeenAt, s.ExpiresAt, encerradaEm = s.RevokedAt }),
            registroDeAcesso = access.Select(a => new { a.At, a.Ip, a.Port, evento = a.Event }),   // Marco Civil, art. 15 (6 meses)
            limites = msgs.Count >= Max || dms.Count >= Max ? $"Mostrando as primeiras {Max} mensagens de cada tipo. Peça o restante à administração." : null
        };
        log.LogInformation("Usuário {Uid} baixou os próprios dados", uid);
        var json = JsonSerializer.SerializeToUtf8Bytes(data, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        return File(json, "application/json", $"vyron-meus-dados-{u.Username}.json");
    }

    /// <summary>
    /// Excluir a conta: apaga os dados pessoais (e-mail, nascimento, perfil, foto, visual, amizades, bloqueios, sessões, 2 etapas)
    /// e tira a pessoa dos servidores. O nome vira "excluido_N". Mensagens enviadas continuam para os outros, como "usuário excluído"
    /// (são parte das conversas deles). Pagamentos ficam pelo prazo exigido em lei (LGPD art. 16, I), sem nome.
    /// </summary>
    [Authorize, HttpPost("delete")]
    public async Task<IActionResult> DeleteAccount(DeleteAccountRequest r)
    {
        var u = await db.Users.FindAsync(Uid); if (u == null) return Unauthorized();
        if (!BCrypt.Net.BCrypt.Verify(r.Password ?? "", u.PasswordHash)) return BadRequest("Senha incorreta.");
        if (!string.Equals((r.Confirm ?? "").Trim(), "EXCLUIR", StringComparison.Ordinal)) return BadRequest("Digite EXCLUIR para confirmar.");
        if (await db.ServerMembers.AnyAsync(m => m.UserId == u.Id && m.Role == "Owner")) return BadRequest("Você é dono de servidor. Exclua ou passe os seus servidores antes de excluir a conta.");
        if (SiteAdmins.IsRoot(cfg, u.Id)) return BadRequest("O administrador principal (configuração do servidor) não pode ser excluído pelo app.");
        var uid = u.Id; var oldName = u.Username;
        var serverIds = await db.ServerMembers.Where(m => m.UserId == uid).Select(m => m.ServerId).ToListAsync();
        foreach (var sid in serverIds) { try { await membership.Detach(sid, uid); } catch { } }
        await db.ExternalLogins.Where(x => x.UserId == uid).ExecuteDeleteAsync();   // v7.77: login com Google sai junto
        await db.ServerMembers.Where(m => m.UserId == uid).ExecuteDeleteAsync();
        await db.MemberRoles.Where(m => m.UserId == uid).ExecuteDeleteAsync();
        await db.ChannelAccesses.Where(a => a.UserId == uid).ExecuteDeleteAsync();
        PermCache.Bump();   // v6.18
        await db.Friendships.Where(f => f.RequesterUserId == uid || f.AddresseeUserId == uid).ExecuteDeleteAsync();
        await db.FeedbackMessages.Where(f => f.UserId == uid).ExecuteDeleteAsync();   // v6.18: conversa com a equipe
        await db.FeedbackThreads.Where(f => f.UserId == uid).ExecuteDeleteAsync();
        await db.VoiceListens.Where(v => v.UserId == uid).ExecuteDeleteAsync();   // v6.21
        await db.VoiceAlertPrefs.Where(v => v.UserId == uid).ExecuteDeleteAsync();   // v6.22
        await db.PushSubs.Where(v => v.UserId == uid).ExecuteDeleteAsync();
        await db.FileDownloads.Where(v => v.UserId == uid).ExecuteDeleteAsync();
        await db.UserBlocks.Where(b => b.BlockerUserId == uid || b.BlockedUserId == uid).ExecuteDeleteAsync();
        await db.ChannelReadStates.Where(x => x.UserId == uid).ExecuteDeleteAsync();
        await db.DirectReadStates.Where(x => x.UserId == uid).ExecuteDeleteAsync();
        await db.SteamLinks.Where(x => x.UserId == uid).ExecuteDeleteAsync();   // v7.15: Steam
        await db.EmailTokens.Where(x => x.UserId == uid).ExecuteDeleteAsync();   // v7.16
        await db.SteamStats.Where(x => x.UserId == uid).ExecuteDeleteAsync();
        await db.SteamAwards.Where(x => x.UserId == uid).ExecuteDeleteAsync();
        await db.UserItems.Where(x => x.UserId == uid).ExecuteDeleteAsync();   // v7.04: itens (um item único volta a não ter dono)
        await db.PearlEntries.Where(x => x.UserId == uid).ExecuteDeleteAsync();
        await db.PearlDays.Where(x => x.UserId == uid).ExecuteDeleteAsync();
        await db.UserProfiles.Where(p => p.UserId == uid).ExecuteDeleteAsync();
        await db.UserSessions.Where(s => s.UserId == uid).ExecuteDeleteAsync();
        await db.ErrorReports.Where(e => e.UserId == uid).ExecuteUpdateAsync(e => e.SetProperty(x => x.UserId, (int?)null));
        u.Username = $"excluido_{uid}"; u.Email = null; u.BirthDate = null; u.ThemeJson = null; u.TotpSecretEnc = null; u.TotpEnabled = false;
        u.PasswordHash = BCrypt.Net.BCrypt.HashPassword(Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)), SecurityPolicy.BcryptWorkFactor);
        u.Disabled = true; u.SiteAdmin = false; u.StaffRoles = ""; u.TokenVersion++; u.LastLoginAt = null;
        await db.SaveChangesAsync();
        Sessions.ForgetUser(uid);
        await KickEverywhere(u);
        Sessions.ClearCookie(HttpContext);
        log.LogInformation("Conta excluída a pedido do titular: id {Id} (era {Nome})", uid, oldName);
        return NoContent();
    }
}
