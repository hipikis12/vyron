using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Hubs;
using Vyron.Server.Models;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v3.4 — Upload de avatar e de ícone do servidor. As imagens ficam em Uploads/avatars e Uploads/icons
/// e são públicas em /media/{tipo}/{arquivo} (como os avatares do Discord), então o cliente
/// guarda só o caminho relativo ("/media/avatars/abc.png").
/// </summary>
[ApiController]
public sealed class MediaController(AppDbContext db, IConfiguration cfg, ServerPermissionService perms, ServerEvents events, IHubContext<ChatHub> hub, AuditLog audit, SiteConfig site) : ControllerBase
{
    const long MaxImageBytes = 50L * 1024 * 1024;   // teto do pedido; o limite real vem do painel (SiteConfig)
    static readonly Regex SafeName = new("^[a-f0-9]{32}\\.(png|jpg|gif|webp)$");
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    string Root(string kind) { var p = Path.Combine(Path.GetFullPath(cfg["Storage:Root"] ?? "Uploads"), kind); Directory.CreateDirectory(p); return p; }

    /// <summary>Confere o tipo pelos primeiros bytes (não confia na extensão nem no Content-Type).</summary>
    internal static string? ImageExtension(byte[] head)
    {
        if (head.Length >= 8 && head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47) return "png";
        if (head.Length >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF) return "jpg";
        if (head.Length >= 6 && head[0] == 0x47 && head[1] == 0x49 && head[2] == 0x46 && head[3] == 0x38) return "gif";
        if (head.Length >= 12 && head[0] == 0x52 && head[1] == 0x49 && head[2] == 0x46 && head[3] == 0x46 && head[8] == 0x57 && head[9] == 0x45 && head[10] == 0x42 && head[11] == 0x50) return "webp";
        return null;
    }

    async Task<(string? Url, IActionResult? Error)> Save(string kind, IFormFile? file)
    {
        if (file == null || file.Length <= 0) return (null, BadRequest("Envie uma imagem."));
        if (file.Length > site.MaxImageBytes) return (null, BadRequest($"Imagem maior que {site.Current.MaxImageMB} MB."));
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var bytes = ms.ToArray();
        var ext = ImageExtension(bytes.Take(16).ToArray());
        if (ext == null) return (null, BadRequest("Formato não suportado. Use PNG, JPG, GIF ou WEBP."));
        var name = $"{Guid.NewGuid():N}.{ext}";
        await System.IO.File.WriteAllBytesAsync(Path.Combine(Root(kind), name), bytes);
        return ($"/media/{kind}/{name}", null);
    }

    void DeleteOld(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("/media/")) return;
        var parts = url.Split('/', StringSplitOptions.RemoveEmptyEntries);   // media, kind, file
        if (parts.Length != 3 || !SafeName.IsMatch(parts[2]) || (parts[1] != "avatars" && parts[1] != "icons" && parts[1] != "emojis")) return;
        try { System.IO.File.Delete(Path.Combine(Root(parts[1]), parts[2])); } catch { }
    }

    // ── avatar ─────────────────────────────────────────────────
    [Authorize, HttpPost("api/social/me/avatar"), RequestSizeLimit(MaxImageBytes + 65536), Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("upload")]
    public async Task<IActionResult> UploadAvatar(IFormFile file)
    {
        var (url, err) = await Save("avatars", file); if (err != null) return err;
        var p = await Profile();
        DeleteOld(p.AvatarUrl);
        p.AvatarUrl = url!; p.UpdatedAt = DateTime.UtcNow; await db.SaveChangesAsync();
        await hub.Clients.Group($"user:{Uid}").SendAsync("ProfileUpdated", new { p.UserId, p.DisplayName, p.Bio, p.AvatarUrl, p.Status });
        return Ok(new { AvatarUrl = url });
    }

    [Authorize, HttpDelete("api/social/me/avatar")]
    public async Task<IActionResult> RemoveAvatar()
    {
        var p = await Profile();
        DeleteOld(p.AvatarUrl); p.AvatarUrl = ""; p.UpdatedAt = DateTime.UtcNow; await db.SaveChangesAsync();
        await hub.Clients.Group($"user:{Uid}").SendAsync("ProfileUpdated", new { p.UserId, p.DisplayName, p.Bio, p.AvatarUrl, p.Status });
        return NoContent();
    }

    async Task<UserProfile> Profile()
    {
        var p = await db.UserProfiles.SingleOrDefaultAsync(x => x.UserId == Uid);
        if (p != null) return p;
        var u = await db.Users.FindAsync(Uid);
        p = new UserProfile { UserId = Uid, DisplayName = u?.Username ?? "" };
        db.UserProfiles.Add(p); await db.SaveChangesAsync();
        return p;
    }

    // ── ícone do servidor ──────────────────────────────────────
    [Authorize, HttpPost("api/servers/{serverId:int}/icon"), RequestSizeLimit(MaxImageBytes + 65536), Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("upload")]
    public async Task<IActionResult> UploadIcon(int serverId, IFormFile file)
    {
        if (!await perms.Has(serverId, Uid, Perm.ManageServer)) return Forbid();
        var s = await db.Servers.FirstOrDefaultAsync(x => x.Id == serverId); if (s == null) return NotFound();
        var (url, err) = await Save("icons", file); if (err != null) return err;
        DeleteOld(s.IconUrl); s.IconUrl = url!; await db.SaveChangesAsync();
        await audit.Add(serverId, Uid, "Trocou o ícone do servidor");
        await events.ServerUpdated(serverId);
        return Ok(new { IconUrl = url });
    }

    [Authorize, HttpDelete("api/servers/{serverId:int}/icon")]
    public async Task<IActionResult> RemoveIcon(int serverId)
    {
        if (!await perms.Has(serverId, Uid, Perm.ManageServer)) return Forbid();
        var s = await db.Servers.FirstOrDefaultAsync(x => x.Id == serverId); if (s == null) return NotFound();
        DeleteOld(s.IconUrl); s.IconUrl = ""; await db.SaveChangesAsync();
        await events.ServerUpdated(serverId);
        return NoContent();
    }

    // ── v6.3: imagem de promoção (mensagens do VYRON) — só planos e promoções ──
    [Authorize, HttpPost("api/admin/promo-image"), RequestSizeLimit(MaxImageBytes + 65536), Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("upload")]
    public async Task<IActionResult> UploadPromo(IFormFile file)
    {
        if (await AdminGate.Deny(HttpContext, db, cfg, Uid, StaffRole.Sales) is { } deny) return deny;
        var (url, err) = await Save("promos", file); if (err != null) return err;
        return Ok(new { url });
    }

    // ── arquivos públicos ──────────────────────────────────────
    [AllowAnonymous, HttpGet("media/{kind}/{file}")]
    public IActionResult Get(string kind, string file)
    {
        if ((kind != "avatars" && kind != "icons" && kind != "emojis" && kind != "promos" && kind != "products") || !SafeName.IsMatch(file)) return NotFound();   // v7.31: imagens dos produtos das lojas   // v5.7: emojis do servidor; v6.3: imagens das promoções
        var path = Path.Combine(Root(kind), file);
        if (!System.IO.File.Exists(path)) return NotFound();
        var type = Path.GetExtension(file) switch { ".png" => "image/png", ".jpg" => "image/jpeg", ".gif" => "image/gif", _ => "image/webp" };
        Response.Headers.CacheControl = "public, max-age=31536000, immutable";   // nome é único por upload
        return PhysicalFile(path, type);
    }
}
