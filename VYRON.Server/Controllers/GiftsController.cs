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
/// v7.10 — Presentes com o saldo de pérolas: comprar um item da loja PARA outra pessoa e Premium com pérolas (para você ou
/// de presente). Limite de presentes por dia (painel), ninguém presenteia quem bloqueou ou foi bloqueado, e item único não
/// entra (esse só passa de mão pelo dono, no certificado).
/// </summary>
[Authorize, ApiController]
public sealed class GiftsController(AppDbContext db, Pearls pearls, PearlConfig pcfg, PlanConfig plans, Entitlements ents, IHubContext<ChatHub> hub) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    public sealed record GiftBuyRequest(string ItemId, string ToUsername, string? Note);
    public sealed record PremiumRequest(int Months, string? ToUsername, string? Note);

    /// <summary>Começo do dia de hoje (horário de Brasília) em UTC.</summary>
    static DateTime TodayStartUtc => DateTime.UtcNow.AddHours(-3).Date.AddHours(3);

    async Task<int> GiftsToday() => await db.PearlEntries.AsNoTracking().CountAsync(e => e.UserId == Uid && e.At >= TodayStartUtc && e.Ref.StartsWith("gift:"));

    async Task<(User? To, string? Error)> Recipient(string? username)
    {
        var name = (username ?? "").Trim().TrimStart('@').ToLowerInvariant();
        if (name.Length == 0) return (null, "Diga para quem é o presente (nome de usuário).");
        var to = await db.Users.FirstOrDefaultAsync(u => u.Username.ToLower() == name && !u.Disabled);
        if (to == null) return (null, "Pessoa não encontrada.");
        if (to.Id == Uid) return (null, "Para você mesmo é na compra normal.");
        if (await db.UserBlocks.AnyAsync(b => (b.BlockerUserId == Uid && b.BlockedUserId == to.Id) || (b.BlockerUserId == to.Id && b.BlockedUserId == Uid)))
            return (null, "Não dá para mandar presente para essa pessoa.");
        return (to, null);
    }

    async Task<string> MyName()
    {
        var u = await db.Users.AsNoTracking().Where(x => x.Id == Uid).Select(x => x.Username).FirstAsync();
        var d = await db.UserProfiles.AsNoTracking().Where(x => x.UserId == Uid).Select(x => x.DisplayName).FirstOrDefaultAsync();
        return string.IsNullOrWhiteSpace(d) ? u : d!;
    }

    static string CleanNote(string? n) { n = (n ?? "").Trim(); return n.Length > 120 ? n[..120] : n; }

    /// <summary>O que dá para fazer com o saldo (a tela do Arsenal mostra os botões).</summary>
    [HttpGet("api/items/gift-info")]
    public async Task<IActionResult> Info()
    {
        var c = pcfg.Current;
        return Ok(new
        {
            enabled = c.Enabled, giftsPerDay = c.GiftsPerDay, giftsLeft = Math.Max(0, c.GiftsPerDay - await GiftsToday()),
            premiumPearls30 = plans.Current.PremiumEnabled ? c.PremiumPearls30 : 0, plansOn = plans.Current.PremiumEnabled
        });
    }

    /// <summary>Compra um item da loja para outra pessoa (sai do seu saldo, vai para o inventário dela).</summary>
    [HttpPost("api/items/gift-buy"), EnableRateLimiting("write")]
    public async Task<IActionResult> GiftBuy(GiftBuyRequest r)
    {
        var c = pcfg.Current;
        if (!c.Enabled) return BadRequest("As pérolas estão desligadas no momento.");
        var item = ItemCatalog.Sale(r.ItemId);
        if (item == null) return NotFound("Item não encontrado.");
        if (!item.Shop || item.Price <= 0 || item.Unique) return BadRequest("Este item não está à venda.");
        var (to, err) = await Recipient(r.ToUsername);
        if (to == null) return BadRequest(err);
        if (await GiftsToday() >= c.GiftsPerDay) return StatusCode(429, $"Você já mandou {c.GiftsPerDay} presentes hoje. Amanhã tem mais.");
        if (await db.UserItems.AnyAsync(x => x.UserId == to.Id && x.ItemId == item.Id)) return Conflict("Essa pessoa já tem este item.");
        var note = CleanNote(r.Note);
        var from = await MyName();
        await ItemCatalog.LimitedGate.WaitAsync();
        try
        {
            int serial = 0;
            if (item.Limited)
            {
                var used = await db.UserItems.Where(x => x.ItemId == item.Id).Select(x => x.Serial).ToListAsync();
                serial = Enumerable.Range(1, item.MaxCopies).FirstOrDefault(n => !used.Contains(n));
                if (serial == 0) return Conflict("Esgotado: todas as " + item.MaxCopies + " cópias já foram vendidas.");
            }
            var bal = await pearls.Add(Uid, -item.Price, $"presente para @{to.Username}: {item.Name}" + (serial > 0 ? $" Nº {serial:000}" : ""), "gift:" + item.Id);
            if (bal == null) return BadRequest($"Pérolas insuficientes: este item custa {item.Price}.");
            db.UserItems.Add(new UserItem { UserId = to.Id, ItemId = item.Id, Serial = serial, Source = "presente", Note = note.Length > 0 ? note : "presente de " + from });
            if (serial > 0)
            {
                db.ItemEvents.Add(new ItemEvent { ItemId = item.Id, Serial = serial, UserId = Uid, Kind = "comprado", Note = $"Nº {serial:000} de {item.MaxCopies}" });
                db.ItemEvents.Add(new ItemEvent { ItemId = item.Id, Serial = serial, UserId = to.Id, FromUserId = Uid, Kind = "presente", Note = note });
            }
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateException)
            {
                db.ChangeTracker.Clear();
                await pearls.Add(Uid, item.Price, "devolução (" + item.Name + ")", "item:" + item.Id);
                return Conflict("Essa pessoa já tem este item.");
            }
            try { await hub.Clients.User(to.Id.ToString()).SendAsync("ItemReceived", new { itemId = item.Id, name = item.Name, serial, from, note }); } catch { }
            return Ok(new { pearls = bal, serial });
        }
        finally { ItemCatalog.LimitedGate.Release(); }
    }

    /// <summary>Premium com pérolas: meses de 30 dias, para você (sem nome) ou de presente.</summary>
    [HttpPost("api/items/premium"), EnableRateLimiting("write")]
    public async Task<IActionResult> Premium(PremiumRequest r)
    {
        var c = pcfg.Current;
        if (!c.Enabled) return BadRequest("As pérolas estão desligadas no momento.");
        if (!plans.Current.PremiumEnabled) return BadRequest("Os planos estão desligados: todo mundo já tem tudo liberado.");
        if (c.PremiumPearls30 <= 0) return BadRequest("Premium com pérolas está desligado no momento.");
        int months = Math.Clamp(r.Months, 1, 12);
        long cost = (long)c.PremiumPearls30 * months;
        if (cost > int.MaxValue) return BadRequest("Valor alto demais.");
        bool gift = !string.IsNullOrWhiteSpace(r.ToUsername);
        User? to;
        if (gift)
        {
            string? err; (to, err) = await Recipient(r.ToUsername);
            if (to == null) return BadRequest(err);
            if (await GiftsToday() >= c.GiftsPerDay) return StatusCode(429, $"Você já mandou {c.GiftsPerDay} presentes hoje. Amanhã tem mais.");
        }
        else to = await db.Users.FirstAsync(u => u.Id == Uid);
        var label = months == 1 ? "1 mês" : months + " meses";
        var bal = await pearls.Add(Uid, -(int)cost, gift ? $"presente para @{to.Username}: Premium {label}" : $"Premium {label}", gift ? "gift:premium" : "premium");
        if (bal == null) return BadRequest($"Pérolas insuficientes: Premium de {label} custa {cost}.");
        var start = Entitlements.IsPremium(to.PremiumUntil) ? to.PremiumUntil!.Value : DateTime.UtcNow;
        to.PremiumUntil = start.AddDays(30 * months);
        to.PremiumPlan = gift ? "presente" : "perolas";
        await db.SaveChangesAsync();
        try { var e = await ents.For(to.Id); await hub.Clients.User(to.Id.ToString()).SendAsync("PremiumChanged", e.ToClient()); } catch { }
        if (gift)
        {
            var from = await MyName();
            try { await hub.Clients.User(to.Id.ToString()).SendAsync("ItemReceived", new { itemId = "premium", name = "Premium (" + label + ")", serial = 0, from, note = CleanNote(r.Note) }); } catch { }
        }
        return Ok(new { pearls = bal, premiumUntil = to.PremiumUntil });
    }
}
