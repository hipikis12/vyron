using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Models;

namespace Vyron.Server.Controllers;

/// <summary>Figurinha que vai junto da mensagem (o app monta os endereços /api/stickers/{Key}/img e /snd).</summary>
public sealed record StickerDto(string Key, bool Animated, bool Sound, int SoundMs);

/// <summary>
/// v7.64 — figurinhas (como as do WhatsApp: WEBP animado ou parado, PNG, GIF, JPG) com som opcional que toca quando tocam nela.
/// Cada pessoa tem a sua coleção ("Minhas figurinhas", até 300). Só manda figurinha que está na própria coleção; quem recebe pode salvar.
/// Arquivos conferidos pelos primeiros bytes (não confia no nome nem no tipo dito pelo app), guardados em Uploads/stickers
/// (fora da raiz: não vão para o R2) e entregues só para quem está logado, com cache longo (o arquivo de uma chave nunca muda).
/// </summary>
[Authorize, ApiController, Route("api/stickers")]
public sealed class StickersController(AppDbContext db, IConfiguration cfg) : ControllerBase
{
    public const int MaxPerUser = 300;
    public const long MaxImageBytes = 1024 * 1024;
    public const long MaxSoundBytes = 1024 * 1024;
    public const string Text = "🏷️ Figurinha";
    public const int MaxSide = 1024;          // v7.66: figurinha maior que 1024×1024 é recusada (imagem "bomba" que trava quem abre)
    public const int MaxNewPerDay = 60;        // v7.66: figurinhas NOVAS por pessoa por dia (sem isso dava para encher o disco criando e tirando)
    static readonly Regex KeyRx = new("^[a-f0-9]{32}$", RegexOptions.Compiled);
    static readonly Regex StoredRx = new("^[a-f0-9]{32}\\.(webp|png|gif|jpg|m4a|ogg|webm|mp3|wav)$", RegexOptions.Compiled);
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    string Dir() { var p = Path.Combine(Path.GetFullPath(cfg["Storage:Root"] ?? "Uploads"), "stickers"); Directory.CreateDirectory(p); return p; }

    public static StickerDto ToDto(Sticker s) => new(s.Key, s.Animated, s.SoundStored.Length > 0, s.SoundMs);
    public static bool ValidKey(string? k) => k != null && KeyRx.IsMatch(k);

    /// <summary>Figurinha da coleção da pessoa (para mandar). null = não tem.</summary>
    public static async Task<Sticker?> Mine(AppDbContext db, int uid, string? key)
    {
        if (!ValidKey(key)) return null;
        return await (from s in db.Stickers.AsNoTracking() join u in db.UserStickers.AsNoTracking() on s.Id equals u.StickerId
                      where s.Key == key && u.UserId == uid select s).FirstOrDefaultAsync();
    }

    /// <summary>Figurinhas das mensagens (por id) — para o histórico.</summary>
    public static async Task<Dictionary<long, StickerDto>> Of(AppDbContext db, IEnumerable<long?> ids)
    {
        var l = ids.Where(x => x != null).Select(x => x!.Value).Distinct().ToList();
        if (l.Count == 0) return new();
        return (await db.Stickers.AsNoTracking().Where(s => l.Contains(s.Id)).ToListAsync()).ToDictionary(s => s.Id, ToDto);
    }

    /// <summary>Tipo da imagem pelos primeiros bytes e se ela é animada (WEBP com ANIM, GIF com várias imagens, PNG animado).</summary>
    internal static (string Ext, string Mime, bool Animated)? ImageInfo(byte[] b)
    {
        var ext = MediaController.ImageExtension(b.Take(16).ToArray());
        if (ext == null) return null;
        bool anim = ext switch
        {
            "webp" => b.Length > 21 && b[12] == 'V' && b[13] == 'P' && b[14] == '8' && b[15] == 'X' && (b[20] & 0x02) != 0,
            "gif" => Count(b, "NETSCAPE2.0"u8) > 0,
            "png" => IndexOf(b, "acTL"u8, 4096) >= 0,
            _ => false
        };
        var mime = ext switch { "webp" => "image/webp", "png" => "image/png", "gif" => "image/gif", _ => "image/jpeg" };
        return (ext, mime, anim);
    }

    /// <summary>Tipo do som pelos primeiros bytes.</summary>
    internal static (string Ext, string Mime)? SoundInfo(byte[] b)
    {
        if (b.Length < 12) return null;
        if (b[4] == 'f' && b[5] == 't' && b[6] == 'y' && b[7] == 'p') return ("m4a", "audio/mp4");
        if (b[0] == 'O' && b[1] == 'g' && b[2] == 'g' && b[3] == 'S') return ("ogg", "audio/ogg");
        if (b[0] == 0x1A && b[1] == 0x45 && b[2] == 0xDF && b[3] == 0xA3) return ("webm", "audio/webm");
        if ((b[0] == 'I' && b[1] == 'D' && b[2] == '3') || (b[0] == 0xFF && (b[1] & 0xE0) == 0xE0)) return ("mp3", "audio/mpeg");
        if (b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'A' && b[10] == 'V' && b[11] == 'E') return ("wav", "audio/wav");
        return null;
    }

    /// <summary>v7.66: largura e altura declaradas no arquivo (PNG, GIF, JPEG, WEBP). null = não deu para ler (recusa).</summary>
    internal static (int W, int H)? Dimensions(byte[] b, string ext)
    {
        try
        {
            switch (ext)
            {
                case "png": if (b.Length >= 24) return (BE32(b, 16), BE32(b, 20)); break;
                case "gif": if (b.Length >= 10) return (b[6] | b[7] << 8, b[8] | b[9] << 8); break;
                case "webp":
                    if (b.Length < 30) break;
                    var chunk = System.Text.Encoding.ASCII.GetString(b, 12, 4);
                    if (chunk == "VP8X") return (1 + (b[24] | b[25] << 8 | b[26] << 16), 1 + (b[27] | b[28] << 8 | b[29] << 16));
                    if (chunk == "VP8 " && b.Length >= 30) return ((b[26] | b[27] << 8) & 0x3FFF, (b[28] | b[29] << 8) & 0x3FFF);
                    if (chunk == "VP8L" && b.Length >= 25) { int x = b[21] | b[22] << 8 | b[23] << 16 | b[24] << 24; return (1 + (x & 0x3FFF), 1 + ((x >> 14) & 0x3FFF)); }
                    break;
                case "jpg":
                    for (int i = 2; i + 9 < b.Length;)
                    {
                        if (b[i] != 0xFF) { i++; continue; }
                        int m = b[i + 1];
                        if (m == 0xD8 || m == 0x01 || (m >= 0xD0 && m <= 0xD7) || m == 0xFF) { i++; continue; }
                        int len = b[i + 2] << 8 | b[i + 3];
                        if (m >= 0xC0 && m <= 0xCF && m != 0xC4 && m != 0xC8 && m != 0xCC) return (b[i + 7] << 8 | b[i + 8], b[i + 5] << 8 | b[i + 6]);
                        i += 2 + len;
                    }
                    break;
            }
        }
        catch { }
        return null;
    }
    static int BE32(byte[] b, int o) => b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3];

    static int IndexOf(byte[] b, ReadOnlySpan<byte> pat, int limit) { var n = Math.Min(b.Length, limit); return b.AsSpan(0, n).IndexOf(pat); }
    static int Count(byte[] b, ReadOnlySpan<byte> pat) => b.AsSpan().IndexOf(pat) >= 0 ? 1 : 0;

    [HttpGet]
    public async Task<IActionResult> List()
    {
        var rows = await (from u in db.UserStickers.AsNoTracking() join s in db.Stickers.AsNoTracking() on u.StickerId equals s.Id
                          where u.UserId == Uid orderby u.Id descending select s).Take(MaxPerUser).ToListAsync();
        return Ok(rows.Select(ToDto));
    }

    /// <summary>Nova figurinha: imagem (até 1 MB) e, se quiser, um som (até 1 MB, de 0,3 a 15 segundos). Já entra na coleção.</summary>
    [HttpPost, RequestSizeLimit(MaxImageBytes + MaxSoundBytes + 65536), EnableRateLimiting("upload")]
    public async Task<IActionResult> Create(IFormFile? image, IFormFile? sound, [FromForm] int soundMs = 0)
    {
        if (image == null || image.Length <= 0) return BadRequest("Envie a imagem da figurinha.");
        if (image.Length > MaxImageBytes) return BadRequest("A figurinha pode ter no máximo 1 MB.");
        if (sound != null && sound.Length > MaxSoundBytes) return BadRequest("O som da figurinha pode ter no máximo 1 MB.");
        if (await db.UserStickers.CountAsync(x => x.UserId == Uid) >= MaxPerUser) return BadRequest($"Você já tem {MaxPerUser} figurinhas (o máximo). Remova alguma antes.");
        var img = await Bytes(image);
        var ii = ImageInfo(img);
        if (ii == null) return BadRequest("Formato não suportado. Use WEBP (como as do WhatsApp), PNG, GIF ou JPG.");
        var dim = Dimensions(img, ii.Value.Ext);   // v7.66
        if (dim is not { } d || d.W < 1 || d.H < 1) return BadRequest("Não deu para ler o tamanho da imagem. Use WEBP, PNG, GIF ou JPG.");
        if (d.W > MaxSide || d.H > MaxSide) return BadRequest($"A figurinha pode ter no máximo {MaxSide}×{MaxSide} pixels (as do WhatsApp têm 512×512).");
        byte[]? snd = null; (string Ext, string Mime)? si = null;
        if (sound != null && sound.Length > 0)
        {
            if (soundMs < 300 || soundMs > 15000) return BadRequest("O som da figurinha precisa ter de 0,3 a 15 segundos.");
            snd = await Bytes(sound);
            si = SoundInfo(snd);
            if (si == null) return BadRequest("Som não suportado. Use M4A, MP3, OGG, WEBM ou WAV.");
        }
        var key = KeyOf(img, snd);
        var s = await db.Stickers.FirstOrDefaultAsync(x => x.Key == key);
        if (s == null)
        {
            var since = DateTime.UtcNow.AddDays(-1);   // v7.66: limite de figurinhas novas por dia
            if (await db.Stickers.CountAsync(x => x.CreatedByUserId == Uid && x.CreatedAt > since) >= MaxNewPerDay)
                return StatusCode(429, $"Você já criou {MaxNewPerDay} figurinhas hoje. Tente de novo amanhã.");
            var dir = Dir();
            var imgName = $"{key}.{ii.Value.Ext}";
            await System.IO.File.WriteAllBytesAsync(Path.Combine(dir, imgName), img);
            string sndName = "";
            if (snd != null) { sndName = $"{KeyOf(snd, null)}.{si!.Value.Ext}"; await System.IO.File.WriteAllBytesAsync(Path.Combine(dir, sndName), snd); }
            s = new Sticker { Key = key, ImageStored = imgName, ImageType = ii.Value.Mime, Animated = ii.Value.Animated, SoundStored = sndName, SoundType = si?.Mime ?? "", SoundMs = snd != null ? soundMs : 0, CreatedByUserId = Uid };
            db.Stickers.Add(s);
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateException) { db.ChangeTracker.Clear(); s = await db.Stickers.FirstAsync(x => x.Key == key); }   // duas pessoas ao mesmo tempo
        }
        await AddToMine(s.Id);
        return Ok(ToDto(s));
    }

    /// <summary>Salvar nas minhas figurinhas uma que recebi.</summary>
    [HttpPost("{key}/save"), EnableRateLimiting("write")]
    public async Task<IActionResult> Save(string key)
    {
        if (!ValidKey(key)) return NotFound();
        var s = await db.Stickers.AsNoTracking().FirstOrDefaultAsync(x => x.Key == key);
        if (s == null) return NotFound();
        if (!await db.UserStickers.AnyAsync(x => x.UserId == Uid && x.StickerId == s.Id))
        {
            if (await db.UserStickers.CountAsync(x => x.UserId == Uid) >= MaxPerUser) return BadRequest($"Você já tem {MaxPerUser} figurinhas (o máximo). Remova alguma antes.");
            await AddToMine(s.Id);
        }
        return Ok(ToDto(s));
    }

    /// <summary>Tirar da minha coleção (as mensagens já enviadas continuam mostrando a figurinha).</summary>
    [HttpDelete("{key}"), EnableRateLimiting("write")]
    public async Task<IActionResult> Remove(string key)
    {
        if (!ValidKey(key)) return NotFound();
        var s = await db.Stickers.AsNoTracking().FirstOrDefaultAsync(x => x.Key == key);
        if (s != null)
        {
            await db.UserStickers.Where(x => x.UserId == Uid && x.StickerId == s.Id).ExecuteDeleteAsync();
            // v7.66: ninguém mais tem e nenhuma mensagem usa → apaga os arquivos (não fica lixo no disco)
            if (!await db.UserStickers.AnyAsync(x => x.StickerId == s.Id) && !await db.Messages.AnyAsync(x => x.StickerId == s.Id) && !await db.DirectMessages.AnyAsync(x => x.StickerId == s.Id))
            {
                var dir = Dir();
                var sameSound = s.SoundStored.Length > 0 && await db.Stickers.AnyAsync(x => x.Id != s.Id && x.SoundStored == s.SoundStored);
                await db.Stickers.Where(x => x.Id == s.Id).ExecuteDeleteAsync();
                foreach (var f in new[] { s.ImageStored, sameSound ? "" : s.SoundStored })
                    if (StoredRx.IsMatch(f)) try { System.IO.File.Delete(Path.Combine(dir, f)); } catch { }
            }
        }
        return NoContent();
    }

    [HttpGet("{key}/img")]
    public Task<IActionResult> Image(string key) => Serve(key, false);

    [HttpGet("{key}/snd")]
    public Task<IActionResult> Sound(string key) => Serve(key, true);

    async Task<IActionResult> Serve(string key, bool sound)
    {
        if (!ValidKey(key)) return NotFound();
        var s = await db.Stickers.AsNoTracking().FirstOrDefaultAsync(x => x.Key == key);
        var name = s == null ? "" : sound ? s.SoundStored : s.ImageStored;
        if (s == null || !StoredRx.IsMatch(name)) return NotFound();
        var path = Path.Combine(Dir(), name);
        if (!System.IO.File.Exists(path)) return NotFound();
        Response.Headers.CacheControl = "private, max-age=31536000, immutable";   // a chave muda se o arquivo mudar
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return PhysicalFile(path, sound ? s.SoundType : s.ImageType, enableRangeProcessing: true);
    }

    async Task AddToMine(long stickerId)
    {
        if (await db.UserStickers.AnyAsync(x => x.UserId == Uid && x.StickerId == stickerId)) return;
        db.UserStickers.Add(new UserSticker { UserId = Uid, StickerId = stickerId });
        try { await db.SaveChangesAsync(); } catch (DbUpdateException) { db.ChangeTracker.Clear(); }
    }

    static async Task<byte[]> Bytes(IFormFile f) { using var ms = new MemoryStream(); await f.CopyToAsync(ms); return ms.ToArray(); }

    static string KeyOf(byte[] img, byte[]? snd)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        h.AppendData(img);
        if (snd != null) { h.AppendData(new byte[] { 0 }); h.AppendData(snd); }
        return Convert.ToHexString(h.GetHashAndReset())[..32].ToLowerInvariant();
    }
}
