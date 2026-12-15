using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v7.01 — Prévia de links (canais de texto e DMs), como no Discord. Só com login.
/// GET /api/embeds?url=…        → título/descrição/site/cor/imagem (204 = o link não tem prévia)
/// GET /api/embeds/img?u=…&amp;s=… → a imagem da prévia (WebP regravado pelo servidor; só com a assinatura que a prévia trouxe)
/// </summary>
[Authorize, ApiController, Route("api/embeds")]
public class EmbedController(LinkPreviews previews) : ControllerBase
{
    [HttpGet, EnableRateLimiting("embed")]
    public async Task<IActionResult> Get([FromQuery] string? url)
    {
        if (previews.Normalize(url) is not Uri u) return NoContent();
        var p = await previews.Get(u);
        if (p == null) return NoContent();
        Response.Headers.CacheControl = "private, max-age=3600";
        return Ok(p);
    }

    [HttpGet("img"), EnableRateLimiting("embedimg")]
    public async Task<IActionResult> Image([FromQuery] string? u, [FromQuery] string? s, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(u) || u.Length > 2048 || !previews.Verify(u, s)) return NotFound();
        var path = await previews.ImageFile(u, ct);
        if (path == null) return NotFound();
        Response.Headers.CacheControl = "private, max-age=86400";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return PhysicalFile(Path.GetFullPath(path), "image/webp");
    }
}
