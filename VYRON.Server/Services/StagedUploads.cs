using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Vyron.Server.Services;

/// <summary>
/// v6.18 — Envio de arquivos em pedaços, com retomada.
///  • A Cloudflare (planos Free/Pro) recusa qualquer pedido acima de 100 MB: arquivos maiores que isso não chegavam.
///  • Em internet ruim, um envio grande que caía no meio recomeçava do zero.
/// Agora o app e a web mandam arquivos grandes em pedaços de 8 MB para uma área de espera (Uploads/staging); se um pedaço
/// falhar, mandam de novo só ele. No fim, o envio normal (canal ou DM) recebe "staged=ID" no lugar do arquivo e tudo segue
/// igual (limite do plano, espaço do servidor, tipos proibidos...). Pedaços de quem não terminou somem em 24 h.
/// </summary>
public static class StagedUploads
{
    public const int ChunkSize = 8 * 1024 * 1024;
    public const int MaxActivePerUser = 3;
    static readonly Regex IdRx = new("^[a-f0-9]{32}$", RegexOptions.Compiled);
    static readonly ConcurrentDictionary<string, SemaphoreSlim> Locks = new();
    static DateTime _lastCleanup = DateTime.MinValue;

    public sealed class Meta
    {
        public int UserId { get; set; }
        public string Name { get; set; } = "";
        public string ContentType { get; set; } = "application/octet-stream";
        public long Size { get; set; }
        public long Received { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        // v7.58: envio direto para o R2 (o arquivo não passa pelo servidor)
        public bool Direct { get; set; }
        public string Key { get; set; } = "";        // nome final do arquivo no R2 (= StoredName)
        public string UploadId { get; set; } = "";   // número do envio em partes no R2
        public int PartSize { get; set; }
        public bool Done { get; set; }               // todas as partes chegaram e o R2 juntou
    }

    public static string Dir(string root) => Path.Combine(root, "staging");
    static string PartPath(string root, string id) => Path.Combine(Dir(root), id + ".part");
    static string MetaPath(string root, string id) => Path.Combine(Dir(root), id + ".json");
    public static bool ValidId(string? id) => id != null && IdRx.IsMatch(id);

    public static Meta? Load(string root, string id)
    {
        if (!ValidId(id)) return null;
        try { var p = MetaPath(root, id); return File.Exists(p) ? JsonSerializer.Deserialize<Meta>(File.ReadAllText(p)) : null; }
        catch { return null; }
    }

    static void Save(string root, string id, Meta m)
    {
        var p = MetaPath(root, id); var tmp = p + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(m));
        File.Move(tmp, p, true);
    }

    /// <summary>Começa um envio. Erro = mensagem para a pessoa.</summary>
    public static (string? Id, string? Error) Create(string root, int userId, string name, string contentType, long size)
    {
        Directory.CreateDirectory(Dir(root));
        Cleanup(root, TimeSpan.FromHours(24));
        int active = 0;
        foreach (var f in Directory.EnumerateFiles(Dir(root), "*.json"))
        {
            try { if (JsonSerializer.Deserialize<Meta>(File.ReadAllText(f))?.UserId == userId) active++; } catch { }
        }
        if (active >= MaxActivePerUser) return (null, "Você já tem envios grandes em andamento. Espere terminar (ou cancele) e tente de novo.");
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        Save(root, id, new Meta { UserId = userId, Name = name, ContentType = contentType, Size = size });
        File.WriteAllBytes(PartPath(root, id), Array.Empty<byte>());
        return (id, null);
    }

    /// <summary>v7.58: começa um envio DIRETO para o R2 (sem arquivo local). Erro = mensagem para a pessoa.</summary>
    public static (string? Id, string? Error) CreateDirect(string root, int userId, string name, string contentType, long size, string key, string uploadId, int partSize)
    {
        Directory.CreateDirectory(Dir(root));
        Cleanup(root, TimeSpan.FromHours(24));
        int active = 0;
        foreach (var f in Directory.EnumerateFiles(Dir(root), "*.json"))
        {
            try { if (JsonSerializer.Deserialize<Meta>(File.ReadAllText(f))?.UserId == userId) active++; } catch { }
        }
        if (active >= MaxActivePerUser) return (null, "Você já tem envios grandes em andamento. Espere terminar (ou cancele) e tente de novo.");
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        Save(root, id, new Meta { UserId = userId, Name = name, ContentType = contentType, Size = size, Direct = true, Key = key, UploadId = uploadId, PartSize = partSize });
        return (id, null);
    }

    public static void MarkDone(string root, string id) { var m = Load(root, id); if (m == null) return; m.Done = true; m.Received = m.Size; Save(root, id, m); }

    /// <summary>
    /// Grava um pedaço que começa em <paramref name="offset"/>. Tem que continuar de onde parou (Received); um pedaço
    /// interrompido no meio não conta e é sobrescrito na próxima tentativa.
    /// </summary>
    public static async Task<(int Status, long Received, string? Error)> Append(string root, string id, int userId, long offset, Stream body, CancellationToken ct)
    {
        if (!ValidId(id)) return (404, 0, "Envio não encontrado.");
        var gate = Locks.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            var m = Load(root, id);
            if (m == null || m.UserId != userId) return (404, 0, "Envio não encontrado (expirou?). Envie o arquivo de novo.");
            if (m.Direct) return (409, m.Received, "Este envio vai direto para o armazenamento.");
            if (offset != m.Received) return (409, m.Received, "Pedaço fora de ordem.");
            long max = Math.Min(ChunkSize, m.Size - offset);
            if (max <= 0) return (409, m.Received, "O arquivo já chegou inteiro.");
            long written = 0;
            await using (var fs = new FileStream(PartPath(root, id), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                fs.SetLength(offset);   // sobra de uma tentativa que caiu no meio
                fs.Position = offset;
                var buf = new byte[81920];
                int n;
                while ((n = await body.ReadAsync(buf, ct)) > 0)
                {
                    if (written + n > max) return (413, m.Received, "Pedaço maior que o combinado.");
                    await fs.WriteAsync(buf.AsMemory(0, n), ct);
                    written += n;
                }
                await fs.FlushAsync(ct);
            }
            if (written == 0) return (400, m.Received, "Pedaço vazio.");
            m.Received = offset + written;
            Save(root, id, m);
            return (200, m.Received, null);
        }
        finally { gate.Release(); }
    }

    /// <summary>O arquivo inteiro, pronto para o envio normal (null = não existe, é de outra pessoa ou não terminou).</summary>
    public static StagedFile? Take(string root, string id, int userId)
    {
        var m = Load(root, id);
        if (m == null || m.UserId != userId) return null;
        if (m.Direct) return m.Done && R2Store.On ? new StagedFile(root, id, "", m) : null;   // v7.58: já está no R2 (juntado e conferido)
        if (m.Received != m.Size) return null;
        var part = PartPath(root, id);
        if (!File.Exists(part) || new FileInfo(part).Length != m.Size) return null;
        return new StagedFile(root, id, part, m);
    }

    public static void Delete(string root, string id)
    {
        if (!ValidId(id)) return;
        Locks.TryRemove(id, out _);
        try { File.Delete(PartPath(root, id)); } catch { }
        try { File.Delete(MetaPath(root, id)); } catch { }
    }

    /// <summary>Apaga envios abandonados (no máximo uma varredura por minuto).</summary>
    public static void Cleanup(string root, TimeSpan maxAge, bool force = false)
    {
        if (!force && DateTime.UtcNow - _lastCleanup < TimeSpan.FromMinutes(1)) return;
        _lastCleanup = DateTime.UtcNow;
        var dir = Dir(root);
        if (!Directory.Exists(dir)) return;
        var limit = DateTime.UtcNow - maxAge;
        foreach (var f in new DirectoryInfo(dir).EnumerateFiles())
            if (f.LastWriteTimeUtc < limit) {
                if (f.Extension == ".json") { try { var dm = JsonSerializer.Deserialize<Meta>(File.ReadAllText(f.FullName)); if (dm is { Direct: true, Done: false }) R2Store.QueueAbort(dm.Key, dm.UploadId); } catch { } }   // v7.58: parte abandonada no R2 também é cancelada
                try { f.Delete(); Locks.TryRemove(Path.GetFileNameWithoutExtension(f.Name), out _); } catch { }
            }
    }
}

/// <summary>Arquivo montado a partir dos pedaços, entregue ao envio normal como se tivesse vindo de uma vez.</summary>
public sealed class StagedFile(string root, string id, string partPath, StagedUploads.Meta meta) : Microsoft.AspNetCore.Http.IFormFile
{
    public string PartPath => partPath;
    /// <summary>v7.58: o arquivo já está no R2 (envio direto).</summary>
    public bool Remote => meta.Direct;
    public string RemoteKey => meta.Key;
    public void Finish() => StagedUploads.Delete(root, id);
    public string ContentType => meta.ContentType;
    public string ContentDisposition => "form-data; name=\"file\"; filename=\"" + meta.Name.Replace("\"", "") + "\"";
    public Microsoft.AspNetCore.Http.IHeaderDictionary Headers { get; } = new Microsoft.AspNetCore.Http.HeaderDictionary();
    public long Length => meta.Size;
    public string Name => "file";
    public string FileName => meta.Name;
    public Stream OpenReadStream() => File.OpenRead(partPath);
    public void CopyTo(Stream target) { using var s = OpenReadStream(); s.CopyTo(target); }
    public async Task CopyToAsync(Stream target, CancellationToken cancellationToken = default) { await using var s = OpenReadStream(); await s.CopyToAsync(target, cancellationToken); }

    /// <summary>Move para o lugar definitivo (sem copiar 500 MB de novo) e apaga o registro do envio.</summary>
    public void MoveTo(string dest)
    {
        File.Move(partPath, dest);
        StagedUploads.Delete(root, id);
    }
}
