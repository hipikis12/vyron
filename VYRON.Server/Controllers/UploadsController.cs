using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v6.18 — Envio de arquivos grandes em pedaços (veja StagedUploads):
///   POST   /api/uploads               { fileName, size, contentType, channelId? } → { id, chunkSize, received }
///   PUT    /api/uploads/{id}?offset=N corpo = pedaço (até 8 MB)                → { received, size }
///   GET    /api/uploads/{id}                                                    → { received, size }  (para retomar)
///   DELETE /api/uploads/{id}                                                    → cancela
/// Depois: o envio normal do canal ou da DM com o campo "staged" = id (no lugar do arquivo).
/// </summary>
[Authorize, ApiController, Route("api/uploads")]
public sealed class UploadsController(MessageExtras extras, Entitlements ents, IConfiguration cfg, Vyron.Server.Data.AppDbContext db) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public sealed record StartRequest(string? FileName, long Size, string? ContentType, int? ChannelId);

    [HttpPost, EnableRateLimiting("upload")]
    public async Task<IActionResult> Start(StartRequest r)
    {
        var name = SecurityPolicy.CleanFileName(r.FileName ?? "arquivo");
        if (r.Size <= 0) return BadRequest("Arquivo vazio.");
        if (SecurityPolicy.BlockedExtension(cfg, name)) return BadRequest("Esse tipo de arquivo não é permitido por segurança.");
        int? server = r.ChannelId is int cid ? await ents.ServerOfChannel(cid) : null;
        if (SecurityPolicy.IsExecutable(name) && await SecurityPolicy.ServerBlocksExecutables(db, server)) return BadRequest(SecurityPolicy.ExecutableBlocked);   // v7.25: antes de mandar os pedaços
        var maxUp = await ents.MaxUploadBytes(Uid, server);
        if (r.Size > maxUp) return BadRequest($"Arquivo maior que o limite de {maxUp / 1048576} MB" + (maxUp < extras.MaxUploadBytes ? " do seu plano (o Premium envia arquivos maiores)." : "."));
        var (id, err) = StagedUploads.Create(extras.StorageRoot, Uid, name, string.IsNullOrWhiteSpace(r.ContentType) ? "application/octet-stream" : r.ContentType!, r.Size);
        if (id == null) return Conflict(err);
        return Ok(new { id, chunkSize = StagedUploads.ChunkSize, received = 0L });
    }

    [HttpGet("{id}")]
    public IActionResult Status(string id)
    {
        var m = StagedUploads.Load(extras.StorageRoot, id);
        if (m == null || m.UserId != Uid) return NotFound("Envio não encontrado (expirou?). Envie o arquivo de novo.");
        return Ok(new { received = m.Received, size = m.Size });
    }

    [HttpPut("{id}"), EnableRateLimiting("chunk"), RequestSizeLimit(StagedUploads.ChunkSize + 64 * 1024)]
    public async Task<IActionResult> Chunk(string id, [FromQuery] long offset, CancellationToken ct)
    {
        var (status, received, err) = await StagedUploads.Append(extras.StorageRoot, id, Uid, offset, Request.Body, ct);
        if (status == 200) return Ok(new { received });
        // 409: o cliente continua de "received" (um pedaço chegou mas a resposta se perdeu, por exemplo)
        return StatusCode(status, new { error = err, received });
    }

    [HttpDelete("{id}")]
    public IActionResult Cancel(string id)
    {
        var m = StagedUploads.Load(extras.StorageRoot, id);
        if (m == null || m.UserId != Uid) return NotFound();
        StagedUploads.Delete(extras.StorageRoot, id);
        return NoContent();
    }
}
