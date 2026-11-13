using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Models;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>v7.43 — painel › 🕹️ Jogos: cadastrar jogos, o que cada um pode usar, limites de pérolas, chave do servidor do jogo.</summary>
[Authorize, ApiController, Route("api/admin/games"), EnableRateLimiting("admin"), TypeFilter(typeof(AdminAuditFilter))]
public sealed class AdminGamesController(AppDbContext db, IConfiguration cfg) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    ObjectResult? _deny;
    async Task<bool> Allowed() { _deny = await AdminGate.Deny(HttpContext, db, cfg, Uid, StaffRole.Tech); return _deny == null; }

    public sealed record GameBody(string? Slug, string? Name, string? Description, string? IconUrl, string? Url, bool Enabled, bool CanRoom, bool CanEarn, bool CanSpend,
        int EarnPerUserDay, int SpendMaxPerTx, int DefaultAllowance, int Position);

    static readonly Regex SlugRe = new("^[a-z0-9][a-z0-9-]{1,30}$", RegexOptions.Compiled);

    [HttpGet]
    public async Task<IActionResult> List()
    {
        if (!await Allowed()) return _deny!;
        var day = Pearls.Today; var since = DateTime.UtcNow.AddDays(-30);
        var games = await db.Games.AsNoTracking().OrderBy(g => g.Position).ThenBy(g => g.Name).ToListAsync();
        var stats = await db.GameTxs.AsNoTracking().Where(t => t.At > since).GroupBy(t => new { t.GameId, t.Kind }).Select(g => new { g.Key.GameId, g.Key.Kind, Sum = g.Sum(t => t.Amount), N = g.Count() }).ToListAsync();
        var players = await db.GamePlayers.AsNoTracking().Where(p => p.LastAt > since).GroupBy(p => p.GameId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        return Ok(games.Select(g => new
        {
            g.Id, g.Slug, g.Name, g.Description, g.IconUrl, g.Url, g.Enabled, g.CanRoom, g.CanEarn, g.CanSpend, g.EarnPerUserDay, g.SpendMaxPerTx, g.DefaultAllowance, g.Position,
            hasKey = g.KeyHash.Length > 0, g.KeyHint, origin = GameRegistry.OriginOf(g.Url),
            spent30 = stats.Where(s => s.GameId == g.Id && s.Kind == "spend").Sum(s => s.Sum), earned30 = stats.Where(s => s.GameId == g.Id && s.Kind == "earn").Sum(s => s.Sum),
            players30 = players.GetValueOrDefault(g.Id)
        }));
    }

    [HttpPost]
    public async Task<IActionResult> Create(GameBody b)
    {
        if (!await Allowed()) return _deny!;
        if (Validate(b) is string err) return BadRequest(err);
        var slug = b.Slug!.Trim().ToLowerInvariant();
        if (await db.Games.AnyAsync(g => g.Slug == slug)) return BadRequest("Já existe um jogo com esse endereço curto.");
        var g = new GameApp { Slug = slug };
        Apply(g, b);
        var (key, hash, hint) = GameRegistry.NewServerKey(slug);
        g.KeyHash = hash; g.KeyHint = hint;
        db.Games.Add(g); await db.SaveChangesAsync();
        await GameRegistry.Refresh(db);
        return Ok(new { g.Id, key });   // a chave aparece só agora (no banco fica só o hash)
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, GameBody b)
    {
        if (!await Allowed()) return _deny!;
        var g = await db.Games.FirstOrDefaultAsync(x => x.Id == id); if (g == null) return NotFound();
        if (Validate(b with { Slug = g.Slug }) is string err) return BadRequest(err);
        Apply(g, b);
        await db.SaveChangesAsync();
        await GameRegistry.Refresh(db);
        return Ok(new { g.Id });
    }

    /// <summary>Chave nova para o servidor do jogo (a antiga para de valer na hora).</summary>
    [HttpPost("{id:int}/key")]
    public async Task<IActionResult> NewKey(int id)
    {
        if (!await Allowed()) return _deny!;
        var g = await db.Games.FirstOrDefaultAsync(x => x.Id == id); if (g == null) return NotFound();
        var (key, hash, hint) = GameRegistry.NewServerKey(g.Slug);
        g.KeyHash = hash; g.KeyHint = hint;
        await db.SaveChangesAsync();
        return Ok(new { key });
    }

    static string? Validate(GameBody b)
    {
        if (string.IsNullOrWhiteSpace(b.Slug) || !SlugRe.IsMatch(b.Slug.Trim().ToLowerInvariant())) return "Endereço curto: 2 a 31 letras minúsculas, números ou hífen.";
        if (string.IsNullOrWhiteSpace(b.Name) || b.Name.Trim().Length > 40) return "Nome de 1 a 40 caracteres.";
        if (GameRegistry.OriginOf(b.Url) == null) return "O endereço do jogo precisa ser https:// (sem usuário/senha no endereço).";
        if (!string.IsNullOrWhiteSpace(b.IconUrl) && GameRegistry.OriginOf(b.IconUrl) == null && !b.IconUrl.StartsWith("/media/", StringComparison.Ordinal)) return "Ícone: endereço https:// ou /media/...";
        return null;
    }

    static void Apply(GameApp g, GameBody b)
    {
        g.Name = GameRegistry.Clean(b.Name, 40); g.Description = GameRegistry.Clean(b.Description, 200); g.IconUrl = GameRegistry.Clean(b.IconUrl, 300);
        g.Url = b.Url!.Trim(); g.Enabled = b.Enabled; g.CanRoom = b.CanRoom; g.CanEarn = b.CanEarn; g.CanSpend = b.CanSpend;
        g.EarnPerUserDay = Math.Clamp(b.EarnPerUserDay, 0, 100_000); g.SpendMaxPerTx = Math.Clamp(b.SpendMaxPerTx, 1, 100_000);
        g.DefaultAllowance = Math.Clamp(b.DefaultAllowance, 0, 100_000); g.Position = Math.Clamp(b.Position, 0, 1000);
    }
}
