using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;

namespace Vyron.Server.Services;

/// <summary>
/// v7.40 — dados que mudam pouco guardados na memória, para o envio de mensagem, a voz e a presença não irem ao banco toda hora:
///  • canal → servidor, nome, tipo e se é privado;
///  • nome do servidor;
///  • quem pode ver cada canal (texto e voz) — antes recalculado no banco a CADA entrada/saída/mudo na voz e a cada mensagem;
///  • nome, foto e itens de quem escreve (o cabeçalho de cada mensagem).
/// Tudo amarrado à versão do <see cref="PermCache"/>: mudou membro, cargo, canal, acesso, banimento ou servidor → nada antigo
/// vale mais (na hora, para todos). Além disso cada item tem prazo curto, por segurança.
/// </summary>
public static class HotCache
{
    public sealed record ChannelInfo(int Id, int ServerId, string Name, string Type, bool IsPrivate);
    public sealed record AuthorRow(string Username, string Display, string Avatar, string? Frame, string? Name, string? Badge, string? Bubble);

    static readonly ConcurrentDictionary<int, (ChannelInfo? Info, long V, DateTime At)> Channels = new();
    static readonly ConcurrentDictionary<int, (string Name, long V, DateTime At)> ServerNames = new();
    static readonly ConcurrentDictionary<int, (int[] Ids, long V, DateTime At)> Audiences = new();
    static readonly ConcurrentDictionary<int, (AuthorRow Row, DateTime At)> Authors = new();
    static readonly TimeSpan ChannelTtl = TimeSpan.FromMinutes(5), AudienceTtl = TimeSpan.FromSeconds(60), AuthorTtl = TimeSpan.FromSeconds(60);
    const int MaxItems = 50_000;

    static long _hits, _misses;
    public static (long Hits, long Misses, int Channels, int Audiences, int Authors) Stats =>
        (Interlocked.Read(ref _hits), Interlocked.Read(ref _misses), Channels.Count, Audiences.Count, Authors.Count);
    static void Hit() => Interlocked.Increment(ref _hits);
    static void Miss() => Interlocked.Increment(ref _misses);

    public static async Task<ChannelInfo?> Channel(AppDbContext db, int channelId)
    {
        if (Channels.TryGetValue(channelId, out var e) && e.V == PermCache.Version && DateTime.UtcNow - e.At < ChannelTtl) { Hit(); return e.Info; }
        Miss();
        var v = PermCache.Version;
        var info = await db.Channels.AsNoTracking().Where(c => c.Id == channelId)
            .Select(c => new ChannelInfo(c.Id, c.ServerId, c.Name, c.Type, c.IsPrivate)).FirstOrDefaultAsync();
        if (Channels.Count > MaxItems) Channels.Clear();
        Channels[channelId] = (info, v, DateTime.UtcNow);
        return info;
    }

    public static async Task<int?> ServerOf(AppDbContext db, int channelId) => (await Channel(db, channelId))?.ServerId;

    public static async Task<string> ServerName(AppDbContext db, int serverId)
    {
        if (ServerNames.TryGetValue(serverId, out var e) && e.V == PermCache.Version && DateTime.UtcNow - e.At < ChannelTtl) { Hit(); return e.Name; }
        Miss();
        var v = PermCache.Version;
        var name = await db.Servers.AsNoTracking().Where(x => x.Id == serverId).Select(x => x.Name).FirstOrDefaultAsync() ?? "";
        if (ServerNames.Count > MaxItems) ServerNames.Clear();
        ServerNames[serverId] = (name, v, DateTime.UtcNow);
        return name;
    }

    /// <summary>Quem pode ver o canal. <paramref name="load"/> faz a conta no banco quando não há nada guardado (ou mudou algo).</summary>
    public static async Task<List<int>> Audience(int channelId, Func<Task<List<int>>> load)
    {
        if (Audiences.TryGetValue(channelId, out var e) && e.V == PermCache.Version && DateTime.UtcNow - e.At < AudienceTtl) { Hit(); return new List<int>(e.Ids); }
        Miss();
        var v = PermCache.Version;   // lida ANTES da consulta: mudança no meio do caminho = o que foi lido não fica valendo
        var ids = await load();
        if (Audiences.Count > 5_000) Audiences.Clear();
        Audiences[channelId] = (ids.ToArray(), v, DateTime.UtcNow);
        return ids;
    }

    /// <summary>Cabeçalho das mensagens (nome, foto, itens): o que não estiver guardado vem numa consulta só.</summary>
    public static async Task<Dictionary<int, AuthorRow>> AuthorRows(AppDbContext db, IReadOnlyCollection<int> ids)
    {
        var map = new Dictionary<int, AuthorRow>();
        var missing = new List<int>();
        var now = DateTime.UtcNow;
        foreach (var id in ids)
        {
            if (Authors.TryGetValue(id, out var e) && now - e.At < AuthorTtl) { map[id] = e.Row; Hit(); }
            else missing.Add(id);
        }
        if (missing.Count == 0) return map;
        Miss();
        var rows = await (from u in db.Users.AsNoTracking() where missing.Contains(u.Id)
                          join p in db.UserProfiles.AsNoTracking() on u.Id equals p.UserId into pp
                          from p in pp.DefaultIfEmpty()
                          select new { u.Id, u.Username, Display = p == null ? null : p.DisplayName, Avatar = p == null ? null : p.AvatarUrl,
                              F = p == null ? null : p.EquipFrame, N = p == null ? null : p.EquipName, B = p == null ? null : p.EquipBadge, Bu = p == null ? null : p.EquipBubble }).ToListAsync();
        if (Authors.Count > MaxItems) Authors.Clear();
        foreach (var r in rows)
        {
            var row = new AuthorRow(r.Username, string.IsNullOrWhiteSpace(r.Display) ? r.Username : r.Display, r.Avatar ?? "", r.F, r.N, r.B, r.Bu);
            map[r.Id] = row; Authors[r.Id] = (row, now);
        }
        return map;
    }

    /// <summary>v7.40: antes de aceitar conexões (servidor reiniciando): canais e nomes dos servidores numa consulta cada,
    /// para a volta de todo mundo não virar milhares de consultas iguais.</summary>
    public static async Task WarmAsync(AppDbContext db)
    {
        var v = PermCache.Version; var now = DateTime.UtcNow;
        foreach (var c in await db.Channels.AsNoTracking().Select(c => new ChannelInfo(c.Id, c.ServerId, c.Name, c.Type, c.IsPrivate)).Take(MaxItems).ToListAsync())
            Channels[c.Id] = (c, v, now);
        foreach (var s in await db.Servers.AsNoTracking().Select(s => new { s.Id, s.Name }).Take(MaxItems).ToListAsync())
            ServerNames[s.Id] = (s.Name, v, now);
    }

    /// <summary>Mudou o perfil, o nome ou os itens da pessoa: o cabeçalho das mensagens dela é lido de novo.</summary>
    public static void ForgetAuthor(int userId) => Authors.TryRemove(userId, out _);

    /// <summary>Só quem está conectado agora (o tempo real só entrega para conectados — a lista de milhares não precisa ir inteira).</summary>
    public static List<string> OnlineOnly(IEnumerable<int> ids) => ids.Where(Vyron.Server.Hubs.PresenceTracker.IsOnline).Select(i => i.ToString()).ToList();
}
