using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;

namespace Vyron.Server.Services;

/// <summary>
/// v7.56 — limite de servidores por conta (antes não havia nenhum: um robô ou uma conta nova podia encher o banco de servidores vazios).
/// Valores em appsettings (seção "Limits"): ServersOwned (padrão 10), ServersOwnedPremium (30), ServersOwnedNewAccount (3, contas com menos de 24 h)
/// e ServerCreatesPerHour (5, em Program.cs). Só conta os servidores de que a pessoa é dona; participar de servidores não entra.
/// </summary>
public static class ServerCap
{
    public const int DefaultOwned = 10, DefaultOwnedPremium = 30, DefaultOwnedNew = 3, DefaultPerHour = 5;
    public static readonly TimeSpan NewAccountAge = TimeSpan.FromHours(24);

    /// <summary>Quantos servidores a pessoa pode ter como dona (função pura: fácil de testar).</summary>
    public static int Allowed(int owned, int premium, int newAccount, bool isPremium, DateTime createdAt, DateTime now) =>
        now - createdAt < NewAccountAge ? Math.Min(newAccount, isPremium ? premium : owned) : isPremium ? premium : owned;

    /// <summary>Texto de erro para a pessoa, ou null se ainda pode criar.</summary>
    public static string? Message(int ownedNow, int allowed, bool isPremium, bool newAccount)
    {
        if (ownedNow < allowed) return null;
        if (newAccount) return $"Contas novas podem ter até {allowed} servidores nas primeiras 24 horas. Tente de novo amanhã.";
        return isPremium ? $"Você já tem {ownedNow} servidores (o limite é {allowed}). Apague um que não usa mais."
                         : $"Você já tem {ownedNow} servidores (o limite é {allowed}). Apague um que não usa mais ou assine o Premium para ter mais.";
    }

    public static async Task<string?> Problem(AppDbContext db, IConfiguration cfg, int userId)
    {
        var u = await db.Users.AsNoTracking().Where(x => x.Id == userId).Select(x => new { x.CreatedAt, x.PremiumUntil }).FirstOrDefaultAsync();
        if (u == null) return null;
        var now = DateTime.UtcNow;
        bool prem = u.PremiumUntil != null && u.PremiumUntil > now;
        int owned = Math.Clamp(cfg.GetValue("Limits:ServersOwned", DefaultOwned), 1, 1000);
        int pre = Math.Clamp(cfg.GetValue("Limits:ServersOwnedPremium", DefaultOwnedPremium), 1, 1000);
        int fresh = Math.Clamp(cfg.GetValue("Limits:ServersOwnedNewAccount", DefaultOwnedNew), 1, 1000);
        int allowed = Allowed(owned, pre, fresh, prem, u.CreatedAt, now);
        int have = await db.Servers.CountAsync(s => s.OwnerUserId == userId);
        return Message(have, allowed, prem, now - u.CreatedAt < NewAccountAge);
    }
}
