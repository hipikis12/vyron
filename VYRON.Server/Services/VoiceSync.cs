using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Vyron.Server.Hubs;

namespace Vyron.Server.Services;

/// <summary>
/// v5.9.2 — Mantém todo mundo da sala de voz na mesma sala, qualquer que seja a versão do app.
///
/// 1) Reinício do servidor (atualização): o modo de cada sala (só áudio ou vídeo) e quem estava nela ficam
///    guardados em Data/voice-state.json. Antes, o servidor "esquecia" que a sala estava no modo vídeo: quem
///    entrava depois ia para o servidor de mídia próprio e quem já estava continuava no Tencent — salas partidas.
/// 2) A cada 15 s confere, pelo servidor de mídia, se alguém ficou na sala errada:
///    • sala só de áudio e alguém da lista não está no áudio → avisa o app dele de novo do modo da sala;
///      se continuar fora (app antigo que só conhece o Tencent), a sala inteira vai para o Tencent enquanto ele estiver;
///    • sala em modo vídeo e alguém continua no áudio do servidor próprio → avisa de novo; se não sair, é desconectado
///      de lá (o app reconecta no modo certo);
///    • alguém conectado no áudio sem aparecer na lista → ganha o lugar na lista de volta.
/// </summary>
public sealed class VoiceSync(LiveKitService livekit, IServiceProvider services, IHostApplicationLifetime life, ILogger<VoiceSync> log) : BackgroundService
{
    static readonly TimeSpan Every = TimeSpan.FromSeconds(15), Settle = TimeSpan.FromSeconds(30), MaxAge = TimeSpan.FromMinutes(10);
    static string FilePath => Path.Combine("Data", "voice-state.json");
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    sealed record ModRow(int ServerId, int UserId, bool Mute, bool Deaf);
    sealed record Snapshot(DateTime SavedAt, VoiceModes.State Modes, List<VoiceMember> Members, List<ModRow> Moderation);

    readonly Dictionary<(int Ch, int Uid, string Kind), int> _strikes = new();
    readonly Dictionary<(int Ch, int Uid), DateTime> _firstSeen = new();
    readonly Dictionary<int, string> _lastMode = new();
    readonly DateTime _started = DateTime.UtcNow;
    bool _backCheckDone;

    public override Task StartAsync(CancellationToken ct)
    {
        Restore();   // antes de o servidor aceitar conexões
        life.ApplicationStopping.Register(Save);
        return base.StartAsync(ct);
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var _bg = Vyron.Server.Data.DbSetup.Background();   // v7.40: conexões do banco do grupo das tarefas de fundo
        while (!stop.IsCancellationRequested)
        {
            try { await Task.Delay(Every, stop); } catch (TaskCanceledException) { break; }
            Save();
            try
            {
                // passou o tempo dos apps reconectarem depois do reinício: sala em vídeo sem câmera/tela pode voltar para só áudio
                if (!_backCheckDone && DateTime.UtcNow - _started > TimeSpan.FromMinutes(3))
                {
                    _backCheckDone = true;
                    foreach (var ch in VoiceModes.VideoChannels())
                        if (VoiceTracker.ChannelCount(ch) == 0) VoiceModes.Reset(ch); else VoiceModes.ScheduleBackToAudio(ch);
                }
                if (livekit.Enabled && DateTime.UtcNow - _started > Settle) await Reconcile();
            }
            catch (Exception ex) { log.LogWarning("Sincronia das salas: {Error}", ex.Message); }
        }
    }

    // ── guardar / voltar ───────────────────────────────────────
    void Save()
    {
        try
        {
            var snap = new Snapshot(DateTime.UtcNow, VoiceModes.Export(), VoiceTracker.All(),
                VoiceTracker.ModerationList().Select(x => new ModRow(x.Key.ServerId, x.Key.UserId, x.Value.Mute, x.Value.Deaf)).ToList());
            Directory.CreateDirectory("Data");
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(snap, Json));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception ex) { log.LogWarning("Não foi possível guardar o estado das salas: {Error}", ex.Message); }
    }

    void Restore()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            var snap = JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(FilePath), Json);
            if (snap == null || DateTime.UtcNow - snap.SavedAt > MaxAge) return;   // muito velho: ninguém mais está nessas salas
            VoiceModes.Import(snap.Modes);
            foreach (var m in snap.Moderation ?? new()) VoiceTracker.SetModeration(m.ServerId, m.UserId, m.Mute, m.Deaf);
            VoiceSeats.SetRestorable(snap.Members ?? new(), TimeSpan.FromMinutes(3));
            log.LogInformation("Salas de voz restauradas depois do reinício: {Rooms} em modo vídeo, {People} pessoa(s) para voltar",
                snap.Modes.Modes.Count, snap.Members?.Count ?? 0);
        }
        catch (Exception ex) { log.LogWarning("Estado das salas ignorado: {Error}", ex.Message); }
    }

    // ── conferência com o servidor de mídia ────────────────────
    async Task Reconcile()
    {
        var now = DateTime.UtcNow;
        var rooms = (await livekit.ListRooms()).ToHashSet();
        var channels = VoiceTracker.Channels().Select(c => c.ChannelId).ToHashSet();
        foreach (var r in rooms) if (r.StartsWith("ch", StringComparison.Ordinal) && int.TryParse(r[2..], out var rid)) channels.Add(rid);
        var seenStrikes = new HashSet<(int, int, string)>();
        var seenMembers = new HashSet<(int, int)>();

        using var scope = services.CreateScope();
        var hub = scope.ServiceProvider.GetRequiredService<IHubContext<ChatHub>>();

        foreach (var ch in channels)
        {
            var mode = VoiceModes.Get(ch, true);
            if (_lastMode.TryGetValue(ch, out var was) && was != mode)
            {
                // a sala acabou de trocar de modo: todo mundo está reconectando — começa a contar de novo
                foreach (var k in _strikes.Keys.Where(x => x.Ch == ch).ToList()) _strikes.Remove(k);
                foreach (var k in _firstSeen.Keys.Where(x => x.Ch == ch).ToList()) _firstSeen[k] = now;
            }
            _lastMode[ch] = mode;

            var roomName = LiveKitService.RoomName(ch);
            var parts = rooms.Contains(roomName) ? await livekit.ListParticipants(roomName) : new();
            var inAudio = new Dictionary<int, (string Identity, DateTimeOffset JoinedAt)>();
            var natives = new List<(string Identity, DateTimeOffset JoinedAt)>();   // v6.44: tela nativa ("u12_ana.tela") não conta como voz
            foreach (var p in parts)
            {
                if (UserIdOf(p.Identity) is not int u) continue;
                if (LiveKitService.IsNativeScreen(p.Identity)) natives.Add(p);
                else if (LiveKitService.IsNativeViewer(p.Identity)) continue;   // v6.96: a página escondida da voz nativa não é a voz
                else inAudio[u] = p;
            }

            // gente da lista da sala (uma vez por pessoa)
            var members = VoiceTracker.ConnectionsIn(ch)
                .Select(c => (Conn: c, M: VoiceTracker.Get(c)))
                .Where(x => x.M != null)
                .GroupBy(x => x.M!.UserId)
                .ToList();

            if (mode == VoiceModes.Audio)
            {
                foreach (var g in members)
                {
                    int uid = g.Key; var key = (ch, uid); seenMembers.Add(key);
                    if (!_firstSeen.TryGetValue(key, out var since)) { _firstSeen[key] = now; continue; }
                    if (now - since < Settle) continue;
                    if (inAudio.ContainsKey(uid)) { foreach (var x in g) VoiceSeats.Confirmed(x.Conn); _strikes.Remove((ch, uid, "fora")); continue; }
                    // lugar devolvido depois do reinício, mas a pessoa não voltou para o áudio: saiu da sala enquanto o servidor reiniciava
                    if (g.All(x => VoiceSeats.IsUnconfirmedRestore(x.Conn)))
                    {
                        foreach (var x in g) { VoiceSeats.Confirmed(x.Conn); await VoiceRooms.LeaveAsync(x.Conn); }
                        continue;
                    }
                    if (g.All(x => VoiceSeats.IsWeb(x.Conn))) continue;            // a web cuida de si (não tem Tencent)
                    var live = ChatHub.ConnectionIds(uid);
                    if (live.Count == 0) continue;                                 // caiu: a saída atrasada resolve
                    var sk = (ch, uid, "fora"); seenStrikes.Add(sk);
                    int n = _strikes[sk] = _strikes.TryGetValue(sk, out var s) ? s + 1 : 1;
                    if (n < 3)
                    {
                        await hub.Clients.Clients(live).SendAsync("VoiceModeChanged", ch, VoiceModes.Audio);
                        continue;
                    }
                    _strikes.Remove(sk);
                    log.LogInformation("Compatibilidade: usuário {Uid} na sala {Ch} não está no servidor de mídia próprio (app antigo?) — sala vai para o Tencent", uid, ch);
                    ErrorSink.CaptureMessage("Compatibilidade", "voz:compat", $"Usuário {uid} ficou fora do áudio da sala {ch} (versão {VersionOf(live)}); " + (VoiceModes.CanUseVyronTencent(ch) ? "a sala passou para o Tencent para todos se ouvirem" : "sem Tencent de reserva: a sala continua nas VPS"));
                    await VoiceModes.PinNetwork(ch, uid);
                }
                // v7.75: tela nativa ("….tela") de quem não está mais na sala sai (ficava transmitindo para os outros)
                foreach (var p in natives)
                    if (DateTimeOffset.UtcNow - p.JoinedAt >= Settle && UserIdOf(p.Identity) is int nu && !VoiceTracker.UserStillIn(nu, ch)) await livekit.RemoveFrom(roomName, p.Identity);
                // no áudio sem estar na lista (app que não avisou a sala ao reconectar): devolve o lugar
                foreach (var (uid, p) in inAudio)
                {
                    if (DateTimeOffset.UtcNow - p.JoinedAt < TimeSpan.FromSeconds(20) || VoiceTracker.UserStillIn(uid, ch)) continue;
                    if (await VoiceSeats.TryReseat(uid, ch)) log.LogInformation("Compatibilidade: usuário {Uid} voltou para a lista da sala {Ch}", uid, ch);
                }
            }
            else
            {
                // v6.44: a sala foi para o Tencent — a tela nativa (que só existe no servidor próprio) sai
                foreach (var p in natives)
                    if (DateTimeOffset.UtcNow - p.JoinedAt >= Settle) await livekit.RemoveFrom(roomName, p.Identity);
                // modo vídeo: ninguém deveria estar no áudio do servidor próprio
                foreach (var (uid, p) in inAudio)
                {
                    if (DateTimeOffset.UtcNow - p.JoinedAt < Settle) continue;
                    var sk = (ch, uid, "audio"); seenStrikes.Add(sk);
                    int n = _strikes[sk] = _strikes.TryGetValue(sk, out var s) ? s + 1 : 1;
                    var live = ChatHub.ConnectionIds(uid);
                    if (n < 3)
                    {
                        if (live.Count > 0) await hub.Clients.Clients(live).SendAsync("VoiceModeChanged", ch, VoiceModes.Video);
                        continue;
                    }
                    _strikes.Remove(sk);
                    log.LogInformation("Compatibilidade: usuário {Uid} continuou no áudio próprio da sala {Ch} em modo vídeo — desconectando de lá", uid, ch);
                    await livekit.RemoveFrom(roomName, p.Identity);
                }
            }
        }
        foreach (var k in _strikes.Keys.Where(x => !seenStrikes.Contains(x)).ToList()) _strikes.Remove(k);
        foreach (var k in _firstSeen.Keys.Where(x => !seenMembers.Contains(x) && !VoiceTracker.UserStillIn(x.Uid, x.Ch)).ToList()) _firstSeen.Remove(k);
    }

    static string VersionOf(IReadOnlyList<string> conns) =>
        string.Join(", ", conns.Select(c => VoiceSeats.Info(c) is { } i ? (i.Web ? "web" : i.Version?.ToString(3) ?? "antiga") : "?").Distinct());

    /// <summary>"u12_ana" → 12.</summary>
    static int? UserIdOf(string identity)
    {
        var i = identity.IndexOf('_');
        return identity.StartsWith('u') && i > 1 && int.TryParse(identity[1..i], out var id) ? id : null;
    }
}
