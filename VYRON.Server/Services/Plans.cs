using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;

namespace Vyron.Server.Services;

/// <summary>
/// v6.0 — Cofre simples para segredos guardados no banco (ex.: a chave do Tencent de um servidor).
/// AES-256-GCM com a chave em Data/secrets.key (criada na primeira vez, só o serviço lê). A chave nunca sai do servidor.
/// </summary>
public sealed class SecretBox
{
    readonly byte[] _key;

    public SecretBox()
    {
        var path = Path.Combine("Data", "secrets.key");
        Directory.CreateDirectory("Data");
        if (!File.Exists(path))
        {
            File.WriteAllBytes(path, RandomNumberGenerator.GetBytes(32));
            try { if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite); } catch { }
        }
        _key = File.ReadAllBytes(path);
        if (_key.Length != 32) throw new InvalidOperationException("Data/secrets.key inválido (precisa de 32 bytes).");
    }

    public string Protect(string plain)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var data = Encoding.UTF8.GetBytes(plain);
        var cipher = new byte[data.Length]; var tag = new byte[16];
        using (var aes = new AesGcm(_key, 16)) aes.Encrypt(nonce, data, cipher, tag);
        return "v1:" + Convert.ToBase64String(nonce.Concat(cipher).Concat(tag).ToArray());
    }

    public string? Unprotect(string? box)
    {
        if (string.IsNullOrEmpty(box) || !box.StartsWith("v1:")) return null;
        try
        {
            var all = Convert.FromBase64String(box[3..]);
            var nonce = all[..12]; var tag = all[^16..]; var cipher = all[12..^16];
            var plain = new byte[cipher.Length];
            using var aes = new AesGcm(_key, 16);
            aes.Decrypt(nonce, cipher, tag, plain);
            return Encoding.UTF8.GetString(plain);
        }
        catch { return null; }
    }
}

/// <summary>v6.0: o que um plano libera.</summary>
/// <param name="MaxQuality">qualidade máxima da transmissão de tela (540p30, 720p15, 720p30, 1080p15, 1080p30; v6.9: 720p60, 1080p60)</param>
/// <param name="WatchHQ">assistir telas em alta qualidade (no servidor próprio, sem: recebe a camada média)</param>
/// <param name="MaxUploadMB">limite de envio (0 = o do painel, Configurações)</param>
/// <param name="Themes">v6.1: visual personalizado (cores e fonte do app e da web)</param>
/// <param name="HideIp">v6.3: ocultar o IP nas chamadas de DM (a chamada passa pelo servidor do VYRON)</param>
/// <param name="ServerStorageMB">v6.11: espaço de arquivos de cada servidor cujo DONO tem este plano (0 = sem limite)</param>
public sealed record Tier(bool Camera = true, bool Screen = true, string MaxQuality = "1080p30", bool WatchHQ = true, int MaxUploadMB = 0, bool? Themes = null, bool? HideIp = null, int? ServerStorageMB = null);   // null (plans.json antigo) = o padrão do plano

/// <summary>v6.0: configuração dos planos (painel /admin → Planos). Fica em Data/plans.json.</summary>
public sealed record PlanSettings(
    bool PremiumEnabled = false, bool MonthlyEnabled = true, bool AnnualEnabled = true,
    decimal MonthlyPrice = 6.99m, decimal AnnualPrice = 69.99m,
    bool ServerTencentEnabled = false, bool ServerTencentRequiresPremium = false,
    Tier? Free = null, Tier? Premium = null, Tier? ServerTencent = null,
    bool FreeCanUseVyronTencent = false,
    int TencentMonthlyCapMinutes = 0, bool TencentCapBlocksVideo = true,
    double PriceAudio = 0.99, double PriceSD = 3.99, double PriceHD = 8.99, double PriceFHD = 15.99, string PriceCurrency = "USD",
    bool TrtcStrict = false,   // v6.1: controle avançado de permissões ligado no console do TRTC do VYRON
    bool Fps60 = false,        // v6.9: já passou pela troca "Premium 1080p30 → 1080p60" (só uma vez; depois vale o que o painel escolher)
    bool Free720p60 = false,   // v6.55: já passou pela troca "Grátis 720p30 → 720p60" (tela nativa automática; só uma vez)
    int NativeMaxHeight = 1440);   // v6.58: limite da tela nativa no Premium (e com planos desligados): 1080, 1440 ou 2160 (4K)

public sealed class PlanConfig
{
    // v6.9: 60 fps no fim da lista (a ordem é a do "até": quem pode 1080p30 não pode 60 fps)
    public static readonly string[] Qualities = { "540p30", "720p15", "720p30", "1080p15", "1080p30", "720p60", "1080p60" };
    // v6.55: Grátis até 720p 60 fps (a tela nativa escolhe sozinha, dentro do que o PC aguenta). Premium "1080p60" = o máximo
    // da lista; na tela nativa isso quer dizer "o máximo que o PC permitir" (resolução do monitor, 60 fps).
    public static readonly Tier DefaultFree = new(true, true, "720p60", false, 0, false, false, 2048);        // v6.11: 2 GB por servidor
    public static readonly Tier DefaultPremium = new(true, true, "1080p60", true, 0, true, true, 20480);    // v6.11: 20 GB por servidor
    public static readonly Tier DefaultServer = new(true, true, "1080p30", true, 0, false, false, 0);

    static string FilePath => Path.Combine("Data", "plans.json");
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    readonly object _gate = new();
    PlanSettings _v;

    public PlanConfig(ILogger<PlanConfig> log)
    {
        _v = Clean(new PlanSettings());
        try { if (File.Exists(FilePath) && JsonSerializer.Deserialize<PlanSettings>(File.ReadAllText(FilePath), Json) is { } s) _v = Clean(s); }
        catch (Exception ex) { log.LogWarning("Planos: arquivo inválido ignorado ({Error})", ex.Message); }
        // v6.9: o Premium que estava no máximo antigo (1080p30) passa a ter 60 fps — uma vez só
        // v6.55: o Grátis que estava no padrão antigo (720p30) passa a 720p60 — uma vez só
        if (!_v.Free720p60)
        {
            try
            {
                var free = _v.Free!;
                Save(_v with { Free = free.MaxQuality == "720p30" ? free with { MaxQuality = "720p60" } : free });
                log.LogInformation("Planos: Grátis com transmissão de tela até 720p 60 fps");
            }
            catch (Exception ex) { log.LogWarning("Planos: não deu para gravar a troca para 720p60 ({Error})", ex.Message); }
        }
        if (!_v.Fps60)
        {
            try
            {
                var prem = _v.Premium!;
                Save(_v with { Premium = prem.MaxQuality == "1080p30" ? prem with { MaxQuality = "1080p60" } : prem });
                log.LogInformation("Planos: Premium com transmissão de tela em 60 fps");
            }
            catch (Exception ex) { log.LogWarning("Planos: não deu para gravar a troca para 60 fps ({Error})", ex.Message); }
        }
    }

    public PlanSettings Current { get { lock (_gate) return _v; } }

    static Tier CleanTier(Tier? t, Tier def) => t == null ? def : t with
    {
        MaxQuality = Qualities.Contains(t.MaxQuality) ? t.MaxQuality : def.MaxQuality,
        MaxUploadMB = Math.Clamp(t.MaxUploadMB, 0, SiteConfig.MaxUploadLimitMB),
        Themes = t.Themes ?? def.Themes,
        HideIp = t.HideIp ?? def.HideIp,
        ServerStorageMB = Math.Clamp(t.ServerStorageMB ?? def.ServerStorageMB ?? 0, 0, 100_000_000)
    };

    public static PlanSettings Clean(PlanSettings s) => s with
    {
        MonthlyPrice = Math.Clamp(Math.Round(s.MonthlyPrice, 2), 0.5m, 10000m),
        AnnualPrice = Math.Clamp(Math.Round(s.AnnualPrice, 2), 0.5m, 100000m),
        Free = CleanTier(s.Free, DefaultFree), Premium = CleanTier(s.Premium, DefaultPremium), ServerTencent = CleanTier(s.ServerTencent, DefaultServer),
        TencentMonthlyCapMinutes = Math.Clamp(s.TencentMonthlyCapMinutes, 0, 100_000_000),
        PriceAudio = Math.Clamp(s.PriceAudio, 0, 1000), PriceSD = Math.Clamp(s.PriceSD, 0, 1000), PriceHD = Math.Clamp(s.PriceHD, 0, 1000), PriceFHD = Math.Clamp(s.PriceFHD, 0, 1000),
        NativeMaxHeight = s.NativeMaxHeight is 1080 or 1440 or 2160 ? s.NativeMaxHeight : 1440,
        PriceCurrency = string.IsNullOrWhiteSpace(s.PriceCurrency) ? "USD" : s.PriceCurrency.Trim().ToUpperInvariant()[..Math.Min(3, s.PriceCurrency.Trim().Length)]
    };

    public PlanSettings Save(PlanSettings s)
    {
        s = Clean(s) with { Fps60 = true, Free720p60 = true };
        lock (_gate)
        {
            Directory.CreateDirectory("Data");
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(s, Json));
            File.Move(tmp, FilePath, overwrite: true);
            _v = s;
        }
        return s;
    }

    public static int QualityIndex(string? id) { var i = Array.IndexOf(Qualities, id ?? ""); return i < 0 ? 2 : i; }
}

/// <summary>v6.0: o que a pessoa pode fazer agora (plano dela + servidor com Tencent próprio).</summary>
public sealed record Entitlement(string Plan, bool Camera, bool Screen, string MaxQuality, bool WatchHQ, int MaxUploadMB,
    bool CanUseVyronTencent, bool Premium, DateTime? PremiumUntil, bool PlansOn, bool Themes = false, bool HideIp = false, int NativeMax = 1440)
{
    /// <param name="NativeMax">v6.58: limite (altura) da tela nativa quando o plano vai "até o máximo" (Premium ou planos desligados).</param>
    public object ToClient() => new { plan = Plan, camera = Camera, screen = Screen, maxQuality = MaxQuality, watchHQ = WatchHQ, maxUploadMB = MaxUploadMB, canUseVyronTencent = CanUseVyronTencent, premium = Premium, premiumUntil = PremiumUntil, plansOn = PlansOn, themes = Themes, hideIp = HideIp, nativeMax = NativeMax };

    /// <summary>v6.1: o que a pessoa pode enviar numa sala do Tencent (vai no PrivateMapKey).</summary>
    public uint TrtcPrivileges(bool ownTencent, bool afk)
    {
        uint p = TrtcPrivilege.Base;
        bool media = !afk && (ownTencent || CanUseVyronTencent);
        if (media && Camera) p |= TrtcPrivilege.SendVideo;
        if (media && Screen) p |= TrtcPrivilege.SendScreen;
        return p;
    }
}

/// <summary>
/// v6.0 — Decide o que cada pessoa pode (câmera, tela, qualidade, assistir em HD, tamanho de envio, usar o Tencent do VYRON).
///  • Planos desligados no painel: todo mundo como Premium (como era antes).
///  • Premium em dia: plano Premium.
///  • Sala de um servidor com Tencent próprio: o plano "servidor com Tencent" (o dono paga), somado ao da pessoa.
///  • Senão: Grátis.
/// </summary>
public sealed class Entitlements(AppDbContext db, PlanConfig plans, SiteConfig site, TrtcUsage trtc)
{
    static Tier Max(Tier a, Tier b) => new(a.Camera || b.Camera, a.Screen || b.Screen,
        PlanConfig.QualityIndex(a.MaxQuality) >= PlanConfig.QualityIndex(b.MaxQuality) ? a.MaxQuality : b.MaxQuality,
        a.WatchHQ || b.WatchHQ, a.MaxUploadMB == 0 || b.MaxUploadMB == 0 ? 0 : Math.Max(a.MaxUploadMB, b.MaxUploadMB),
        a.Themes, a.HideIp);   // v6.1: o visual é da pessoa — o plano do servidor não libera (v6.3: nem ocultar o IP)

    public static bool IsPremium(DateTime? until) => until != null && until > DateTime.UtcNow;

    public async Task<Entitlement> For(int userId, int? serverId = null)
    {
        var p = plans.Current;
        var until = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.PremiumUntil).FirstOrDefaultAsync();
        bool premium = IsPremium(until);
        Tier tier; string name;
        if (!p.PremiumEnabled) { tier = p.Premium!; name = "premium"; }
        else if (premium) { tier = p.Premium!; name = "premium"; }
        else { tier = p.Free!; name = "free"; }
        bool serverTencent = false;
        if (serverId is int sid && p.ServerTencentEnabled && await db.Servers.AsNoTracking().AnyAsync(s => s.Id == sid && s.TencentEnabled && s.TencentAppId != null))
        {
            serverTencent = true;
            tier = Max(tier, p.ServerTencent!);
            if (name == "free") name = "server";
        }
        bool canTencent = serverTencent || !p.PremiumEnabled || premium || p.FreeCanUseVyronTencent;
        if (canTencent && !serverTencent && await trtc.CapBlocksVideo()) canTencent = false;   // limite do mês do Tencent do VYRON
        return new Entitlement(name, tier.Camera, tier.Screen, tier.MaxQuality, tier.WatchHQ, tier.MaxUploadMB, canTencent, premium || !p.PremiumEnabled, until, p.PremiumEnabled, tier.Themes == true, tier.HideIp == true, p.NativeMaxHeight);
    }

    public async Task<int?> ServerOfChannel(int channelId) =>
        await db.Channels.AsNoTracking().Where(c => c.Id == channelId).Select(c => (int?)c.ServerId).FirstOrDefaultAsync();

    /// <summary>Limite de envio em bytes para a pessoa (o do plano, sem passar do teto do painel).</summary>
    public async Task<long> MaxUploadBytes(int userId, int? serverId = null)
    {
        var e = await For(userId, serverId);
        long global = site.MaxUploadBytes;
        return e.MaxUploadMB <= 0 ? global : Math.Min(global, e.MaxUploadMB * 1024L * 1024);
    }
}

/// <summary>
/// v6.0 — Salas de servidores com Tencent próprio: sempre no Tencent (com o SDKAppID do dono).
/// O VoiceModes consulta aqui; o VoiceController marca cada sala na hora de entrar.
/// </summary>
public static class TencentServers
{
    static readonly ConcurrentDictionary<int, int> ForcedChannels = new();   // canal → servidor

    public static bool IsForced(int channelId) => ForcedChannels.ContainsKey(channelId);
    /// <summary>v7.40: algum servidor usa Tencent próprio (a página do app precisa liberar os endereços do Tencent)</summary>
    public static bool Any => !ForcedChannels.IsEmpty;
    public static int? ServerOf(int channelId) => ForcedChannels.TryGetValue(channelId, out var s) ? s : null;
    public static void Mark(int channelId, int serverId) => ForcedChannels[channelId] = serverId;
    public static void Unmark(int channelId) => ForcedChannels.TryRemove(channelId, out _);

    /// <summary>Servidor ligou/desligou o Tencent próprio (ou a função foi desligada no painel): refaz a lista.</summary>
    public static async Task Refresh(AppDbContext db, bool featureOn)
    {
        ForcedChannels.Clear();
        if (!featureOn) return;
        var rows = await db.Channels.AsNoTracking()
            .Join(db.Servers.AsNoTracking().Where(s => s.TencentEnabled && s.TencentAppId != null), c => c.ServerId, s => s.Id, (c, s) => new { c.Id, c.ServerId, c.Type })
            .ToListAsync();
        foreach (var r in rows) if (string.Equals(r.Type, "Voice", StringComparison.OrdinalIgnoreCase)) ForcedChannels[r.Id] = r.ServerId;
    }
}

/// <summary>v6.0: SDKAppID e passe (UserSig) do Tencent para entrar numa sala: do dono (servidor com Tencent próprio) ou do VYRON.</summary>
public static class TrtcCreds
{
    /// <summary>v6.1: SDKAppID, UserSig e — com o controle avançado ligado — o PrivateMapKey (sala + o que pode enviar).</summary>
    public sealed record Pass(uint AppId, string Sig, bool Own, string? Key, bool Strict);

    public static async Task<(uint AppId, string Sig, bool Own)> For(AppDbContext db, SecretBox box, PlanConfig plans, TrtcUserSigService sig, IConfiguration cfg, int serverId, string identity)
    {
        var p = await For(db, box, plans, sig, cfg, serverId, identity, 0, TrtcPrivilege.All);
        return (p.AppId, p.Sig, p.Own);
    }

    public static async Task<Pass> For(AppDbContext db, SecretBox box, PlanConfig plans, TrtcUserSigService sig, IConfiguration cfg, int? serverId, string identity, uint roomId, uint privileges)
    {
        if (serverId is int sid && plans.Current.ServerTencentEnabled)
        {
            var s = await db.Servers.AsNoTracking().Where(x => x.Id == sid).Select(x => new { x.TencentEnabled, x.TencentAppId, x.TencentKeyEnc, x.TencentStrict }).FirstOrDefaultAsync();
            if (s != null && s.TencentEnabled && s.TencentAppId is long appId && box.Unprotect(s.TencentKeyEnc) is { Length: > 0 } key)
                return new((uint)appId, TrtcUserSigService.Generate(identity, appId, key), true,
                    s.TencentStrict && roomId > 0 ? TrtcUserSigService.PrivateMapKey(identity, appId, key, roomId, privileges) : null, s.TencentStrict);
        }
        var userSig = sig.Generate(identity);   // confere se o TRTC do VYRON está configurado
        long vyApp = cfg.GetValue<long>("TRTC:SdkAppId");
        bool strict = plans.Current.TrtcStrict;
        return new((uint)vyApp, userSig, false,
            strict && roomId > 0 ? TrtcUserSigService.PrivateMapKey(identity, vyApp, cfg["TRTC:SecretKey"]!.Trim(), roomId, privileges) : null, strict);
    }

    /// <summary>v6.1: o app sabe usar o PrivateMapKey (6.1+). Apps antigos entrariam sem ele e o Tencent recusaria.</summary>
    public static bool ClientKnowsKey(HttpRequest req)
    {
        var v = req.Headers["X-Vyron-Version"].ToString();
        return Version.TryParse(v.Split('+', '-')[0], out var have) && have >= new Version(6, 1);
    }

    public const string OldAppMessage = "Esta sala usa permissões protegidas no Tencent. Atualize o VYRON para a versão 6.1 ou mais nova para entrar (ícone de atualização no canto da janela ou reinicie o app).";
}
