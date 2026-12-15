using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Hubs;
using Vyron.Server.Models;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v7.04 — Arsenal Abissal: catálogo, pérolas, comprar, equipar, vitrine, recompensa do dia, certificado e presente de item único.
/// Painel: configurar as pérolas e entregar itens/pérolas (admin com a função "Planos e promoções").
/// </summary>
[Authorize, ApiController]
public sealed class ItemsController(AppDbContext db, Pearls pearls, PearlConfig pcfg, IHubContext<ChatHub> hub, IConfiguration cfg, ShopConfig shop) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    public sealed record BuyRequest(string ItemId);
    public sealed record EquipRequest(string Slot, string? ItemId);
    public sealed record ShowcaseRequest(List<string>? Ids);
    public sealed record GiftRequest(string ItemId, string ToUsername, string? Note);

    static object ItemView(ItemCatalog.Item i) => new { i.Id, i.Slot, i.Name, i.Rarity, i.Price, i.Desc, i.Shop, i.Unique, i.MaxCopies, i.Limited, i.Tag };
    static SemaphoreSlim LimitedGate => ItemCatalog.LimitedGate;

    [HttpGet("api/items/catalog")]
    public async Task<IActionResult> Catalog()
    {
        // quem tem cada item único (o nome aparece na loja e no certificado)
        var uniques = ItemCatalog.All.Where(i => i.Unique).Select(i => i.Id).ToList();
        var limited = ItemCatalog.All.Where(i => i.Limited).Select(i => i.Id).ToList();   // v7.07: quantas já foram vendidas
        var sold = await db.UserItems.AsNoTracking().Where(x => limited.Contains(x.ItemId)).GroupBy(x => x.ItemId).Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n);
        var owners = await (from ui in db.UserItems.AsNoTracking() where uniques.Contains(ui.ItemId) join u in db.Users.AsNoTracking() on ui.UserId equals u.Id
                            join p in db.UserProfiles.AsNoTracking() on u.Id equals p.UserId into pp from p in pp.DefaultIfEmpty()
                            select new { ui.ItemId, ui.Serial, u.Username, Display = p == null ? null : p.DisplayName }).ToListAsync();
        var sc = shop.Current; int salePct = shop.SaleNow(sc);   // v7.12: regras da loja do painel
        return Ok(new
        {
            slots = ItemCatalog.Slots.Select(s => new { id = s, name = ItemCatalog.SlotNames[s] }),
            sale = salePct > 0 ? new { percent = salePct, until = sc.SaleUntil, title = sc.SaleTitle } : null,
            items = ItemCatalog.All.Select(b => (b, a: shop.Apply(b))).Select(x => new
            {
                x.b.Id, x.b.Slot, x.b.Name, x.b.Rarity, x.a.Item.Price, x.b.Desc, x.a.Item.Shop, x.b.Unique, x.b.MaxCopies, x.b.Limited, x.b.Tag,
                basePrice = x.a.BasePrice, featured = x.a.Featured, isNew = x.a.New,
                sold = x.b.Limited ? sold.GetValueOrDefault(x.b.Id) : 0,
                owners = owners.Where(o => o.ItemId == x.b.Id).Select(o => new { o.Serial, name = string.IsNullOrWhiteSpace(o.Display) ? o.Username : o.Display, o.Username })
            })
        });
    }

    async Task<UserProfile> Profile()
    {
        var p = await db.UserProfiles.FirstOrDefaultAsync(x => x.UserId == Uid);
        if (p != null) return p;
        p = new UserProfile { UserId = Uid }; db.UserProfiles.Add(p); await db.SaveChangesAsync();
        return p;
    }

    [HttpGet("api/items/me")]
    public async Task<IActionResult> Me()
    {
        var p = await Profile();
        var owned = await db.UserItems.AsNoTracking().Where(x => x.UserId == Uid).OrderBy(x => x.Id).Select(x => new { x.ItemId, x.Serial, x.Source, x.AcquiredAt }).ToListAsync();
        var c = pcfg.Current;
        bool mp = (cfg["MercadoPago:AccessToken"] ?? "").Trim().Length > 20;
        return Ok(new
        {
            pearls = p.Pearls, owned = owned.Where(o => ItemCatalog.ById.ContainsKey(o.ItemId)),
            equipped = ItemCatalog.Slots.ToDictionary(s => s, s => ItemCatalog.Get(ItemCatalog.Equipped(p, s)) != null ? ItemCatalog.Equipped(p, s) : ""),
            showcase = ItemCatalog.ShowcaseOf(p),
            today = await pearls.TodayOf(Uid),
            enabled = c.Enabled,
            shop = c.Enabled && c.ShopEnabled && mp ? c.Packs!.Select(x => new { x.Id, x.Pearls, x.Price }) : null
        });
    }

    [HttpGet("api/items/ledger")]
    public async Task<IActionResult> Ledger() =>
        Ok(await db.PearlEntries.AsNoTracking().Where(x => x.UserId == Uid).OrderByDescending(x => x.Id).Take(40).Select(x => new { x.Delta, x.Balance, x.Reason, x.At }).ToListAsync());

    [HttpPost("api/items/daily"), EnableRateLimiting("write")]
    public async Task<IActionResult> Daily()
    {
        if (!pcfg.Current.Enabled) return BadRequest("As pérolas estão desligadas no momento.");
        var got = await pearls.ClaimDaily(Uid);
        return Ok(new { got, pearls = await pearls.Balance(Uid) });
    }

    [HttpPost("api/items/buy"), EnableRateLimiting("write")]
    public async Task<IActionResult> Buy(BuyRequest r)
    {
        if (!pcfg.Current.Enabled) return BadRequest("As pérolas estão desligadas no momento.");
        var item = ItemCatalog.Sale(r.ItemId);
        if (item == null) return NotFound("Item não encontrado.");
        if (!item.Shop || item.Price <= 0) return BadRequest(item.Unique ? "Este item é único: não se compra, só se conquista." : "Este item não está à venda.");
        if (await db.UserItems.AnyAsync(x => x.UserId == Uid && x.ItemId == item.Id)) return Conflict("Você já tem este item.");
        if (item.Limited) return await BuyLimited(item);   // v7.07
        var bal = await pearls.Add(Uid, -item.Price, "comprou " + item.Name, "item:" + item.Id);
        if (bal == null) return BadRequest($"Pérolas insuficientes: este item custa {item.Price}.");
        db.UserItems.Add(new UserItem { UserId = Uid, ItemId = item.Id, Source = "loja" });
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException)
        {   // comprou duas vezes ao mesmo tempo: devolve
            db.ChangeTracker.Clear();
            await pearls.Add(Uid, item.Price, "devolução (já tinha " + item.Name + ")", "item:" + item.Id);
            return Conflict("Você já tem este item.");
        }
        return Ok(new { pearls = bal, itemId = item.Id });
    }

    /// <summary>v7.07: edição limitada — pega o próximo número livre, cobra e registra no certificado ("comprado na loja").</summary>
    async Task<IActionResult> BuyLimited(ItemCatalog.Item item)
    {
        await LimitedGate.WaitAsync();
        try
        {
            var used = await db.UserItems.Where(x => x.ItemId == item.Id).Select(x => x.Serial).ToListAsync();
            int serial = Enumerable.Range(1, item.MaxCopies).FirstOrDefault(n => !used.Contains(n));
            if (serial == 0) return Conflict("Esgotado: todas as " + item.MaxCopies + " cópias já foram vendidas.");
            var bal = await pearls.Add(Uid, -item.Price, $"comprou {item.Name} Nº {serial:000}", "item:" + item.Id);
            if (bal == null) return BadRequest($"Pérolas insuficientes: este item custa {item.Price}.");
            db.UserItems.Add(new UserItem { UserId = Uid, ItemId = item.Id, Serial = serial, Source = "loja", Note = "edição limitada" });
            db.ItemEvents.Add(new ItemEvent { ItemId = item.Id, Serial = serial, UserId = Uid, Kind = "comprado", Note = $"Nº {serial:000} de {item.MaxCopies}" });
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateException)
            {
                db.ChangeTracker.Clear();
                await pearls.Add(Uid, item.Price, "devolução (" + item.Name + ")", "item:" + item.Id);
                return Conflict("Você já tem este item.");
            }
            return Ok(new { pearls = bal, itemId = item.Id, serial });
        }
        finally { LimitedGate.Release(); }
    }

    [HttpPost("api/items/equip"), EnableRateLimiting("write")]
    public async Task<IActionResult> Equip(EquipRequest r)
    {
        if (!ItemCatalog.ValidSlot(r.Slot)) return BadRequest("Espaço inválido.");
        var p = await Profile();
        var id = (r.ItemId ?? "").Trim();
        if (id.Length > 0)
        {
            var item = ItemCatalog.Get(id);
            if (item == null || item.Slot != r.Slot) return BadRequest("Esse item não vai nesse espaço.");
            if (!await db.UserItems.AnyAsync(x => x.UserId == Uid && x.ItemId == id)) return StatusCode(403, "Você não tem este item.");
        }
        ItemCatalog.Equip(p, r.Slot, id);
        p.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await Announce(p);
        return Ok(new { equipped = ItemCatalog.Slots.ToDictionary(s => s, s => ItemCatalog.Equipped(p, s)) });
    }

    [HttpPost("api/items/showcase"), EnableRateLimiting("write")]
    public async Task<IActionResult> Showcase(ShowcaseRequest r)
    {
        var p = await Profile();
        var mine = (await db.UserItems.AsNoTracking().Where(x => x.UserId == Uid).Select(x => x.ItemId).ToListAsync()).ToHashSet();
        var ids = (r.Ids ?? new()).Where(x => mine.Contains(x) && ItemCatalog.ById.ContainsKey(x)).Distinct().Take(3).ToList();
        p.Showcase = string.Join(",", ids); p.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Ok(new { showcase = ids });
    }

    /// <summary>Equipou ou tirou: quem está vendo atualiza o nome/avatar da pessoa (chat, lista, sala).</summary>
    async Task Announce(UserProfile p)
    {
        try
        {
            var servers = db.ServerMembers.Where(m => m.UserId == p.UserId).Select(m => m.ServerId);
            var people = await db.ServerMembers.AsNoTracking().Where(m => servers.Contains(m.ServerId)).Select(m => m.UserId).Distinct().Take(5000).ToListAsync();
            if (!people.Contains(p.UserId)) people.Add(p.UserId);
            await hub.Clients.Users(people.Select(x => x.ToString()).ToList()).SendAsync("DecoChanged", p.UserId, ItemCatalog.DecoOf(p));
        }
        catch { }
    }

    /// <summary>Certificado de um item único (ou de tiragem limitada): quem tem e a história.</summary>
    [HttpGet("api/items/unique/{itemId}")]
    public async Task<IActionResult> Unique(string itemId, [FromQuery] int serial = 1)
    {
        var item = ItemCatalog.Get(itemId);
        if (item == null || item.MaxCopies == 0) return NotFound("Item não encontrado.");
        var owner = await (from ui in db.UserItems.AsNoTracking() where ui.ItemId == item.Id && ui.Serial == serial join u in db.Users.AsNoTracking() on ui.UserId equals u.Id
                           join p in db.UserProfiles.AsNoTracking() on u.Id equals p.UserId into pp from p in pp.DefaultIfEmpty()
                           select new { u.Id, u.Username, Display = p == null ? null : p.DisplayName, ui.AcquiredAt, ui.Source, ui.Note }).FirstOrDefaultAsync();
        var events = await (from e in db.ItemEvents.AsNoTracking() where e.ItemId == item.Id && e.Serial == serial orderby e.Id descending
                            join u in db.Users.AsNoTracking() on e.UserId equals u.Id into uu from u in uu.DefaultIfEmpty()
                            select new { e.Kind, e.Note, e.At, name = u == null ? "" : u.Username }).Take(50).ToListAsync();
        return Ok(new
        {
            item = ItemView(item), serial, copies = item.MaxCopies,
            owner = owner == null ? null : new { owner.Id, name = string.IsNullOrWhiteSpace(owner.Display) ? owner.Username : owner.Display, owner.Username, since = owner.AcquiredAt, how = owner.Note },
            events, mine = owner?.Id == Uid
        });
    }

    /// <summary>A pessoa que tem um item único presenteia outra (uma vez a cada 7 dias por item).</summary>
    [HttpPost("api/items/gift"), EnableRateLimiting("write")]
    public async Task<IActionResult> Gift(GiftRequest r)
    {
        var item = ItemCatalog.Get(r.ItemId);
        if (item == null || item.MaxCopies == 0) return BadRequest("Só itens únicos e de edição limitada podem ser presenteados.");
        var mine = await db.UserItems.FirstOrDefaultAsync(x => x.UserId == Uid && x.ItemId == item.Id);
        if (mine == null) return StatusCode(403, "Você não tem este item.");
        var name = (r.ToUsername ?? "").Trim().TrimStart('@').ToLowerInvariant();
        var to = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Username.ToLower() == name && !u.Disabled);
        if (to == null) return NotFound("Pessoa não encontrada.");
        if (to.Id == Uid) return BadRequest("Escolha outra pessoa.");
        if (await db.UserItems.AnyAsync(x => x.UserId == to.Id && x.ItemId == item.Id)) return Conflict("Essa pessoa já tem este item.");
        var last = await db.ItemEvents.AsNoTracking().Where(e => e.ItemId == item.Id && e.Serial == mine.Serial && e.Kind == "presente").OrderByDescending(e => e.Id).Select(e => (DateTime?)e.At).FirstOrDefaultAsync();
        if (last is DateTime l && DateTime.UtcNow - l < TimeSpan.FromDays(7)) return BadRequest("Este item já foi presenteado nos últimos 7 dias.");
        var note = (r.Note ?? "").Trim(); if (note.Length > 120) note = note[..120];
        var prof = await db.UserProfiles.FirstOrDefaultAsync(x => x.UserId == Uid);
        if (prof != null) ItemCatalog.Unequip(prof, item.Id);
        mine.UserId = to.Id; mine.Source = "presente"; mine.AcquiredAt = DateTime.UtcNow; mine.Note = note;
        db.ItemEvents.Add(new ItemEvent { ItemId = item.Id, Serial = mine.Serial, UserId = to.Id, FromUserId = Uid, Kind = "presente", Note = note });
        await db.SaveChangesAsync();
        if (prof != null) await Announce(prof);
        try { await hub.Clients.User(to.Id.ToString()).SendAsync("ItemReceived", new { itemId = item.Id, name = item.Name, serial = mine.Serial }); } catch { }
        return Ok(new { ok = true });
    }

    // ── painel: configuração e entregas ──────────────────────────
    public sealed record AwardRequest(string Username, string? ItemId, int Pearls, string? Note);

    async Task<ObjectResult?> AdminDeny() => await AdminGate.Deny(HttpContext, db, cfg, Uid, new[] { StaffRole.Sales });

    [HttpGet("api/admin/pearls"), EnableRateLimiting("admin")]
    public async Task<IActionResult> AdminConfig()
    {
        if (await AdminDeny() is { } d) return d;
        var total = await db.UserProfiles.AsNoTracking().SumAsync(p => (long)p.Pearls);
        var top = await db.UserItems.AsNoTracking().GroupBy(x => x.ItemId).Select(g => new { itemId = g.Key, n = g.Count() }).OrderByDescending(x => x.n).Take(30).ToListAsync();
        return Ok(new { settings = pcfg.Current, totalPearls = total, items = ItemCatalog.All.Select(ItemView), owned = top,
            mercadoPago = (cfg["MercadoPago:AccessToken"] ?? "").Trim().Length > 20 });
    }

    // ── v7.12: controle da loja (preço, à venda, destaque, novo, promoção) ──
    [HttpGet("api/admin/shop"), EnableRateLimiting("admin")]
    public async Task<IActionResult> AdminShop()
    {
        if (await AdminDeny() is { } d) return d;
        var owned = await db.UserItems.AsNoTracking().GroupBy(x => x.ItemId).Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n);
        var since = DateTime.UtcNow.AddDays(-30);
        var spent = await db.PearlEntries.AsNoTracking().Where(e => e.At >= since && e.Delta < 0 && (e.Ref.StartsWith("item:") || e.Ref.StartsWith("gift:")))
            .GroupBy(e => e.Ref).Select(g => new { g.Key, n = g.Count(), sum = g.Sum(e => -e.Delta) }).ToListAsync();
        var sc = shop.Current;
        return Ok(new
        {
            settings = new { sc.SalePercent, sc.SaleUntil, sc.SaleTitle }, saleNow = shop.SaleNow(sc),
            items = ItemCatalog.All.Select(i =>
            {
                var a = shop.Apply(i); var rule = sc.Items != null && sc.Items.TryGetValue(i.Id, out var r) ? r : null;
                var s30 = spent.Where(s => s.Key == "item:" + i.Id || s.Key == "gift:" + i.Id).ToList();
                return new
                {
                    i.Id, i.Slot, i.Name, i.Rarity, i.Tag, i.Unique, i.Limited, i.MaxCopies, defaultPrice = i.Price, defaultShop = i.Shop,
                    price = a.BasePrice, shop = a.Item.Shop, featured = a.Featured, isNew = a.New, salePrice = a.Item.Price,
                    custom = rule != null, owned = owned.GetValueOrDefault(i.Id), sales30 = s30.Sum(s => s.n), pearls30 = s30.Sum(s => s.sum)
                };
            })
        });
    }

    public sealed record ShopItemEdit(string Id, int? Price, bool? Shop, bool Featured, bool New);
    public sealed record ShopEdit(int SalePercent, DateTime? SaleUntil, string? SaleTitle, List<ShopItemEdit>? Items);

    [HttpPut("api/admin/shop"), EnableRateLimiting("admin"), TypeFilter(typeof(AdminAuditFilter))]
    public async Task<IActionResult> AdminShopSave(ShopEdit e)
    {
        if (await AdminDeny() is { } d) return d;
        var rules = new Dictionary<string, ShopConfig.ItemRule>();
        foreach (var x in e.Items ?? new())
        {
            if (!ItemCatalog.ById.TryGetValue(x.Id ?? "", out var it)) continue;
            // só guarda o que muda em relação ao padrão do catálogo
            int? price = x.Price is int p && p != it.Price ? p : null;
            bool? sell = x.Shop is bool s && s != it.Shop ? s : null;
            rules[it.Id] = new ShopConfig.ItemRule(price, sell, x.Featured, x.New);
        }
        var saved = shop.Save(new ShopConfig.Values(e.SalePercent, e.SaleUntil, e.SaleTitle ?? "", rules));
        return Ok(new { ok = true, items = saved.Items?.Count ?? 0, saleNow = shop.SaleNow(saved) });
    }

    [HttpPut("api/admin/pearls"), EnableRateLimiting("admin"), TypeFilter(typeof(AdminAuditFilter))]
    public async Task<IActionResult> AdminSave(PearlConfig.Values v)
    {
        if (await AdminDeny() is { } d) return d;
        return Ok(pcfg.Save(v));
    }

    /// <summary>Entrega um item (inclusive único — com número e história) e/ou pérolas para alguém.</summary>
    [HttpPost("api/admin/items/award"), EnableRateLimiting("admin"), TypeFilter(typeof(AdminAuditFilter))]
    public async Task<IActionResult> Award(AwardRequest r)
    {
        if (await AdminDeny() is { } d) return d;
        var name = (r.Username ?? "").Trim().TrimStart('@').ToLowerInvariant();
        var to = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Username.ToLower() == name);
        if (to == null) return NotFound("Pessoa não encontrada.");
        var note = (r.Note ?? "").Trim(); if (note.Length > 120) note = note[..120];
        string? given = null;
        if (!string.IsNullOrWhiteSpace(r.ItemId))
        {
            var item = ItemCatalog.Get(r.ItemId);
            if (item == null) return BadRequest("Item não encontrado.");
            if (await db.UserItems.AnyAsync(x => x.UserId == to.Id && x.ItemId == item.Id)) return Conflict("Essa pessoa já tem este item.");
            int serial = 0;
            if (item.MaxCopies > 0)
            {
                var used = await db.UserItems.Where(x => x.ItemId == item.Id).Select(x => x.Serial).ToListAsync();
                serial = Enumerable.Range(1, item.MaxCopies).FirstOrDefault(n => !used.Contains(n));
                if (serial == 0) return Conflict(item.Unique ? $"O item único \"{item.Name}\" já tem dono. Para passar para outra pessoa, o dono presenteia." : "Todas as cópias deste item já foram entregues.");
                if (!await db.ItemEvents.AnyAsync(e => e.ItemId == item.Id && e.Serial == serial && e.Kind == "forjado"))
                    db.ItemEvents.Add(new ItemEvent { ItemId = item.Id, Serial = serial, UserId = Uid, Kind = "forjado", Note = "peça da temporada Mergulho Cósmico" });
                db.ItemEvents.Add(new ItemEvent { ItemId = item.Id, Serial = serial, UserId = to.Id, Kind = "entregue", Note = note });
            }
            db.UserItems.Add(new UserItem { UserId = to.Id, ItemId = item.Id, Serial = serial, Source = "evento", Note = note });
            await db.SaveChangesAsync();
            given = item.Name + (serial > 0 ? $" (Nº {serial:000})" : "");
            try { await hub.Clients.User(to.Id.ToString()).SendAsync("ItemReceived", new { itemId = item.Id, name = item.Name, serial }); } catch { }
        }
        int? bal = null;
        if (r.Pearls != 0) bal = await pearls.Add(to.Id, Math.Clamp(r.Pearls, -1_000_000, 1_000_000), note.Length > 0 ? note : "da equipe do VYRON", "admin:" + Uid, allowNegative: true);
        if (bal != null) { try { await hub.Clients.User(to.Id.ToString()).SendAsync("PearlsChanged", bal.Value); } catch { } }
        return Ok(new { user = to.Username, item = given, pearls = bal });
    }
}
