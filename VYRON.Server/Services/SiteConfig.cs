using System.Text.Json;

namespace Vyron.Server.Services;

/// <summary>
/// v5.10 — Configurações do site que o administrador muda pelo painel (/admin → Configurações), sem reiniciar:
///  • tamanho máximo dos arquivos enviados (anexos, imagens de perfil/servidor, emojis);
///  • onde rodam as salas de voz (automático, só Tencent, ou tudo no servidor próprio — áudio e vídeo).
/// Ficam em Data/site-settings.json. Sem o arquivo, valem os padrões (e o Storage:MaxUploadMB do appsettings).
/// </summary>
public sealed class SiteConfig
{
    public const string VoiceAuto = "auto", VoiceTencent = "tencent", VoiceOwn = "own";
    public const int MaxUploadLimitMB = 2000;   // o Caddy da instalação aceita até 2100 MB por envio

    /// <param name="CpuLimitPct">v5.11: CPU da VPS (%) a partir da qual o vídeo vai para o Tencent.</param>
    /// <param name="MemLimitPct">v5.11: memória (%) idem.</param>
    /// <param name="BandwidthLimitMbps">v5.11: banda contratada da VPS em Mbps (0 = não controlar).</param>
    /// <param name="BandwidthLimitPct">v5.11: % da banda a partir da qual conta como "perto do limite".</param>
    /// <param name="AutoFallback">v5.11: perto do limite → câmera e tela passam para o Tencent sozinhas.</param>
    /// <param name="PremiumReservePct">v6.5: parte de cada VPS de voz (pessoas, CPU e rede) guardada só para o Premium. O Grátis entra no que sobra.</param>
    public sealed record Values(int MaxUploadMB, int MaxImageMB, int MaxEmojiKB, string VoiceBackend,
        int CpuLimitPct = 85, int MemLimitPct = 90, int BandwidthLimitMbps = 0, int BandwidthLimitPct = 80, bool AutoFallback = true, int PremiumReservePct = 20);

    static string FilePath => Path.Combine("Data", "site-settings.json");
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    readonly object _gate = new();
    readonly ILogger<SiteConfig> _log;
    Values _v;

    public SiteConfig(IConfiguration cfg, ILogger<SiteConfig> log)
    {
        _log = log;
        int upload = cfg.GetValue<int?>("Storage:MaxUploadMB") ?? 500;
        _v = Clean(new Values(upload, 8, 512, VoiceAuto));
        try
        {
            if (File.Exists(FilePath))
            {
                var saved = JsonSerializer.Deserialize<Values>(File.ReadAllText(FilePath), Json);
                if (saved != null) _v = Clean(saved);
            }
        }
        catch (Exception ex) { log.LogWarning("Configurações do site ignoradas (arquivo inválido): {Error}", ex.Message); }
    }

    public Values Current { get { lock (_gate) return _v; } }
    public long MaxUploadBytes => Current.MaxUploadMB * 1024L * 1024;
    public long MaxImageBytes => Current.MaxImageMB * 1024L * 1024;
    public long MaxEmojiBytes => Current.MaxEmojiKB * 1024L;
    public string VoiceBackend => Current.VoiceBackend;
    /// <summary>Câmera e tela também no servidor próprio (sem passar a sala para o Tencent).</summary>
    public bool VideoOnOwnServer => Current.VoiceBackend == VoiceOwn;

    /// <summary>Corrige valores fora da faixa permitida.</summary>
    public static Values Clean(Values v) => new(
        Math.Clamp(v.MaxUploadMB, 1, MaxUploadLimitMB),
        Math.Clamp(v.MaxImageMB, 1, 50),
        Math.Clamp(v.MaxEmojiKB, 32, 4096),
        v.VoiceBackend is VoiceTencent or VoiceOwn ? v.VoiceBackend : VoiceAuto,
        v.CpuLimitPct <= 0 ? 85 : Math.Clamp(v.CpuLimitPct, 30, 100),
        v.MemLimitPct <= 0 ? 90 : Math.Clamp(v.MemLimitPct, 30, 100),
        Math.Clamp(v.BandwidthLimitMbps, 0, 100000),
        v.BandwidthLimitPct <= 0 ? 80 : Math.Clamp(v.BandwidthLimitPct, 30, 100),
        v.AutoFallback,
        Math.Clamp(v.PremiumReservePct, 0, 90));

    public Values Save(Values v, int byUserId)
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
        _log.LogInformation("Configurações do site alteradas pelo usuário {Uid}: {@Values}", byUserId, v);
        return v;
    }
}
