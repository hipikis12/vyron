using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Vyron.Server.Models;

namespace Vyron.Server.Services;

/// <summary>
/// v6.18 — "Pode ver este canal?" guardado por alguns segundos. Mandar mensagem, digitar e abrir o histórico faziam de 2 a 4
/// consultas ao banco só para isso. Qualquer mudança em membros, cargos, canais, acessos ou banimentos (gravada pelo EF ou
/// pelas exclusões em lote) invalida TUDO na hora — a regra continua exatamente a mesma.
/// </summary>
public static class PermCache
{
    static long _version;
    static readonly ConcurrentDictionary<(int Channel, int User), (bool Ok, long Version, DateTime At)> Access = new();
    static readonly ConcurrentDictionary<int, (string Name, DateTime At)> Names = new();
    static readonly TimeSpan Ttl = TimeSpan.FromSeconds(20);

    public static long Version => Interlocked.Read(ref _version);

    /// <summary>Mudou alguma permissão: tudo que estava guardado deixa de valer.</summary>
    public static void Bump()
    {
        Interlocked.Increment(ref _version);
        if (Access.Count > 50_000) Access.Clear();
    }

    public static bool TryGet(int channelId, int userId, out bool ok)
    {
        ok = false;
        if (!Access.TryGetValue((channelId, userId), out var e)) return false;
        if (e.Version != Version || DateTime.UtcNow - e.At > Ttl) { Access.TryRemove((channelId, userId), out _); return false; }
        ok = e.Ok; return true;
    }

    /// <param name="version">a versão lida ANTES de consultar o banco (mudança no meio do caminho = não guarda nada velho)</param>
    public static void Set(int channelId, int userId, bool ok, long version)
    {
        if (Access.Count > 50_000) Access.Clear();
        Access[(channelId, userId)] = (ok, version, DateTime.UtcNow);
    }

    /// <summary>Nome mostrado no "fulano está digitando" (2 min; muda quando a pessoa edita o perfil).</summary>
    public static async Task<string> DisplayName(Vyron.Server.Data.AppDbContext db, int userId)
    {
        if (Names.TryGetValue(userId, out var n) && DateTime.UtcNow - n.At < TimeSpan.FromMinutes(2)) return n.Name;
        var name = await db.UserProfiles.AsNoTracking().Where(x => x.UserId == userId).Select(x => x.DisplayName).FirstOrDefaultAsync();
        if (string.IsNullOrWhiteSpace(name)) name = await db.Users.AsNoTracking().Where(x => x.Id == userId).Select(x => x.Username).FirstOrDefaultAsync() ?? "Alguém";
        if (Names.Count > 50_000) Names.Clear();
        Names[userId] = (name, DateTime.UtcNow);
        return name;
    }
    public static void ForgetName(int userId) => Names.TryRemove(userId, out _);
}

/// <summary>Gravou membro, cargo, canal, acesso a canal, banimento ou servidor → PermCache.Bump() (depois de gravar).</summary>
public sealed class PermCacheInterceptor : SaveChangesInterceptor
{
    public static readonly PermCacheInterceptor Instance = new();
    static readonly HashSet<Type> Watched = new() { typeof(ServerMember), typeof(MemberRole), typeof(ServerRole), typeof(Channel), typeof(ChannelAccess), typeof(ServerBan), typeof(ChatServer) };
    static readonly ConditionalWeakTableFlag Pending = new();

    static void Check(DbContext? ctx)
    {
        if (ctx == null) return;
        foreach (var e in ctx.ChangeTracker.Entries())
        {
            if (e.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) continue;
            if (e.Entity is UserProfile up) { PermCache.ForgetName(up.UserId); HotCache.ForgetAuthor(up.UserId); continue; }   // nome novo no "digitando" (v7.40: e no cabeçalho das mensagens)
            if (e.Entity is User uu) { HotCache.ForgetAuthor(uu.Id); continue; }   // v7.40: trocou o nome de usuário
            if (Watched.Contains(e.Entity.GetType())) Pending.Set(ctx);
        }
    }
    static void After(DbContext? ctx) { if (ctx != null && Pending.Take(ctx)) PermCache.Bump(); }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result) { Check(eventData.Context); return result; }
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    { Check(eventData.Context); return ValueTask.FromResult(result); }
    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result) { After(eventData.Context); return result; }
    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    { After(eventData.Context); return ValueTask.FromResult(result); }
    // falhou ao gravar: invalida mesmo assim (na dúvida, consulta de novo)
    public override void SaveChangesFailed(DbContextErrorEventData eventData) { if (eventData.Context != null && Pending.Take(eventData.Context)) PermCache.Bump(); }
    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    { SaveChangesFailed(eventData); return Task.CompletedTask; }

    /// <summary>Marca por contexto (sem segurar o contexto na memória).</summary>
    sealed class ConditionalWeakTableFlag
    {
        readonly System.Runtime.CompilerServices.ConditionalWeakTable<DbContext, object> _t = new();
        public void Set(DbContext c) => _t.AddOrUpdate(c, this);
        public bool Take(DbContext c) => _t.Remove(c);
    }
}
