using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v7.34 — Vitrine pública das lojas na web (/loja/ e /loja/?s=N), aberta para quem não tem conta e para buscadores.
/// Só lojas cujo dono ligou "Vitrine pública". Mostra o que já está na vitrine do servidor (produtos ativos, nota, selo) e o
/// convite permanente para entrar e comprar. Nada de nomes de clientes nas avaliações ("Compra verificada"), nada de tickets.
/// </summary>
[AllowAnonymous, ApiController, Route("api/public/shops"), EnableRateLimiting("embed")]
public sealed class PublicShopController(AppDbContext db) : ControllerBase
{
    [HttpGet("")]
    public async Task<IActionResult> List()
    {
        var shops = await db.ShopSettings.AsNoTracking().Where(s => s.Enabled && s.PublicPage).Take(500).ToListAsync();
        var sids = shops.Select(s => s.ServerId).ToList();
        var servers = await db.Servers.AsNoTracking().Where(s => sids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => new { s.IconUrl, s.OwnerUserId });
        var flagged = (await db.ScamFlags.AsNoTracking().Where(f => f.Active).Select(f => f.UserId).ToListAsync()).ToHashSet();
        var reviews = await db.ShopReviews.AsNoTracking().Where(r => sids.Contains(r.ServerId)).GroupBy(r => r.ServerId).Select(g => new { g.Key, N = g.Count(), Avg = g.Average(r => r.Stars) }).ToDictionaryAsync(x => x.Key);
        var counts = await db.ShopProducts.AsNoTracking().Where(p => sids.Contains(p.ServerId) && p.Active).GroupBy(p => p.ServerId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        var verified = (await db.ShopVerifications.AsNoTracking().Where(v => sids.Contains(v.ServerId) && v.Status == "approved").Select(v => new { v.ServerId, v.OwnerUserId }).ToListAsync())
            .Where(v => servers.TryGetValue(v.ServerId, out var sv) && sv.OwnerUserId == v.OwnerUserId).Select(v => v.ServerId).ToHashSet();
        Response.Headers.CacheControl = "public, max-age=120";
        return Ok(shops.Where(s => servers.TryGetValue(s.ServerId, out var sv) && !flagged.Contains(sv.OwnerUserId) && counts.ContainsKey(s.ServerId))
            .Select(s => new
            {
                serverId = s.ServerId, s.Name, about = s.About.Length > 200 ? s.About[..200] + "…" : s.About, icon = servers[s.ServerId].IconUrl,
                verified = verified.Contains(s.ServerId), products = counts.GetValueOrDefault(s.ServerId),
                rating = reviews.TryGetValue(s.ServerId, out var r) ? Math.Round(r.Avg, 1) : 0, reviews = reviews.TryGetValue(s.ServerId, out var r2) ? r2.N : 0
            })
            .OrderByDescending(x => x.verified).ThenByDescending(x => x.reviews).ThenBy(x => x.Name).Take(100));
    }

    [HttpGet("{serverId:int}")]
    public async Task<IActionResult> Get(int serverId)
    {
        var s = await db.ShopSettings.AsNoTracking().FirstOrDefaultAsync(x => x.ServerId == serverId && x.Enabled && x.PublicPage);
        if (s == null) return NotFound("Esta loja não tem vitrine pública.");
        var server = await db.Servers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == serverId); if (server == null) return NotFound();
        if (await ShopTrust.IsScammer(db, server.OwnerUserId)) return NotFound("Esta loja está suspensa.");
        var products = await db.ShopProducts.AsNoTracking().Where(p => p.ServerId == serverId && p.Active).OrderBy(p => p.Position).ThenBy(p => p.Id).Take(200).ToListAsync();
        var rev = await db.ShopReviews.AsNoTracking().Where(r => r.ServerId == serverId).OrderByDescending(r => r.Id).Take(10).Select(r => new { r.Stars, r.Comment, r.CreatedAt }).ToListAsync();
        var rep = await ShopTrust.OwnerReputation(db, serverId);
        Response.Headers.CacheControl = "public, max-age=60";
        return Ok(new
        {
            serverId, s.Name, s.About, s.Hours, s.IsOpen, icon = server.IconUrl, verified = await ShopTrust.Verified(db, serverId), legal = s.LegalEnabled,
            owner = new { average = rep.Average, count = rep.Count, shops = rep.Shops, since = rep.Since },
            invite = s.PublicInvite,
            products = products.Select(p => new { p.Id, p.Name, p.Description, price = ShopController.Money(p.PriceCents), p.ImageUrl, soldOut = p.Stock == 0 }),
            reviews = rev
        });
    }
}
