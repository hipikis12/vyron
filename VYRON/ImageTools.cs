using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace Vyron;

/// <summary>v3.4 — Prepara avatar e ícone do servidor: recorta o centro em quadrado e redimensiona para PNG.</summary>
internal static class ImageTools
{
    public const string Filter = "Imagens|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp|Todos os arquivos|*.*";

    /// <summary>Lê a imagem, corta o centro em quadrado e devolve PNG (size x size).</summary>
    public static byte[] SquarePng(string path, int size = 256)
    {
        using var fs = File.OpenRead(path);
        using var src = Image.FromStream(fs);
        int side = Math.Min(src.Width, src.Height);
        var crop = new Rectangle((src.Width - side) / 2, (src.Height - side) / 2, side, side);
        using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.Clear(Color.Transparent);
            g.DrawImage(src, new Rectangle(0, 0, size, size), crop, GraphicsUnit.Pixel);
        }
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    public static Image FromBytes(byte[] png)
    {
        using var ms = new MemoryStream(png);
        using var img = Image.FromStream(ms);
        return new Bitmap(img);
    }

    /// <summary>v4.1: limite do servidor para avatar/ícone (GIF animado vai do jeito que está).</summary>
    public static long MaxAnimatedBytes => ServerLimits.MaxImageBytes;   // v5.10: definido no painel de administração

    /// <summary>GIF com mais de um quadro?</summary>
    public static bool IsAnimatedGif(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            var head = new byte[6];
            if (fs.Read(head, 0, 6) < 6 || head[0] != 'G' || head[1] != 'I' || head[2] != 'F') return false;
            fs.Position = 0;
            using var img = Image.FromStream(fs);
            return img.GetFrameCount(FrameDimension.Time) > 1;
        }
        catch { return false; }
    }

    /// <summary>
    /// Pergunta o arquivo e já devolve o PNG quadrado (ou null se cancelou / falhou).
    /// v4.1: GIF animado é enviado original (até 8 MB) para continuar animado; o app corta o centro ao mostrar.
    /// </summary>
    public static byte[]? Pick(IWin32Window owner, string title, int size = 256)
    {
        using var d = new OpenFileDialog { Title = title, Filter = Filter };
        if (d.ShowDialog(owner) != DialogResult.OK) return null;
        var len = new FileInfo(d.FileName).Length;
        long maxPick = Math.Max(20L * 1024 * 1024, MaxAnimatedBytes);
        if (len > maxPick) { ModernDialog.ShowError(owner, title, $"Escolha uma imagem com menos de {ServerLimits.Mb(maxPick)}."); return null; }
        if (IsAnimatedGif(d.FileName))
        {
            if (len <= MaxAnimatedBytes) { try { return File.ReadAllBytes(d.FileName); } catch { } }
            else if (!ModernDialog.Confirm(owner, title, $"Esse GIF animado tem mais de {ServerLimits.Mb(MaxAnimatedBytes)}, o limite para ficar animado. Usar só o primeiro quadro (imagem parada)?", "Usar imagem parada")) return null;
        }
        try { return SquarePng(d.FileName, size); }
        catch { ModernDialog.ShowError(owner, title, "Não foi possível abrir essa imagem. Use PNG, JPG, GIF ou BMP."); return null; }
    }
}

/// <summary>Prévia redonda (avatar) ou arredondada (ícone do servidor) com a imagem escolhida ou as iniciais.</summary>
internal sealed class ImagePreview : Control
{
    Image? _local;
    public string Label { get; set; } = "";
    public int Seed { get; set; }
    public string? Url { get; set; }
    public bool Rounded { get; set; }   // true = cantos arredondados (servidor); false = círculo (avatar)

    public ImagePreview()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Size = new Size(88, 88);
        AvatarCache.Loaded += Invalidate;
        AvatarCache.Tick += OnTick;
    }

    public void SetLocal(byte[]? png)
    {
        if (_local != null) { AvatarCache.Forget(_local); _local.Dispose(); _local = null; }
        if (png != null)
        {
            try { _local = AvatarCache.Decode(png, out var animated); if (animated) AvatarCache.EnsureTimer(); }   // v4.1: GIF animado já toca na prévia
            catch { _local = null; }
        }
        Invalidate();
    }

    void OnTick() { if (!Visible || !IsHandleCreated || Motion.Reduced) return; var img = _local ?? AvatarCache.Get(Url); if (AvatarCache.IsAnimated(img)) Invalidate(); }   // v7.91: escondida não redesenha

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(ModernTheme.BackOf(Parent));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        var img = _local ?? AvatarCache.Get(Url);
        using var path = Rounded ? ModernTheme.RoundRect(r, Width * .3f) : Ellipse(r);
        if (img != null)
        {
            var st = g.Save(); g.SetClip(path); g.InterpolationMode = InterpolationMode.HighQualityBicubic; AvatarCache.DrawCover(g, img, r, animate: !Motion.Reduced); g.Restore(st);
        }
        else
        {
            using var b = new SolidBrush(Rounded ? ModernTheme.Accent : ModernTheme.AvatarColor(Seed));
            g.FillPath(b, path);
            ModernTheme.DrawCenter(g, ModernTheme.Initials(Label), ModernTheme.Semibold(Width * .22f), r, Color.White);
        }
    }

    static GraphicsPath Ellipse(Rectangle r) { var p = new GraphicsPath(); p.AddEllipse(r); return p; }

    protected override void Dispose(bool disposing) { if (disposing) { AvatarCache.Loaded -= Invalidate; AvatarCache.Tick -= OnTick; if (_local != null) { AvatarCache.Forget(_local); _local.Dispose(); } } base.Dispose(disposing); }
}
