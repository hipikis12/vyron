using System.Diagnostics;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Hubs;
using Vyron.Server.Models;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v5.8 — API do painel de administração do site (/admin). Só para administradores do site:
/// as contas de Diagnostics:AdminUserIds (padrão: conta nº 1) e as marcadas como administrador no painel.
/// Tudo o que muda (desativar, promover, nova senha, excluir servidor) fica no log do servidor.
/// </summary>
/// v6.2: exige o painel desbloqueado (senha + código, 30 min por sessão), respeita a lista de IPs e registra cada mudança.
[Authorize, ApiController, Route("api/admin"), EnableRateLimiting("admin"), TypeFilter(typeof(AdminAuditFilter))]
public sealed class SiteAdminController(AppDbContext db, IConfiguration cfg, Membership membership, IHubContext<ChatHub> hub, LiveKitService livekit, ILogger<SiteAdminController> log, SiteConfig site, UsageMonitor usage,
    PlanConfig plans, TrtcUsage trtc, Entitlements ents) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    ObjectResult? _deny;
    async Task<bool> Allowed(params string[] areas) { _deny = await AdminGate.Deny(HttpContext, db, cfg, Uid, areas); return _deny == null; }   // v6.3: por função
    ObjectResult Denied() => _deny ?? StatusCode(403, "Só administradores do site.");

    public sealed record FlagRequest(bool Value);

    // ── v7.40: desempenho (rotas, conexões do banco, tempo real, caches) ──
    [HttpGet("metrics")]
    public async Task<IActionResult> GetMetrics()
    {
        if (!await Allowed(StaffRole.Tech)) return Denied();
        return Ok(Metrics.Snapshot(cfg));
    }
    [HttpPost("metrics/reset")]
    public async Task<IActionResult> ResetMetrics()
    {
        if (!await Allowed(StaffRole.Tech)) return Denied();
        Metrics.Reset();
        return NoContent();
    }

    // ── v5.10: configurações do site ──────────────────────────
    [HttpGet("settings")]
    public async Task<IActionResult> GetSettings()
    {
        if (!await Allowed(StaffRole.Tech)) return Denied();
        return Ok(new
        {
            Values = site.Current,
            MaxUploadLimitMB = SiteConfig.MaxUploadLimitMB,
            LiveKit = livekit.Enabled ? (await livekit.Healthy() ? "no ar" : "fora do ar") : "não configurado",
            Rooms = VoiceTracker.Channels().Count
        });
    }

    // ── v6.0: planos ───────────────────────────────────────────
    [HttpGet("plans")]
    public async Task<IActionResult> GetPlans()
    {
        if (!await Allowed(StaffRole.Sales)) return Denied();
        var now = DateTime.UtcNow;
        var approved = await db.Payments.AsNoTracking().Where(p => p.Status == "approved" && p.GrantedByAdmin == null).Select(p => new { p.Amount, p.ApprovedAt }).ToListAsync();
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        return Ok(new
        {
            settings = plans.Current, qualities = PlanConfig.Qualities,
            mercadoPago = (cfg["MercadoPago:AccessToken"] ?? "").Trim().Length > 20,
            mercadoPagoTest = (cfg["MercadoPago:AccessToken"] ?? "").StartsWith("TEST-", StringComparison.OrdinalIgnoreCase),
            webhookSecret = (cfg["MercadoPago:WebhookSecret"] ?? "").Trim().Length > 0,
            webhookUrl = $"{Request.Scheme}://{Request.Host}/api/billing/mercadopago/webhook",
            premiumUsers = await db.Users.CountAsync(u => u.PremiumUntil > now),
            serversWithTencent = await db.Servers.CountAsync(s => s.TencentEnabled),
            revenueMonth = approved.Where(p => p.ApprovedAt >= monthStart).Sum(p => p.Amount),
            revenueTotal = approved.Sum(p => p.Amount)
        });
    }

    [HttpPut("plans")]
    public async Task<IActionResult> PutPlans([FromBody] PlanSettings body)
    {
        if (!await Allowed(StaffRole.Sales)) return Denied();
        var before = plans.Current;
        var saved = plans.Save(body);
        log.LogInformation("Admin {Uid} alterou os planos: Premium {On}, mensal {M}, anual {A}, Tencent próprio {T}", Uid, saved.PremiumEnabled, saved.MonthlyPrice, saved.AnnualPrice, saved.ServerTencentEnabled);
        if (before.ServerTencentEnabled != saved.ServerTencentEnabled) await TencentServers.Refresh(db, saved.ServerTencentEnabled);
        await hub.Clients.All.SendAsync("PlansChanged");   // apps e web buscam o plano de novo
        if (before.TrtcStrict != saved.TrtcStrict)
        {
            // v6.1: permissões protegidas no Tencent do VYRON ligadas/desligadas → quem está numa sala do Tencent entra de novo
            log.LogInformation("Admin {Uid} {Acao} as permissões protegidas do TRTC", Uid, saved.TrtcStrict ? "ligou" : "desligou");
            foreach (var (ch, _, _) in VoiceTracker.Channels())
                if (VoiceModes.Get(ch, livekit.Enabled) == VoiceModes.Video && !TencentServers.IsForced(ch))
                    await hub.Clients.Clients(VoiceTracker.ConnectionsIn(ch)).SendAsync("VoiceRefresh", ch);
        }
        return Ok(saved);
    }

    [HttpGet("subscribers")]
    public async Task<IActionResult> Subscribers([FromQuery] string? q = null)
    {
        if (!await Allowed(StaffRole.Sales)) return Denied();
        var now = DateTime.UtcNow;
        var users = db.Users.AsNoTracking().Where(u => u.PremiumUntil != null);
        if (!string.IsNullOrWhiteSpace(q)) { var t = q.Trim().ToLower(); users = users.Where(u => u.Username.ToLower().Contains(t) || (u.Email != null && u.Email.Contains(t))); }
        var list = await users.OrderByDescending(u => u.PremiumUntil).Take(100)
            .Select(u => new { u.Id, u.Username, u.Email, u.PremiumUntil, u.PremiumPlan, active = u.PremiumUntil > now }).ToListAsync();
        var pays = await db.Payments.AsNoTracking().OrderByDescending(p => p.Id).Take(50)
            .Join(db.Users.AsNoTracking(), p => p.UserId, u => u.Id, (p, u) => new { p.Id, p.UserId, u.Username, p.Plan, p.Amount, p.Days, p.Status, p.Method, p.ProviderPaymentId, p.CreatedAt, p.ApprovedAt, admin = p.GrantedByAdmin != null })
            .ToListAsync();
        return Ok(new { users = list, payments = pays });
    }

    public sealed record GrantRequest(int Days, string? Note);

    /// <summary>Dá (ou tira, com dias negativos) dias de Premium para alguém — cortesia, teste, acerto de pagamento.</summary>
    [HttpPost("users/{id:int}/premium")]
    public async Task<IActionResult> GrantPremium(int id, [FromBody] GrantRequest req)
    {
        if (!await Allowed(StaffRole.Sales)) return Denied();
        if (req.Days == 0 || Math.Abs(req.Days) > 3650) return BadRequest("Dias entre -3650 e 3650 (sem zero).");
        if (!await db.Users.AnyAsync(x => x.Id == id)) return NotFound();
        // v7.82: dias e registro juntos, e a data trocada de forma atômica (um pagamento chegando ao mesmo tempo não se perde)
        DateTime? until = null;
        await DbTx.Run(db, async () =>
        {
            until = await PremiumDays.Shift(db, id, req.Days, "cortesia", keepPlan: true);
            db.Payments.Add(new Payment { UserId = id, Plan = "admin", Amount = 0, Days = req.Days, Status = "granted", ExternalRef = "adm-" + Guid.NewGuid().ToString("N"),
                GrantedByAdmin = Uid, ApprovedAt = DateTime.UtcNow, Method = (req.Note ?? "").Length > 60 ? req.Note![..60] : req.Note });
            await db.SaveChangesAsync();
        });
        log.LogInformation("Admin {Uid} deu {Days} dia(s) de Premium ao usuário {Target}", Uid, req.Days, id);
        try { var e = await ents.For(id); await hub.Clients.User(id.ToString()).SendAsync("PremiumChanged", e.ToClient()); } catch { }
        return Ok(new { PremiumUntil = until });
    }

    [HttpGet("tencent-usage")]
    public async Task<IActionResult> TencentUsage([FromQuery] bool refresh = false)
    {
        if (!await Allowed(StaffRole.Sales, StaffRole.Tech)) return Denied();
        object? official = null; string? officialError = null;
        try { official = await trtc.OfficialMonth(refresh); } catch (Exception ex) { officialError = ex.Message; }
        var p = plans.Current;
        var month = await trtc.MonthMinutesVyron();
        return Ok(new
        {
            own = await trtc.OwnCount(), official, officialError, officialConfigured = trtc.OfficialConfigured,
            cap = p.TencentMonthlyCapMinutes, capBlocks = p.TencentCapBlocksVideo, monthMinutes = Math.Round(month),
            capReached = p.TencentMonthlyCapMinutes > 0 && month >= p.TencentMonthlyCapMinutes,
            prices = new { p.PriceAudio, p.PriceSD, p.PriceHD, p.PriceFHD, p.PriceCurrency }
        });
    }

    // ── v5.11: uso das VPS ─────────────────────────────────────
    [HttpGet("usage")]
    public async Task<IActionResult> Usage([FromQuery] string? range = "1h")
    {
        if (!await Allowed(StaffRole.Tech)) return Denied();
        bool day = range == "24h";
        var v = site.Current;
        var now = DateTime.UtcNow;
        return Ok(new
        {
            Overloaded = usage.Overloaded, Reason = usage.OverloadReason, Since = usage.OverloadSince,
            VideoOnOwnServer = site.VideoOnOwnServer, VideoNow = usage.VideoAllowedOnOwnServer,
            Limits = new { v.CpuLimitPct, v.MemLimitPct, v.BandwidthLimitMbps, v.BandwidthLimitPct, v.AutoFallback },
            Media = usage.Media,
            Rooms = VoiceTracker.Channels().Select(c => new { c.ChannelId, c.Users, c.Video, Mode = VoiceModes.Get(c.ChannelId, livekit.Enabled) }).ToList(),
            Online = PresenceTracker.Count,
            AgentConfigured = (cfg["Usage:NodeToken"] ?? "").Length >= 16,
            Voice = livekit.Status(),   // v6.5: cada VPS de voz (prioridade Premium)
            Nodes = usage.Nodes.OrderByDescending(n => n.Local).ThenBy(n => n.Name).Select(n => new
            {
                n.Name, n.Role, n.Local, n.LastSeen,
                Online = n.Local || now - n.LastSeen < TimeSpan.FromMinutes(2),
                n.Latest,
                Series = usage.Series(n, day)
            })
        });
    }

    /// <summary>v6.5: ajustes de uma VPS de voz pelo painel — não receber salas novas, só Premium, máximo de pessoas.</summary>
    public sealed record MediaNodeBody(bool Draining, bool? PremiumOnly, int? MaxPeople);

    [HttpPut("media-nodes/{name}")]
    public async Task<IActionResult> PutMediaNode(string name, [FromBody] MediaNodeBody body)
    {
        if (!await Allowed(StaffRole.Tech)) return Denied();
        if (body.Draining && livekit.Nodes.Count(n => n.Valid && !n.Draining && !n.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) == 0)
            return BadRequest("Esta é a única VPS de voz recebendo salas. Sem ela, as salas novas iriam para o Tencent — adicione outra VPS de voz antes.");
        var n = livekit.SetOptions(name, body.Draining, body.PremiumOnly, body.MaxPeople);
        if (n == null) return NotFound("VPS de voz não encontrada.");
        log.LogInformation("Admin {Uid} ajustou a VPS de voz {Node}: novas salas {Drain}, só Premium {Vip}, máximo {Max}", Uid, n.Name, n.Draining ? "não" : "sim", n.PremiumOnly, n.MaxPeople);
        return Ok(livekit.Status());
    }

    // ── v7.35: liga/desliga das lojas (3 jeitos de receber) e da IA (OpenRouter) ─────────
    [HttpGet("features")]
    public async Task<IActionResult> GetFeatures()
    {
        if (!await Allowed(StaffRole.Tech)) return Denied();
        var f = HttpContext.RequestServices.GetRequiredService<Features>().Current;
        return Ok(new
        {
            values = f,
            openRouter = AiClient.Configured(cfg),
            mpApp = (cfg["MercadoPago:ShopClientId"] ?? "").Trim().Length > 3 && (cfg["MercadoPago:ShopClientSecret"] ?? "").Trim().Length > 8,
            mpRedirect = ((cfg["App:PublicUrl"] ?? $"{Request.Scheme}://{Request.Host}").TrimEnd('/')) + "/api/shop/mp/callback",
            publicServer = PublicServer.Id, guideChannel = await GuideAi.ChannelId(db), guideToday = GuideAi.Today,
            guideLog = GuideAi.Log.Reverse().Take(20).Select(x => new { at = x.At, q = x.Question, a = x.Answer })
        });
    }

    [HttpPut("features")]
    public async Task<IActionResult> PutFeatures([FromBody] Features.Values body)
    {
        if (!await Allowed(StaffRole.Tech)) return Denied();
        var feats = HttpContext.RequestServices.GetRequiredService<Features>();
        bool wasGuide = feats.Current.GuideAi, wasTencent = feats.Current.TencentFallback;
        var saved = feats.Save(body);
        if (wasTencent && !saved.TencentFallback) Vyron.Server.Hubs.VoiceModes.ReleaseVyronTencent();   // v7.37
        if (wasTencent != saved.TencentFallback) log.LogWarning("Admin {Admin} {Acao} o Tencent do VYRON como reserva da voz", Uid, saved.TencentFallback ? "ligou" : "desligou");
        log.LogWarning("Admin {Admin} mudou as chaves das lojas e da IA: lojas {Shops}, Pix {Pix}, Mercado Pago {Mp}, sistema da loja {Ext}, IA das lojas {ShopAi}, IA do geral {Guide}, modelo {Model}",
            Uid, saved.Shops, saved.ShopPixManual, saved.ShopMpOAuth, saved.ShopExtWebhook, saved.ShopAssistantAi, saved.GuideAi, saved.AiModel);
        if (saved.GuideAi && !wasGuide) { try { await GuideAi.Announce(HttpContext.RequestServices); } catch { } }   // aviso no canal: as respostas com 🤖 são de IA
        return await GetFeatures();
    }

    [HttpPut("settings")]
    public async Task<IActionResult> PutSettings([FromBody] SiteConfig.Values body)
    {
        if (!await Allowed(StaffRole.Tech)) return Denied();
        if (body.VoiceBackend == SiteConfig.VoiceOwn && !livekit.Enabled)
            return BadRequest("O servidor de mídia próprio (LiveKit) não está configurado neste servidor. Rode o server-setup.sh de novo.");
        var before = site.VoiceBackend;
        var saved = site.Save(body, Uid);
        log.LogInformation("Admin {Uid} alterou as configurações do site: envio {Up} MB, imagens {Img} MB, emojis {Emo} KB, voz {Voice}", Uid, saved.MaxUploadMB, saved.MaxImageMB, saved.MaxEmojiKB, saved.VoiceBackend);
        if (before != saved.VoiceBackend) await VoiceModes.PolicyChanged();   // salas com gente agora passam para o modo novo
        await hub.Clients.All.SendAsync("SiteConfigChanged", new { saved.MaxUploadMB, saved.MaxImageMB, saved.MaxEmojiKB, saved.VoiceBackend, VideoOnOwnServer = site.VideoOnOwnServer });
        return Ok(saved);
    }

    // ── visão geral ────────────────────────────────────────────
    [HttpGet("stats")]
    public async Task<IActionResult> Stats()
    {
        if (!await Allowed()) return Denied();
        var now = DateTime.UtcNow; var day = now.AddDays(-1); var week = now.AddDays(-7);
        var root = Path.GetFullPath(cfg["Storage:Root"] ?? "Uploads");
        long storage = 0; int files = 0;
        try { foreach (var f in new DirectoryInfo(root).EnumerateFiles("*", SearchOption.AllDirectories)) { storage += f.Length; files++; } } catch { }
        long dbSize = 0;
        try
        {
            var part = (cfg.GetConnectionString("Default") ?? "").Split(';').Select(x => x.Trim()).FirstOrDefault(x => x.StartsWith("Data Source=", StringComparison.OrdinalIgnoreCase));
            var path = part == null ? null : part.Substring("Data Source=".Length);
            if (path != null && System.IO.File.Exists(path)) dbSize = new FileInfo(path).Length;
        }
        catch { }
        if (dbSize == 0 && HealthWatch.DatabaseBytes is long pgSize) dbSize = pgSize;   // v6.11: PostgreSQL (lido pelo monitoramento)
        var p = Process.GetCurrentProcess();
        // cadastros por dia nos últimos 14 dias
        var since = now.Date.AddDays(-13);
        var signups = (await db.Users.AsNoTracking().Where(u => u.CreatedAt >= since).Select(u => u.CreatedAt).ToListAsync())
            .GroupBy(d => d.Date).ToDictionary(g => g.Key, g => g.Count());
        var messages = (await db.Messages.AsNoTracking().Where(m => m.CreatedAt >= since).Select(m => m.CreatedAt).ToListAsync())
            .Concat(await db.DirectMessages.AsNoTracking().Where(m => m.CreatedAt >= since).Select(m => m.CreatedAt).ToListAsync())
            .GroupBy(d => d.Date).ToDictionary(g => g.Key, g => g.Count());
        var days = Enumerable.Range(0, 14).Select(i => since.AddDays(i)).Select(d => new { Day = d.ToString("yyyy-MM-dd"), Signups = signups.GetValueOrDefault(d), Messages = messages.GetValueOrDefault(d) }).ToList();
        return Ok(new
        {
            Users = await db.Users.CountAsync(),
            UsersWithoutEmail = await db.Users.CountAsync(u => u.Email == null),
            DisabledUsers = await db.Users.CountAsync(u => u.Disabled),
            Active24h = await db.Users.CountAsync(u => u.LastLoginAt >= day),
            Active7d = await db.Users.CountAsync(u => u.LastLoginAt >= week),
            NewUsers7d = await db.Users.CountAsync(u => u.CreatedAt >= week),
            Online = PresenceTracker.Count,
            InVoice = VoiceTracker.Channels().Sum(c => c.Users),
            Servers = await db.Servers.CountAsync(),
            Channels = await db.Channels.CountAsync(),
            Messages = await db.Messages.CountAsync() + await db.DirectMessages.CountAsync(),
            Messages24h = await db.Messages.CountAsync(m => m.CreatedAt >= day) + await db.DirectMessages.CountAsync(m => m.CreatedAt >= day),
            Webhooks = await db.Webhooks.CountAsync(),
            Errors24h = await db.ErrorReports.Where(e => e.LastAt >= day).SumAsync(e => (int?)e.Count) ?? 0,
            StorageBytes = storage, StorageFiles = files, DatabaseBytes = dbSize,
            MemoryMb = p.WorkingSet64 / (1024 * 1024),
            UptimeMinutes = (int)(now - ErrorSink.StartedAt).TotalMinutes,
            Version = typeof(SiteAdminController).Assembly.GetName().Version?.ToString(),
            LiveKit = livekit.Enabled ? (await livekit.Healthy() ? "no ar" : "fora do ar") : "não configurado",
            RegistrationOpen = cfg.GetValue<bool?>("Security:AllowRegistration") ?? true,
            RequireEmail = cfg.GetValue<bool?>("Security:RequireEmail") ?? true,
            Days = days,
            // v6.11: monitoramento
            Alerts = HealthWatch.Current, HealthCheckedAt = HealthWatch.CheckedAt == default ? (DateTime?)null : HealthWatch.CheckedAt,
            BackupDb = HealthWatch.BackupDb, BackupApp = HealthWatch.BackupApp, Cleanup = StorageJanitor.LastRun
        });
    }

    // ── v7.81: online agora — em que app cada pessoa está e o que transmite na voz ──
    [HttpGet("online")]
    public async Task<IActionResult> Online()
    {
        if (!await Allowed()) return Denied();
        var clients = VoiceSeats.Snapshot();
        var conns = ChatHub.AllConnections();
        List<LiveKitService.MediaPresence> media = new();
        bool mediaOk = true;
        if (livekit.Enabled) { try { media = await livekit.MediaSnapshot(); } catch { mediaOk = false; } }
        var voice = VoiceTracker.All().ToDictionary(v => v.UserId);
        var mediaBy = media.GroupBy(m => m.UserId).ToDictionary(g => g.Key, g => g.ToList());
        var ids = conns.Select(c => c.Uid).Concat(voice.Keys).Concat(mediaBy.Keys).Distinct().ToList();
        var take = ids.Take(1000).ToList();
        var users = await db.Users.AsNoTracking().Where(u => take.Contains(u.Id)).Select(u => new { u.Id, u.Username }).ToDictionaryAsync(u => u.Id, u => u.Username);
        var profiles = await db.UserProfiles.AsNoTracking().Where(p => take.Contains(p.UserId)).Select(p => new { p.UserId, p.DisplayName, p.AvatarUrl }).ToDictionaryAsync(p => p.UserId);
        var chIds = voice.Values.Select(v => v.ChannelId).Concat(media.Select(m => LiveKitService.ChannelOf(m.Room) ?? 0)).Where(x => x > 0).Distinct().ToList();
        var channels = await db.Channels.AsNoTracking().Where(c => chIds.Contains(c.Id)).Select(c => new { c.Id, c.Name, c.ServerId }).ToDictionaryAsync(c => c.Id);
        var srvIds = channels.Values.Select(c => c.ServerId).Distinct().ToList();
        var servers = await db.Servers.AsNoTracking().Where(x => srvIds.Contains(x.Id)).Select(x => new { x.Id, x.Name }).ToDictionaryAsync(x => x.Id, x => x.Name);
        var byUser = conns.GroupBy(c => c.Uid).ToDictionary(g => g.Key, g => g.Select(c => c.ConnectionId).ToList());

        var rows = take.Select(uid =>
        {
            var apps = (byUser.TryGetValue(uid, out var cl) ? cl : new List<string>()).Select(c => clients.GetValueOrDefault(c)).Where(c => c != null)
                .GroupBy(c => c!.Platform + "|" + c.VersionText)
                .Select(g => new { platform = g.First()!.Platform, version = g.First()!.VersionText, since = g.Min(x => x!.Since), connections = g.Count() })
                .OrderBy(a => a.since).ToList();
            voice.TryGetValue(uid, out var v);
            mediaBy.TryGetValue(uid, out var ml);
            ml ??= new List<LiveKitService.MediaPresence>();
            var roomOf = (string r) => LiveKitService.ChannelOf(r);
            object? call = null;
            int chId = v?.ChannelId ?? ml.Select(m => roomOf(m.Room) ?? 0).FirstOrDefault(x => x > 0);
            bool dmCall = v == null && ml.Any(m => m.Room.StartsWith("call-", StringComparison.Ordinal));
            if (chId > 0 || dmCall)
            {
                var chn = chId > 0 ? channels.GetValueOrDefault(chId) : null;
                call = new
                {
                    kind = dmCall ? "dm" : "server",
                    channelId = chId, channelName = chn?.Name ?? (dmCall ? "Chamada direta" : "#" + chId),
                    serverName = chn != null ? servers.GetValueOrDefault(chn.ServerId, "") : "",
                    since = v?.JoinedAt is DateTime j && j != default ? j : ml.Count > 0 ? ml.Min(m => m.JoinedAt).UtcDateTime : (DateTime?)null,
                    // o que o app diz (lista da sala)
                    muted = v?.Muted ?? false, deafened = v?.Deafened ?? false, serverMuted = v?.ServerMuted ?? false, serverDeafened = v?.ServerDeafened ?? false,
                    video = v?.Video ?? false, streaming = v?.Streaming ?? false, mobile = v?.Mobile ?? false, hot = v?.Hot ?? false,
                    // o que o servidor de voz vê publicado de verdade
                    media = ml.Count == 0 ? null : new
                    {
                        mic = ml.Any(m => m.Mic), micMuted = ml.Where(m => m.Mic).All(m => m.MicMuted),
                        camera = ml.Any(m => m.Camera), screen = ml.Any(m => m.Screen), screenAudio = ml.Any(m => m.ScreenAudio),
                        node = string.Join(", ", ml.Select(m => m.Node).Distinct())
                    }
                };
            }
            var prof = profiles.GetValueOrDefault(uid);
            var uname = users.GetValueOrDefault(uid, "#" + uid);
            return new { userId = uid, username = uname, displayName = string.IsNullOrWhiteSpace(prof?.DisplayName) ? uname : prof!.DisplayName, avatarUrl = prof?.AvatarUrl ?? "", apps, call };
        })
        .OrderByDescending(r => r.call != null).ThenBy(r => r.displayName, StringComparer.OrdinalIgnoreCase).ToList();

        int Count(string p) => rows.Count(r => r.apps.Any(a => a.platform == p));
        return Ok(new
        {
            at = DateTime.UtcNow, total = rows.Count, more = Math.Max(0, ids.Count - take.Count), mediaOk = mediaOk && livekit.Enabled,
            windows = Count("windows"), web = Count("web"), webMobile = Count("web-celular"), android = Count("android"), other = Count("app"),
            inCall = rows.Count(r => r.call != null),
            users = rows
        });
    }

    // ── usuários ───────────────────────────────────────────────
    [HttpGet("users")]
    public async Task<IActionResult> Users([FromQuery] string? q = null, [FromQuery] string? filter = null, [FromQuery] int skip = 0, [FromQuery] int take = 50)
    {
        if (!await Allowed()) return Denied();
        take = Math.Clamp(take, 1, 100); skip = Math.Max(0, skip);
        var query = db.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var t = q.Trim().ToLower();
            if (int.TryParse(t, out var id)) query = query.Where(u => u.Id == id || u.Username.ToLower().Contains(t));
            else query = query.Where(u => u.Username.ToLower().Contains(t) || (u.Email != null && u.Email.Contains(t)));
        }
        query = filter switch
        {
            "disabled" => query.Where(u => u.Disabled),
            "admins" => query.Where(u => u.SiteAdmin || u.StaffRoles != ""),   // v6.3: equipe
            "noemail" => query.Where(u => u.Email == null),
            _ => query
        };
        var total = await query.CountAsync();
        var rows = await query.OrderByDescending(u => u.Id).Skip(skip).Take(take)
            .Select(u => new { u.Id, u.Username, u.Email, u.CreatedAt, u.LastLoginAt, u.Disabled, u.SiteAdmin, u.StaffRoles, u.LockoutUntil }).ToListAsync();
        var myRoles = await SiteAdmins.RolesAsync(db, cfg, Uid);
        bool seeEmail = myRoles.Contains(StaffRole.Owner) || myRoles.Contains(StaffRole.Sales) || myRoles.Contains(StaffRole.Tech);   // v6.3: moderação não precisa do e-mail
        var ids = rows.Select(r => r.Id).ToList();
        var names = await db.UserProfiles.AsNoTracking().Where(p => ids.Contains(p.UserId)).ToDictionaryAsync(p => p.UserId, p => new { p.DisplayName, p.AvatarUrl });
        var servers = (await db.ServerMembers.AsNoTracking().Where(m => ids.Contains(m.UserId)).GroupBy(m => m.UserId).Select(g => new { g.Key, N = g.Count() }).ToListAsync()).ToDictionary(x => x.Key, x => x.N);
        var owned = (await db.Servers.AsNoTracking().Where(s => ids.Contains(s.OwnerUserId)).GroupBy(s => s.OwnerUserId).Select(g => new { g.Key, N = g.Count() }).ToListAsync()).ToDictionary(x => x.Key, x => x.N);
        return Ok(new
        {
            Total = total,
            Users = rows.Select(r => new
            {
                r.Id, r.Username, Email = seeEmail ? r.Email ?? "" : (r.Email != null ? "(oculto)" : ""), r.CreatedAt, r.LastLoginAt, r.Disabled,
                Admin = r.SiteAdmin || SiteAdmins.IsRoot(cfg, r.Id), Root = SiteAdmins.IsRoot(cfg, r.Id),
                Roles = r.SiteAdmin || SiteAdmins.IsRoot(cfg, r.Id) ? new[] { StaffRole.Owner } : StaffRole.Parse(r.StaffRoles).ToArray(),
                Locked = r.LockoutUntil is DateTime l && l > DateTime.UtcNow,
                DisplayName = names.TryGetValue(r.Id, out var n) && !string.IsNullOrWhiteSpace(n.DisplayName) ? n.DisplayName : r.Username,
                AvatarUrl = names.TryGetValue(r.Id, out var n2) ? n2.AvatarUrl ?? "" : "",
                Online = PresenceTracker.IsOnline(r.Id),
                Servers = servers.GetValueOrDefault(r.Id), Owns = owned.GetValueOrDefault(r.Id)
            })
        });
    }

    async Task Kick(int userId)
    {
        await Sessions.RevokeAll(db, userId);   // v6.2: encerra também as sessões (lista de aparelhos)
        SecurityPolicy.Forget(userId);
        await hub.Clients.Group($"user:{userId}").SendAsync("SessionRevoked");
        ChatHub.AbortUser(userId);
    }

    [HttpPost("users/{id:int}/disabled")]
    public async Task<IActionResult> SetDisabled(int id, FlagRequest r)
    {
        if (!await Allowed(StaffRole.Mod)) return Denied();
        if (id == Uid) return BadRequest("Você não pode desativar a sua própria conta por aqui.");
        if (SiteAdmins.IsRoot(cfg, id)) return BadRequest("Essa conta é o administrador principal (configuração do servidor).");
        var u = await db.Users.FindAsync(id); if (u == null) return NotFound();
        u.Disabled = r.Value;
        if (r.Value) { u.TokenVersion++; u.SiteAdmin = false; u.StaffRoles = ""; }
        await db.SaveChangesAsync();
        if (r.Value) await Kick(id);
        log.LogWarning("Admin {Admin} {Action} a conta {User}", Uid, r.Value ? "desativou" : "reativou", u.Username);
        return NoContent();
    }

    [HttpPost("users/{id:int}/admin")]
    public async Task<IActionResult> SetAdmin(int id, FlagRequest r)
    {
        if (!await Allowed(StaffRole.Owner)) return Denied();
        if (id == Uid) return BadRequest("Você não pode mudar o seu próprio acesso de administrador.");
        if (SiteAdmins.IsRoot(cfg, id)) return BadRequest("Essa conta é o administrador principal (configuração do servidor).");
        var u = await db.Users.FindAsync(id); if (u == null) return NotFound();
        if (u.Disabled && r.Value) return BadRequest("Reative a conta antes.");
        u.SiteAdmin = r.Value; await db.SaveChangesAsync();
        log.LogWarning("Admin {Admin} {Action} {User} como administrador do site", Uid, r.Value ? "marcou" : "desmarcou", u.Username);
        return NoContent();
    }

    public sealed record RolesRequest(List<string>? Roles);

    /// <summary>v6.3: funções na equipe (só o dono). Roles vazio = sai da equipe. Para tornar alguém dono, use users/{id}/admin.</summary>
    [HttpPost("users/{id:int}/roles")]
    public async Task<IActionResult> SetRoles(int id, RolesRequest r)
    {
        if (!await Allowed(StaffRole.Owner)) return Denied();
        if (id == Uid) return BadRequest("Você não pode mudar as suas próprias funções.");
        if (SiteAdmins.IsRoot(cfg, id)) return BadRequest("Essa conta é o administrador principal (configuração do servidor).");
        var u = await db.Users.FindAsync(id); if (u == null) return NotFound();
        var roles = StaffRole.Join(r.Roles);
        if (u.Disabled && roles.Length > 0) return BadRequest("Reative a conta antes.");
        u.StaffRoles = roles; await db.SaveChangesAsync();
        log.LogWarning("Admin {Admin} deu as funções [{Roles}] para {User}", Uid, roles, u.Username);
        return Ok(new { roles = StaffRole.Parse(roles) });
    }

    /// <summary>Encerra todas as sessões da pessoa (ela precisa entrar de novo).</summary>
    [HttpPost("users/{id:int}/logout")]
    public async Task<IActionResult> Logout(int id)
    {
        if (!await Allowed(StaffRole.Mod, StaffRole.Tech)) return Denied();
        var u = await db.Users.FindAsync(id); if (u == null) return NotFound();
        u.TokenVersion++; await db.SaveChangesAsync();
        await Kick(id);
        log.LogWarning("Admin {Admin} encerrou as sessões de {User}", Uid, u.Username);
        return NoContent();
    }

    /// <summary>Gera uma senha temporária (para quem esqueceu a senha). Mostrada só uma vez para o administrador.</summary>
    [HttpPost("users/{id:int}/reset-password")]
    public async Task<IActionResult> ResetPassword(int id)
    {
        if (!await Allowed(StaffRole.Owner)) return Denied();
        if (id == Uid) return BadRequest("Troque a sua senha em Configurações.");
        var u = await db.Users.FindAsync(id); if (u == null) return NotFound();
        if (SiteAdmins.IsRoot(cfg, id) && !SiteAdmins.IsRoot(cfg, Uid)) return BadRequest("Só o administrador principal pode trocar a senha dele.");
        const string alphabet = "abcdefghjkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var temp = new string(Enumerable.Range(0, 12).Select(_ => alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)]).ToArray());
        u.PasswordHash = BCrypt.Net.BCrypt.HashPassword(temp, SecurityPolicy.BcryptWorkFactor);
        u.PasswordChangedAt = DateTime.UtcNow; u.TokenVersion++; u.FailedLogins = 0; u.LockoutUntil = null;
        await db.SaveChangesAsync();
        await Kick(id);
        log.LogWarning("Admin {Admin} gerou senha temporária para {User}", Uid, u.Username);
        return Ok(new { Password = temp });
    }

    /// <summary>Corrige o e-mail de alguém (ex.: digitou errado no cadastro). Vazio = remove.</summary>
    [HttpPost("users/{id:int}/email")]
    public async Task<IActionResult> SetEmail(int id, [FromBody] Dictionary<string, string?> body)
    {
        if (!await Allowed(StaffRole.Owner)) return Denied();
        var u = await db.Users.FindAsync(id); if (u == null) return NotFound();
        var raw = body.TryGetValue("email", out var e) ? e : body.TryGetValue("Email", out var e2) ? e2 : null;
        if (string.IsNullOrWhiteSpace(raw)) u.Email = null;
        else
        {
            if (SecurityPolicy.EmailProblem(raw, out var email) is string ep) return BadRequest(ep);
            if (await db.Users.AnyAsync(x => x.Email == email && x.Id != id)) return Conflict("Esse e-mail já está em outra conta.");
            u.Email = email;
        }
        await db.SaveChangesAsync();
        log.LogWarning("Admin {Admin} alterou o e-mail de {User}", Uid, u.Username);
        return Ok(new { Email = u.Email ?? "" });
    }

    // ── servidores ─────────────────────────────────────────────
    [HttpGet("servers")]
    public async Task<IActionResult> Servers([FromQuery] string? q = null, [FromQuery] int skip = 0, [FromQuery] int take = 50)
    {
        if (!await Allowed()) return Denied();
        take = Math.Clamp(take, 1, 100); skip = Math.Max(0, skip);
        var query = db.Servers.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q)) { var t = q.Trim().ToLower(); query = query.Where(s => s.Name.ToLower().Contains(t)); }
        var total = await query.CountAsync();
        var rows = await query.OrderByDescending(s => s.Id).Skip(skip).Take(take).Select(s => new { s.Id, s.Name, s.IconUrl, s.CreatedAt, s.OwnerUserId }).ToListAsync();
        var ids = rows.Select(r => r.Id).ToList();
        var owners = rows.Select(r => r.OwnerUserId).Distinct().ToList();
        var ownerNames = await db.Users.AsNoTracking().Where(u => owners.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);
        var members = (await db.ServerMembers.AsNoTracking().Where(m => ids.Contains(m.ServerId)).GroupBy(m => m.ServerId).Select(g => new { g.Key, N = g.Count() }).ToListAsync()).ToDictionary(x => x.Key, x => x.N);
        var channels = await db.Channels.AsNoTracking().Where(c => ids.Contains(c.ServerId)).Select(c => new { c.Id, c.ServerId }).ToListAsync();
        var chIds = channels.Select(c => c.Id).ToList();
        var msgs = (await db.Messages.AsNoTracking().Where(m => chIds.Contains(m.ChannelId)).GroupBy(m => m.ChannelId).Select(g => new { g.Key, N = g.Count(), Last = g.Max(m => m.CreatedAt) }).ToListAsync());
        var byServer = channels.GroupBy(c => c.ServerId).ToDictionary(g => g.Key, g => g.Select(c => c.Id).ToHashSet());
        return Ok(new
        {
            Total = total,
            Servers = rows.Select(r =>
            {
                var set = byServer.GetValueOrDefault(r.Id) ?? new HashSet<int>();
                var mine = msgs.Where(m => set.Contains(m.Key)).ToList();
                return new
                {
                    r.Id, r.Name, r.IconUrl, r.CreatedAt, Owner = ownerNames.GetValueOrDefault(r.OwnerUserId, $"#{r.OwnerUserId}"), r.OwnerUserId,
                    Members = members.GetValueOrDefault(r.Id), Channels = set.Count, Messages = mine.Sum(m => m.N),
                    LastMessageAt = mine.Count > 0 ? mine.Max(m => m.Last) : (DateTime?)null,
                    InVoice = VoiceTracker.InServer(r.Id).Count()
                };
            })
        });
    }

    [HttpDelete("servers/{id:int}")]
    public async Task<IActionResult> DeleteServer(int id)
    {
        if (!await Allowed(StaffRole.Mod)) return Denied();
        var s = await db.Servers.FirstOrDefaultAsync(x => x.Id == id); if (s == null) return NotFound();
        var name = s.Name;
        await membership.DeleteServer(s, "a administração do VYRON (o servidor foi excluído)");
        log.LogWarning("Admin {Admin} excluiu o servidor {Server} (#{Id})", Uid, name, id);
        return NoContent();
    }

    // ── v7.30: servidor geral (aberto a todos) ─────────────────
    public sealed record PublicServerBody(string? Name, string? Owner);

    [HttpGet("public-server")]
    public async Task<IActionResult> GetPublicServer()
    {
        if (!await Allowed(StaffRole.Owner)) return Denied();
        var st = PublicServer.Current;
        var s = st == null ? null : await db.Servers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == st.ServerId);
        if (st != null && s == null) { PublicServer.Forget(st.ServerId); st = null; }
        if (st == null || s == null) return Ok(new { exists = false });
        var owner = await db.Users.AsNoTracking().Where(u => u.Id == s.OwnerUserId).Select(u => u.Username).FirstOrDefaultAsync();
        int members = await db.ServerMembers.CountAsync(m => m.ServerId == s.Id);
        return Ok(new { exists = true, serverId = s.Id, s.Name, s.IconUrl, owner, members, left = st.Left.Count, inviteCode = st.InviteCode, st.CreatedAt });
    }

    [HttpPost("public-server")]
    public async Task<IActionResult> CreatePublicServer([FromBody] PublicServerBody body)
    {
        if (!await Allowed(StaffRole.Owner)) return Denied();
        if (PublicServer.Current is { } cur && await db.Servers.AnyAsync(x => x.Id == cur.ServerId)) return Conflict("Já existe um servidor geral. Encerre o atual antes de criar outro.");
        var name = (body.Name ?? "").Trim(); if (name.Length == 0) name = "VYRON — Geral"; if (name.Length > 100) name = name[..100];
        int ownerId = Uid;
        if (!string.IsNullOrWhiteSpace(body.Owner))
        {
            var who = body.Owner.Trim().TrimStart('@').ToLowerInvariant();
            var u = await db.Users.AsNoTracking().Where(x => x.Username.ToLower() == who && !x.Disabled).Select(x => (int?)x.Id).FirstOrDefaultAsync();
            if (u == null) return BadRequest("Pessoa não encontrada para ser a dona do servidor.");
            ownerId = u.Value;
        }
        // igual a um servidor novo (categorias com "geral" de texto e de voz + sala Ausente), com a imagem do VYRON
        var s = new ChatServer { Name = name, OwnerUserId = ownerId, IconUrl = VyronIcon() };
        db.Servers.Add(s); await db.SaveChangesAsync();
        db.ServerMembers.Add(new ServerMember { ServerId = s.Id, UserId = ownerId, Role = "Owner" });
        if (ownerId != Uid) db.ServerMembers.Add(new ServerMember { ServerId = s.Id, UserId = Uid, Role = "Admin" });   // o dono do VYRON também cuida
        var text = new ChannelCategory { ServerId = s.Id, Name = "Canais de texto", Position = 0 };
        var voice = new ChannelCategory { ServerId = s.Id, Name = "Canais de voz", Position = 1 };
        db.ChannelCategories.AddRange(text, voice); await db.SaveChangesAsync();
        db.Channels.Add(new Channel { ServerId = s.Id, Name = "geral", Type = "Text", CategoryId = text.Id, Position = 0 });
        db.Channels.Add(new Channel { ServerId = s.Id, Name = "Geral", Type = "Voice", CategoryId = voice.Id, Position = 0 });
        var afk = new Channel { ServerId = s.Id, Name = "Ausente", Type = "Voice", CategoryId = voice.Id, Position = 1 };
        db.Channels.Add(afk); await db.SaveChangesAsync();
        s.AfkChannelId = afk.Id;
        // convite permanente (para quem saiu voltar, e para divulgar)
        string code;
        do code = "geral-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(3)).ToLowerInvariant();
        while (await db.ServerInvites.AnyAsync(x => x.Code == code));
        db.ServerInvites.Add(new ServerInvite { ServerId = s.Id, Code = code, CreatedByUserId = Uid, ExpiresAt = null, MaxUses = 0 });
        await db.SaveChangesAsync();
        PublicServer.Set(s.Id, code);
        log.LogWarning("Admin {Admin} criou o servidor geral {Server} (#{Id})", Uid, name, s.Id);
        return await GetPublicServer();
    }

    /// <summary>Cópia do ícone do VYRON (wwwroot/shared/icon-512.png) como ícone de servidor comum (/media/icons/…), para o app e a web.</summary>
    string VyronIcon()
    {
        try
        {
            var web = HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>().WebRootPath ?? "wwwroot";
            var src = Path.Combine(web, "shared", "icon-512.png");
            if (!System.IO.File.Exists(src)) return "";
            var dir = Path.Combine(Path.GetFullPath(cfg["Storage:Root"] ?? "Uploads"), "icons"); Directory.CreateDirectory(dir);
            var file = $"{Guid.NewGuid():N}.png";
            System.IO.File.Copy(src, Path.Combine(dir, file));
            return "/media/icons/" + file;
        }
        catch { return ""; }
    }

    [HttpDelete("public-server")]
    public async Task<IActionResult> ClosePublicServer()
    {
        if (!await Allowed(StaffRole.Owner)) return Denied();
        var st = PublicServer.Current; if (st == null) return NotFound();
        var s = await db.Servers.FirstOrDefaultAsync(x => x.Id == st.ServerId);
        if (s != null) await membership.DeleteServer(s, "a administração do VYRON (o servidor geral foi encerrado)");
        PublicServer.Forget(st.ServerId);
        log.LogWarning("Admin {Admin} encerrou o servidor geral (#{Id})", Uid, st.ServerId);
        return NoContent();
    }

    // ── v7.32: confiança das lojas (selo, disputas, golpistas) ──
    public sealed record VerifyDecision(bool Approve, string? Note);
    public sealed record DisputeDecision(string? Resolution, bool FlagScammer, int? ScammerUserId);
    public sealed record ScamBody(string? Username, string? Reason);

    async Task RefreshShopCards(IEnumerable<int> serverIds)
    {
        try
        {
            var shop = ActivatorUtilities.CreateInstance<ShopController>(HttpContext.RequestServices);
            shop.ControllerContext = ControllerContext;
            foreach (var sid in serverIds.Distinct()) await shop.RefreshAllCards(sid);
        }
        catch (Exception ex) { log.LogWarning("Cartões das lojas não atualizados: {Error}", ex.Message); }
    }

    [HttpGet("shop-trust")]
    public async Task<IActionResult> ShopTrustList()
    {
        if (!await Allowed(StaffRole.Mod)) return Denied();
        var ver = await db.ShopVerifications.AsNoTracking().OrderBy(v => v.Status == "pending" ? 0 : 1).ThenByDescending(v => v.Id).Take(60).ToListAsync();
        var dis = await db.ShopDisputes.AsNoTracking().OrderBy(d => d.Status == "open" ? 0 : 1).ThenByDescending(d => d.Id).Take(60).ToListAsync();
        var flags = await db.ScamFlags.AsNoTracking().Where(f => f.Active).OrderByDescending(f => f.Id).Take(200).ToListAsync();
        var sids = ver.Select(v => v.ServerId).Concat(dis.Select(d => d.ServerId)).Distinct().ToList();
        var servers = await db.Servers.AsNoTracking().Where(s => sids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name);
        var tids = dis.Select(d => d.TicketId).ToList();
        var tickets = await db.ShopTickets.AsNoTracking().Where(t => tids.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => new { t.Number, t.CustomerUserId, t.ProductName, t.Sold, t.Status });
        var uids = ver.Select(v => v.OwnerUserId).Concat(flags.Select(f => f.UserId)).Concat(dis.Select(d => d.OpenedByUserId)).Concat(tickets.Values.Select(t => t.CustomerUserId)).Distinct().ToList();
        var owners = await db.Servers.AsNoTracking().Where(s => sids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.OwnerUserId);
        uids.AddRange(owners.Values);
        var names = await db.Users.AsNoTracking().Where(u => uids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);
        string N(int id) => names.GetValueOrDefault(id, "#" + id);
        return Ok(new
        {
            verifications = ver.Select(v => new { v.Id, v.ServerId, server = servers.GetValueOrDefault(v.ServerId, "(excluído)"), owner = N(v.OwnerUserId), v.DocType, v.DocShown, v.LegalName, v.Contact, v.Status, v.Note, v.CreatedAt,
                otherAccounts = ver.Where(x => x.DocHash == v.DocHash && x.OwnerUserId != v.OwnerUserId).Select(x => N(x.OwnerUserId)).Distinct().ToList() }),   // mesmo documento em outra conta
            disputes = dis.Select(d => new
            {
                d.Id, d.ServerId, server = servers.GetValueOrDefault(d.ServerId, "(excluído)"), d.Reason, d.Status, d.Resolution, d.CreatedAt, openedBy = N(d.OpenedByUserId),
                ticket = tickets.TryGetValue(d.TicketId, out var t) ? new { t.Number, customer = N(t.CustomerUserId), customerId = t.CustomerUserId, t.ProductName, t.Sold, t.Status } : null,
                shopOwner = owners.TryGetValue(d.ServerId, out var ow) ? N(ow) : "", shopOwnerId = owners.GetValueOrDefault(d.ServerId),
                d.Transcript
            }),
            scammers = flags.Select(f => new { f.Id, f.UserId, username = N(f.UserId), f.Reason, f.CreatedAt })
        });
    }

    [HttpPost("shop-verifications/{id:int}")]
    public async Task<IActionResult> DecideVerification(int id, [FromBody] VerifyDecision b)
    {
        if (!await Allowed(StaffRole.Mod)) return Denied();
        var v = await db.ShopVerifications.FirstOrDefaultAsync(x => x.Id == id); if (v == null) return NotFound();
        v.Status = b.Approve ? "approved" : "rejected"; v.Note = (b.Note ?? "").Trim(); if (v.Note.Length > 500) v.Note = v.Note[..500];
        v.ReviewedAt = DateTime.UtcNow; v.ReviewedByUserId = Uid;
        await db.SaveChangesAsync();
        log.LogWarning("Admin {Admin} {Acao} o selo da loja do servidor #{Server}", Uid, b.Approve ? "aprovou" : "recusou", v.ServerId);
        await hub.Clients.User(v.OwnerUserId.ToString()).SendAsync("ShopVerificationDecided", new { serverId = v.ServerId, approved = b.Approve, note = v.Note });
        await RefreshShopCards(new[] { v.ServerId });
        return Ok();
    }

    [HttpPost("shop-disputes/{id:int}/resolve")]
    public async Task<IActionResult> ResolveDispute(int id, [FromBody] DisputeDecision b)
    {
        if (!await Allowed(StaffRole.Mod)) return Denied();
        var d = await db.ShopDisputes.FirstOrDefaultAsync(x => x.Id == id); if (d == null) return NotFound();
        var res = (b.Resolution ?? "").Trim(); if (res.Length == 0) return BadRequest("Escreva a decisão (ela vai para o cliente e para a loja).");
        if (res.Length > 1000) res = res[..1000];
        d.Status = "resolved"; d.Resolution = res; d.ResolvedAt = DateTime.UtcNow; d.ResolvedByUserId = Uid;
        var t = await db.ShopTickets.FirstOrDefaultAsync(x => x.Id == d.TicketId);
        if (t != null) t.Disputed = false;
        int? flagged = null;
        if (b.FlagScammer && b.ScammerUserId is int su && su > 0 && !await db.ScamFlags.AnyAsync(f => f.UserId == su && f.Active))
        {
            db.ScamFlags.Add(new ScamFlag { UserId = su, Reason = "Disputa nº " + d.Id + ": " + res, ByUserId = Uid });
            flagged = su;
        }
        await db.SaveChangesAsync();
        var owner = await db.Servers.AsNoTracking().Where(s => s.Id == d.ServerId).Select(s => s.OwnerUserId).FirstOrDefaultAsync();
        var to = new List<string> { owner.ToString() }; if (t != null) to.Add(t.CustomerUserId.ToString());
        await hub.Clients.Users(to.Distinct().ToList()).SendAsync("ShopDisputeUpdated", new { serverId = d.ServerId, ticket = t?.Number, resolution = res });
        if (flagged is int fu) await RefreshShopCards(await db.Servers.AsNoTracking().Where(s => s.OwnerUserId == fu).Select(s => s.Id).ToListAsync());
        log.LogWarning("Admin {Admin} resolveu a disputa {Id}{Flag}", Uid, d.Id, flagged != null ? " e marcou um golpista" : "");
        return Ok();
    }

    [HttpPost("scam-flags")]
    public async Task<IActionResult> AddScamFlag([FromBody] ScamBody b)
    {
        if (!await Allowed(StaffRole.Mod)) return Denied();
        var who = (b.Username ?? "").Trim().TrimStart('@').ToLowerInvariant();
        var u = await db.Users.AsNoTracking().Where(x => x.Username.ToLower() == who).Select(x => (int?)x.Id).FirstOrDefaultAsync();
        if (u == null) return BadRequest("Pessoa não encontrada.");
        var reason = (b.Reason ?? "").Trim(); if (reason.Length < 5) return BadRequest("Explique o motivo (fica no registro).");
        if (reason.Length > 1000) reason = reason[..1000];
        if (await db.ScamFlags.AnyAsync(f => f.UserId == u && f.Active)) return Conflict("Esta conta já está marcada.");
        db.ScamFlags.Add(new ScamFlag { UserId = u.Value, Reason = reason, ByUserId = Uid });
        await db.SaveChangesAsync();
        log.LogWarning("Admin {Admin} marcou a conta #{User} como golpista", Uid, u);
        await RefreshShopCards(await db.Servers.AsNoTracking().Where(s => s.OwnerUserId == u).Select(s => s.Id).ToListAsync());
        return Ok();
    }

    [HttpDelete("scam-flags/{id:int}")]
    public async Task<IActionResult> RemoveScamFlag(int id)
    {
        if (!await Allowed(StaffRole.Mod)) return Denied();
        var f = await db.ScamFlags.FirstOrDefaultAsync(x => x.Id == id); if (f == null) return NotFound();
        f.Active = false; await db.SaveChangesAsync();
        log.LogWarning("Admin {Admin} tirou a marca de golpista da conta #{User}", Uid, f.UserId);
        await RefreshShopCards(await db.Servers.AsNoTracking().Where(s => s.OwnerUserId == f.UserId).Select(s => s.Id).ToListAsync());
        return NoContent();
    }

    // ── v7.30: VPS de voz fixa por servidor ────────────────────
    public sealed record VoicePinBody(string? Node, string? OnDown);

    [HttpGet("voice-pins")]
    public async Task<IActionResult> GetVoicePins()
    {
        if (!await Allowed(StaffRole.Tech)) return Denied();
        var ids = livekit.Pins.Keys.ToList();
        var names = await db.Servers.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name);
        return Ok(new
        {
            nodes = livekit.Nodes.Where(n => n.Valid).Select(n => new { n.Name, n.Healthy }).ToList(),
            pins = livekit.Pins.OrderBy(p => p.Key).Select(p => new { serverId = p.Key, serverName = names.GetValueOrDefault(p.Key, "(servidor excluído)"), node = p.Value.Node, onDown = p.Value.OnDown }).ToList()
        });
    }

    [HttpPut("voice-pins/{serverId:int}")]
    public async Task<IActionResult> PutVoicePin(int serverId, [FromBody] VoicePinBody body)
    {
        if (!await Allowed(StaffRole.Tech)) return Denied();
        if (!string.IsNullOrWhiteSpace(body.Node) && !await db.Servers.AnyAsync(s => s.Id == serverId)) return NotFound("Servidor não encontrado.");
        if (livekit.SetPin(serverId, body.Node, body.OnDown) is string err) return BadRequest(err);
        log.LogInformation("Admin {Uid} fixou a VPS de voz do servidor #{Server}: {Node} ({OnDown})", Uid, serverId, string.IsNullOrWhiteSpace(body.Node) ? "nenhuma" : body.Node, body.OnDown);
        return await GetVoicePins();
    }
}
