using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using Vyron.Server.Services;

namespace Vyron.Server.Hubs;

/// <summary>
/// v5.0 — Em que servidor cada sala de voz está rodando:
///  • "livekit" (padrão): só áudio, no servidor de mídia próprio — sem custo por minuto;
///  • "trtc": alguém ligou câmera ou tela → a sala inteira passa para o Tencent (vídeo).
/// Quando ninguém mais está com câmera/tela por 20 s, a sala volta sozinha para só áudio.
/// Toda mudança é avisada a quem enxerga o canal ("VoiceModeChanged"); quem está na sala reconecta (1–2 s).
/// </summary>
public static class VoiceModes
{
    public const string Audio = "livekit", Video = "trtc";
    static readonly ConcurrentDictionary<int, string> Modes = new();
    static readonly ConcurrentDictionary<int, CancellationTokenSource> BackTimers = new();
    static readonly ConcurrentDictionary<int, byte> Legacy = new();   // tem app antigo (v4.x, só Tencent) na sala
    static readonly ConcurrentDictionary<int, byte> Capacity = new(); // v6.5: abriu no Tencent porque as VPS de voz estavam cheias (Premium)
    // v5.6: gente cuja internet não conecta no servidor de mídia próprio (UDP/portas bloqueadas): a sala fica no Tencent enquanto ela estiver
    static readonly ConcurrentDictionary<int, ConcurrentDictionary<int, DateTime>> NetPins = new();
    static IServiceProvider? _services;

    public static void Init(IServiceProvider services) => _services = services;

    /// <summary>v5.10: onde rodam as salas, escolhido no painel de administração (auto / tencent / own).</summary>
    public static string Policy => (_services?.GetService(typeof(SiteConfig)) as SiteConfig)?.VoiceBackend ?? SiteConfig.VoiceAuto;

    public static string Get(int channelId, bool liveKitEnabled) =>
        TencentServers.IsForced(channelId) || !liveKitEnabled || Policy == SiteConfig.VoiceTencent ? Video
        : Modes.TryGetValue(channelId, out var m) ? m : Audio; // v6.0: servidor com Tencent próprio → sempre Tencent

    /// <summary>
    /// v5.10: o administrador mudou onde as salas rodam. Salas com gente agora:
    ///  • só Tencent → todas passam para o Tencent;
    ///  • automático → salas com câmera/tela continuam no Tencent, as outras voltam para o servidor próprio;
    ///  • tudo no próprio → as salas no Tencent voltam quando ninguém mais estiver com câmera/tela (sem cortar quem transmite).
    /// </summary>
    public static async Task PolicyChanged()
    {
        if (_services == null) return;
        var policy = Policy;
        foreach (var (ch, _, video) in VoiceTracker.Channels())
        {
            if (policy == SiteConfig.VoiceTencent) { await Notify(ch, Video); continue; }
            if (policy == SiteConfig.VoiceAuto && video) { Modes[ch] = Video; await Notify(ch, Video); continue; }
            if (Modes.TryGetValue(ch, out var m) && m == Video) { ScheduleBackToAudio(ch); await Notify(ch, Video); }
            else await Notify(ch, Audio);
        }
    }

    static async Task Notify(int channelId, string mode)
    {
        using var scope = _services!.CreateScope();
        var perms = scope.ServiceProvider.GetRequiredService<ServerPermissionService>();
        var hub = scope.ServiceProvider.GetRequiredService<IHubContext<ChatHub>>();
        var audience = (await perms.ChannelAudience(channelId)).Select(x => x.ToString()).ToList();
        await hub.Clients.Users(audience).SendAsync("VoiceModeChanged", channelId, mode);
    }

    /// <summary>Muda o modo e avisa quem enxerga o canal.</summary>
    public static async Task Set(int channelId, string mode)
    {
        if (mode == Video && !CanUseVyronTencent(channelId)) return;   // v7.37: Tencent do VYRON fora da reserva (painel)
        var old = Modes.TryGetValue(channelId, out var m) ? m : Audio;
        if (mode == Audio) Modes.TryRemove(channelId, out _); else Modes[channelId] = mode;
        if (old == mode || _services == null) return;
        using var scope = _services.CreateScope();
        var perms = scope.ServiceProvider.GetRequiredService<ServerPermissionService>();
        var hub = scope.ServiceProvider.GetRequiredService<IHubContext<ChatHub>>();
        var audience = (await perms.ChannelAudience(channelId)).Select(x => x.ToString()).ToList();
        await hub.Clients.Users(audience).SendAsync("VoiceModeChanged", channelId, mode);
    }

    /// <summary>
    /// Alguém entrou com um app antigo (só conhece o Tencent): a sala fica no modo vídeo até esvaziar,
    /// para todo mundo se ouvir. Quem tem a v5 reconecta sozinho.
    /// </summary>
    public static async Task PinLegacy(int channelId)
    {
        if (!CanUseVyronTencent(channelId)) return;   // v7.37
        Legacy[channelId] = 1;
        if (BackTimers.TryRemove(channelId, out var t)) t.Cancel();
        await Set(channelId, Video);
    }

    /// <summary>
    /// v5.6: o app de alguém não conseguiu entrar no servidor de mídia próprio (internet com portas bloqueadas, por exemplo).
    /// A sala inteira passa para o Tencent (que funciona até pela porta 443) e fica lá enquanto essa pessoa estiver na sala.
    /// Assim todo mundo continua se ouvindo, em vez de a pessoa cair da sala.
    /// </summary>
    public static async Task PinNetwork(int channelId, int userId)
    {
        if (!CanUseVyronTencent(channelId)) return;   // v7.37: a pessoa tenta de novo nas VPS (o app reconecta sozinho)
        NetPins.GetOrAdd(channelId, _ => new())[userId] = DateTime.UtcNow;
        if (BackTimers.TryRemove(channelId, out var t)) t.Cancel();
        await Set(channelId, Video);
    }

    /// <summary>
    /// v6.5: um Premium abriu a sala quando todas as VPS de voz estavam cheias → a sala abre no Tencent do VYRON.
    /// Ela tenta voltar para só áudio de vez em quando (a cada 1 min), quando alguma VPS tiver lugar para a sala inteira.
    /// </summary>
    /// <summary>v7.37: a sala pode ir para o Tencent? Sempre que o painel liga a reserva, ou o servidor usa o Tencent próprio do dono.</summary>
    public static bool CanUseVyronTencent(int channelId) => Features.TencentFallbackOn || TencentServers.IsForced(channelId) || Policy == SiteConfig.VoiceTencent;

    /// <summary>v7.37: o painel desligou a reserva → salas que estavam no Tencent do VYRON voltam para as VPS em instantes.</summary>
    public static void ReleaseVyronTencent()
    {
        foreach (var ch in Modes.Where(x => x.Value == Video).Select(x => x.Key).ToList())
        {
            if (TencentServers.IsForced(ch)) continue;
            Legacy.TryRemove(ch, out _); NetPins.TryRemove(ch, out _); Capacity.TryRemove(ch, out _);
            ScheduleBackToAudio(ch, 5);
        }
    }

    public static async Task PinCapacity(int channelId)
    {
        if (!CanUseVyronTencent(channelId)) return;   // v7.37
        Capacity[channelId] = 1;
        await Set(channelId, Video);
        ScheduleBackToAudio(channelId, 60);
    }

    /// <summary>A pessoa que segurava a sala no Tencent saiu: a sala pode voltar para só áudio.</summary>
    public static void UnpinUser(int channelId, int userId)
    {
        if (!NetPins.TryGetValue(channelId, out var set) || !set.TryRemove(userId, out _)) return;
        if (set.IsEmpty) NetPins.TryRemove(new KeyValuePair<int, ConcurrentDictionary<int, DateTime>>(channelId, set));
        ScheduleBackToAudio(channelId);
    }

    /// <summary>Alguém na sala precisa do Tencent por causa da rede? (limpa quem já saiu)</summary>
    static bool HasNetPins(int channelId)
    {
        if (!NetPins.TryGetValue(channelId, out var set)) return false;
        foreach (var uid in set.Keys) if (!VoiceTracker.UserStillIn(uid, channelId)) set.TryRemove(uid, out _);
        return !set.IsEmpty;
    }

    // ── v5.9.2: o estado sobrevive a reinícios do servidor (atualização) ──
    public sealed record State(Dictionary<int, string> Modes, List<int> Legacy, Dictionary<int, List<int>> NetPins, List<int>? Capacity = null);

    public static State Export() => new(
        new Dictionary<int, string>(Modes),
        Legacy.Keys.ToList(),
        NetPins.ToDictionary(x => x.Key, x => x.Value.Keys.ToList()),
        Capacity.Keys.ToList());

    /// <summary>Volta o modo das salas como estava antes do reinício (sem avisar ninguém: os apps já estão nesse modo).</summary>
    public static void Import(State s)
    {
        foreach (var (ch, mode) in s.Modes ?? new()) if (mode == Video) Modes[ch] = mode;
        foreach (var ch in s.Legacy ?? new()) Legacy[ch] = 1;
        foreach (var ch in s.Capacity ?? new()) Capacity[ch] = 1;
        foreach (var (ch, users) in s.NetPins ?? new())
        {
            var set = NetPins.GetOrAdd(ch, _ => new());
            foreach (var u in users) set[u] = DateTime.UtcNow;
        }
    }

    /// <summary>Salas no modo vídeo agora.</summary>
    public static List<int> VideoChannels() => Modes.Where(x => x.Value == Video).Select(x => x.Key).ToList();

    /// <summary>Por que a sala está presa no modo vídeo (para o painel de diagnóstico).</summary>
    public static string? PinReason(int channelId)
    {
        if (Legacy.ContainsKey(channelId)) return "app antigo na sala";
        if (HasNetPins(channelId) && NetPins.TryGetValue(channelId, out var set)) return $"{set.Count} pessoa(s) sem o servidor de mídia próprio (rede bloqueada ou app antigo)";
        if (Capacity.ContainsKey(channelId)) return "servidores de voz cheios quando a sala abriu (Premium no Tencent)";
        return null;
    }

    /// <summary>Sala vazia volta ao padrão (só áudio) sem avisar ninguém.</summary>
    public static void Reset(int channelId)
    {
        Modes.TryRemove(channelId, out _);
        Legacy.TryRemove(channelId, out _);
        NetPins.TryRemove(channelId, out _);
        Capacity.TryRemove(channelId, out _);
        if (BackTimers.TryRemove(channelId, out var t)) t.Cancel();
        (_services?.GetService(typeof(LiveKitService)) as LiveKitService)?.Release(channelId);   // v6.5: sala vazia escolhe a VPS de novo
    }

    /// <summary>Sala em modo vídeo sem câmera/tela ligada → volta para só áudio em 20 s (se continuar assim).</summary>
    public static void ScheduleBackToAudio(int channelId, int seconds = 20)
    {
        if (!Modes.TryGetValue(channelId, out var m) || m != Video || Legacy.ContainsKey(channelId) || HasNetPins(channelId)) return;
        if (VoiceTracker.ChannelHasVideo(channelId) && Features.TencentFallbackOn)   // v7.37: sem reserva, volta mesmo com câmera/tela (elas rodam nas VPS)
        {
            if (BackTimers.TryRemove(channelId, out var running)) running.Cancel();
            return;
        }
        if (BackTimers.ContainsKey(channelId)) return;   // já contando
        var cts = new CancellationTokenSource();
        if (!BackTimers.TryAdd(channelId, cts)) return;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(seconds), cts.Token);
                BackTimers.TryRemove(new KeyValuePair<int, CancellationTokenSource>(channelId, cts));
                if (Legacy.ContainsKey(channelId) || HasNetPins(channelId)) return;
                if ((!VoiceTracker.ChannelHasVideo(channelId) || !Features.TencentFallbackOn) && VoiceTracker.ChannelCount(channelId) > 0)
                {
                    // v6.5: só volta se alguma VPS de voz tiver lugar para a sala inteira (já reserva); senão tenta de novo em 1 min
                    var lk = _services?.GetService(typeof(LiveKitService)) as LiveKitService;
                    if (lk != null && lk.Enabled && !await lk.PlaceGroup(channelId)) { ScheduleBackToAudio(channelId, 60); return; }
                    Capacity.TryRemove(channelId, out _);
                    await Set(channelId, Audio);
                }
                else if (VoiceTracker.ChannelCount(channelId) == 0) Reset(channelId);
            }
            catch (TaskCanceledException) { }
            catch { BackTimers.TryRemove(new KeyValuePair<int, CancellationTokenSource>(channelId, cts)); }
        });
    }
}
