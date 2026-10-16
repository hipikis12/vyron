using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Vyron.Server.Data;
using Vyron.Server.Hubs;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>v6.22 — Sons escolhidos no painel: o app e a web pedem a escolha e baixam os arquivos (sem login: são só sons).</summary>
[ApiController, Route("api/sounds")]
public sealed class SoundsController(SoundLibrary sounds) : ControllerBase
{
    [HttpGet, AllowAnonymous]
    public IActionResult Get()
    {
        var all = sounds.All().ToDictionary(x => x.Id);
        var v = sounds.Version;
        return Ok(new
        {
            version = v,
            slots = sounds.Choices().ToDictionary(x => x.Key, x => x.Value == "" || !all.ContainsKey(x.Value) ? null
                : (object)new { id = x.Value, ext = all[x.Value].Ext, url = $"/api/sounds/file/{x.Value}", loop = SoundLibrary.Slots.First(s => s.Key == x.Key).Loop })
        });
    }

    /// <summary>O arquivo do som. O id nunca muda de conteúdo (som novo = id novo): guarda por 30 dias.</summary>
    [HttpGet("file/{id}"), AllowAnonymous]
    public IActionResult File(string id)
    {
        if (id.Length > 40 || !id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')) return NotFound();
        var f = sounds.FileOf(id);
        if (f == null) return NotFound();
        Response.Headers.CacheControl = "public, max-age=2592000, immutable";
        return PhysicalFile(Path.GetFullPath(f.Value.Path), f.Value.Type);
    }
}

/// <summary>v6.22 — Painel /admin › Sons: enviar, ouvir, renomear, apagar e escolher o som de cada evento (Suporte técnico).</summary>
[Authorize, ApiController, Route("api/admin/sounds"), EnableRateLimiting("admin"), TypeFilter(typeof(AdminAuditFilter))]
public sealed class AdminSoundsController(AppDbContext db, IConfiguration cfg, SoundLibrary sounds, IHubContext<ChatHub> hub) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    Task<ObjectResult?> Gate() => AdminGate.Deny(HttpContext, db, cfg, Uid, StaffRole.Tech);

    public sealed record ChoicesRequest(Dictionary<string, string>? Slots);
    public sealed record RenameRequest(string? Name);

    [HttpGet]
    public async Task<IActionResult> Get()
    {
        if (await Gate() is { } deny) return deny;
        return Ok(new
        {
            slots = sounds.Choices(),
            events = SoundLibrary.Slots.Select(s => new { s.Key, s.Label, s.Hint, s.Loop, s.Default }),
            library = sounds.All().Select(s => new { s.Id, s.Name, s.Builtin, s.Ext, s.Size, url = $"/api/sounds/file/{s.Id}" }),
            maxBytes = SoundLibrary.MaxBytes
        });
    }

    [HttpPut("slots")]
    public async Task<IActionResult> SetSlots(ChoicesRequest r)
    {
        if (await Gate() is { } deny) return deny;
        if (sounds.SetChoices(r.Slots ?? new()) is string err) return BadRequest(err);
        await hub.Clients.All.SendAsync("SoundsChanged", sounds.Version);
        return Ok(new { slots = sounds.Choices() });
    }

    [HttpPost, RequestSizeLimit(SoundLibrary.MaxBytes + 64 * 1024)]
    public async Task<IActionResult> Upload(IFormFile? file, [FromForm] string? name)
    {
        if (await Gate() is { } deny) return deny;
        if (file == null || file.Length == 0) return BadRequest("Escolha um arquivo de som.");
        if (file.Length > SoundLibrary.MaxBytes) return BadRequest("O som precisa ter até 1 MB.");
        using var ms = new MemoryStream(); await file.CopyToAsync(ms);
        var (snd, err) = sounds.Add(string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(file.FileName) : name!, ms.ToArray());
        if (err != null) return BadRequest(err);
        return Ok(new { snd!.Id, snd.Name, snd.Builtin, snd.Ext, snd.Size, url = $"/api/sounds/file/{snd.Id}" });
    }

    [HttpPatch("{id}")]
    public async Task<IActionResult> Rename(string id, RenameRequest r)
    {
        if (await Gate() is { } deny) return deny;
        if (sounds.Rename(id, r.Name ?? "") is string err) return BadRequest(err);
        return NoContent();
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(string id)
    {
        if (await Gate() is { } deny) return deny;
        if (sounds.Delete(id) is string err) return BadRequest(err);
        await hub.Clients.All.SendAsync("SoundsChanged", sounds.Version);
        return NoContent();
    }
}
