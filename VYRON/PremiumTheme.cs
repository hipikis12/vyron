using System.Drawing.Drawing2D;
using System.Text.Json.Nodes;

namespace Vyron;

/// <summary>v6.1 — Visual Premium: as 9 cores que a pessoa escolhe + a fonte (o resto é derivado, igual na web).</summary>
internal sealed record PremiumPalette(string Preset, Color Bg, Color Panel, Color Rail, Color Input,
    Color Text, Color TextNormal, Color Muted, Color Accent, Color Link, string Font)
{
    public static readonly string[] Keys = { "bg", "panel", "rail", "input", "text", "textNormal", "muted", "accent", "link" };
    public static readonly string[] Labels = { "Fundo do chat", "Colunas (canais e membros)", "Barra de servidores", "Caixa de mensagem", "Títulos", "Texto", "Texto secundário", "Destaque (botões, seleção)", "Links" };

    public Color this[int i] => i switch { 0 => Bg, 1 => Panel, 2 => Rail, 3 => Input, 4 => Text, 5 => TextNormal, 6 => Muted, 7 => Accent, _ => Link };

    public PremiumPalette With(int i, Color c) => i switch
    {
        0 => this with { Bg = c }, 1 => this with { Panel = c }, 2 => this with { Rail = c }, 3 => this with { Input = c },
        4 => this with { Text = c }, 5 => this with { TextNormal = c }, 6 => this with { Muted = c }, 7 => this with { Accent = c }, _ => this with { Link = c }
    };

    public static string Hex(Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";

    public static Color? ParseHex(string? s)
    {
        s = (s ?? "").Trim().TrimStart('#');
        if (s.Length != 6 || !int.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out var v)) return null;
        return Color.FromArgb((v >> 16) & 255, (v >> 8) & 255, v & 255);
    }

    /// <summary>Lê o tema no formato do servidor: { preset, colors: { bg, panel, ... }, font }.</summary>
    public static PremiumPalette? From(JsonNode? n)
    {
        if (n?["colors"] is not JsonObject c) return null;
        var cs = new Color[Keys.Length];
        for (int i = 0; i < Keys.Length; i++) { if (ParseHex((string?)c[Keys[i]]) is not Color k) return null; cs[i] = k; }
        return new((string?)n["preset"] ?? "custom", cs[0], cs[1], cs[2], cs[3], cs[4], cs[5], cs[6], cs[7], cs[8], (string?)n["font"] ?? "");
    }

    public static PremiumPalette? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return From(JsonNode.Parse(json)); } catch { return null; }
    }

    public JsonObject ToJson()
    {
        var c = new JsonObject();
        for (int i = 0; i < Keys.Length; i++) c[Keys[i]] = Hex(this[i]);
        return new JsonObject { ["preset"] = Preset, ["colors"] = c, ["font"] = Font };
    }

    /// <summary>Contraste (WCAG) entre duas cores — o servidor recusa temas ilegíveis com as mesmas regras.</summary>
    public static double Contrast(Color a, Color b)
    {
        static double Ch(int v) { var x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        static double L(Color c) => 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
        double la = L(a), lb = L(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>Mesmo teste do servidor. null = legível.</summary>
    public string? LegibilityProblem()
    {
        if (Contrast(Text, Bg) < 4.5) return "Pouco contraste nos títulos.";
        if (Contrast(TextNormal, Bg) < 4.5) return "Pouco contraste no texto.";
        if (Contrast(TextNormal, Panel) < 3.5) return "Pouco contraste no texto das colunas.";
        if (Contrast(TextNormal, Input) < 3.5) return "Pouco contraste na caixa de mensagem.";
        if (Contrast(Muted, Bg) < 2.2) return "Pouco contraste no texto secundário.";
        return null;
    }
}

/// <summary>v6.1: todas as cores do app a partir das 9 escolhidas (a web usa a mesma conta em vyron.css/app.js).</summary>
internal sealed record ThemeTokens(bool IsLight,
    Color Bg, Color Panel, Color Rail, Color UserBar, Color Input, Color InputDark, Color Hover, Color Selected, Color MessageHover,
    Color MenuBg, Color Divider, Color Separator, Color SelectedChannel,
    Color Text, Color TextNormal, Color Interactive, Color Muted, Color Link,
    Color Accent, Color AccentHover, Color AccentText, Color AccentLight, Color Secondary, Color SecondaryHover, Color OnSecondary)
{
    static float Lum(Color c) => (c.R * 299 + c.G * 587 + c.B * 114) / 1000f;

    public static ThemeTokens From(PremiumPalette p)
    {
        static Color B(Color a, Color b, float t) => ModernTheme.Blend(a, b, t);
        bool light = Lum(p.Bg) > 140;
        var secondary = B(p.Bg, p.Text, .10f);
        return new ThemeTokens(light,
            p.Bg, p.Panel, p.Rail, B(p.Panel, p.Rail, .5f), p.Input, B(p.Rail, p.Bg, .2f),
            B(p.Bg, p.Text, .05f), B(p.Bg, p.Text, .08f), B(p.Bg, p.Text, .025f),
            light ? B(p.Input, p.Rail, .3f) : B(p.Rail, p.Bg, .1f), B(p.Rail, Color.Black, light ? .08f : .3f), B(p.Bg, p.Text, .08f),
            B(p.Panel, p.Accent, light ? .14f : .22f),
            p.Text, p.TextNormal, B(p.Muted, p.TextNormal, .5f), p.Muted, p.Link,
            p.Accent, B(p.Accent, Color.Black, .2f), Lum(p.Accent) > 150 ? Color.FromArgb(12, 13, 16) : Color.White,
            light ? B(p.Accent, p.Text, .25f) : B(p.Accent, Color.White, .55f),
            secondary, B(p.Bg, p.Text, .17f), Lum(secondary) > 150 ? p.Text : Color.White);
    }
}

/// <summary>
/// v6.1 — Mantém o visual Premium do app igual ao da conta: aplica o salvo ao abrir e, depois de entrar,
/// confere no servidor (mudou em outro PC/na web, ou o Premium venceu/voltou) — se mudou, pede para reiniciar.
/// </summary>
internal static class ThemeSync
{
    static bool _asking;
    /// <summary>Até quando ignorar o aviso "ThemeChanged" (o próprio app acabou de salvar).</summary>
    public static DateTime QuietUntil { get; set; }

    public static void ApplyAtStartup()
    {
        if (PremiumPalette.Parse(AppSettings.Current.PremiumTheme) is { } p) ModernTheme.ApplyPremium(p);
    }

    static string Norm(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return "";
        try { return PremiumPalette.Parse(json)?.ToJson().ToJsonString() ?? ""; } catch { return ""; }
    }

    /// <summary>Guarda o visual que vale agora neste PC. Devolve true se mudou.</summary>
    public static bool Store(JsonNode? active)
    {
        string? json = active == null ? null : PremiumPalette.From(active)?.ToJson().ToJsonString();
        if (Norm(json) == Norm(AppSettings.Current.PremiumTheme)) return false;
        var s = AppSettings.Current.Clone(); s.PremiumTheme = json; AppSettings.Save(s);
        return true;
    }

    /// <summary>O que está na tela agora é diferente do que está guardado (precisa reiniciar).</summary>
    public static bool NeedsRestart =>
        Norm(AppSettings.Current.PremiumTheme) != (ModernTheme.PremiumActive ? Norm(_appliedJson) : "");

    static string? _appliedJson = AppSettings.Current.PremiumTheme;

    public static async Task RefreshAsync(ApiClient api, ChatHomeForm home)
    {
        if (DateTime.UtcNow < QuietUntil || _asking) return;
        JsonNode? j;
        try { j = await api.ThemeGet(); } catch { return; }
        if (j == null || home.IsDisposed) return;   // servidor antigo: sem visual Premium
        Store(j["active"]);
        if (!NeedsRestart) return;
        _asking = true;
        try
        {
            var off = string.IsNullOrEmpty(AppSettings.Current.PremiumTheme);
            if (ModernDialog.Confirm(home, "Visual do VYRON",
                    (off ? "O visual personalizado foi desligado (fim do Premium ou voltou ao padrão)." : "Seu visual personalizado mudou (em outro computador ou na web).") +
                    "\n\nReiniciar o VYRON agora para aplicar?", "Reiniciar agora"))
                home.RestartForTheme();
        }
        finally { _asking = false; }
    }
}

/// <summary>v6.1: miniatura do app com as cores do tema (cartões de preset e prévia do editor).</summary>
internal sealed class ThemePreview : Control
{
    PremiumPalette? _p;
    bool _selected, _hover;
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public bool Mini { get; set; }
    public PremiumPalette? Palette { get => _p; set { _p = value; Invalidate(); } }
    public bool Selected { get => _selected; set { _selected = value; Invalidate(); } }

    public ThemePreview()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(ModernTheme.BackOf(Parent));
        if (_p == null) return;
        var t = ThemeTokens.From(_p);
        float W = Width - 2, H = Height - 2;
        int footer = Mini ? 30 : 0;
        var app = new RectangleF(1, 1, W, H - footer);
        using (var clip = ModernTheme.RoundRect(app, 8))
        {
            g.SetClip(clip);
            float rail = Mini ? 16 : 46, side = Mini ? 34 : 150;
            Fill(g, t.Rail, 1, 1, rail, app.Height);
            Fill(g, t.Panel, 1 + rail, 1, side, app.Height);
            Fill(g, t.Bg, 1 + rail + side, 1, W - rail - side, app.Height);
            // servidores
            float d = Mini ? 9 : 30;
            for (int i = 0; i < (Mini ? 4 : 5); i++)
                using (var b = new SolidBrush(i == 0 ? t.Accent : t.Selected)) g.FillEllipse(b, 1 + (rail - d) / 2, 8 + i * (d + (Mini ? 5 : 9)), d, d);
            // canais
            float cx = 1 + rail + (Mini ? 4 : 10), cw = side - (Mini ? 8 : 20);
            for (int i = 0; i < (Mini ? 4 : 6); i++)
            {
                float y = (Mini ? 10 : 18) + i * (Mini ? 9 : 26);
                if (i == 1) ModernTheme.FillRound(g, t.SelectedChannel, new RectangleF(cx - 2, y - 3, cw + 4, Mini ? 8 : 22), 3);
                if (Mini) Fill(g, i == 1 ? t.Text : t.Muted, cx + 2, y, cw * (i % 2 == 0 ? .7f : .55f), 2.5f);
                else ModernTheme.DrawText(g, "# " + new[] { "geral", "jogos", "música", "memes", "avisos", "dúvidas" }[i], ModernTheme.F(9.5f),
                    Rectangle.Round(new RectangleF(cx + 4, y - 3, cw, 22)), i == 1 ? t.Text : t.Muted);
            }
            // mensagens
            float mx = 1 + rail + side + (Mini ? 6 : 16), mw = W - rail - side - (Mini ? 12 : 32);
            for (int i = 0; i < (Mini ? 3 : 3); i++)
            {
                float y = (Mini ? 10 : 16) + i * (Mini ? 15 : 48);
                float av = Mini ? 8 : 32;
                using (var b = new SolidBrush(i == 1 ? t.Accent : ModernTheme.AvatarColor(i + 2))) g.FillEllipse(b, mx, y, av, av);
                if (Mini)
                {
                    Fill(g, t.Text, mx + 12, y, mw * .3f, 2.5f);
                    Fill(g, t.TextNormal, mx + 12, y + 5, mw * (i == 1 ? .5f : .7f), 2.5f);
                }
                else
                {
                    using var font = PreviewFont(10f, FontStyle.Bold);
                    using var body = PreviewFont(10f, FontStyle.Regular);
                    TextRenderer.DrawText(g, new[] { "Ana", "Você", "Leo" }[i], font, new Point((int)(mx + 44), (int)y), t.Text, TextFormatFlags.NoPrefix);
                    TextRenderer.DrawText(g, "hoje às 21:0" + i, PreviewFont(8f, FontStyle.Regular, cache: true), new Point((int)(mx + 92), (int)y + 2), t.Muted, TextFormatFlags.NoPrefix);
                    var line = new[] { "Bora jogar mais tarde?", "Bora! Entro às 22h na sala de voz.", "Olha esse vídeo: vyron.gg/clipe" }[i];
                    if (i == 2)
                    {
                        TextRenderer.DrawText(g, "Olha esse vídeo: ", body, new Point((int)(mx + 44), (int)y + 18), t.TextNormal, TextFormatFlags.NoPrefix);
                        var w = TextRenderer.MeasureText("Olha esse vídeo: ", body, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width;
                        TextRenderer.DrawText(g, "vyron.gg/clipe", body, new Point((int)(mx + 44 + w), (int)y + 18), t.Link, TextFormatFlags.NoPrefix);
                    }
                    else TextRenderer.DrawText(g, line, body, new Point((int)(mx + 44), (int)y + 18), t.TextNormal, TextFormatFlags.NoPrefix);
                }
            }
            // caixa de mensagem + botão
            float ih = Mini ? 9 : 36;
            var input = new RectangleF(mx, app.Bottom - ih - (Mini ? 6 : 14), mw, ih);
            ModernTheme.FillRound(g, t.Input, input, Mini ? 3 : 8);
            if (!Mini)
            {
                using var body = PreviewFont(10f, FontStyle.Regular);
                TextRenderer.DrawText(g, "Conversar em #jogos", body, Rectangle.Round(new RectangleF(input.X + 12, input.Y, input.Width - 110, input.Height)), t.Muted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                var btn = new RectangleF(input.Right - 84, input.Y + 6, 76, input.Height - 12);
                ModernTheme.FillRound(g, t.Accent, btn, 4);
                TextRenderer.DrawText(g, "Enviar", body, Rectangle.Round(btn), t.AccentText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            g.ResetClip();
        }
        // borda / seleção
        var border = _selected ? ModernTheme.Accent : _hover ? ModernTheme.Interactive : ModernTheme.Separator;
        using (var path = ModernTheme.RoundRect(app, 8)) using (var pen = new Pen(border, _selected ? 2.4f : 1f)) g.DrawPath(pen, path);
        if (Mini)
        {
            ModernTheme.DrawText(g, Title, ModernTheme.Semibold(9.5f), new Rectangle(2, Height - footer, Width - 4, 16), _selected ? ModernTheme.Text : ModernTheme.TextNormal);
            ModernTheme.DrawText(g, Subtitle, ModernTheme.F(8f), new Rectangle(2, Height - footer + 15, Width - 4, 14), ModernTheme.Muted);
        }
    }

    static void Fill(Graphics g, Color c, float x, float y, float w, float h) { using var b = new SolidBrush(c); g.FillRectangle(b, x, y, w, h); }

    Font? _small;
    Font PreviewFont(float size, FontStyle style, bool cache = false)
    {
        var family = _p != null && _p.Font.Length > 0 ? _p.Font : ModernTheme.Family;
        if (cache) { if (_small == null || _small.FontFamily.Name != family) { _small?.Dispose(); _small = Make(family, size, style); } return _small; }
        return Make(family, size, style);
        static Font Make(string f, float s, FontStyle st) { try { return new Font(f, s, st); } catch { return new Font("Segoe UI", s, st); } }
    }

    protected override void Dispose(bool disposing) { if (disposing) _small?.Dispose(); base.Dispose(disposing); }
}

/// <summary>
/// v6.1 — Editor do visual Premium: temas prontos, as 9 cores e a fonte, com prévia ao vivo.
/// Vale no app e na web (fica salvo na conta). Sem Premium dá para experimentar, mas salvar pede o plano.
/// </summary>
internal sealed class ThemeEditorDialog : ModernModal
{
    readonly ApiClient _api;
    readonly ThemePreview _preview = new() { Size = new Size(452, 236) };
    readonly FlowLayoutPanel _presets = new() { Size = new Size(452, 236), BackColor = ModernTheme.Bg, Margin = new Padding(0), WrapContents = true, AutoScroll = true };
    readonly List<(Panel Swatch, InputBox Hex)> _rows = new();
    readonly ModernCombo _font = new() { Width = 220 };
    readonly Label _status = new() { AutoSize = false, Size = new Size(340, 40), ForeColor = ModernTheme.Muted, BackColor = Color.Transparent, Font = ModernTheme.F(9f) };
    readonly ModernButton _save, _reset;
    PremiumPalette _p;
    string[] _fonts = { "" };
    bool _allowed, _plansOn, _hasSaved, _loading;

    /// <summary>A pessoa salvou e quer reiniciar o app para aplicar.</summary>
    public bool RestartWanted { get; private set; }

    public ThemeEditorDialog(ApiClient api) : base("💎 Visual personalizado", "Cores e fonte do VYRON — valem no app e na web.", 860)
    {
        _api = api;
        _p = Current();
        var left = new Panel { Location = new Point(16, 4), Size = new Size(452, 500), BackColor = ModernTheme.Bg };
        left.Controls.Add(new Label { Text = "TEMAS PRONTOS", Font = ModernTheme.Bold(8.25f), ForeColor = ModernTheme.Interactive, Location = new Point(0, 0), AutoSize = true, BackColor = Color.Transparent });
        _presets.Location = new Point(0, 22);
        left.Controls.Add(_presets);
        left.Controls.Add(new Label { Text = "PRÉVIA", Font = ModernTheme.Bold(8.25f), ForeColor = ModernTheme.Interactive, Location = new Point(0, 266), AutoSize = true, BackColor = Color.Transparent });
        _preview.Location = new Point(0, 288);
        left.Controls.Add(_preview);

        var right = new Panel { Location = new Point(488, 4), Size = new Size(340, 500), BackColor = ModernTheme.Bg };
        right.Controls.Add(new Label { Text = "CORES", Font = ModernTheme.Bold(8.25f), ForeColor = ModernTheme.Interactive, Location = new Point(0, 0), AutoSize = true, BackColor = Color.Transparent });
        for (int i = 0; i < PremiumPalette.Keys.Length; i++)
        {
            int idx = i, y = 22 + i * 38;
            right.Controls.Add(new Label { Text = PremiumPalette.Labels[i], Font = ModernTheme.F(9.5f), ForeColor = ModernTheme.TextNormal, Location = new Point(0, y + 8), Size = new Size(190, 20), BackColor = Color.Transparent, AutoEllipsis = true });
            var sw = new Panel { Location = new Point(196, y + 4), Size = new Size(34, 26), Cursor = Cursors.Hand };
            sw.Paint += (_, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias; e.Graphics.Clear(ModernTheme.Bg);
                ModernTheme.FillRound(e.Graphics, _p[idx], new RectangleF(0.5f, 0.5f, sw.Width - 2, sw.Height - 2), 5);
                using var path = ModernTheme.RoundRect(new RectangleF(0.5f, 0.5f, sw.Width - 2, sw.Height - 2), 5);
                using var pen = new Pen(ModernTheme.Separator); e.Graphics.DrawPath(pen, path);
            };
            sw.Click += (_, _) => PickColor(idx);
            var hex = new InputBox("#rrggbb") { Location = new Point(238, y), Size = new Size(98, 34) };
            hex.Box.MaxLength = 7; hex.Box.Font = ModernTheme.Mono(10f);
            hex.Box.TextChanged += (_, _) => { if (_loading) return; if (PremiumPalette.ParseHex(hex.Text) is Color c) { SetColor(idx, c, fromHex: true); hex.Error = false; } else hex.Error = hex.Text.Trim().Length >= 6; };
            right.Controls.Add(sw); right.Controls.Add(hex);
            _rows.Add((sw, hex));
        }
        int fy = 22 + PremiumPalette.Keys.Length * 38 + 6;
        right.Controls.Add(new Label { Text = "FONTE", Font = ModernTheme.Bold(8.25f), ForeColor = ModernTheme.Interactive, Location = new Point(0, fy + 10), AutoSize = true, BackColor = Color.Transparent });
        _font.Location = new Point(116, fy + 2); _font.Width = 220;
        _font.SelectedIndexChanged += (_, _) => { if (_loading || _font.SelectedIndex < 0) return; _p = _p with { Font = _fonts[_font.SelectedIndex] }; Changed(); };
        right.Controls.Add(_font);
        _status.Location = new Point(0, fy + 42);
        right.Controls.Add(_status);

        Body.Controls.Add(left); Body.Controls.Add(right);
        DarkWindow.DarkScroll(_presets);

        AddFooterButton("Cancelar", ButtonKind.Secondary, DialogResult.Cancel);
        _save = new ModernButton("Salvar e aplicar", ButtonKind.Primary) { AutoSize = true, Height = 38, Margin = new Padding(8, 0, 0, 0), MinimumSize = new Size(150, 38), Enabled = false };
        _save.ClickBusy(SaveAsync, "Salvando...");
        Footer.Controls.Add(_save);
        _reset = new ModernButton("Voltar ao padrão", ButtonKind.Secondary) { AutoSize = true, Height = 38, Margin = new Padding(8, 0, 0, 0), MinimumSize = new Size(140, 38), Visible = false };
        _reset.ClickBusy(ResetAsync, "Voltando...");
        Footer.Controls.Add(_reset);
        SetBodyHeight(510);
        Shown += async (_, _) => await LoadAsync();
        ShowPalette();
    }

    /// <summary>Começa pelo visual atual (Premium ou o tema de cor escolhido nas configurações).</summary>
    static PremiumPalette Current() =>
        PremiumPalette.Parse(AppSettings.Current.PremiumTheme) ??
        new("vyron", ModernTheme.Bg, ModernTheme.Panel, ModernTheme.Rail, ModernTheme.Input, ModernTheme.Text, ModernTheme.TextNormal, ModernTheme.Muted, ModernTheme.Accent, ModernTheme.Link, "");

    async Task LoadAsync()
    {
        _status.Text = "Carregando...";
        JsonNode? j = null;
        try { j = await _api.ThemeGet(); } catch { }
        if (IsDisposed) return;
        if (j == null) { _status.Text = "O servidor ainda não tem o visual personalizado."; _status.ForeColor = ModernTheme.Red; return; }
        _allowed = (bool?)j["allowed"] == true; _plansOn = (bool?)j["plansOn"] == true;
        _hasSaved = j["theme"] != null;
        if (PremiumPalette.From(j["theme"]) is { } saved) _p = saved;
        if (j["fonts"] is JsonArray fonts) _fonts = fonts.Select(f => (string?)f ?? "").ToArray();
        if (j["presets"] is JsonArray presets)
            foreach (var pr in presets)
            {
                var pal = PremiumPalette.From(new JsonObject { ["preset"] = (string?)pr?["id"], ["colors"] = pr?["colors"]?.DeepClone(), ["font"] = (string?)pr?["font"] ?? "" });
                if (pal == null) continue;
                var card = new ThemePreview { Mini = true, Palette = pal, Title = (string?)pr?["name"] ?? "", Subtitle = (string?)pr?["subtitle"] ?? "", Size = new Size(136, 104), Margin = new Padding(0, 0, 8, 8), Cursor = Cursors.Hand };   // 3 por linha, com a barra de rolagem
                card.Click += (_, _) => { _p = pal; ShowPalette(); };
                _presets.Controls.Add(card);
            }
        _loading = true;
        _font.Items.Clear();
        foreach (var f in _fonts) _font.Items.Add(f.Length == 0 ? "Padrão do VYRON" : f);
        _loading = false;
        _reset.Visible = _hasSaved;
        if (!_allowed)
        {
            _save.Text = _plansOn ? "💎 Ver planos" : "Indisponível";
            _save.Enabled = _plansOn;
        }
        ShowPalette();
    }

    void ShowPalette()
    {
        _loading = true;
        for (int i = 0; i < _rows.Count; i++) { _rows[i].Hex.Text = PremiumPalette.Hex(_p[i]); _rows[i].Hex.Error = false; _rows[i].Swatch.Invalidate(); }
        var fi = Array.IndexOf(_fonts, _p.Font);
        if (_font.Items.Count > 0) _font.SelectedIndex = Math.Max(0, fi);
        _loading = false;
        Changed();
    }

    void SetColor(int i, Color c, bool fromHex = false)
    {
        _p = _p.With(i, c) with { Preset = "custom" };
        _rows[i].Swatch.Invalidate();
        if (!fromHex) { _loading = true; _rows[i].Hex.Text = PremiumPalette.Hex(c); _loading = false; }
        Changed();
    }

    void PickColor(int i)
    {
        using var d = new ColorDialog { FullOpen = true, AnyColor = true, Color = _p[i] };
        if (d.ShowDialog(this) == DialogResult.OK) SetColor(i, d.Color);
    }

    void Changed()
    {
        _preview.Palette = _p;
        foreach (ThemePreview c in _presets.Controls) c.Selected = c.Palette != null && c.Palette.Preset == _p.Preset;
        var problem = _p.LegibilityProblem();
        if (problem != null) { _status.Text = problem + " Escolha cores mais diferentes entre texto e fundo."; _status.ForeColor = ModernTheme.Red; }
        else if (!_allowed && _plansOn) { _status.Text = "Você pode experimentar à vontade. Salvar o visual é do Premium (💎)."; _status.ForeColor = ModernTheme.Muted; }
        else { _status.Text = "Ao salvar, o VYRON reinicia para aplicar. Na web o visual troca na hora."; _status.ForeColor = ModernTheme.Muted; }
        if (_allowed) _save.Enabled = problem == null;
    }

    async Task SaveAsync()
    {
        if (!_allowed) { if (_plansOn) { using var d = new PremiumDialog(_api); d.ShowModal(this); await PlanState.RefreshAsync(_api); _presets.Controls.Clear(); await LoadAsync(); } return; }
        try
        {
            ThemeSync.QuietUntil = DateTime.UtcNow.AddSeconds(10);   // o aviso "ThemeChanged" deste salvamento não pergunta de novo
            var r = await _api.ThemePut(_p.ToJson());
            ThemeSync.Store(r?["active"]);
            Finish();
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Visual", ex.Message); }
    }

    async Task ResetAsync()
    {
        try
        {
            ThemeSync.QuietUntil = DateTime.UtcNow.AddSeconds(10);
            await _api.ThemeDelete();
            ThemeSync.Store(null);
            Finish();
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Visual", ex.Message); }
    }

    void Finish()
    {
        RestartWanted = ThemeSync.NeedsRestart && ModernDialog.Confirm(this, "Visual do VYRON",
            (SavedSession.Exists ? "Reiniciar o VYRON agora para aplicar o visual?" : "Reiniciar o VYRON agora para aplicar o visual? Você vai precisar entrar de novo (marque \"Manter conectado\" para entrar direto).") +
            "\n\nNa versão web ele já está valendo.", "Reiniciar agora");
        DialogResult = DialogResult.OK; Close();
    }
}
