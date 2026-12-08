using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Vyron.Server.Data;
using Vyron.Server.Hubs;
using Vyron.Server.Services;

// v6.4: no PostgreSQL as datas continuam como no SQLite (sem fuso; o VYRON grava tudo em UTC)
AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
var b = WebApplication.CreateBuilder(args);
SystemdWatchdog.Start();   // v7.40: vigia do systemd (avisa desde já; o banco pode demorar para abrir)
// v6.4: cópia única do SQLite para o PostgreSQL (mudança para as 3 VPS) — roda e sai, sem abrir o servidor
if (args.Length >= 2 && args[0] == "--migrate-sqlite-to-postgres")
{
    Environment.ExitCode = await SqliteToPostgres.RunAsync(args[1], b.Configuration, args.Contains("--force"));
    return;
}
b.WebHost.ConfigureKestrel(o => o.AddServerHeader = false);
b.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(25));   // v7.40: desligar com calma (o systemd espera 30 s)   // v6.2: não anuncia o servidor ("Server: Kestrel")
Directory.CreateDirectory("Data");
Directory.CreateDirectory(b.Configuration["Storage:Root"] ?? "Uploads");

// ── v3.5: chave do JWT ─────────────────────────────────────────
// Se o appsettings ainda tem a chave de exemplo, gera uma aleatória (64 bytes) e guarda em Data/jwt.key.
// Em produção você também pode passar pela variável de ambiente Jwt__Key.
var jwtKey = b.Configuration["Jwt:Key"] ?? "";
if (jwtKey.Length < 32 || jwtKey.StartsWith("CHANGE-ME", StringComparison.OrdinalIgnoreCase))
{
    var keyFile = Path.Combine("Data", "jwt.key");
    if (!File.Exists(keyFile))
    {
        File.WriteAllText(keyFile, Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)));
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(keyFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
    jwtKey = File.ReadAllText(keyFile).Trim();
}
JwtService.SigningKey = jwtKey;

b.Services.AddDbContext<AppDbContext>(o => DbSetup.Configure(o, b.Configuration));   // v6.4: SQLite (padrão) ou PostgreSQL (Database__Provider=postgres)
b.Services.AddScoped<JwtService>();
b.Services.AddScoped<ServerPermissionService>();
b.Services.AddScoped<TrtcUserSigService>();
b.Services.AddScoped<MessageExtras>();
b.Services.AddScoped<ServerEvents>();
b.Services.AddScoped<AuditLog>();
b.Services.AddScoped<Membership>();   // v5.6.1: perder acesso tira dos canais/voz; excluir canal apaga o conteúdo
b.Services.AddSingleton<SiteConfig>();
b.Services.AddSingleton<Features>();   // v7.35: liga/desliga das lojas e da IA (painel)
b.Services.AddSingleton<Vyron.Server.Controllers.CamPairs>();   // v6.30: câmera do celular no Estúdio (pareamentos na memória)
b.Services.AddSingleton<SecretBox>();   // v6.0: segredos cifrados no banco (Data/secrets.key)
b.Services.AddSingleton<PlanConfig>();  // v6.0: planos Grátis / Premium / servidor com Tencent próprio
b.Services.AddScoped<Entitlements>();
b.Services.AddHttpClient("mercadopago", c => { c.BaseAddress = new Uri("https://api.mercadopago.com/"); c.Timeout = TimeSpan.FromSeconds(20); });
b.Services.AddHttpClient("tencentapi", c => c.Timeout = TimeSpan.FromSeconds(20));
b.Services.AddHttpClient("google", c => { c.Timeout = TimeSpan.FromSeconds(15); c.DefaultRequestHeaders.UserAgent.ParseAdd("VYRON-Server"); });   // v7.77: login com Google (token e chaves públicas)
b.Services.AddHttpClient("steam", c => { c.Timeout = TimeSpan.FromSeconds(12); c.DefaultRequestHeaders.UserAgent.ParseAdd("VYRON-Server"); });   // v7.15: Steam Web API e entrar pela Steam
b.Services.AddSingleton<TrtcUsage>();   // v6.0: minutos do Tencent (contagem própria + API oficial)
b.Services.AddHostedService(sp => sp.GetRequiredService<TrtcUsage>());
b.Services.AddSingleton<UsageMonitor>();   // v5.11: uso das VPS e troca automática para o Tencent perto do limite
b.Services.AddHostedService(sp => sp.GetRequiredService<UsageMonitor>());   // v5.10: configurações do site pelo painel (limites de envio, servidor de voz)
b.Services.AddSingleton<LiveKitService>();
b.Services.AddSingleton<CallCenter>();   // v7.39: central de chamadas (estado no servidor, todos os aparelhos, grupo)
b.Services.AddHostedService<CallSweeper>();   // v5.0: salas de voz no servidor de mídia próprio
b.Services.AddHostedService<AfkMover>();   // v5.2: sala Ausente
b.Services.AddHostedService<VoiceSync>();   // v5.9.2: estado das salas sobrevive ao reinício + ninguém fica em sala partida
b.Services.AddHostedService<VoiceRoomGuard>();   // v5.3: ninguém fica ouvindo escondido nas salas do LiveKit
b.Services.AddHostedService<MediaNodeWatch>();   // v6.5: várias VPS de voz — a que cair passa as salas para outra
b.Services.AddHostedService<ShopPayWatch>();   // v7.33: Pix do Mercado Pago das lojas (aprovado → vendido + entrega automática)
b.Services.AddHostedService<MessageExpiry>();   // v5.5: mensagens temporárias
b.Services.AddSingleton<FcmSender>();     // v6.82: avisos do app Android (Firebase; a conta de serviço fica só no servidor)
b.Services.AddSingleton<PushSender>();    // v6.22: notificações push (celular e navegador fechado)
b.Services.AddSingleton<VoiceAlerts>();   // v6.22: aviso "alguém entrou numa sala de voz"
b.Services.AddSingleton<SoundLibrary>();  // v6.22: sons escolhidos no painel
// v5.6: relatórios de erro (apps, páginas e o próprio servidor) gravados na tabela ErrorReports
b.Services.AddScoped<WebhookPoster>();   // v5.7: avisos de outros sistemas e respostas de bots no canal
b.Services.AddSingleton<ShopConfig>();   // v7.12: controle da loja (Data/shop.json)
b.Services.AddSingleton<PearlConfig>();   // v7.04: pérolas (Data/pearls.json)
b.Services.AddSingleton<SteamConfig>();   // v7.15: Steam ligada/desligada no painel (Data/steam.json)
b.Services.AddSingleton<SteamService>();
b.Services.AddHostedService<SteamWorker>();   // v7.16: ranking e desafios (leituras em segundo plano e fim da temporada)
b.Services.AddSingleton<EmailRules>();   // v7.16: regras do e-mail no cadastro (Data/email.json)
b.Services.AddSingleton<EmailChecker>();   // v7.16: digitação, descartável e domínio (MX)
b.Services.AddScoped<Vyron.Server.Controllers.EmailConfirmations>();
b.Services.AddScoped<Pearls>();
b.Services.AddScoped<IBillingNotifier, HubBillingNotifier>();   // v7.82: recebimento do Mercado Pago (Services/MercadoPagoPayments.cs)
b.Services.AddScoped<MercadoPagoPayments>();
b.Services.AddHostedService<ItemRewards>();   // v7.04: pérolas por tempo em voz e mensagens
b.Services.AddSingleton<LinkPreviews>();   // v7.01: prévia de links nos canais e DMs (busca segura feita pelo servidor)
b.Services.AddSingleton<OutgoingBots>();   // v5.7: comandos (!algo) enviados para bots externos
b.Services.AddHostedService(sp => sp.GetRequiredService<OutgoingBots>());
b.Services.AddSingleton<ErrorSink>();
b.Services.AddHostedService(sp => sp.GetRequiredService<ErrorSink>());
b.Logging.AddProvider(new ErrorSinkLoggerProvider());
// v6.18: o servidor gravava no log CADA consulta ao banco ("Executed DbCommand") — gastava processador e disco e escondia o que
// importa. Agora só avisos e erros do banco (vale mesmo se um appsettings antigo na VPS pedir mais).
b.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning);
b.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);
b.Services.AddHostedService<SessionJanitor>();
b.Services.AddSingleton<HealthWatch>();             // v6.11: monitoramento (banco, disco, cópias, VPS de voz) → painel e e-mail
b.Services.AddHostedService(sp => sp.GetRequiredService<HealthWatch>());
R2Store.Init(b.Configuration);   // v7.57: anexos no R2 privado (desligado se não houver as chaves)
b.Services.AddHostedService<R2Offload>();
b.Services.AddSingleton<StorageJanitor>();          // v6.11: limpeza diária de arquivos sem uso
b.Services.AddHostedService(sp => sp.GetRequiredService<StorageJanitor>());
// v6.11: respostas compactadas (Brotli/Gzip): listas de mensagens e páginas 3 a 5 vezes menores
b.Services.AddResponseCompression(o =>
{
    o.EnableForHttps = true;
    o.Providers.Add<BrotliCompressionProvider>(); o.Providers.Add<GzipCompressionProvider>();
    o.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(new[] { "application/manifest+json", "image/svg+xml" });
});
b.Services.Configure<BrotliCompressionProviderOptions>(o => o.Level = System.IO.Compression.CompressionLevel.Fastest);
b.Services.Configure<GzipCompressionProviderOptions>(o => o.Level = System.IO.Compression.CompressionLevel.Fastest);
b.Services.AddSingleton<WordFilter>();          // v6.3: filtro de palavras (global + por servidor), em memória
b.Services.AddScoped<ModerationService>();      // v6.3: denúncias
b.Services.AddSingleton<ModerationConfig>();    // v6.3 passo 3: pontos e escada do VYRON (Data/moderation.json)
b.Services.AddScoped<Discipline>();             // v6.3 passo 3: silenciar, suspender, pontos
b.Services.AddScoped<Wellbeing>();
b.Services.AddSingleton<AiModeration>();            // v6.3 passo 5: moderação por IA (fila em segundo plano)
b.Services.AddHostedService(sp => sp.GetRequiredService<AiModeration>());
b.Services.AddSingleton<Mailer>();                  // v6.4: e-mail (esqueci a senha) pelo Postfix local ou um serviço de envio
b.Services.AddSingleton<SiteOps>();                 // v6.3: manutenção e avisos gerais (Data/site-ops.json)
b.Services.AddScoped<VyronInbox>();                 // v6.3: mensagens do VYRON (caixa na barra de servidores)              // v6.3 passo 4: acolhimento (risco de suicídio/autolesão — nunca pune)
b.Services.AddControllers(o => o.Filters.Add<InputSanitizer>())   // v6.2: tira caracteres de controle e de direção do texto
    .AddJsonOptions(j => j.JsonSerializerOptions.Converters.Add(new UtcDateTimeConverter()));   // v7.83: datas sempre em UTC com "Z"
b.Services.ConfigureHttpJsonOptions(j => j.SerializerOptions.Converters.Add(new UtcDateTimeConverter()));
// v7.40: erros da API sem detalhes internos — sem o "type"/"traceId" do ASP.NET nas respostas 4xx e sem o texto do leitor de JSON
b.Services.Configure<Microsoft.AspNetCore.Mvc.ApiBehaviorOptions>(o =>
{
    o.SuppressMapClientErrors = true;
    o.InvalidModelStateResponseFactory = ApiErrors.Invalid;
});
b.Services.AddSignalR(o =>
{
    o.MaximumReceiveMessageSize = 64 * 1024;        // nada legítimo pelo hub passa disso
    o.EnableDetailedErrors = b.Environment.IsDevelopment();
    Microsoft.AspNetCore.SignalR.HubOptionsExtensions.AddFilter(o, new ErrorCaptureHubFilter());   // v5.6: erros inesperados nos métodos do tempo real viram relatório
    Microsoft.AspNetCore.SignalR.HubOptionsExtensions.AddFilter(o, new HubRateLimitFilter());     // v6.2: limite de chamadas por conexão
}).AddJsonProtocol(j => j.PayloadSerializerOptions.Converters.Add(new UtcDateTimeConverter()));   // v7.83: datas sempre em UTC com "Z"

b.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.TokenValidationParameters = new()
    {
        ValidateIssuer = true, ValidateAudience = true, ValidateLifetime = true, ValidateIssuerSigningKey = true,
        ValidIssuer = b.Configuration["Jwt:Issuer"], ValidAudience = b.Configuration["Jwt:Audience"],
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
        ClockSkew = TimeSpan.FromMinutes(1)
    };
    o.Events = new JwtBearerEvents
    {
        OnMessageReceived = c =>
        {
            var t = c.Request.Query["access_token"];
            if (!string.IsNullOrEmpty(t) && c.HttpContext.Request.Path.StartsWithSegments("/hubs/chat")) { c.Token = t; return Task.CompletedTask; }
            // v6.2: versão web — o token fica num cookie HttpOnly (o JavaScript da página não enxerga)
            if (string.IsNullOrEmpty(c.Request.Headers.Authorization) && Sessions.ReadCookie(c.Request) is string ck)
            {
                // tempo real: só aceita o cookie vindo de uma página do próprio site (sem isso, outro site abriria a conexão em seu nome)
                if (c.Request.Path.StartsWithSegments("/hubs") && !Sessions.SameOrigin(c.Request)) return Task.CompletedTask;
                c.Token = ck;
                c.HttpContext.Items[Sessions.CookieAuthItem] = true;
            }
            return Task.CompletedTask;
        },
        // v3.5: token de antes da troca de senha / "sair de todos" / conta desativada não vale mais
        OnTokenValidated = async c =>
        {
            var id = c.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            var tv = c.Principal?.FindFirstValue("tv");
            if (!int.TryParse(id, out var uid) || !int.TryParse(tv ?? "0", out var version)) { c.Fail("Token inválido."); return; }
            var db = c.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
            if (!await SecurityPolicy.TokenIsCurrent(db, uid, version)) { c.Fail("Sessão encerrada."); return; }
            // v6.2: a sessão (aparelho) foi encerrada pela pessoa ou venceu
            if (c.Principal?.FindFirstValue(Sessions.Claim) is string sid && !await Sessions.IsActive(db, sid, uid)) c.Fail("Sessão encerrada.");
        }
    };
});
b.Services.AddAuthorization();

// ── v3.5: limite de requisições (anti força bruta e anti spam) ──
static string ClientIp(HttpContext c) => c.Connection.RemoteIpAddress?.ToString() ?? "desconhecido";
static string UserOrIp(HttpContext c) => c.User.FindFirstValue(ClaimTypes.NameIdentifier) is string u ? "u" + u : "ip" + ClientIp(c);
b.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.OnRejected = async (ctx, ct) =>
    {
        ctx.HttpContext.Response.ContentType = "text/plain; charset=utf-8";
        if (ctx.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry)) ctx.HttpContext.Response.Headers.RetryAfter = ((int)retry.TotalSeconds).ToString();
        await ctx.HttpContext.Response.WriteAsync("Você está indo rápido demais. Espere alguns segundos e tente de novo.", ct);
    };
    // geral: 600 requisições por minuto por usuário (ou IP)
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(c =>
        c.Request.Path.StartsWithSegments("/api/game-server") ? RateLimitPartition.GetNoLimiter("gamesrv")   // v7.43: o servidor do jogo tem limite próprio por jogo ("gamesrv")
        : RateLimitPartition.GetFixedWindowLimiter(UserOrIp(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = 600, Window = TimeSpan.FromMinutes(1) }));
    // login/cadastro: 10 por minuto por IP
    o.AddPolicy("auth", c => RateLimitPartition.GetFixedWindowLimiter(ClientIp(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
    // v7.77: login com Google — contagem própria (não gasta as tentativas do login com senha); 20 por minuto por IP
    o.AddPolicy("google", c => RateLimitPartition.GetFixedWindowLimiter("g:" + ClientIp(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) }));
    // v6.98: desafio anti-robô do cadastro: 30 por minuto por IP (pegar um desafio não cria nada)
    o.AddPolicy("challenge", c => RateLimitPartition.GetFixedWindowLimiter("pow:" + ClientIp(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
    // v6.2: contas novas por IP por dia (anti robôs criando contas em massa) — Security:RegistrationsPerIpPerDay
    var regPerDay = Math.Clamp(b.Configuration.GetValue<int?>("Security:RegistrationsPerIpPerDay") ?? 5, 1, 1000);
    o.AddPolicy("register", c => RateLimitPartition.GetFixedWindowLimiter("reg:" + ClientIp(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = regPerDay, Window = TimeSpan.FromDays(1) }));
    // v6.2: painel admin (por usuário) e o desbloqueio dele (por IP)
    o.AddPolicy("admin", c => RateLimitPartition.GetFixedWindowLimiter("adm:" + UserOrIp(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = 240, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("unlock", c => RateLimitPartition.GetFixedWindowLimiter("unl:" + ClientIp(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(5) }));
    // v6.2: exportar os dados (pesado): 3 por hora por usuário
    // v6.3: denúncias: 10 por hora por usuário (evita "denúncia em massa" como forma de assédio)
    o.AddPolicy("forgot", c => RateLimitPartition.GetFixedWindowLimiter("fg:" + ClientIp(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(15) }));   // v6.4: esqueci a senha
    o.AddPolicy("nettest", c => RateLimitPartition.GetFixedWindowLimiter("nt:" + UserOrIp(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = 12, Window = TimeSpan.FromMinutes(10) }));   // v6.76: teste de envio da web
    o.AddPolicy("download", c => RateLimitPartition.GetFixedWindowLimiter("dl:" + ClientIp(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromHours(1) }));   // v6.4: baixar o instalador
    o.AddPolicy("report", c => RateLimitPartition.GetFixedWindowLimiter("rep:" + UserOrIp(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromHours(1) }));
    o.AddPolicy("export", c => RateLimitPartition.GetFixedWindowLimiter("exp:" + UserOrIp(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = 3, Window = TimeSpan.FromHours(1) }));
    // mensagens, reações, edições: 20 a cada 10 s por usuário (rajada curta, como o "slow down" do Discord)
    o.AddPolicy("write", c => RateLimitPartition.GetSlidingWindowLimiter(UserOrIp(c), _ => new SlidingWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromSeconds(10), SegmentsPerWindow = 5 }));
    // v7.56: criar servidor — 5 por hora por conta (appsettings: Limits:ServerCreatesPerHour)
    o.AddPolicy("servercreate", c => RateLimitPartition.GetFixedWindowLimiter("svc:" + UserOrIp(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = Math.Clamp(b.Configuration.GetValue("Limits:ServerCreatesPerHour", ServerCap.DefaultPerHour), 1, 1000), Window = TimeSpan.FromHours(1) }));
    // uploads: 30 por minuto por usuário
    o.AddPolicy("upload", c => RateLimitPartition.GetFixedWindowLimiter(UserOrIp(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
    // v6.18: pedaços dos envios grandes (8 MB cada; 600/min ≈ 80 MB/s — o limite real é o tamanho combinado no início)
    o.AddPolicy("feedback", c => RateLimitPartition.GetFixedWindowLimiter(UserOrIp(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = 8, Window = TimeSpan.FromMinutes(10) }));   // v6.18: fale com o VYRON
    o.AddPolicy("chunk", c => RateLimitPartition.GetFixedWindowLimiter(UserOrIp(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = 600, Window = TimeSpan.FromMinutes(1) }));
    // v5.6: relatórios de erro dos apps: 30 por minuto por usuário (ou IP)
    // v7.01: prévia de links — cada link novo é uma busca para fora (o resto sai do cache)
    o.AddPolicy("embed", c => RateLimitPartition.GetFixedWindowLimiter("emb:" + UserOrIp(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = 90, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("embedimg", c => RateLimitPartition.GetFixedWindowLimiter("embi:" + UserOrIp(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = 180, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("diag", c => RateLimitPartition.GetFixedWindowLimiter(UserOrIp(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("mp", c => RateLimitPartition.GetFixedWindowLimiter("mp:" + ClientIp(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) }));   // v6.0: avisos do Mercado Pago
    // convites (ver/entrar): 20 por minuto por usuário — evita adivinhar códigos
    // v5.7: URL pública dos webhooks: 30 avisos por minuto por webhook (o id vem na rota)
    o.AddPolicy("webhook", c => RateLimitPartition.GetFixedWindowLimiter("wh:" + (c.Request.RouteValues.TryGetValue("id", out var whId) ? whId?.ToString() : ClientIp(c)), _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("cam", c => RateLimitPartition.GetFixedWindowLimiter("cam:" + ClientIp(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = 180, Window = TimeSpan.FromMinutes(1) }));   // v6.30: celular pareado
    o.AddPolicy("usersearch", c => RateLimitPartition.GetFixedWindowLimiter("us:" + UserOrIp(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = 90, Window = TimeSpan.FromMinutes(1) }));   // v6.78: busca de pessoas enquanto digita
    o.AddPolicy("steam", c => RateLimitPartition.GetFixedWindowLimiter("stm:" + UserOrIp(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(10) }));   // v7.15: entrar pela Steam / atualizar
    // v7.43: servidor do jogo (chave do jogo): 600 por minuto por jogo — o jogo cobra/dá pérolas o tempo todo
    o.AddPolicy("gamesrv", c => RateLimitPartition.GetFixedWindowLimiter("gs:" + (c.Request.Headers.Authorization.ToString() is { Length: > 12 } k ? k[..Math.Min(k.Length, 48)] : ClientIp(c)), _ => new FixedWindowRateLimiterOptions { PermitLimit = 600, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("invite", c => RateLimitPartition.GetFixedWindowLimiter(UserOrIp(c), _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) }));
});

// atrás de Caddy/Nginx na mesma máquina: confia nos cabeçalhos X-Forwarded-* vindos do localhost
// Proxy em OUTRA máquina/contêiner: liste o IP dele em Security:TrustedProxies (senão todos parecem vir do mesmo IP)
b.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    foreach (var ip in b.Configuration.GetSection("Security:TrustedProxies").Get<string[]>() ?? Array.Empty<string>())
        if (System.Net.IPAddress.TryParse(ip, out var addr)) o.KnownProxies.Add(addr);
});

var app = b.Build();
VoiceModes.Init(app.Services);
VoiceRooms.Init(app.Services);
VoiceSeats.Init(app.Services);   // v5.9.2: compatibilidade entre versões nas salas de voz   // v5.6: saída das salas com tolerância para quedas de conexão
// v6.4: Cloudflare Tunnel — a conexão chega do cloudflared (localhost) com o IP real em CF-Connecting-IP.
// Só vale vindo do próprio servidor (o Caddy apaga esse cabeçalho de quem tenta mandar de fora).
app.Use(async (c, next) =>
{
    var ip = c.Connection.RemoteIpAddress;
    if (ip != null && System.Net.IPAddress.IsLoopback(ip) && c.Request.Headers["CF-Connecting-IP"].ToString() is { Length: > 0 } cf
        && System.Net.IPAddress.TryParse(cf.Trim(), out var real))
    {
        c.Connection.RemoteIpAddress = real;
        if (string.Equals(c.Request.Headers["X-Forwarded-Proto"].ToString(), "https", StringComparison.OrdinalIgnoreCase)) c.Request.Scheme = "https";
        c.Request.Headers.Remove("X-Forwarded-For"); c.Request.Headers.Remove("X-Forwarded-Proto");   // já resolvido aqui
    }
    await next();
});
app.UseForwardedHeaders();
// v7.40: tempo de cada rota da API (painel ⏱️ Desempenho); o tempo real (/hubs) fica de fora — é uma conexão longa
app.Use(async (c, next) =>
{
    if (!c.Request.Path.StartsWithSegments("/api")) { await next(); return; }
    var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
    try { await next(); }
    finally
    {
        var ep = c.GetEndpoint() as Microsoft.AspNetCore.Routing.RouteEndpoint;
        var key = c.Request.Method + " /" + (ep?.RoutePattern.RawText?.TrimStart('/') ?? "(sem rota)");
        Metrics.Record(key, (long)System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds, c.Response.StatusCode);
    }
});
// v6.11: compacta tudo menos login/senha (respostas com segredos não são compactadas: evita o ataque BREACH) e o tempo real
app.UseWhen(c => !c.Request.Path.StartsWithSegments("/api/auth") && !c.Request.Path.StartsWithSegments("/api/password") && !c.Request.Path.StartsWithSegments("/hubs"),
    a => a.UseResponseCompression());

if (!app.Environment.IsDevelopment()) app.UseExceptionHandler(e => e.Run(async c =>
{
    // v5.6: o erro vai para os relatórios (com a rota), sem detalhes para quem chamou
    var err = c.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerPathFeature>();
    // v6.17: o banco piscou → resposta rápida "instabilidade, tente de novo" (503), sem relatório por pedido
    if (DbGate.IsDbDown(err?.Error))
    {
        DbGate.Saw(err!.Error);
        c.Response.StatusCode = 503; c.Response.ContentType = "text/plain; charset=utf-8";
        c.Response.Headers.RetryAfter = "3"; c.Response.Headers.CacheControl = "no-store";
        await c.Response.WriteAsync(DbGate.UserMessage);
        return;
    }
    if (err?.Error != null)
    {
        int? uid = int.TryParse(c.User.FindFirstValue(ClaimTypes.NameIdentifier), out var u) ? u : null;
        ErrorSink.Capture(err.Error, "http:" + c.Request.Method + " " + err.Path, null, uid);
    }
    c.Response.StatusCode = 500; c.Response.ContentType = "text/plain; charset=utf-8";
    await c.Response.WriteAsync("Erro interno no servidor. Tente de novo em instantes. (código E500)");   // sem detalhes/stack trace para o cliente
}));

// v3.5: HTTPS direto no Kestrel (opcional; com proxy na frente, o proxy cuida do certificado)
if (app.Configuration.GetValue<bool>("Security:HttpsRedirect")) { app.UseHsts(); app.UseHttpsRedirection(); }

// v6.2: o servidor de mídia (LiveKit) pode estar em outro endereço/porta — só ele entra no connect-src além do próprio site
// v6.5: todas as VPS de voz
var mediaOrigins = string.Concat(app.Services.GetRequiredService<LiveKitService>().PublicOrigins().Concat(R2Store.Origin is { } r2o ? new[] { r2o } : Array.Empty<string>()).Distinct().Select(o => " " + o));   // v7.57: o app baixa anexos do R2 por link assinado

// v3.5: cabeçalhos de segurança em todas as respostas
app.Use(async (c, next) =>
{
    var h = c.Response.Headers;
    h.XContentTypeOptions = "nosniff";
    h.XFrameOptions = "DENY";
    h["Referrer-Policy"] = "no-referrer";
    h["Cross-Origin-Resource-Policy"] = "same-site";
    // v6.2: mais cabeçalhos — janela isolada de outros sites, recursos do navegador só os que usamos, Flash/PDF antigos sem acesso
    h["Cross-Origin-Opener-Policy"] = "same-origin";
    // v7.43: os jogos ligados no painel podem usar tela cheia, som automático e controle (só eles, só dentro do app)
    var gameOrigins = string.Concat(GameRegistry.FrameOrigins.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(o => " \"" + o + "\""));
    h["Permissions-Policy"] = "camera=(self), microphone=(self), display-capture=(self), fullscreen=(self" + gameOrigins + "), autoplay=(self" + gameOrigins + "), gamepad=(self" + gameOrigins + "), geolocation=(), payment=(), usb=(), serial=(), bluetooth=(), magnetometer=(), gyroscope=(), accelerometer=()";
    h["X-Permitted-Cross-Domain-Policies"] = "none";
    if (c.Request.IsHttps) h.StrictTransportSecurity = "max-age=31536000; includeSubDomains";   // atrás do Caddy: vale pelo X-Forwarded-Proto
    var path = c.Request.Path;
    if (path.StartsWithSegments("/api") || path.StartsWithSegments("/hubs")) h.CacheControl = "no-store";   // respostas com dados pessoais não ficam em cache
    // v5.8: versão web (/app) e painel (/admin): só scripts e estilos do próprio servidor, tempo real no mesmo endereço
    // v7.40: três regras — site (página inicial, termos, ajuda, download, loja: o mínimo), painel (sem áudio) e app (voz e vídeo)
    var kind = CspKindOf(path);
    h.ContentSecurityPolicy = kind == CspKind.None
        ? "default-src 'none'; img-src 'self'; media-src 'self'; frame-ancestors 'none'"
        : PageCsp(kind, c.Request.IsHttps, mediaOrigins);
    // v6.95: a regra sem <style> embutido ficou só avisando; v7.40: vale de verdade no painel e no app — só fica em aviso quando o
    // Tencent pode entrar (o SDK dele cria <style>)
    if (kind == CspKind.App && TencentPossible()) h["Content-Security-Policy-Report-Only"] = PageCspNext();
    if (path.StartsWithSegments("/admin")) h["X-Robots-Tag"] = "noindex, nofollow";
    await next();
});

// v6.2: página "não encontrado" no estilo do VYRON para quem abre um endereço errado no navegador (a API continua respondendo só 404)
app.UseStatusCodePages(async ctx =>
{
    var c = ctx.HttpContext; var p = c.Request.Path;
    if (c.Response.StatusCode != 404 || !HttpMethods.IsGet(c.Request.Method)) return;
    if (p.StartsWithSegments("/api") || p.StartsWithSegments("/hubs") || p.StartsWithSegments("/media") || p.StartsWithSegments("/updates") || p.StartsWithSegments("/vendor")) return;
    if (!c.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase)) return;
    var file = Path.Combine(app.Environment.WebRootPath ?? "wwwroot", "404.html");
    if (!File.Exists(file)) return;
    c.Response.ContentType = "text/html; charset=utf-8";
    c.Response.Headers.CacheControl = "no-store";
    c.Response.Headers.ContentSecurityPolicy = PageCsp(CspKind.Site, c.Request.IsHttps, mediaOrigins);   // v7.40: a 404 só usa .css
    c.Response.Headers["X-Robots-Tag"] = "noindex";
    await c.Response.SendFileAsync(file);
});

// v6.11: "está tudo ok?" para um monitor de fora (UptimeRobot, Cloudflare Health Checks): 200 = ok, 503 = banco fora.
// Sem detalhes internos; guarda a resposta por 10 s (ninguém derruba o banco chamando isto sem parar).
(DateTime At, bool Ok, object Body) healthCache = (DateTime.MinValue, false, new object());
app.MapGet("/api/health", async (HttpContext c, AppDbContext db, LiveKitService lk) =>
{
    if (DateTime.UtcNow - healthCache.At > TimeSpan.FromSeconds(10))
    {
        var (ok, body) = await HealthWatch.Probe(db, lk, c.RequestAborted);
        healthCache = (DateTime.UtcNow, ok, body);
    }
    c.Response.Headers.CacheControl = "no-store";
    return Results.Json(healthCache.Body, statusCode: healthCache.Ok ? 200 : 503);
}).AllowAnonymous();

// v7.43: chave pública dos passes dos jogos (o servidor do jogo confere a assinatura do passe com ela)
app.MapGet("/.well-known/vyron-games-jwks.json", (HttpContext c) =>
{
    c.Response.Headers.CacheControl = "public, max-age=3600";
    c.Response.Headers["Access-Control-Allow-Origin"] = "*";   // só a chave PÚBLICA
    return Results.Json(GameRegistry.Jwks());
}).AllowAnonymous().RequireRateLimiting("embed");

// v6.2: como avisar sobre falhas de segurança (padrão RFC 9116)
app.MapGet("/.well-known/security.txt", (HttpContext c) =>
{
    var contact = (app.Configuration["Legal:SecurityContact"] ?? app.Configuration["Legal:ContactEmail"] ?? "").Trim();
    var site = $"{c.Request.Scheme}://{c.Request.Host}";
    var lines = new List<string>
    {
        "Contact: " + (contact.Length == 0 ? site + "/termos/#lei" : contact.Contains(':') ? contact : "mailto:" + contact),
        "Expires: " + DateTime.UtcNow.Date.AddYears(1).ToString("yyyy-MM-dd'T'00:00:00.000'Z'"),
        "Preferred-Languages: pt, en",
        "Policy: " + site + "/termos/#seguranca",
        "Canonical: " + site + "/.well-known/security.txt"
    };
    return Results.Text(string.Join("\n", lines) + "\n", "text/plain; charset=utf-8");
});

// v6.2: versão web com sessão em cookie — pedido que muda algo precisa vir das nossas páginas (anti-CSRF).
// O cookie já é SameSite=Strict; além disso exigimos o cabeçalho X-Vyron-Version (outro site não consegue mandá-lo sem permissão de CORS,
// que não damos) e, se o navegador informar a origem, ela tem de ser este site.
static bool UnsafeMethod(string m) => !(HttpMethods.IsGet(m) || HttpMethods.IsHead(m) || HttpMethods.IsOptions(m));


// v5.8: versão web em /app e painel de administração em /admin (arquivos em wwwroot)
// v7.11: "/" é a página inicial do VYRON (wwwroot/index.html, para buscadores e IAs); sem ela, continua indo para a versão web
if (!File.Exists(Path.Combine(app.Environment.WebRootPath ?? "wwwroot", "index.html"))) app.MapGet("/", () => Results.Redirect("/app/"));
// v7.40: o código do painel (/admin/admin.js) só sai para quem entrou com uma conta da equipe, na rede permitida.
// Para os outros é como se não existisse (404) — a página /admin/ pública só tem o login (entrar.js).
app.Use(async (c, next) =>
{
    if (c.Request.Path.Equals("/admin/admin.js", StringComparison.OrdinalIgnoreCase))
    {
        var auth = await c.AuthenticateAsync(JwtBearerDefaults.AuthenticationScheme);
        bool ok = false;
        if (auth.Succeeded && int.TryParse(auth.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var uid)
            && AdminGate.IpAllowed(app.Configuration, c.Connection.RemoteIpAddress))
            ok = await SiteAdmins.IsAsync(c.RequestServices.GetRequiredService<AppDbContext>(), app.Configuration, uid);
        if (!ok) { c.Response.StatusCode = 404; c.Response.Headers.CacheControl = "no-store"; return; }
    }
    await next();
});
// v7.44: o app Android abre o endereço do site — logado ou não, vai direto para o VYRON (sem a página de apresentação)
app.Use(async (c, next) =>
{
    if (c.Request.Path.Value is "/" or "/index.html" && HttpMethods.IsGet(c.Request.Method) && c.Request.Headers.UserAgent.ToString().Contains("VYRON-Android/", StringComparison.Ordinal))
    {
        c.Response.Headers.CacheControl = "no-store";
        c.Response.Redirect("/app/" + c.Request.QueryString);
        return;
    }
    await next();
});
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = c =>
    {
        // páginas sempre conferem se há versão nova; scripts/estilos têm ?v= no endereço
        // v6.7: o service worker e o manifest da versão instalável também conferem sempre
        // v6.11: com ?v= no endereço o arquivo nunca muda → o navegador guarda por 1 ano sem nem perguntar
        c.Context.Response.Headers.CacheControl = c.Context.Request.Path.StartsWithSegments("/admin/admin.js") ? "private, no-store"   // v7.40: só da equipe — nem o navegador nem um cache no caminho guardam
            : c.File.Name.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || c.File.Name is "sw.js" or "manifest.json" ? "no-cache"
            : c.Context.Request.Query.ContainsKey("v") ? "public, max-age=31536000, immutable" : "public, max-age=3600";
    }
});

// v7.56: pacotes grandes (.nupkg etc.) podem sair do R2 (R2:PublicBase); a lista releases.win.json continua daqui
app.Use(async (c, next) =>
{
    if (HttpMethods.IsGet(c.Request.Method) && c.Request.Path.StartsWithSegments("/updates", out var rest) && rest.Value is { Length: > 1 } rv && rv.IndexOf('/', 1) < 0
        && R2Public.UrlFor(b.Configuration, rv[1..]) is { } r2) { c.Response.Headers.CacheControl = "no-cache"; c.Response.Redirect(r2, false); return; }
    await next();
});
// v3.4: pasta das atualizações do app (gerada pelo "vpk pack" do Velopack) servida em /updates
var releases = Path.GetFullPath(b.Configuration["Updates:Root"] ?? "Releases"); Directory.CreateDirectory(releases);
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(releases), RequestPath = "/updates",
    ServeUnknownFileTypes = true, DefaultContentType = "application/octet-stream",
    OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache"
});

// v7.54: "Compartilhar" para o app instalado pelo Chrome (share_target do manifest). Quem recebe é o sw.js, no próprio
// aparelho; se ele ainda não estiver ativo o pedido chega aqui — não guarda nada, só abre o VYRON.
app.Use(async (c, next) =>
{
    if (HttpMethods.IsPost(c.Request.Method) && c.Request.Path.Equals("/app/compartilhar"))
    { c.Response.StatusCode = 303; c.Response.Headers.Location = "/app/"; return; }
    await next();
});
app.UseAuthentication();
app.Use(async (c, next) =>
{
    // v6.95: o aviso da CSP vem do próprio navegador (sem o cabeçalho); não muda nada da conta, só grava o relatório
    if (c.Items.ContainsKey(Sessions.CookieAuthItem) && UnsafeMethod(c.Request.Method) && !c.Request.Path.Equals("/api/diagnostics/csp") &&
        (string.IsNullOrEmpty(c.Request.Headers["X-Vyron-Version"]) || !Sessions.SameOrigin(c.Request)))
    {
        c.Response.StatusCode = 403; c.Response.ContentType = "text/plain; charset=utf-8";
        await c.Response.WriteAsync("Pedido recusado (origem não confere). Recarregue a página.");
        return;
    }
    await next();
});
// v6.3: manutenção — a API e o tempo real só atendem a equipe (web e app mostram a tela "Em manutenção")
app.Use(async (c, next) =>
{
    var ops = c.RequestServices.GetRequiredService<SiteOps>();
    if (await ops.Blocks(c)) { await ops.Write503(c); return; }
    await next();
});
app.UseRateLimiter();
app.UseAuthorization();
app.UseMiddleware<ReadAudit>();   // v7.41: quem da equipe abriu dados pessoais (registro do painel)
app.MapControllers();
app.MapHub<ChatHub>("/hubs/chat", o => o.CloseOnAuthenticationExpiration = true);   // token venceu → conexão fecha

app.Services.GetRequiredService<ShopConfig>();   // v7.12: carrega as regras da loja (o catálogo usa logo no primeiro pedido)
using (var s = app.Services.CreateScope())
{
    var db = s.ServiceProvider.GetRequiredService<AppDbContext>();
    await DbSetup.InitAsync(db, app.Logger);   // v6.4: SQLite ou PostgreSQL (cria o que falta, nunca apaga)
    await TencentServers.Refresh(db, app.Services.GetRequiredService<PlanConfig>().Current.ServerTencentEnabled);   // v6.0
    try { await GameRegistry.Refresh(db); } catch (Exception e) { app.Logger.LogWarning("Jogos: {Erro}", e.Message); }   // v7.43
    try { await HotCache.WarmAsync(db); } catch (Exception e) { app.Logger.LogWarning("Memória inicial dos canais: {Erro}", e.Message); }   // v7.40
    // v6.3: lista global inicial do filtro (só na primeira vez; depois o admin cuida pelo painel)
    var seeded = Path.Combine("Data", "filter.seeded");
    if (!File.Exists(seeded))
    {
        if (!await db.FilterRules.AnyAsync(x => x.ServerId == null)) await Vyron.Server.Controllers.AdminModerationController.Seed(db, 0);
        File.WriteAllText(seeded, DateTime.UtcNow.ToString("O"));
    }
}
// v6.98: lista das rotas e quem pode chamar (Diagnostics__DumpRoutes=true → Data/routes.txt). O GitHub compara as
// rotas SEM login com tools/security/anonymous-routes.txt: rota nova aberta sem querer não passa despercebida.
if (app.Configuration.GetValue<bool>("Diagnostics:DumpRoutes"))
    app.Lifetime.ApplicationStarted.Register(() =>
    {
        var ds = app.Services.GetRequiredService<Microsoft.AspNetCore.Routing.EndpointDataSource>();
        var lines = ds.Endpoints.OfType<Microsoft.AspNetCore.Routing.RouteEndpoint>().Select(e =>
        {
            bool anon = e.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>() != null;
            bool auth = e.Metadata.GetOrderedMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>().Any();
            var methods = e.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.HttpMethodMetadata>()?.HttpMethods ?? new[] { "*" };
            return (auth && !anon ? "auth " : "anon ") + string.Join(",", methods.OrderBy(m => m)) + " /" + (e.RoutePattern.RawText ?? "").TrimStart('/');
        }).Distinct().OrderBy(x => x, StringComparer.Ordinal);
        File.WriteAllLines(Path.Combine("Data", "routes.txt"), lines);
    });
// v7.40: ligado → a vigia passa a conferir se o servidor responde; desligando → avisa o systemd e os apps (voltam sozinhos, cada um no seu tempo)
app.Lifetime.ApplicationStarted.Register(() =>
{
    var addr = app.Urls.FirstOrDefault(u => u.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) ?? "http://127.0.0.1:5080";
    addr = addr.Replace("://0.0.0.0", "://127.0.0.1").Replace("://*", "://127.0.0.1").Replace("://+", "://127.0.0.1").Replace("://[::]", "://127.0.0.1");
    SystemdWatchdog.Started(addr.TrimEnd('/') + "/.well-known/security.txt");
});
app.Lifetime.ApplicationStopping.Register(SystemdWatchdog.Stopping);
app.Run();

// v6.2: CSP das páginas (web, painel, termos, ajuda, 404): tempo real só no mesmo endereço; em HTTPS, nada carrega por http
// v6.16: + endereços do Tencent (salas no modo vídeo pela web: sinalização, agendamento e relatórios do SDK);
// scripts blob: = processadores de áudio que o SDK do Tencent cria na hora
// v7.40: o Tencent está desligado por padrão — os endereços dele e o blob: só entram quando ele pode ser usado (reserva ligada
// no painel, modo "só Tencent" ou algum servidor com Tencent próprio). Os processadores de áudio do VYRON são arquivos .js.
// v7.01: img-src https://get.microsoft.com = só o selo oficial "Baixe na Microsoft Store" da página /baixar
// v7.15: img-src https://*.steamstatic.com = avatar e capas dos jogos de quem conectou a Steam (o servidor só guarda endereços desses domínios)
// v7.38: frame-src https://www.youtube-nocookie.com = o player do YouTube na prévia do link, só depois do clique (modo sem cookies)
// v7.0: 'wasm-unsafe-eval' = só compilar WebAssembly (a supressão de ruído com IA do microfone); continua sem eval de JavaScript. v7.40: só no app
static string TencentOrigins() => " https://*.rtc-web.com wss://*.rtc-web.com https://*.rtc-web.io wss://*.rtc-web.io https://*.tencentcloud.com wss://*.tencentcloud.com" +
    " https://*.tencent-cloud.com wss://*.tencent-cloud.com https://*.qcloud.com wss://*.qcloud.com https://*.qq.com wss://*.qq.com https://*.my-imcloud.com wss://*.my-imcloud.com https://*.trtc.io wss://*.trtc.io";
static CspKind CspKindOf(PathString path)
{
    if (path.StartsWithSegments("/app") || path.StartsWithSegments("/cam")) return CspKind.App;   // v6.33: câmera do celular também transmite
    if (path.StartsWithSegments("/admin")) return CspKind.Admin;
    if (path == "/" || path.StartsWithSegments("/index.html") || path.StartsWithSegments("/site") || path.StartsWithSegments("/shared")
        || path.StartsWithSegments("/termos") || path.StartsWithSegments("/ajuda") || path.StartsWithSegments("/baixar") || path.StartsWithSegments("/loja") || path.StartsWithSegments("/cookies"))
        return CspKind.Site;
    return CspKind.None;
}
static string PageCsp(CspKind kind, bool https, string mediaOrigins)
{
    const string tail = "font-src 'self'; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";
    var end = (https ? "; upgrade-insecure-requests" : "") + "; report-uri /api/diagnostics/csp";   // v6.95: o que a CSP barrar chega aos relatórios do painel
    if (kind == CspKind.Site)   // v7.40: páginas públicas — nada embutido, nada de fora além do selo da Microsoft
        return "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data: https://get.microsoft.com; media-src 'self'; connect-src 'self'; " +
            tail + "; worker-src 'none'; frame-src 'none'" + end;
    if (kind == CspKind.Admin)
        return "default-src 'self'; script-src 'self'; " + StrictStyles() + "; img-src 'self' data: blob: https://*.steamstatic.com; media-src 'self' blob:; connect-src 'self'; " +
            tail + "; worker-src 'none'; frame-src 'self'" + end;
    bool tencent = TencentPossible();
    return "default-src 'self'; script-src 'self' 'wasm-unsafe-eval'" + (tencent ? " blob:" : "") + "; " + (tencent ? "style-src 'self' 'unsafe-inline'" : StrictStyles()) + "; img-src 'self' data: blob: https://*.steamstatic.com; media-src 'self' blob:" + (R2Store.Origin is { } r2m ? " " + r2m : "") + "; " +   // v7.64: vídeo toca direto do R2 (link assinado), sem baixar tudo antes
        "connect-src 'self'" + mediaOrigins + (tencent ? TencentOrigins() : "") + "; " + tail + "; worker-src 'self'" + (tencent ? " blob:" : "") +
        "; frame-src 'self' https://www.youtube-nocookie.com" + GameRegistry.FrameOrigins + end;   // v7.43: jogos ligados no painel
}
// v7.40: o Tencent pode entrar em alguma sala? (reserva ligada no painel, modo "só Tencent" ou servidor com Tencent próprio)
static bool TencentPossible() => Features.TencentFallbackOn || VoiceModes.Policy == SiteConfig.VoiceTencent || TencentServers.Any;
// v6.95: a próxima regra, por enquanto só avisando (Report-Only): nenhum <style> embutido na página — só os arquivos .css do
// próprio VYRON. Atributos style="" continuam (a interface usa). Quando os relatórios ficarem limpos (o SDK do Tencent é o
// único que pode criar <style>), esta regra entra na CSP de verdade.
// v7.40: em vigor — folhas de estilo só do VYRON (nada de <style> na página); atributos style="" das telas continuam
static string StrictStyles() => "style-src 'self' 'unsafe-inline'; style-src-elem 'self'; style-src-attr 'unsafe-inline'";
static string PageCspNext() => "style-src 'self' 'unsafe-inline'; style-src-elem 'self'; style-src-attr 'unsafe-inline'; report-uri /api/diagnostics/csp";
enum CspKind { None, Site, Admin, App }
