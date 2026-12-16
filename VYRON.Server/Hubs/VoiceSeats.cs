using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Services;

namespace Vyron.Server.Hubs;

/// <summary>
/// v5.9.2 — Compatibilidade entre versões nas salas de voz: ninguém fica "invisível".
/// Apps mais antigos não avisam de novo em que sala estão quando o tempo real reconecta (queda de internet ou
/// servidor atualizado/reiniciado). Antes, eles sumiam da lista da sala para todo mundo (e o servidor de mídia
/// ainda os tirava depois de 2 min). Agora o servidor devolve o lugar deles na sala sozinho:
///  • servidor reiniciado: quem estava em sala volta para ela ao reconectar (estado guardado em Data/voice-state.json);
///  • pessoa conectada no áudio de uma sala sem estar na lista: ganha o lugar de volta (se ainda tem acesso).
/// Também sabe quem é a versão web e quem é o app (e de que versão), para as conferências do <see cref="VoiceSync"/>.
/// </summary>
public static class VoiceSeats
{
    public sealed record ClientInfo(bool Web, Version? Version, bool Mobile = false)   // v6.41: Mobile = navegador de celular/tablet
    {
        /// <summary>v7.81: "windows", "android", "web-celular", "web" ou "app" (outro sistema) — painel "Online agora".</summary>
        public string Platform { get; init; } = "";
        public string VersionText { get; init; } = "";
        public DateTime Since { get; init; } = DateTime.UtcNow;
    }

    /// <summary>A partir desta versão o app volta sozinho para a sala ao reconectar e informa a versão no tempo real.</summary>
    public static readonly Version SelfRejoins = new(5, 9, 2);

    static readonly ConcurrentDictionary<string, ClientInfo> Clients = new();
    static readonly ConcurrentDictionary<int, VoiceMember> Restorable = new();
    static readonly ConcurrentDictionary<string, byte> RestoredSeats = new();   // lugar devolvido sem prova de que a pessoa ainda está no áudio
    static DateTime _restoreUntil = DateTime.MinValue;
    static IServiceProvider? _services;

    public static void Init(IServiceProvider services) => _services = services;

    // ── quem é cada conexão ────────────────────────────────────
    public static void Register(string connectionId, HttpContext? http)
    {
        string v = http?.Request.Headers["X-Vyron-Version"].ToString() ?? "";
        if (v.Length == 0) v = http?.Request.Query["v"].ToString() ?? "";
        bool web = v.EndsWith("-web", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(http?.Request.Query["client"].ToString(), "web", StringComparison.OrdinalIgnoreCase);
        Version.TryParse(v.Split('+', '-')[0], out var ver);
        // v6.41: celular = a versão web aberta num navegador de celular/tablet (o app para Windows nunca é)
        var ua = http?.Request.Headers.UserAgent.ToString() ?? "";
        bool mobile = web && System.Text.RegularExpressions.Regex.IsMatch(ua, "Android|iPhone|iPad|iPod|Mobile|Windows Phone", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        // v7.81: plataforma para o painel (o app Android abre a página com "VYRON-Android/x.yy" no fim do navegador)
        string platform = ua.Contains("VYRON-Android/", StringComparison.Ordinal) ? "android"
            : web ? (mobile ? "web-celular" : "web")
            : System.Text.RegularExpressions.Regex.IsMatch(ua, "Linux|Mac ?OS|Darwin", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ? "app" : "windows";
        Clients[connectionId] = new ClientInfo(web, ver, mobile) { Platform = platform, VersionText = v.Length > 24 ? v[..24] : v, Since = DateTime.UtcNow };
    }

    public static void Forget(string connectionId) { Clients.TryRemove(connectionId, out _); RestoredSeats.TryRemove(connectionId, out _); }

    /// <summary>O app avisou a sala sozinho (VoiceJoin): o lugar é de verdade.</summary>
    public static void Confirmed(string connectionId) => RestoredSeats.TryRemove(connectionId, out _);
    /// <summary>Lugar devolvido depois do reinício que ainda não foi confirmado pelo app nem visto no áudio.</summary>
    public static bool IsUnconfirmedRestore(string connectionId) => RestoredSeats.ContainsKey(connectionId);
    public static ClientInfo? Info(string connectionId) => Clients.TryGetValue(connectionId, out var c) ? c : null;
    /// <summary>v7.81: todas as conexões conhecidas (painel "Online agora").</summary>
    public static Dictionary<string, ClientInfo> Snapshot() => new(Clients);
    public static bool IsMobile(string connectionId) => Info(connectionId)?.Mobile == true;   // v6.41
    public static bool IsWeb(string connectionId) => Info(connectionId)?.Web == true;

    /// <summary>Conexão de um app que volta sozinho para a sala (web ou app 5.9.2+).</summary>
    static bool RejoinsByItself(string connectionId) =>
        Info(connectionId) is ClientInfo c && (c.Web || (c.Version != null && c.Version >= SelfRejoins));

    /// <summary>Versões em uso agora (para o painel de diagnóstico).</summary>
    public static Dictionary<string, int> VersionsInUse() =>
        Clients.Values.GroupBy(c => c.Web ? "web" : c.Version?.ToString(3) ?? "antigo (sem versão)")
            .ToDictionary(g => g.Key, g => g.Count());

    // ── reinício do servidor ───────────────────────────────────
    /// <summary>Quem estava em sala antes do reinício (vale por alguns minutos).</summary>
    public static void SetRestorable(IEnumerable<VoiceMember> members, TimeSpan window)
    {
        foreach (var m in members) Restorable[m.UserId] = m;
        _restoreUntil = DateTime.UtcNow + window;
    }

    /// <summary>Nova conexão: se a pessoa estava numa sala antes do reinício e o app dela não volta sozinho, devolve o lugar.</summary>
    public static async Task OnConnected(string connectionId, int userId)
    {
        if (DateTime.UtcNow > _restoreUntil) { if (!Restorable.IsEmpty) Restorable.Clear(); return; }
        if (!Restorable.TryGetValue(userId, out var prev)) return;
        if (RejoinsByItself(connectionId)) { Restorable.TryRemove(userId, out _); return; }   // o app avisa sozinho
        if (await Seat(connectionId, userId, prev.ChannelId, prev)) { Restorable.TryRemove(userId, out _); RestoredSeats[connectionId] = 1; }
    }

    /// <summary>
    /// A pessoa está conectada no áudio da sala mas não aparece na lista: devolve o lugar usando uma conexão
    /// aberta dela (de preferência a do app). false = não tem conexão aberta, já está em outra sala ou perdeu o acesso.
    /// </summary>
    public static async Task<bool> TryReseat(int userId, int channelId)
    {
        if (VoiceTracker.ConnectionsOf(userId).Count > 0) return false;
        var conns = ChatHub.ConnectionIds(userId);
        if (conns.Count == 0) return false;
        var conn = conns.FirstOrDefault(c => !IsWeb(c)) ?? conns[0];
        Restorable.TryGetValue(userId, out var prev);
        return await Seat(conn, userId, channelId, prev?.ChannelId == channelId ? prev : null);
    }

    static async Task<bool> Seat(string connectionId, int userId, int channelId, VoiceMember? previous)
    {
        if (_services == null || VoiceTracker.ConnectionsOf(userId).Count > 0) return false;
        try
        {
            using var scope = _services.CreateScope();
            var sp = scope.ServiceProvider;
            var db = sp.GetRequiredService<AppDbContext>();
            var perms = sp.GetRequiredService<ServerPermissionService>();
            var hub = sp.GetRequiredService<IHubContext<ChatHub>>();
            var ch = await db.Channels.AsNoTracking().FirstOrDefaultAsync(x => x.Id == channelId);
            if (ch == null || !string.Equals(ch.Type, "Voice", StringComparison.OrdinalIgnoreCase)) return false;
            if (!await perms.CanAccessChannel(channelId, userId)) return false;
            var mod = VoiceTracker.GetModeration(ch.ServerId, userId);
            VoiceMember m;
            if (previous != null) m = previous with { ServerId = ch.ServerId, ChannelId = ch.Id, ServerMuted = mod.Mute, ServerDeafened = mod.Deaf, Dropping = false,
                JoinedAt = previous.JoinedAt == default ? DateTime.UtcNow : previous.JoinedAt };   // v7.37: mantém o lugar na lista depois do reinício
            else
            {
                var p = await db.UserProfiles.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId);
                var username = await db.Users.AsNoTracking().Where(x => x.Id == userId).Select(x => x.Username).FirstOrDefaultAsync() ?? "";
                m = new VoiceMember(ch.ServerId, ch.Id, userId, string.IsNullOrWhiteSpace(p?.DisplayName) ? username : p!.DisplayName, p?.AvatarUrl ?? "",
                    false, false, false, false, mod.Mute, mod.Deaf) { Mobile = IsMobile(connectionId), JoinedAt = DateTime.UtcNow };
            }
            if (VoiceTracker.ConnectionsOf(userId).Count > 0) return false;   // entrou sozinho enquanto isso
            m = VoiceTracker.Set(connectionId, m);   // v7.87: com o início da sala
            var audience = HotCache.OnlineOnly(await perms.ChannelAudience(channelId));
            await hub.Clients.Users(audience).SendAsync("VoiceStateChanged", m, true);
            foreach (var (sharer, names) in ScreenWatchers.InChannel(channelId)) await hub.Clients.Client(connectionId).SendAsync("ScreenViewers", channelId, sharer, names);
            return true;
        }
        catch (Exception ex) { ErrorSink.Capture(ex, "voz:lugar-devolvido", $"sala {channelId}", userId); return false; }
    }
}
