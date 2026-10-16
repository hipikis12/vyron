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

/// <summary>
/// v5.7 — Emojis personalizados do servidor. Usados como :nome: nas mensagens e nas reações.
/// Quem tem "Gerenciar servidor" envia/remove; todos os membros veem. Imagem até 512 KB (PNG, JPG, GIF ou WEBP),
/// conferida pelos primeiros bytes; fica em Uploads/emojis e é pública em /media/emojis/{arquivo}.
/// </summary>
[Authorize, ApiController, Route("api/servers/{serverId:int}/emojis")]
public sealed class EmojiController(AppDbContext db, IConfiguration cfg, ServerPermissionService perms, ServerEvents events, AuditLog audit, SiteConfig site) : ControllerBase
{
    public const int MaxPerServer = 50;
    const long MaxBytes = 4L * 1024 * 1024;   // teto do pedido; o limite real vem do painel (SiteConfig)
    public static readonly Regex NameRule = new("^[a-z0-9_]{2,32}$");
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public sealed record EmojiDto(int Id, string Name, string Url);

    [HttpGet]
    public async Task<IActionResult> List(int serverId)
    {
        if (await perms.Role(serverId, Uid) == null) return Forbid();
        return Ok(await db.ServerEmojis.AsNoTracking().Where(e => e.ServerId == serverId).OrderBy(e => e.Name)
            .Select(e => new EmojiDto(e.Id, e.Name, e.Url)).ToListAsync());
    }

    [HttpPost, RequestSizeLimit(MaxBytes + 65536), EnableRateLimiting("upload")]
    public async Task<IActionResult> Upload(int serverId, [FromForm] string? name, IFormFile? file)
    {
        if (!await perms.Has(serverId, Uid, Perm.ManageServer)) return Forbid();
        var n = (name ?? "").Trim().Trim(':').ToLowerInvariant();
        if (!NameRule.IsMatch(n)) return BadRequest("Nome do emoji: 2 a 32 letras minúsculas, números ou _ (ex.: festa_boa).");
        if (await db.ServerEmojis.CountAsync(e => e.ServerId == serverId) >= MaxPerServer) return BadRequest($"O servidor já tem {MaxPerServer} emojis (o máximo). Remova algum antes.");
        if (await db.ServerEmojis.AnyAsync(e => e.ServerId == serverId && e.Name == n)) return Conflict($"Já existe um emoji :{n}:.");
        if (file == null || file.Length <= 0) return BadRequest("Envie uma imagem.");
        if (file.Length > site.MaxEmojiBytes) return BadRequest($"O emoji pode ter no máximo {site.Current.MaxEmojiKB} KB.");
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var bytes = ms.ToArray();
        var ext = MediaController.ImageExtension(bytes.Take(16).ToArray());
        if (ext == null) return BadRequest("Formato não suportado. Use PNG, JPG, GIF ou WEBP.");
        var dir = Path.Combine(Path.GetFullPath(cfg["Storage:Root"] ?? "Uploads"), "emojis");
        Directory.CreateDirectory(dir);
        var stored = $"{Guid.NewGuid():N}.{ext}";
        await System.IO.File.WriteAllBytesAsync(Path.Combine(dir, stored), bytes);
        var e = new ServerEmoji { ServerId = serverId, Name = n, Url = $"/media/emojis/{stored}", CreatedByUserId = Uid };
        db.ServerEmojis.Add(e);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException)
        {
            try { System.IO.File.Delete(Path.Combine(dir, stored)); } catch { }
            return Conflict($"Já existe um emoji :{n}:.");
        }
        await audit.Add(serverId, Uid, "Adicionou um emoji", null, $":{n}:");
        await events.Send(serverId, "EmojisChanged", serverId);
        return Ok(new EmojiDto(e.Id, e.Name, e.Url));
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int serverId, int id)
    {
        if (!await perms.Has(serverId, Uid, Perm.ManageServer)) return Forbid();
        var e = await db.ServerEmojis.FirstOrDefaultAsync(x => x.Id == id && x.ServerId == serverId);
        if (e == null) return NotFound();
        db.ServerEmojis.Remove(e);
        // as reações com esse emoji somem junto (senão ficariam como texto ":nome:")
        var channelIds = db.Channels.Where(c => c.ServerId == serverId).Select(c => c.Id);
        var msgIds = db.Messages.Where(m => channelIds.Contains(m.ChannelId)).Select(m => m.Id);
        var tag = $":{e.Name}:";
        await db.MessageReactions.Where(r => r.Scope == "c" && r.Emoji == tag && msgIds.Contains(r.MessageId)).ExecuteDeleteAsync();
        await db.SaveChangesAsync();
        DeleteFile(e.Url);
        await audit.Add(serverId, Uid, "Removeu um emoji", null, tag);
        await events.Send(serverId, "EmojisChanged", serverId);
        return NoContent();
    }

    /// <summary>Apaga o arquivo do emoji (url no formato /media/emojis/{arquivo}).</summary>
    internal void DeleteFile(string url) => DeleteFiles(cfg, [url]);

    internal static void DeleteFiles(IConfiguration cfg, IEnumerable<string> urls)
    {
        var dir = Path.Combine(Path.GetFullPath(cfg["Storage:Root"] ?? "Uploads"), "emojis");
        foreach (var url in urls)
        {
            var file = (url ?? "").StartsWith("/media/emojis/") ? url![14..] : "";
            if (!Regex.IsMatch(file, "^[a-f0-9]{32}\\.(png|jpg|gif|webp)$")) continue;
            try { System.IO.File.Delete(Path.Combine(dir, file)); } catch { }
        }
    }
}
