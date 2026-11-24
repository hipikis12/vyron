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
/// v7.58: com { direct: true } no início e o R2 ligado, arquivos grandes (não imagem/áudio) respondem { direct, partSize, urls } e cada parte vai
///   direto para o R2 por link assinado (PUT); depois POST /api/uploads/{id}/complete. O resto do fluxo ("staged") é igual.
/// Depois: o envio normal do canal ou da DM com o campo "staged" = id (no lugar do arquivo).
/// </summary>
[Authorize, ApiController, Route("api/uploads")]
public sealed class UploadsController(MessageExtras extras, Entitlements ents, IConfiguration cfg, Vyron.Server.Data.AppDbContext db) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public sealed record StartRequest(string? FileName, long Size, string? ContentType, int? ChannelId, bool? Direct = null);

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
        var ctype = string.IsNullOrWhiteSpace(r.ContentType) ? "application/octet-stream" : r.ContentType!;
        // v7.58: envio DIRETO para o R2 (o arquivo não passa pelo servidor). Só para quem avisa que sabe (Direct) e para arquivos
        // grandes que não são imagem nem áudio (essas continuam passando pelo servidor: miniatura, conferência e áudio temporário).
        if (r.Direct == true && R2Store.Instance is { } r2 && r2.DirectMin > 0 && r.Size >= r2.DirectMin && DirectOk(name, ctype))
        {
            var key = MessageExtras.NewStoredName(name);
            var uploadId = await r2.CreateMultipartAsync(key, SecurityPolicy.SafeContentType(ctype), HttpContext.RequestAborted);
            if (uploadId != null)   // (se o R2 não respondeu, cai para o jeito de sempre, logo abaixo)
            {
                var (did, derr) = StagedUploads.CreateDirect(extras.StorageRoot, Uid, name, ctype, r.Size, key, uploadId, r2.PartBytes);
                if (did == null) { R2Store.QueueAbort(key, uploadId); return Conflict(derr); }
                return Ok(DirectInfo(r2, did, key, uploadId, r.Size, new HashSet<int>()));
            }
        }
        var (id, err) = StagedUploads.Create(extras.StorageRoot, Uid, name, ctype, r.Size);
        if (id == null) return Conflict(err);
        return Ok(new { id, chunkSize = StagedUploads.ChunkSize, received = 0L });
    }

    static bool DirectOk(string name, string ctype)
    {
        var c = ctype.ToLowerInvariant();
        if (c.StartsWith("image/") || c.StartsWith("audio/")) return false;
        var ext = Path.GetExtension(name).ToLowerInvariant();
        return ext is not (".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".heic" or ".heif" or ".bmp" or ".svg" or ".avif" or ".mp3" or ".ogg" or ".opus" or ".m4a" or ".wav" or ".webm" or ".aac" or ".flac");
    }

    /// <summary>Resposta do envio direto: tamanho das partes e um link assinado para cada parte que ainda falta.</summary>
    static object DirectInfo(R2Store r2, string id, string key, string uploadId, long size, HashSet<int> have)
    {
        int ps = r2.PartBytes; int n = (int)((size + ps - 1) / ps);
        var urls = new Dictionary<string, string>();
        for (int i = 1; i <= n; i++) if (!have.Contains(i)) urls[i.ToString()] = r2.PresignPart(key, uploadId, i);
        return new { id, direct = true, partSize = ps, parts = n, have = have.OrderBy(x => x).ToArray(), urls, received = (long)have.Count * ps };
    }

    /// <summary>Partes que o R2 já tem e estão do tamanho certo (a última pode ser menor).</summary>
    static HashSet<int> GoodParts(StagedUploads.Meta m, List<(int N, long Size, string ETag)> parts)
    {
        int n = (int)((m.Size + m.PartSize - 1) / m.PartSize); var ok = new HashSet<int>();
        foreach (var p in parts) { long want = p.N == n ? m.Size - (long)(n - 1) * m.PartSize : m.PartSize; if (p.N >= 1 && p.N <= n && p.Size == want) ok.Add(p.N); }
        return ok;
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> Status(string id)
    {
        var m = StagedUploads.Load(extras.StorageRoot, id);
        if (m == null || m.UserId != Uid) return NotFound("Envio não encontrado (expirou?). Envie o arquivo de novo.");
        if (m.Direct)
        {
            if (m.Done) return Ok(new { direct = true, done = true, received = m.Size, size = m.Size });
            var r2 = R2Store.Instance; if (r2 == null) return StatusCode(503, new { error = "O armazenamento não está disponível agora." });
            var parts = await r2.ListPartsAsync(m.Key, m.UploadId, HttpContext.RequestAborted);
            if (parts == null) return NotFound("Envio não encontrado (expirou?). Envie o arquivo de novo.");
            return Ok(DirectInfo(r2, id, m.Key, m.UploadId, m.Size, GoodParts(m, parts)));
        }
        return Ok(new { received = m.Received, size = m.Size });
    }

    /// <summary>v7.58: todas as partes foram enviadas — o servidor confere (número, tamanho de cada uma e total) e manda o R2 juntar.</summary>
    [HttpPost("{id}/complete"), EnableRateLimiting("upload")]
    public async Task<IActionResult> Complete(string id)
    {
        var m = StagedUploads.Load(extras.StorageRoot, id);
        if (m == null || m.UserId != Uid || !m.Direct) return NotFound("Envio não encontrado (expirou?). Envie o arquivo de novo.");
        if (m.Done) return Ok(new { done = true });
        var r2 = R2Store.Instance; if (r2 == null) return StatusCode(503, new { error = "O armazenamento não está disponível agora." });
        var parts = await r2.ListPartsAsync(m.Key, m.UploadId, HttpContext.RequestAborted);
        if (parts == null) return NotFound("Envio não encontrado (expirou?). Envie o arquivo de novo.");
        int n = (int)((m.Size + m.PartSize - 1) / m.PartSize);
        var good = GoodParts(m, parts);
        // partes demais, repetidas ou com tamanho errado = envio adulterado ou com defeito: cancela tudo
        if (parts.Count != good.Count || parts.Any(p => p.N > n) ) { await r2.AbortMultipartAsync(m.Key, m.UploadId); StagedUploads.Delete(extras.StorageRoot, id); return BadRequest(new { error = "O arquivo enviado não confere com o tamanho combinado. Envie de novo." }); }
        if (good.Count != n) return Conflict(new { error = "Faltam partes do arquivo.", missing = Enumerable.Range(1, n).Where(i => !good.Contains(i)).ToArray() });
        if (!await r2.CompleteMultipartAsync(m.Key, m.UploadId, parts, HttpContext.RequestAborted) || await r2.HeadAsync(m.Key, HttpContext.RequestAborted) != m.Size)
        {
            await r2.DeleteAsync(m.Key); StagedUploads.Delete(extras.StorageRoot, id);
            return StatusCode(502, new { error = "Não deu para juntar o arquivo. Envie de novo." });
        }
        StagedUploads.MarkDone(extras.StorageRoot, id);
        return Ok(new { done = true });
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
        if (m.Direct) { if (m.Done) R2Store.QueueDelete(m.Key); else R2Store.QueueAbort(m.Key, m.UploadId); }   // v7.58
        StagedUploads.Delete(extras.StorageRoot, id);
        return NoContent();
    }
}
