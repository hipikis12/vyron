using System.Collections.Concurrent;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

namespace Vyron;

/// <summary>
/// v6.24 — Capas de filmes/séries e logos de canais. Baixa direto da lista (por este computador), reduz para miniatura
/// e guarda em %LocalAppData%\VYRON\tvcache (próximas vezes abrem na hora). No máximo 6 downloads ao mesmo tempo,
/// 1,5 MB por imagem, só http/https. Quando uma imagem chega, avisa para redesenhar.
/// </summary>
internal static class TvImages
{
    static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VYRON", "tvcache");
    static readonly ConcurrentDictionary<string, Image?> Mem = new();      // null = falhou (não tenta de novo nesta sessão)
    static readonly ConcurrentDictionary<string, byte> Loading = new();
    static readonly SemaphoreSlim Gate = new(6);
    static readonly LinkedList<string> Order = new();
    static readonly object OrderLock = new();
    const int MaxInMemory = 700;
    static bool _cleaned;

    /// <summary>Uma imagem chegou (o controle que mostra redesenha).</summary>
    public static event Action? Arrived;

    static string Key(string url, Size size) => url + "|" + size.Width + "x" + size.Height;

    /// <summary>A miniatura, se já estiver pronta. Senão começa a baixar e devolve null (o desenho usa um fundo).</summary>
    public static Image? Get(string? url, Size size)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var key = Key(url, size);
        if (Mem.TryGetValue(key, out var img)) return img;
        if (Loading.TryAdd(key, 0)) _ = Load(url, size, key);
        return null;
    }

    static async Task Load(string url, Size size, string key)
    {
        Image? result = null;
        try
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) return;
            var file = Path.Combine(Dir, Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key)))[..24] + ".png");
            if (File.Exists(file))
            {
                try { using var fs = File.OpenRead(file); using var tmp = Image.FromStream(fs); result = new Bitmap(tmp); return; }
                catch { try { File.Delete(file); } catch { } }
            }
            await Gate.WaitAsync();
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                var bytes = await TvProvider.GetBytes(url, 1536 * 1024, cts.Token);
                using var ms = new MemoryStream(bytes);
                using var src = Image.FromStream(ms, false, true);
                result = Fit(src, size);
            }
            finally { Gate.Release(); }
            try
            {
                Directory.CreateDirectory(Dir);
                if (!_cleaned) { _cleaned = true; _ = Task.Run(Clean); }
                result.Save(file, System.Drawing.Imaging.ImageFormat.Png);
            }
            catch { }
        }
        catch { result = null; }
        finally
        {
            Mem[key] = result;
            Loading.TryRemove(key, out _);
            lock (OrderLock)
            {
                Order.AddLast(key);
                while (Order.Count > MaxInMemory)
                {
                    var old = Order.First!.Value; Order.RemoveFirst();
                    if (Mem.TryRemove(old, out var gone)) gone?.Dispose();
                }
            }
            if (result != null) Arrived?.Invoke();
        }
    }

    /// <summary>Reduz para caber (capa inteira, sem cortar) com boa qualidade.</summary>
    static Bitmap Fit(Image src, Size box)
    {
        double k = Math.Min(box.Width / (double)Math.Max(1, src.Width), box.Height / (double)Math.Max(1, src.Height));
        k = Math.Min(k, 1.0);
        int w = Math.Max(1, (int)Math.Round(src.Width * k)), h = Math.Max(1, (int)Math.Round(src.Height * k));
        var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.CompositingQuality = CompositingQuality.HighQuality;
        g.DrawImage(src, new Rectangle(0, 0, w, h));
        return bmp;
    }

    /// <summary>Cache em disco com no máximo ~150 MB: apaga as mais antigas.</summary>
    static void Clean()
    {
        try
        {
            var files = new DirectoryInfo(Dir).GetFiles("*.png").OrderByDescending(f => f.LastAccessTimeUtc).ToList();
            long total = 0;
            foreach (var f in files) { total += f.Length; if (total > 150L * 1024 * 1024) try { f.Delete(); } catch { } }
        }
        catch { }
    }

    /// <summary>Desenha a imagem centralizada numa área (sem distorcer); sem imagem, um fundo com a inicial.</summary>
    public static void Draw(Graphics g, Image? img, Rectangle r, string name, bool cover)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        ModernTheme.FillRound(g, ModernTheme.Input, r, 6);
        if (img != null)
        {
            double k = cover ? Math.Max(r.Width / (double)img.Width, r.Height / (double)img.Height) : Math.Min(r.Width / (double)img.Width, r.Height / (double)img.Height);
            int w = (int)(img.Width * k), h = (int)(img.Height * k);
            var dst = new Rectangle(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h);
            using var path = ModernTheme.RoundRect(r, 6);
            var clip = g.Clip; g.SetClip(path, CombineMode.Intersect);
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.DrawImage(img, dst);
            g.Clip = clip;
            return;
        }
        var initial = string.IsNullOrWhiteSpace(name) ? "?" : name.Trim()[..1].ToUpperInvariant();
        ModernTheme.DrawCenter(g, initial, ModernTheme.Bold(Math.Max(10f, Math.Min(r.Width, r.Height) / 3.2f)), r, ModernTheme.Muted);
    }
}
