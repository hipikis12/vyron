using trtc;

namespace Vyron;

/// <summary>
/// v5.6 — Qualidades do compartilhamento de tela (salas com vídeo no Tencent e chamadas de DM).
/// Mais resolução/quadros = imagem melhor, mas gasta mais internet de quem transmite e de quem assiste.
/// No Tencent, 1080p é cobrado na faixa "Full HD" (mais cara que a de 720p).
/// </summary>
internal sealed record ScreenQuality(string Id, string Label, string Hint, int Width, int Height, int Fps, int Kbps, int MinKbps, TRTCVideoResolution TrtcRes)
{
    // v6.20: limites de envio maiores (antes 1,2 / 1,5 / 2,5 / 3 / 4,5 / 4 / 7 Mbps): movimento de jogo sem borrão em internet boa.
    // É só o TETO: o WebRTC/Tencent baixa sozinho quando a internet de quem transmite não aguenta.
    public static readonly ScreenQuality[] All =
    {
        new("540p30",  "540p • 30 fps",   "Internet fraca: leve e fluido",            960,  540, 30, 1500,  300, TRTCVideoResolution.TRTCVideoResolution_960_540),
        new("720p15",  "720p • 15 fps",   "Textos e código (economiza internet)",     1280, 720, 15, 2000,  500, TRTCVideoResolution.TRTCVideoResolution_1280_720),
        new("720p30",  "720p • 30 fps",   "Padrão: bom para quase tudo",              1280, 720, 30, 3500,  800, TRTCVideoResolution.TRTCVideoResolution_1280_720),
        new("1080p15", "1080p • 15 fps",  "Tela nítida, pouco movimento",             1920, 1080, 15, 4000, 1000, TRTCVideoResolution.TRTCVideoResolution_1920_1080),
        new("1080p30", "1080p • 30 fps",  "Jogos e vídeos em Full HD (mais internet)", 1920, 1080, 30, 7000, 1500, TRTCVideoResolution.TRTCVideoResolution_1920_1080),
        // v6.9: 60 fps (Premium) — no fim da lista: o "até" do plano usa a ordem
        new("720p60",  "720p • 60 fps",   "Jogos rápidos bem fluidos",                1280, 720, 60, 6000, 1200, TRTCVideoResolution.TRTCVideoResolution_1280_720),
        new("1080p60", "1080p • 60 fps",  "Jogos em Full HD bem fluidos (internet muito boa)", 1920, 1080, 60, 11000, 2500, TRTCVideoResolution.TRTCVideoResolution_1920_1080),
    };

    public const string DefaultId = "720p30";

    public static ScreenQuality Get(string? id) => All.FirstOrDefault(q => q.Id == id) ?? All.First(q => q.Id == DefaultId);

    public static string Normalize(string? id) => Get(id).Id;

    /// <summary>Parâmetros do codificador do Tencent para a tela (fluxo secundário).</summary>
    public TRTCVideoEncParam TrtcParams() => new()
    {
        videoResolution = TrtcRes,
        resMode = TRTCVideoResolutionMode.TRTCVideoResolutionModeLandscape,
        videoFps = (uint)Fps,
        videoBitrate = (uint)Kbps,
        minVideoBitrate = (uint)MinKbps,
        enableAdjustRes = false,   // tela: nunca diminuir a resolução sozinho (o texto ficaria ilegível); perde quadros antes
    };

    /// <summary>
    /// v6.20 — no Tencent: 60 fps prefere fluidez (perde nitidez antes de travar); o resto prefere nitidez (texto legível).
    /// </summary>
    public TRTCNetworkQosParam TrtcQos() => new()
    {
        preference = Fps >= 60 ? TRTCVideoQosPreference.TRTCVideoQosPreferenceSmooth : TRTCVideoQosPreference.TRTCVideoQosPreferenceClear,
        controlMode = TRTCQosControlMode.TRTCQosControlModeServer,
    };

    /// <summary>Objeto enviado às páginas web (chamada de DM).</summary>
    public object ToPage() => new { id = Id, w = Width, h = Height, fps = Fps, kbps = Kbps };

    public static object PageList() => All.Select(q => new { id = q.Id, label = q.Label, hint = q.Hint }).ToArray();
}
