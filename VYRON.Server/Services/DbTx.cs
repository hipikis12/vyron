using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;

namespace Vyron.Server.Services;

/// <summary>
/// v7.40 — gravações em etapas que precisam acontecer juntas (ou nenhuma): saldo de pérolas + extrato, convite usado + membro novo,
/// venda + estoque. Usa a "estratégia de tentativas" do banco (o PostgreSQL tenta de novo sozinho quando a conexão pisca), então o
/// trabalho pode rodar mais de uma vez — por isso cada bloco só grava (não manda avisos lá dentro).
/// </summary>
public static class DbTx
{
    public static async Task<T> Run<T>(AppDbContext db, Func<Task<T>> work)
    {
        if (db.Database.CurrentTransaction != null) return await work();   // já está dentro de uma
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var r = await work();
            await tx.CommitAsync();
            return r;
        });
    }

    public static Task Run(AppDbContext db, Func<Task> work) => Run(db, async () => { await work(); return true; });

    // ── uma coisa de cada vez por chave (ex.: o mesmo pagamento avisado duas vezes ao mesmo tempo pelo Mercado Pago) ──
    static readonly ConcurrentDictionary<string, SemaphoreSlim> Locks = new();
    public static async Task<IDisposable> Lock(string key)
    {
        if (Locks.Count > 10_000) foreach (var (k, s) in Locks) if (s.CurrentCount == 1) Locks.TryRemove(k, out _);
        var sem = Locks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await sem.WaitAsync();
        return new Release(sem);
    }
    sealed class Release(SemaphoreSlim s) : IDisposable { int _done; public void Dispose() { if (Interlocked.Exchange(ref _done, 1) == 0) s.Release(); } }
}
