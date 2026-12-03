using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;

namespace Vyron.Server.Services;

/// <summary>
/// v7.82 — Somar ou tirar dias de Premium de forma segura com vários pedidos ao mesmo tempo (PostgreSQL e SQLite).
/// Antes cada lugar lia o usuário, calculava a data nova e gravava a entidade inteira: dois pagamentos (ou um pagamento e um
/// presente/cortesia do admin) chegando juntos liam a mesma data e o segundo apagava os dias do primeiro.
/// Agora é "comparar e trocar": UPDATE Users SET PremiumUntil = nova WHERE Id = X AND PremiumUntil = a_que_eu_li.
/// Se outro pedido mudou a data no meio, 0 linhas mudam e a conta é refeita com a data nova.
/// </summary>
public static class PremiumDays
{
    /// <summary>Soma (dias &gt; 0) ou tira (dias &lt; 0) dias. Quem está com Premium soma a partir do fim atual; quem não está, a
    /// partir de agora. Se a data nova já passou, o Premium acaba (null). Devolve a data nova (null = sem Premium) ou
    /// null também quando a pessoa não existe.</summary>
    /// <param name="plan">plano gravado junto (null = deixa o que está)</param>
    /// <param name="keepPlan">true: só grava o plano se a pessoa ainda não tiver um (cortesia do admin)</param>
    public static async Task<DateTime?> Shift(AppDbContext db, int userId, int days, string? plan = null, bool keepPlan = false)
    {
        for (int attempt = 0; attempt < 60; attempt++)
        {
            var cur = await db.Users.AsNoTracking().Where(u => u.Id == userId)
                .Select(u => new { u.PremiumUntil, u.PremiumPlan }).FirstOrDefaultAsync();
            if (cur == null) return null;
            var now = DateTime.UtcNow;
            var start = Entitlements.IsPremium(cur.PremiumUntil) ? cur.PremiumUntil!.Value : now;
            DateTime? next = start.AddDays(days);
            if (next <= now) next = null;
            var newPlan = plan == null || next == null ? cur.PremiumPlan : keepPlan && cur.PremiumPlan != null ? cur.PremiumPlan : plan;
            var seen = cur.PremiumUntil;
            int n = await db.Users.Where(u => u.Id == userId && u.PremiumUntil == seen)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.PremiumUntil, next).SetProperty(u => u.PremiumPlan, newPlan));
            if (n == 1)
            {
                // a entidade que o pedido talvez tenha carregado antes fica com a data nova (e não grava a velha por cima depois)
                var tracked = db.ChangeTracker.Entries<Vyron.Server.Models.User>().FirstOrDefault(e => e.Entity.Id == userId);
                if (tracked != null)
                {
                    var pu = tracked.Property(u => u.PremiumUntil); pu.CurrentValue = next; pu.OriginalValue = next; pu.IsModified = false;
                    var pp = tracked.Property(u => u.PremiumPlan); pp.CurrentValue = newPlan; pp.OriginalValue = newPlan; pp.IsModified = false;
                }
                return next;
            }
            if (attempt > 3) await Task.Delay(Random.Shared.Next(5, 40));
        }
        throw new DbUpdateConcurrencyException("Premium: muitas mudanças ao mesmo tempo na mesma conta.");
    }
}
