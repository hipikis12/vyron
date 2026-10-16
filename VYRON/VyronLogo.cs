using System.Drawing.Drawing2D;

namespace Vyron;

/// <summary>
/// v3.9 — Marca VYRON desenhada em código: o "V" com pontas abertas na cor do tema e o V prateado por dentro,
/// mais o nome "VYRON" espaçado. Usado no login, na barra de servidores, no seletor de tema e na bandeja.
/// </summary>
internal static class VyronLogo
{
    public const string Name = "VYRON";
    public const string Tagline = "SUA COMUNIDADE. SUA CONEXÃO.";

    // contorno do V (caixa 0..1) e o V prateado de dentro — mesmos pontos do app.ico
    static readonly PointF[] Outer =
    {
        new(0.00f, 0.04f), new(0.31f, 0.17f), new(0.50f, 0.62f), new(0.69f, 0.17f), new(1.00f, 0.04f),
        new(0.80f, 0.31f), new(0.545f, 0.98f), new(0.455f, 0.98f), new(0.20f, 0.31f)
    };
    static readonly PointF[] Inner =
    {
        new(0.235f, 0.27f), new(0.345f, 0.30f), new(0.50f, 0.68f), new(0.655f, 0.30f), new(0.765f, 0.27f),
        new(0.525f, 0.86f), new(0.475f, 0.86f)
    };

    static PointF[] Map(PointF[] pts, RectangleF r) =>
        pts.Select(p => new PointF(r.X + p.X * r.Width, r.Y + (0.04f + p.Y * 0.92f) * r.Height)).ToArray();

    /// <summary>Desenha o V. accent = cor do tema; flat = uma cor só (ex.: branco sobre o destaque).</summary>
    public static void DrawMark(Graphics g, RectangleF r, Color? accent = null, Color? flat = null, bool glow = false)
    {
        var a = accent ?? ModernTheme.Accent;
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var outer = Map(Outer, r);
        if (flat is Color only)
        {
            using var fb = new SolidBrush(only);
            g.FillPolygon(fb, outer);
            g.Restore(state);
            return;
        }
        if (glow)
        {
            for (int i = 4; i >= 1; i--)
            {
                using var pen = new Pen(Color.FromArgb(18, a), r.Width * 0.035f * i) { LineJoin = LineJoin.Round };
                g.DrawPolygon(pen, outer);
            }
        }
        var bright = ModernTheme.Blend(a, Color.White, .12f);
        var dark = ModernTheme.Blend(a, Color.Black, .55f);
        using (var b = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2), bright, dark, 90f))
            g.FillPolygon(b, outer);
        using (var s = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2), Color.FromArgb(228, 231, 238), Color.FromArgb(72, 76, 86), 90f))
            g.FillPolygon(s, Map(Inner, r));
        g.Restore(state);
    }

    /// <summary>"VYRON" com letras espaçadas, centralizado no retângulo.</summary>
    public static void DrawWordmark(Graphics g, Rectangle r, float size, Color? color = null, float spacing = 0.18f)
    {
        var font = ModernTheme.Bold(size);
        var c = color ?? ModernTheme.Text;
        int gap = (int)(size * spacing * 1.33f);
        var widths = Name.Select(ch => TextRenderer.MeasureText(g, ch.ToString(), font, Size.Empty, TextFormatFlags.NoPadding).Width).ToArray();
        int total = widths.Sum() + gap * (Name.Length - 1);
        int x = r.X + (r.Width - total) / 2;
        for (int i = 0; i < Name.Length; i++)
        {
            TextRenderer.DrawText(g, Name[i].ToString(), font, new Rectangle(x, r.Y, widths[i] + 2, r.Height), c,
                TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            x += widths[i] + gap;
        }
    }

    /// <summary>Texto pequeno espaçado (ex.: o slogan).</summary>
    public static void DrawSpaced(Graphics g, string text, Rectangle r, Font font, Color color, int gap)
    {
        var widths = text.Select(ch => ch == ' ' ? (int)(font.Size * .6f) : TextRenderer.MeasureText(g, ch.ToString(), font, Size.Empty, TextFormatFlags.NoPadding).Width).ToArray();
        int total = widths.Sum() + gap * (text.Length - 1);
        int x = r.X + (r.Width - total) / 2;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != ' ')
                TextRenderer.DrawText(g, text[i].ToString(), font, new Rectangle(x, r.Y, widths[i] + 2, r.Height), color,
                    TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            x += widths[i] + gap;
        }
    }
}
