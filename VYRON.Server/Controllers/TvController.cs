using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Models;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v6.23 — Canal de TV. O tocador fica no app para Windows e cada pessoa usa a PRÓPRIA assinatura (o login fica só no
/// computador dela, nunca passa pelo VYRON). Aqui ficam só as configurações dos admins do canal: listas públicas para
/// todos (https, sem login — ex.: canais abertos) e "esconder categorias +18".
/// O servidor nunca baixa essas listas (quem baixa é o app/navegador de cada pessoa).
/// </summary>
[Authorize, ApiController, Route("api/servers/{serverId:int}/channels/{channelId:int}/tv")]
public sealed class TvController(AppDbContext db, ServerPermissionService perms, ServerEvents events, AuditLog audit) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public sealed record TvList(string? Name, string? Url);
    public sealed record TvRequest(bool HideAdult, List<TvList>? Lists);

    public const int MaxLists = 20;

    async Task<Channel?> TvChannel(int serverId, int channelId) =>
        await db.Channels.AsNoTracking().FirstOrDefaultAsync(c => c.Id == channelId && c.ServerId == serverId && c.Type == "Tv");

    [HttpGet]
    public async Task<IActionResult> Get(int serverId, int channelId)
    {
        if (await TvChannel(serverId, channelId) == null) return NotFound();
        if (!await perms.CanAccessChannel(channelId, Uid)) return Forbid();
        var cfg = await db.TvConfigs.AsNoTracking().FirstOrDefaultAsync(t => t.ChannelId == channelId);
        return Ok(new
        {
            hideAdult = cfg?.HideAdult ?? true,
            lists = Parse(cfg?.Lists),
            canManage = await perms.CanManageChannels(serverId, Uid),
            canUse = await perms.Has(serverId, Uid, Perm.UseTv)   // v6.25: só quem tem "Usar a TV" escolhe e transmite
        });
    }

    [HttpPut]
    public async Task<IActionResult> Put(int serverId, int channelId, TvRequest r)
    {
        if (!await perms.CanManageChannels(serverId, Uid)) return Forbid();
        var ch = await TvChannel(serverId, channelId); if (ch == null) return NotFound();
        var lists = new List<TvList>();
        foreach (var l in r.Lists ?? new())
        {
            var name = (l.Name ?? "").Trim(); var url = (l.Url ?? "").Trim();
            if (name.Length == 0 && url.Length == 0) continue;
            if (name.Length == 0) return BadRequest("Dê um nome para cada lista.");
            if (name.Length > 60) name = name[..60];
            if (await this.Filter().NameProblem(name, serverId) is string np) return BadRequest(np);
            if (UrlProblem(url) is string up) return BadRequest($"{name}: {up}");
            lists.Add(new TvList(name, url));
        }
        if (lists.Count > MaxLists) return BadRequest($"No máximo {MaxLists} listas por canal.");
        var cfg = await db.TvConfigs.FirstOrDefaultAsync(t => t.ChannelId == channelId);
        if (cfg == null) { cfg = new TvConfig { ChannelId = channelId }; db.TvConfigs.Add(cfg); }
        cfg.HideAdult = r.HideAdult; cfg.Lists = JsonSerializer.Serialize(lists); cfg.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await audit.Add(serverId, Uid, "Configurou canal de TV", null, $"📺 {ch.Name} • {lists.Count} lista(s){(r.HideAdult ? " • +18 escondido" : "")}");
        await events.Send(serverId, "TvChanged", channelId);
        return Ok(new { hideAdult = cfg.HideAdult, lists, canManage = true, canUse = await perms.Has(serverId, Uid, Perm.UseTv) });
    }

    static List<TvList> Parse(string? json)
    {
        try { return JsonSerializer.Deserialize<List<TvList>>(json ?? "[]") ?? new(); } catch { return new(); }
    }

    static readonly Regex XtreamPath = new(@"/(live|movie|series|timeshift)/[^/]+/[^/]+/", RegexOptions.IgnoreCase);
    static readonly string[] SecretKeys = ["username", "password", "user", "pass", "senha", "login", "usuario"];

    /// <summary>
    /// Lista do servidor = lista PÚBLICA para todos. Só https (a web não toca http) e nada que pareça login de assinatura
    /// (usuário/senha na URL, get.php/player_api.php do Xtream). Login de assinatura é de uma pessoa: cada um coloca o seu no app.
    /// </summary>
    public static string? UrlProblem(string url)
    {
        if (url.Length > 600) return "o endereço é grande demais.";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(u.Host))
            return "use um endereço https:// completo.";
        const string personal = "isso parece o login de uma assinatura. As listas do servidor são para listas públicas (sem login); cada pessoa coloca a própria assinatura no app.";
        if (!string.IsNullOrEmpty(u.UserInfo)) return personal;
        var path = u.AbsolutePath.ToLowerInvariant();
        if (path.EndsWith("/get.php") || path.EndsWith("/player_api.php") || path.EndsWith("/xmltv.php") || path.EndsWith("/panel_api.php") || XtreamPath.IsMatch(u.AbsolutePath)) return personal;
        foreach (var part in u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var key = Uri.UnescapeDataString(part.Split('=')[0]).Trim().ToLowerInvariant();
            if (SecretKeys.Contains(key)) return personal;
        }
        return null;
    }
}
