using System.Collections.Concurrent;

namespace Vyron.Server.Hubs;

/// <summary>v3.0: quem está conectado em cada sala de voz (por conexão SignalR).</summary>
public sealed record VoiceMember(int ServerId, int ChannelId, int UserId, string Name, string AvatarUrl, bool Muted, bool Deafened, bool Video, bool Streaming,
    bool ServerMuted = false, bool ServerDeafened = false, bool Hot = false)   // v6.39: Hot = PC no limite (selo para quem assiste)
{
    /// <summary>v6.41: entrou pelo celular (📱 ao lado do nome na lista da sala).</summary>
    public bool Mobile { get; init; }
    /// <summary>v7.37: quando entrou na sala — a lista fica sempre nesta ordem (reconectar, trocar de aparelho da sala ou o servidor reiniciar não muda).</summary>
    public DateTime JoinedAt { get; init; }
    /// <summary>v7.37: a conexão caiu e a pessoa tem até 20 s para voltar (aparece apagada na lista).</summary>
    public bool Dropping { get; init; }
    /// <summary>v7.87: desde quando a sala tem gente (o primeiro entrou) — o cronômetro da sala. Some quando a sala esvazia.</summary>
    public DateTime RoomSince { get; init; }
}

public static class VoiceTracker
{
    static readonly ConcurrentDictionary<string, VoiceMember> ByConnection = new();

    public static VoiceMember? Get(string connectionId) => ByConnection.TryGetValue(connectionId, out var v) ? v : null;
    /// <summary>v7.87: início de cada sala com gente (cronômetro). Começa com o primeiro que entra; sai quando a sala esvazia
    /// (quem caiu e tem 20 s para voltar ainda conta). Depois de o servidor reiniciar, quem volta com o lugar guardado
    /// (JoinedAt antigo) traz o início de volta.</summary>
    static readonly ConcurrentDictionary<int, DateTime> RoomStart = new();
    public static DateTime? RoomSince(int channelId) => RoomStart.TryGetValue(channelId, out var t) ? t : null;
    static void ForgetIfEmpty(int channelId)
    {
        if (!ByConnection.Values.Any(v => v.ChannelId == channelId)) RoomStart.TryRemove(channelId, out _);
    }

    /// <summary>Grava a pessoa na sala e devolve o registro com o início da sala (RoomSince) — é ele que deve ser avisado.</summary>
    public static VoiceMember Set(string connectionId, VoiceMember m)
    {
        var since = RoomStart.GetOrAdd(m.ChannelId, _ => m.JoinedAt != default && m.JoinedAt < DateTime.UtcNow ? m.JoinedAt : DateTime.UtcNow);
        if (m.JoinedAt != default && m.JoinedAt < since) { RoomStart[m.ChannelId] = m.JoinedAt; since = m.JoinedAt; }
        m = m with { RoomSince = since };
        ByConnection.TryGetValue(connectionId, out var before);
        ByConnection[connectionId] = m;
        if (before != null && before.ChannelId != m.ChannelId) ForgetIfEmpty(before.ChannelId);
        // v5.2: desde quando está silenciado (mic ou fone) — para mandar para a sala Ausente
        if (m.Muted || m.Deafened) MutedSince.TryAdd(connectionId, DateTime.UtcNow); else MutedSince.TryRemove(connectionId, out _);
        return m;
    }
    public static VoiceMember? Remove(string connectionId)
    {
        MutedSince.TryRemove(connectionId, out _);
        if (!ByConnection.TryRemove(connectionId, out var v)) return null;
        ForgetIfEmpty(v.ChannelId);   // v7.87: sala vazia → o cronômetro some
        return v;
    }

    static readonly ConcurrentDictionary<string, DateTime> MutedSince = new();
    /// <summary>v5.2: (conexão, quem, desde quando silenciado) de todo mundo silenciado agora.</summary>
    public static List<(string ConnectionId, VoiceMember Member, DateTime Since)> Muted() =>
        MutedSince.Select(x => (x.Key, Get(x.Key), x.Value)).Where(x => x.Item2 != null).Select(x => (x.Key, x.Item2!, x.Value)).ToList();
    /// <summary>Entrou em outra sala: o tempo silenciado recomeça.</summary>
    public static void ResetMuted(string connectionId) { if (MutedSince.ContainsKey(connectionId)) MutedSince[connectionId] = DateTime.UtcNow; }

    /// <summary>Um registro por usuário e sala (várias conexões do mesmo usuário contam uma vez).</summary>
    /// v7.37: em ordem de entrada; se a pessoa tem uma conexão viva e uma caindo, vale a viva.
    public static List<VoiceMember> InServer(int serverId) =>
        ByConnection.Values.Where(v => v.ServerId == serverId).GroupBy(v => (v.ChannelId, v.UserId))
            .Select(g => g.OrderBy(v => v.Dropping).First() with { JoinedAt = g.Min(v => v.JoinedAt), RoomSince = RoomSince(g.Key.ChannelId) ?? g.Min(v => v.RoomSince) })
            .OrderBy(v => v.JoinedAt).ThenBy(v => v.UserId).ToList();

    /// <summary>v7.37: desde quando a pessoa está nesta sala (por qualquer conexão, inclusive uma que caiu e espera voltar).</summary>
    public static DateTime? JoinedSince(int userId, int channelId)
    {
        var t = ByConnection.Values.Where(v => v.UserId == userId && v.ChannelId == channelId && v.JoinedAt != default).Select(v => v.JoinedAt).DefaultIfEmpty().Min();
        return t == default ? null : t;
    }

    /// <summary>v5.0: alguém na sala está com câmera ou transmitindo a tela?</summary>
    public static bool ChannelHasVideo(int channelId) => ByConnection.Values.Any(v => v.ChannelId == channelId && (v.Video || v.Streaming));
    public static int ChannelCount(int channelId) => ByConnection.Values.Where(v => v.ChannelId == channelId).Select(v => v.UserId).Distinct().Count();

    /// <summary>v5.4: conexões de quem está numa sala.</summary>
    public static List<string> ConnectionsIn(int channelId) => ByConnection.Where(x => x.Value.ChannelId == channelId).Select(x => x.Key).ToList();

    /// <summary>v5.6: salas com gente agora (para o painel de diagnóstico).</summary>
    public static List<(int ChannelId, int Users, bool Video)> Channels() =>
        ByConnection.Values.GroupBy(v => v.ChannelId).Select(g => (g.Key, g.Select(v => v.UserId).Distinct().Count(), g.Any(v => v.Video || v.Streaming))).ToList();

    public static bool UserStillIn(int userId, int channelId) => ByConnection.Values.Any(v => v.UserId == userId && v.ChannelId == channelId);

    public static List<(string ConnectionId, VoiceMember Member)> ConnectionsOf(int userId) =>
        ByConnection.Where(x => x.Value.UserId == userId).Select(x => (x.Key, x.Value)).ToList();

    /// <summary>v5.9.2: um registro por pessoa em sala (para guardar no reinício).</summary>
    public static List<VoiceMember> All() => ByConnection.Values.GroupBy(v => v.UserId).Select(g => g.Last()).ToList();
    public static List<((int ServerId, int UserId) Key, (bool Mute, bool Deaf) Value)> ModerationList() => Moderation.Select(x => (x.Key, x.Value)).ToList();

    // v3.1: "silenciado/ensurdecido no servidor" vale para a pessoa no servidor inteiro até um moderador remover
    static readonly ConcurrentDictionary<(int ServerId, int UserId), (bool Mute, bool Deaf)> Moderation = new();
    public static (bool Mute, bool Deaf) GetModeration(int serverId, int userId) => Moderation.TryGetValue((serverId, userId), out var m) ? m : (false, false);
    public static void SetModeration(int serverId, int userId, bool mute, bool deaf)
    {
        if (!mute && !deaf) Moderation.TryRemove((serverId, userId), out _);
        else Moderation[(serverId, userId)] = (mute, deaf);
    }
}
