using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Vyron;

/// <summary>
/// v7.54: foto antes de enviar — até 2560 px no lado maior, de pé (orientação da câmera aplicada) e sem os dados
/// escondidos da foto (localização GPS, modelo da câmera). JPEG qualidade 85; PNG com transparência continua PNG.
/// Devolve o caminho de um arquivo temporário (quem chamou apaga) ou null para enviar o original
/// (não é foto, GIF, PNG pequeno ou não abriu).
/// </summary>
static class ImagePrep
{
    const int MaxSide = 2560;
    static readonly string[] Exts = { ".jpg", ".jpeg", ".png", ".webp", ".bmp" };

    public static string? TryPrepare(string filePath)
    {
        try
        {
            var ext = Path.GetExtension(filePath).ToLowerInvariant();
            if (Array.IndexOf(Exts, ext) < 0) return null;
            if (new FileInfo(filePath).Length > 80L * 1024 * 1024) return null;
            using var src = Image.FromFile(filePath);
            Orient(src);
            bool alpha = Image.IsAlphaPixelFormat(src.PixelFormat) && ext == ".png";
            double k = Math.Min(1.0, (double)MaxSide / Math.Max(src.Width, src.Height));
            // PNG pequeno: manda como está (não tem GPS e já é leve)
            if (ext == ".png" && k >= 1.0 && new FileInfo(filePath).Length < 2_500_000) return null;
            int w = Math.Max(1, (int)Math.Round(src.Width * k)), h = Math.Max(1, (int)Math.Round(src.Height * k));
            using var bmp = new Bitmap(w, h, alpha ? PixelFormat.Format32bppArgb : PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                if (!alpha) g.Clear(Color.White);
                g.DrawImage(src, 0, 0, w, h);
            }
            var dir = Path.Combine(Path.GetTempPath(), "VYRON", "envio");
            Directory.CreateDirectory(dir);
            var name = Path.GetFileNameWithoutExtension(filePath);
            var outPath = Path.Combine(dir, Guid.NewGuid().ToString("N")[..8] + "_" + name + (alpha ? ".png" : ".jpg"));
            if (alpha) bmp.Save(outPath, ImageFormat.Png);
            else
            {
                var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                using var ps = new EncoderParameters(1);
                ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 85L);
                bmp.Save(outPath, codec, ps);
            }
            return outPath;
        }
        catch { return null; }
    }

    /// <summary>Nome que vai para a conversa: o original com a extensão nova (sem o prefixo do temporário).</summary>
    public static string NameFor(string original, string prepared)
        => Path.GetFileNameWithoutExtension(original) + Path.GetExtension(prepared);

    static void Orient(Image img)
    {
        const int Tag = 0x0112;
        if (Array.IndexOf(img.PropertyIdList, Tag) < 0) return;
        var v = img.GetPropertyItem(Tag)?.Value;
        if (v == null || v.Length < 1) return;
        var f = v[0] switch
        {
            2 => RotateFlipType.RotateNoneFlipX,
            3 => RotateFlipType.Rotate180FlipNone,
            4 => RotateFlipType.Rotate180FlipX,
            5 => RotateFlipType.Rotate90FlipX,
            6 => RotateFlipType.Rotate90FlipNone,
            7 => RotateFlipType.Rotate270FlipX,
            8 => RotateFlipType.Rotate270FlipNone,
            _ => RotateFlipType.RotateNoneFlipNone
        };
        if (f != RotateFlipType.RotateNoneFlipNone) img.RotateFlip(f);
    }
}
