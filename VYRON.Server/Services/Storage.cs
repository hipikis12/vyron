using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;
using Vyron.Server.Data;

namespace Vyron.Server.Services;

/// <summary>
/// v6.11 — Miniaturas das imagens enviadas no chat: uma WebP leve (até 720 px) para mostrar na conversa; a original só
/// é baixada quando a pessoa abre a imagem. Feita na primeira vez que alguém pede (serve também para as imagens antigas)
/// e guardada em Uploads/thumbs. GIF (animação) e imagens pequenas vão como estão.
/// </summary>
public static class Thumbs
{
    public const int Max = 720;
    static readonly SemaphoreSlim Gate = new(2);                       // no máximo 2 de cada vez (CPU)
    static readonly ConcurrentDictionary<string, byte> Failed = new();  // não tenta de novo o que não abriu

    public static string Dir(string root) => Path.Combine(root, "thumbs");
    public static string PathOf(string root, string stored) => Path.Combine(Dir(root), Path.GetFileNameWithoutExtension(stored) + ".webp");

    /// <summary>Caminho da miniatura (cria se preciso) ou null = use a original.</summary>
    public static async Task<string?> GetOrCreate(string root, string stored, string contentType, long size, CancellationToken ct)
    {
        if (!contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) || contentType.Contains("gif", StringComparison.OrdinalIgnoreCase)
            || contentType.Contains("svg", StringComparison.OrdinalIgnoreCase)) return null;
        if (size < 150 * 1024) return null;   // pequena: a original já é leve
        var dst = PathOf(root, stored);
        if (File.Exists(dst)) return dst;
        if (Failed.ContainsKey(stored)) return null;
        var src = Path.Combine(root, stored);
        await Gate.WaitAsync(ct);
        try
        {
            if (File.Exists(dst)) return dst;
            // v6.98: SkiaSharp (MIT) no lugar do ImageSharp — a 3.1 tinha falha grave e a 3.2 exige licença paga
            var data = await File.ReadAllBytesAsync(src, ct);
            var bytes = Thumb(data);
            if (bytes == null) { Failed[stored] = 1; return null; }
            if (bytes.Length == 0) return null;   // já é pequena: a original serve
            Directory.CreateDirectory(Dir(root));
            var tmp = dst + ".tmp";
            await File.WriteAllBytesAsync(tmp, bytes, ct);
            File.Move(tmp, dst, true);
            return dst;
        }
        catch (OperationCanceledException) { throw; }
        catch { Failed[stored] = 1; return null; }
        finally { Gate.Release(); }
    }

    /// <summary>
    /// WebP de até Max px, girada como a câmera mandou (EXIF), sem os dados da câmera/GPS (o WebP novo não leva EXIF).
    /// null = não abriu / grande demais; vazio = já é pequena (use a original).
    /// </summary>
    public static byte[]? Thumb(byte[] data, long? sizeHint = null)
    {
        using var codec = SKCodec.Create(new SKMemoryStream(data));
        if (codec == null) return null;
        var w = codec.Info.Width; var h = codec.Info.Height;
        if (w <= 0 || h <= 0 || (long)w * h > 60_000_000) return null;   // gigante: não abre (memória)
        if (w <= Max && h <= Max && (sizeHint ?? data.Length) < 400 * 1024) return Array.Empty<byte>();
        // decodifica já reduzida quando o formato deixa (JPEG), depois redimensiona com qualidade
        var scale = Math.Min(1f, (float)Max / Math.Max(w, h));
        var sd = codec.GetScaledDimensions(scale);
        var info = new SKImageInfo(sd.Width, sd.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var decoded = new SKBitmap(info);
        var r = codec.GetPixels(info, decoded.GetPixels());
        if (r != SKCodecResult.Success && r != SKCodecResult.IncompleteInput) return null;
        int tw = Math.Max(1, (int)Math.Round(w * scale)), th = Math.Max(1, (int)Math.Round(h * scale));
        using var resized = (sd.Width == tw && sd.Height == th) ? decoded.Copy() : decoded.Resize(new SKImageInfo(tw, th, SKColorType.Rgba8888, SKAlphaType.Premul), new SKSamplingOptions(SKCubicResampler.Mitchell));
        if (resized == null) return null;
        using var oriented = Orient(resized, codec.EncodedOrigin);
        using var img = SKImage.FromBitmap(oriented);
        using var webp = img.Encode(SKEncodedImageFormat.Webp, 75);
        return webp?.ToArray();
    }

    /// <summary>gira/espelha conforme a orientação EXIF (foto de celular "deitada")</summary>
    static SKBitmap Orient(SKBitmap src, SKEncodedOrigin o)
    {
        if (o == SKEncodedOrigin.TopLeft || o == SKEncodedOrigin.Default) return src.Copy();
        bool swap = o is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var dst = new SKBitmap(swap ? src.Height : src.Width, swap ? src.Width : src.Height, src.ColorType, src.AlphaType);
        using var c = new SKCanvas(dst);
        float W = src.Width, H = src.Height;
        // (x, y) da foto → (x', y') na miniatura: x' = a·x + b·y + tx ; y' = c·x + d·y + ty
        var m = o switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, W, 0, 1, 0, 0, 0, 1),     // espelhada
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, W, 0, -1, H, 0, 0, 1), // 180°
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, H, 0, 0, 1),   // de cabeça para baixo espelhada
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),       // transposta
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, H, 1, 0, 0, 0, 0, 1),     // 90° (celular em pé)
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, H, -1, 0, W, 0, 0, 1), // transversa
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, W, 0, 0, 1),   // 270°
            _ => SKMatrix.Identity
        };
        c.SetMatrix(m);
        c.DrawBitmap(src, 0, 0);
        c.Flush();
        return dst;
    }
}

/// <summary>
/// v6.11 — Espaço de arquivos por servidor (soma dos anexos dos canais). O limite vem do plano do DONO do servidor
/// (painel /admin → Planos → "Espaço de arquivos por servidor"; 0 = sem limite). Mensagens diretas não contam.
/// </summary>
public static class ServerStorage
{
    static readonly ConcurrentDictionary<int, (long Bytes, DateTime At)> Cache = new();

    public static async Task<long> Used(AppDbContext db, int serverId, bool fresh = false)
    {
        if (!fresh && Cache.TryGetValue(serverId, out var c) && DateTime.UtcNow - c.At < TimeSpan.FromMinutes(2)) return c.Bytes;
        var bytes = await db.Attachments.AsNoTracking().Where(a => a.Scope == "c")
            .Join(db.Messages.AsNoTracking(), a => a.MessageId, m => m.Id, (a, m) => new { a.Size, m.ChannelId })
            .Join(db.Channels.AsNoTracking().Where(ch => ch.ServerId == serverId), x => x.ChannelId, ch => ch.Id, (x, ch) => x.Size)
            .SumAsync(x => (long?)x) ?? 0;
        Cache[serverId] = (bytes, DateTime.UtcNow);
        return bytes;
    }

    public static void Added(int serverId, long bytes) => Cache.AddOrUpdate(serverId, _ => (0, DateTime.MinValue), (_, c) => (c.Bytes + bytes, c.At));
    public static void Forget(int serverId) => Cache.TryRemove(serverId, out _);

    /// <summary>Limite em bytes (long.MaxValue = sem limite), pelo plano do dono.</summary>
    public static async Task<long> Limit(AppDbContext db, PlanConfig plans, int serverId)
    {
        var p = plans.Current;
        var owner = await db.Servers.AsNoTracking().Where(s => s.Id == serverId).Select(s => (int?)s.OwnerUserId).FirstOrDefaultAsync();
        if (owner == null) return long.MaxValue;
        var until = await db.Users.AsNoTracking().Where(u => u.Id == owner).Select(u => u.PremiumUntil).FirstOrDefaultAsync();
        var tier = !p.PremiumEnabled || Entitlements.IsPremium(until) ? p.Premium! : p.Free!;
        var mb = tier.ServerStorageMB ?? 0;
        return mb <= 0 ? long.MaxValue : mb * 1024L * 1024;
    }

    /// <summary>null = cabe; senão, a mensagem para quem tentou enviar.</summary>
    public static async Task<string?> Check(AppDbContext db, PlanConfig plans, int serverId, long incoming)
    {
        var limit = await Limit(db, plans, serverId);
        if (limit == long.MaxValue) return null;
        var used = await Used(db, serverId);
        if (used + incoming <= limit) return null;
        used = await Used(db, serverId, fresh: true);   // confere com o número exato antes de recusar
        if (used + incoming <= limit) return null;
        return $"O espaço de arquivos deste servidor acabou ({Gb(used)} de {Gb(limit)}). Apague arquivos antigos" +
               (plans.Current.PremiumEnabled ? " ou peça ao dono do servidor para assinar o 💎 Premium (mais espaço)." : ".");
    }

    public static string Gb(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):0.#} GB" : $"{b / (double)(1L << 20):0} MB";
}

/// <summary>
/// v6.11 — Limpeza automática (uma vez por dia): arquivos de anexos que nenhuma mensagem usa mais (sobras de envios
/// interrompidos ou exclusões antigas), miniaturas de imagens que já foram apagadas e relatórios de erro com mais de 90 dias.
/// Trava de segurança: se a conta parecer errada (sobra mais da metade dos arquivos), não apaga nada e só avisa no log.
/// </summary>
public sealed class StorageJanitor(IServiceProvider services, IConfiguration cfg, ILogger<StorageJanitor> log) : BackgroundService
{
    public static string LastRun { get; private set; } = "ainda não rodou";

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var _bg = Vyron.Server.Data.DbSetup.Background();   // v7.40: conexões do banco do grupo das tarefas de fundo
        try { await Task.Delay(TimeSpan.FromMinutes(10), stop); } catch (TaskCanceledException) { return; }
        while (!stop.IsCancellationRequested)
        {
            try { await Run(stop); }
            catch (Exception ex) { log.LogWarning("Limpeza: {Error}", ex.Message); }
            try { await Task.Delay(TimeSpan.FromHours(24), stop); } catch (TaskCanceledException) { return; }
        }
    }

    public async Task Run(CancellationToken ct)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var root = Path.GetFullPath(cfg["Storage:Root"] ?? "Uploads");
        if (!Directory.Exists(root)) return;
        StagedUploads.Cleanup(root, TimeSpan.FromHours(24), force: true);   // v6.18: envios em pedaços abandonados
        var used = (await db.Attachments.AsNoTracking().Select(a => a.StoredName).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var cutoff = DateTime.UtcNow.AddHours(-24);
        // anexos: só os arquivos da raiz (avatares, ícones e emojis ficam em pastas próprias)
        var files = new DirectoryInfo(root).EnumerateFiles("*", SearchOption.TopDirectoryOnly).ToList();
        var orphans = files.Where(f => f.LastWriteTimeUtc < cutoff && !used.Contains(f.Name)).ToList();
        int removed = 0; long freed = 0;
        if (files.Count > 20 && orphans.Count > files.Count / 2)
        {
            log.LogWarning("Limpeza: {Orf} de {Tot} arquivos sem mensagem — parece errado, nada foi apagado", orphans.Count, files.Count);
            LastRun = $"{DateTime.UtcNow:dd/MM HH:mm} UTC • pulou (conta suspeita: {orphans.Count} de {files.Count})";
            return;
        }
        foreach (var f in orphans) { try { freed += f.Length; f.Delete(); removed++; } catch { } }
        // miniaturas cuja imagem não existe mais
        var stems = used.Select(n => Path.GetFileNameWithoutExtension(n)).ToHashSet(StringComparer.Ordinal);
        var tdir = Thumbs.Dir(root);
        if (Directory.Exists(tdir))
            foreach (var t in new DirectoryInfo(tdir).EnumerateFiles())
                if ((t.Extension == ".tmp" && t.LastWriteTimeUtc < cutoff) || (t.Extension == ".webp" && !stems.Contains(Path.GetFileNameWithoutExtension(t.Name))))
                { try { freed += t.Length; t.Delete(); removed++; } catch { } }
        // relatórios de erro antigos
        int oldErrors = 0;
        try { var limit = DateTime.UtcNow.AddDays(-90); oldErrors = await db.ErrorReports.Where(e => e.LastAt < limit).ExecuteDeleteAsync(ct); } catch { }
        LastRun = $"{DateTime.UtcNow:dd/MM HH:mm} UTC • {removed} arquivos ({ServerStorage.Gb(freed)}) e {oldErrors} relatórios antigos apagados";
        if (removed > 0 || oldErrors > 0) log.LogInformation("Limpeza: {Arq} arquivos sem uso ({Mb} MB) e {Err} relatórios antigos apagados", removed, freed / 1048576, oldErrors);
    }
}
