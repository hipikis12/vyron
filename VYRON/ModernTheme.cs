using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Vyron;

/// <summary>
/// v2.8 — tokens visuais no padrão do tema escuro atual do Discord, fontes em cache,
/// ícones (Segoe Fluent Icons / Segoe MDL2 Assets) e helpers de desenho/tema.
/// </summary>
internal static class ModernTheme
{
    // ── v3.9: VYRON — superfícies quase pretas + cor de destaque do tema escolhido ──
    // Os valores são definidos por ApplyTheme() no início do app (Program.cs), antes de abrir qualquer janela.
    public static Color Bg = Color.FromArgb(21, 22, 27);           // #15161B chat
    public static Color Panel = Color.FromArgb(17, 18, 22);        // #111216 colunas laterais
    public static Color Rail = Color.FromArgb(10, 11, 14);         // #0A0B0E barra de servidores
    public static Color UserBar = Color.FromArgb(14, 15, 18);      // #0E0F12 painel do usuário
    public static Color Input = Color.FromArgb(30, 31, 37);        // #1E1F25 caixa de mensagem
    public static Color InputDark = Color.FromArgb(11, 12, 15);    // #0B0C0F campos de formulário
    public static Color Hover = Color.FromArgb(31, 32, 39);        // #1F2027
    public static Color Selected = Color.FromArgb(40, 41, 49);     // #282931 hover forte / botões
    /// <summary>v3.9: canal selecionado — fundo com um toque da cor do tema + barra à esquerda.</summary>
    public static Color SelectedChannel = Color.FromArgb(52, 20, 25);
    public static Color MessageHover = Color.FromArgb(26, 27, 33); // #1A1B21
    public static Color MenuBg = Color.FromArgb(11, 12, 15);       // #0B0C0F menus/tooltips
    public static Color Divider = Color.FromArgb(9, 10, 12);       // #090A0C sombra do cabeçalho
    public static Color Separator = Color.FromArgb(38, 39, 46);    // #26272E

    // ── Texto ───────────────────────────────────────────────────
    // v6.1: deixaram de ser readonly — o visual Premium troca também as cores do texto
    public static Color Text = Color.FromArgb(242, 243, 245);       // #F2F3F5 títulos
    public static Color TextNormal = Color.FromArgb(219, 222, 225); // #DBDEE1 corpo
    public static Color Interactive = Color.FromArgb(181, 186, 193);// #B5BAC1
    public static Color Muted = Color.FromArgb(142, 147, 158);      // #8E939E
    public static Color Link = Color.FromArgb(0, 168, 252);                  // #00A8FC

    // ── Marca / estados ─────────────────────────────────────────
    public static Color Accent = Color.FromArgb(229, 34, 46);        // #E5222E vermelho VYRON
    public static Color AccentHover = Color.FromArgb(184, 24, 34);   // #B81822
    /// <summary>Texto sobre a cor de destaque (escuro nos temas claros: ciano, verde, dourado).</summary>
    public static Color AccentText = Color.White;
    /// <summary>Destaque claro (menções, reações suas).</summary>
    public static Color AccentLight = Color.FromArgb(255, 160, 165);
    public static readonly Color Green = Color.FromArgb(35, 165, 90);        // #23A55A online
    public static readonly Color GreenButton = Color.FromArgb(36, 128, 70);  // #248046
    public static readonly Color GreenButtonHover = Color.FromArgb(26, 99, 52);
    public static readonly Color Yellow = Color.FromArgb(240, 178, 50);      // #F0B232 ausente
    public static readonly Color Red = Color.FromArgb(242, 63, 67);          // #F23F43 não perturbe
    public static readonly Color RedButton = Color.FromArgb(218, 55, 60);    // #DA373C
    public static readonly Color RedButtonHover = Color.FromArgb(161, 40, 40);
    public static Color Secondary = Color.FromArgb(42, 43, 51);              // #2A2B33
    public static Color SecondaryHover = Color.FromArgb(58, 59, 69);         // #3A3B45
    /// <summary>v6.1: texto sobre os botões secundários (escuro quando o visual é claro).</summary>
    public static Color OnSecondary = Color.White;
    public static readonly Color Offline = Color.FromArgb(128, 132, 142);    // #80848E

    /// <summary>v3.9: temas da marca VYRON (id, nome, destaque, destaque escuro). v7.03: Full = paleta inteira + fonte (Mergulho Cósmico).</summary>
    public sealed record ThemeInfo(string Id, string Name, string Subtitle, Color Accent, Color Hover, PremiumPalette? Full = null);
    static Color H(string hex) => PremiumPalette.ParseHex(hex) ?? Color.Black;
    public static readonly ThemeInfo[] Themes =
    {
        // v7.03 — "Mergulho Cósmico": o fundo do mar e o espaço no mesmo abismo (o mesmo da web: shared/vyron.css)
        new("abismo", "Abismo", "Mergulho Cósmico (padrão)", H("#22e4d6"), H("#18c2b6"),
            new PremiumPalette("abismo", H("#0b1c33"), H("#08162a"), H("#040a17"), H("#10264a"), H("#e6f1ff"), H("#c9d6e8"), H("#8fa6c4"), H("#22e4d6"), H("#5eead4"), "Outfit")),
        new("recife", "Recife", "Coral e turquesa", H("#ff7a59"), H("#e8603f"),
            new PremiumPalette("recife", H("#18225a"), H("#131b45"), H("#0b1230"), H("#222d6e"), H("#fff5f0"), H("#ece4f2"), H("#bfc1ec"), H("#ff7a59"), H("#7ff5de"), "Outfit")),
        new("superficie", "Superfície", "Claro: céu e areia", H("#0a7a8f"), H("#076375"),
            new PremiumPalette("superficie", H("#f6fbff"), H("#e4f2fb"), H("#cfe6f5"), H("#ffffff"), H("#0b2540"), H("#1d3a57"), H("#4f6b86"), H("#0a7a8f"), H("#0b6f86"), "Outfit")),
        new("red",    "Clássico",   "Vermelho (o de antes)", Color.FromArgb(229, 34, 46),  Color.FromArgb(184, 24, 34)),
        new("blue",   "Azul",       "Tech",               Color.FromArgb(30, 123, 255), Color.FromArgb(22, 96, 206)),
        new("purple", "Roxo",       "Streamer",           Color.FromArgb(146, 64, 255), Color.FromArgb(116, 46, 214)),
        new("cyan",   "Ciano",      "Futurista",          Color.FromArgb(24, 206, 236), Color.FromArgb(16, 168, 196)),
        new("green",  "Verde",      "Minimalista",        Color.FromArgb(22, 214, 120), Color.FromArgb(16, 172, 96)),
        new("gold",   "Dourado",    "Premium",            Color.FromArgb(242, 178, 48), Color.FromArgb(200, 142, 28)),
    };
    public static ThemeInfo ThemeOf(string? id) => Themes.FirstOrDefault(t => t.Id == id) ?? Themes[0];
    public static string CurrentTheme { get; private set; } = "abismo";
    /// <summary>v7.05: temas Mergulho Cósmico — desenho das telas igual ao da marca (servidores redondos com anel, cantos
    /// arredondados, títulos em Unbounded, "cápsulas de voz"). Os temas clássicos continuam com o desenho de antes.</summary>
    public static bool Cosmic => CurrentTheme is "abismo" or "recife" or "superficie";
    /// <summary>v7.05: halo do destaque (o "anel de sonar" e a seleção).</summary>
    public static Color Ring => Color.FromArgb(IsLight ? 32 : 46, Accent);
    /// <summary>v7.05: fonte dos títulos (Unbounded Bold, da marca; sem ela, a fonte normal em negrito).</summary>
    public static Font Display(float size) => Cosmic && _brandFamilies.Any(f => f.Name.Equals("Unbounded", StringComparison.OrdinalIgnoreCase)) ? Get("Unbounded", size, FontStyle.Bold) : Bold(size);

    /// <summary>Aplica o tema (chamar antes de criar as janelas; trocar de tema pede reiniciar o app).</summary>
    public static void ApplyTheme(string? id)
    {
        var t = ThemeOf(id);
        CurrentTheme = t.Id;
        if (t.Full is { } full)   // v7.03: tema com paleta inteira (fundo, colunas, texto) e a fonte Outfit
        {
            ApplyTokens(ThemeTokens.From(full));
            if (full.Font.Length > 0 && LoadBrandFonts()) { _family = full.Font; _semibold = full.Font + " SemiBold"; }
            return;
        }
        Accent = t.Accent; AccentHover = t.Hover;
        bool bright = (t.Accent.R * 299 + t.Accent.G * 587 + t.Accent.B * 114) / 1000 > 150;
        AccentText = bright ? Color.FromArgb(12, 13, 16) : Color.White;
        AccentLight = Blend(t.Accent, Color.White, .55f);
        SelectedChannel = Blend(Panel, t.Accent, .22f);          // linha selecionada com um toque da cor do tema
        Link = t.Id is "red" or "gold" or "green" ? Color.FromArgb(0, 168, 252) : AccentLight;
        AvatarColors[0] = t.Accent;
    }

    // ── v6.1: visual Premium (paleta completa + fonte, sincronizado com a conta) ──
    /// <summary>Visual Premium aplicado nesta execução (as cores valem até reiniciar).</summary>
    public static bool PremiumActive { get; private set; }
    public static string PremiumPreset { get; private set; } = "";
    /// <summary>O fundo é claro (texto escuro).</summary>
    public static bool IsLight { get; private set; }

    /// <summary>Aplica o visual Premium por cima do tema (chamar antes de criar as janelas).</summary>
    public static void ApplyPremium(PremiumPalette p)
    {
        ApplyTokens(ThemeTokens.From(p));
        if (p.Font.Length > 0 && (Installed(p.Font) || (p.Font == "Outfit" && LoadBrandFonts()))) { _family = p.Font; _semibold = null; }
        PremiumActive = true; PremiumPreset = p.Preset;
    }

    static void ApplyTokens(ThemeTokens t)
    {
        Bg = t.Bg; Panel = t.Panel; Rail = t.Rail; UserBar = t.UserBar; Input = t.Input; InputDark = t.InputDark;
        Hover = t.Hover; Selected = t.Selected; MessageHover = t.MessageHover; MenuBg = t.MenuBg; Divider = t.Divider; Separator = t.Separator;
        SelectedChannel = t.SelectedChannel;
        Text = t.Text; TextNormal = t.TextNormal; Interactive = t.Interactive; Muted = t.Muted; Link = t.Link;
        Accent = t.Accent; AccentHover = t.AccentHover; AccentText = t.AccentText; AccentLight = t.AccentLight;
        Secondary = t.Secondary; SecondaryHover = t.SecondaryHover; OnSecondary = t.OnSecondary;
        AvatarColors[0] = t.Accent;
        IsLight = t.IsLight;
    }

    // ── v7.03: fontes da marca (Outfit, licença OFL) dentro do app — não precisa instalar nada no Windows ──
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern int AddFontResourceEx(string name, uint fl, IntPtr res);
    const uint FR_PRIVATE = 0x10;
    static readonly System.Drawing.Text.PrivateFontCollection BrandFonts = new();
    static FontFamily[] _brandFamilies = Array.Empty<FontFamily>();
    static bool? _brandLoaded;
    /// <summary>Pasta com as fontes da marca (as páginas do app também usam: fonts/outfit.woff2 e fonts/unbounded.woff).</summary>
    public static string BrandFontDir => System.IO.Path.Combine(AppPaths.LocalAppData, "VYRON", "fonts");

    /// <summary>Tira as fontes de dentro do VYRON.exe e registra só para este programa (GDI e GDI+). false = fica a do Windows.</summary>
    public static bool LoadBrandFonts()
    {
        if (_brandLoaded is bool done) return done;
        try
        {
            System.IO.Directory.CreateDirectory(BrandFontDir);
            foreach (var name in new[] { "Outfit-Regular.ttf", "Outfit-SemiBold.ttf", "Outfit-Bold.ttf", "Unbounded-Bold.ttf" })   // v7.05: Unbounded nos títulos
            {
                var path = System.IO.Path.Combine(BrandFontDir, name);
                using (var s = typeof(ModernTheme).Assembly.GetManifestResourceStream("fonts/" + name))
                {
                    if (s == null) { _brandLoaded = false; return false; }
                    if (!System.IO.File.Exists(path) || new System.IO.FileInfo(path).Length != s.Length)
                    {
                        var tmp = path + "." + Environment.ProcessId + ".tmp";
                        using (var f = System.IO.File.Create(tmp)) s.CopyTo(f);
                        try { System.IO.File.Move(tmp, path, true); } catch (System.IO.IOException) { try { System.IO.File.Delete(tmp); } catch { } }   // outro VYRON aberto já gravou
                    }
                }
                AddFontResourceEx(path, FR_PRIVATE, IntPtr.Zero);   // para o GDI (TextRenderer) achar pelo nome
                BrandFonts.AddFontFile(path);                       // para o GDI+ (Graphics.DrawString)
            }
            _brandFamilies = BrandFonts.Families;
            _brandLoaded = _brandFamilies.Any(f => f.Name.Equals("Outfit", StringComparison.OrdinalIgnoreCase));
        }
        catch { _brandLoaded = false; }
        return _brandLoaded == true;
    }

    static readonly Color[] AvatarColors =
    {
        Color.FromArgb(229, 34, 46), Color.FromArgb(117, 126, 138), Color.FromArgb(59, 165, 92),
        Color.FromArgb(250, 166, 26), Color.FromArgb(237, 66, 69), Color.FromArgb(235, 69, 158)
    };
    public static Color AvatarColor(int seed) => AvatarColors[((seed % AvatarColors.Length) + AvatarColors.Length) % AvatarColors.Length];

    public static Color StatusColor(string? status) => (status ?? "").ToLowerInvariant() switch
    {
        "online" => Green, "away" => Yellow, "busy" => Red, _ => Offline
    };
    public static string StatusLabel(string? status) => (status ?? "").ToLowerInvariant() switch
    {
        "online" => "Disponível", "away" => "Ausente", "busy" => "Não perturbe", _ => "Invisível"
    };

    public static Color RoleColor(string? role) => (role ?? "").ToLowerInvariant() switch
    {
        "owner" => Color.FromArgb(241, 196, 15),
        "admin" => Color.FromArgb(231, 76, 60),
        "moderator" => Color.FromArgb(155, 132, 238),
        _ => TextNormal
    };
    public static string RoleGroup(string? role) => (role ?? "").ToLowerInvariant() switch
    {
        "owner" => "DONO", "admin" => "ADMINISTRADORES", "moderator" => "MODERADORES", _ => "MEMBROS"
    };
    public static int RoleRank(string? role) => (role ?? "").ToLowerInvariant() switch
    {
        "owner" => 4, "admin" => 3, "moderator" => 2, "member" => 1, _ => 0
    };
    public static bool AtLeast(string? role, string required) => RoleRank(role) >= RoleRank(required);

    // ── Fontes (em cache para não vazar handles GDI) ─────────────
    static readonly Dictionary<(string, float, FontStyle), Font> Fonts = new();
    static string? _family, _iconFamily;

    static bool Installed(string name)
    {
        try { using var f = new FontFamily(name); return true; } catch { return false; }
    }

    /// <summary>gg sans (se você tiver a fonte instalada) → Segoe UI.</summary>
    public static string Family => _family ??= Installed("gg sans") ? "gg sans" : "Segoe UI";

    static string? _semibold;
    public static string SemiboldFamily => _semibold ??=
        Family == "Segoe UI" ? "Segoe UI Semibold" : Installed(Family + " Semibold") ? Family + " Semibold" : Family;

    public static string IconFamily => _iconFamily ??= Installed("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";

    static Font Get(string family, float size, FontStyle style)
    {
        var key = (family, size, style);
        if (!Fonts.TryGetValue(key, out var f))
        {
            try
            {
                var bf = _brandFamilies.FirstOrDefault(x => x.Name.Equals(family, StringComparison.OrdinalIgnoreCase));   // v7.03: fonte da marca
                f = bf != null ? new Font(bf, size, bf.IsStyleAvailable(style) ? style : FontStyle.Regular, GraphicsUnit.Point) : new Font(family, size, style, GraphicsUnit.Point);
            }
            catch { f = new Font("Segoe UI", size, style, GraphicsUnit.Point); }
            Fonts[key] = f;
        }
        return f;
    }

    public static Font F(float size, FontStyle style = FontStyle.Regular) => Get(Family, size, style);
    public static Font Semibold(float size) =>
        SemiboldFamily == Family ? Get(Family, size, FontStyle.Bold) : Get(SemiboldFamily, size, FontStyle.Regular);
    public static Font Bold(float size) => Get(Family, size, FontStyle.Bold);
    public static Font Icon(float size) => Get(IconFamily, size, FontStyle.Regular);
    public static Font Mono(float size) => Get("Consolas", size, FontStyle.Regular);

    // ── Glifos (Segoe MDL2 Assets / Segoe Fluent Icons) ──────────
    public static class Glyph
    {
        public const string Add = "\uE710", ChevronDown = "\uE70D", ChevronRight = "\uE76C", Settings = "\uE713";
        public const string Mic = "\uE720", MicOff = "\uEC54", Headphone = "\uE7F6", Volume = "\uE767";
        public const string People = "\uE716", Home = "\uE80F", Lock = "\uE72E", HangUp = "\uE778";
        public const string Video = "\uE714", Screen = "\uE7F4", Link = "\uE71B", Delete = "\uE74D";
        public const string Message = "\uE8BD", Close = "\uE711", Signal = "\uEC05", AddFriend = "\uE8FA";
        public const string Copy = "\uE8C8", Download = "\uE896", Eye = "\uE7B3", Attach = "\uE723";
        public const string Emoji = "\uE76E", Search = "\uE721", Error = "\uE783", Info = "\uE946";
        public const string Warning = "\uE7BA", Compass = "\uE707", Edit = "\uE70F", Play = "\uE768";
        public const string FullScreen = "\uE740", BackToWindow = "\uE73F", Upload = "\uE898", Mute = "\uE74F", Game = "\uE7FC";
        public const string Tv = "\uE7F4", Star = "\uE734", StarFilled = "\uE735", Pause = "\uE769", Stop = "\uE71A", Back = "\uE72B", Refresh = "\uE72C", More = "\uE712";   // v6.23
        public const string Phone = "\uE8EA";   // v6.31: celular como câmera
    }

    // ── Desenho ─────────────────────────────────────────────────
    public static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0.5f) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void FillRound(Graphics g, Color c, RectangleF r, float radius)
    {
        using var path = RoundRect(r, radius);
        using var b = new SolidBrush(c);
        g.FillPath(b, path);
    }

    public static Color Blend(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    /// <summary>Cor efetiva atrás de um controle (ignora pais transparentes).</summary>
    public static Color BackOf(Control? c)
    {
        while (c != null)
        {
            if (c.BackColor.A == 255) return c.BackColor;
            c = c.Parent;
        }
        return Bg;
    }

    // v7.20: o texto acompanha a rolagem. As listas que rolam (canais, servidores, membros) desenham com
    // g.TranslateTransform(0, -rolagem); o TextRenderer IGNORA esse deslocamento se não pedir PreserveGraphicsTranslateTransform —
    // as imagens rolavam e os nomes ficavam parados.
    const TextFormatFlags Keep = TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.PreserveGraphicsClipping;

    public static void DrawText(Graphics g, string text, Font font, Rectangle r, Color color,
        TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis)
        => TextRenderer.DrawText(g, text, font, r, color, flags | TextFormatFlags.NoPrefix | Keep);

    public static void DrawCenter(Graphics g, string text, Font font, Rectangle r, Color color)
        => TextRenderer.DrawText(g, text, font, r, color,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | Keep);

    public static string Initials(string? name)
    {
        var parts = (name ?? "?").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "?";
        if (parts.Length == 1) return char.ToUpperInvariant(parts[0][0]).ToString();
        return string.Concat(parts.Take(3).Select(p => char.ToUpperInvariant(p[0])));
    }

    // ── Fábricas compatíveis com a v2.7 ─────────────────────────
    public static ModernButton Button(string text, bool accent = false) =>
        new(text, accent ? ButtonKind.Primary : ButtonKind.Secondary) { Margin = new Padding(5) };

    public static Label Title(string text, float size = 10) => new()
    {
        Text = text, ForeColor = Text, Font = Semibold(size), AutoSize = false, Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(12, 0, 6, 0), BackColor = Color.Transparent
    };

    public static Label Caption(string text) => new()
    {
        Text = text.ToUpperInvariant(), ForeColor = Interactive, Font = Bold(8.25f), AutoSize = true,
        Margin = new Padding(0, 14, 0, 6), BackColor = Color.Transparent
    };

    public static void StyleList(ListBox list)
    {
        list.BackColor = Panel; list.ForeColor = TextNormal; list.BorderStyle = BorderStyle.None;
        list.Font = F(10.5f); list.IntegralHeight = false;
        DarkWindow.DarkScroll(list);
    }

    public static ContextMenuStrip Menu()
    {
        var m = new ContextMenuStrip
        {
            Renderer = new DarkMenuRenderer(), ShowImageMargin = false, BackColor = MenuBg, ForeColor = TextNormal,
            Font = F(10f), Padding = new Padding(6), DropShadowEnabled = true
        };
        return m;
    }

    public static ToolStripMenuItem Item(ContextMenuStrip menu, string text, EventHandler onClick, bool danger = false)
    {
        var it = MakeItem(text, onClick, danger);
        menu.Items.Add(it);
        return it;
    }

    /// <summary>Cria um item de menu no estilo do tema sem adicioná-lo (ex.: para submenus ou listas montadas por outra janela).</summary>
    public static ToolStripMenuItem MakeItem(string text, EventHandler onClick, bool danger = false) =>
        new(text, null, onClick) { Padding = new Padding(2, 5, 2, 5), Tag = danger ? "danger" : null };

    public static ToolTip Tooltip()
    {
        var t = new ToolTip { OwnerDraw = true, InitialDelay = 250, ReshowDelay = 50, BackColor = MenuBg, ForeColor = TextNormal };
        t.Popup += (_, e) =>
        {
            var text = t.GetToolTip(e.AssociatedControl!);
            if (string.IsNullOrEmpty(text) && e.AssociatedControl is ITooltipText tt) text = tt.CurrentTooltip;
            var s = TextRenderer.MeasureText(text ?? "", Semibold(10.5f));
            e.ToolTipSize = new Size(s.Width + 22, s.Height + 14);
        };
        t.Draw += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(MenuBg);
            DrawCenter(e.Graphics, e.ToolTipText, Semibold(10.5f), e.Bounds, TextNormal);
        };
        return t;
    }

    /// <summary>Aplica o tema escuro recursivamente em controles WinForms padrão.</summary>
    public static void Apply(Control root)
    {
        if (root is Form f)
        {
            f.BackColor = f.BackColor == SystemColors.Control ? Bg : f.BackColor;
            f.ForeColor = TextNormal;
            if (f.Font.Name == Control.DefaultFont.Name) f.Font = F(10f);
            DarkWindow.Apply(f);
        }
        foreach (Control c in root.Controls) ApplyOne(c);
    }

    static void ApplyOne(Control c)
    {
        switch (c)
        {
            case ModernButton: break;
            case System.Windows.Forms.Button b when b.BackColor == SystemColors.Control || b.UseVisualStyleBackColor:
                b.UseVisualStyleBackColor = false;
                b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderSize = 0; b.BackColor = Secondary;
                b.FlatAppearance.MouseOverBackColor = SecondaryHover; b.ForeColor = OnSecondary; b.Cursor = Cursors.Hand;
                break;
            case TextBox t when t.Parent is not InputBox && t.BackColor == SystemColors.Window:
                t.BackColor = InputDark; t.ForeColor = TextNormal;
                if (t.BorderStyle == BorderStyle.Fixed3D) t.BorderStyle = BorderStyle.FixedSingle;
                if (t.Multiline) DarkWindow.DarkScroll(t);
                break;
            case ListBox l:
                StyleList(l); break;
            case ListView lv:
                lv.BackColor = Panel; lv.ForeColor = TextNormal; lv.BorderStyle = BorderStyle.None; DarkWindow.DarkScroll(lv); break;
            case ModernCombo: break;   // v5.9.1: já se desenha sozinho
            case ComboBox cb:
                cb.FlatStyle = FlatStyle.Flat; cb.BackColor = InputDark; cb.ForeColor = TextNormal; break;
            case LinkLabel ll:
                ll.LinkColor = Link; ll.ActiveLinkColor = Link; ll.VisitedLinkColor = Link; ll.LinkBehavior = LinkBehavior.HoverUnderline; break;
            case CheckBox cx:
                cx.ForeColor = TextNormal; break;
        }
        if (c.ContextMenuStrip != null) { c.ContextMenuStrip.Renderer = new DarkMenuRenderer(); c.ContextMenuStrip.BackColor = MenuBg; c.ContextMenuStrip.ForeColor = TextNormal; }
        if (c is ScrollableControl sc && sc.AutoScroll) DarkWindow.DarkScroll(sc);
        foreach (Control child in c.Controls) ApplyOne(child);
    }
}

/// <summary>Controles que mostram tooltips dinâmicos por item.</summary>
internal interface ITooltipText { string CurrentTooltip { get; } }

/// <summary>Barra de título escura, cantos arredondados (Win11) e scrollbars escuras via DWM/UxTheme.</summary>
internal static class DarkWindow
{
    [DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode, EntryPoint = "SetWindowTheme")] static extern int SetWindowTheme(IntPtr hwnd, string? app, string? idList);
    [DllImport("user32.dll", EntryPoint = "ReleaseCapture")] static extern bool ReleaseCapture();
    [DllImport("user32.dll", EntryPoint = "SendMessage")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20, DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWA_BORDER_COLOR = 34, DWMWA_CAPTION_COLOR = 35;

    static int ColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

    public static void Apply(Form f)
    {
        // v3.8: ícone do app na barra de tarefas/Alt+Tab de todas as janelas
        try { if (f.TopLevel) { f.Icon = AppIcon.Get(); f.ShowIcon = true; } } catch { }
        if (f.IsHandleCreated) ApplyNow(f);
        f.HandleCreated += (_, _) => ApplyNow(f);
    }

    static void ApplyNow(Form f)
    {
        if (!f.TopLevel) return;
        try
        {
            int on = 1; DwmSetWindowAttribute(f.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, 4);
            int cap = ColorRef(ModernTheme.Rail); DwmSetWindowAttribute(f.Handle, DWMWA_CAPTION_COLOR, ref cap, 4);
            int border = ColorRef(ModernTheme.Rail); DwmSetWindowAttribute(f.Handle, DWMWA_BORDER_COLOR, ref border, 4);
        }
        catch { /* Windows antigo: ignora */ }
    }

    /// <summary>Cantos arredondados nativos do Windows 11 (sem efeito no Windows 10).</summary>
    public static void RoundCorners(Form f)
    {
        void apply() { try { int round = 2; DwmSetWindowAttribute(f.Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, 4); } catch { } }
        if (f.IsHandleCreated) apply();
        f.HandleCreated += (_, _) => apply();
    }

    /// <summary>Barra de rolagem escura numa janela nativa (ex.: a lista aberta de um ComboBox).</summary>
    public static void DarkScrollHandle(IntPtr hwnd) { try { SetWindowTheme(hwnd, "DarkMode_Explorer", null); } catch { } }

    public static void DarkScroll(Control c)
    {
        void apply() { try { SetWindowTheme(c.Handle, "DarkMode_Explorer", null); } catch { } }
        if (c.IsHandleCreated) apply();
        c.HandleCreated += (_, _) => apply();
    }

    /// <summary>Permite arrastar uma janela sem borda pelo controle informado.</summary>
    public static void MakeDraggable(Control handle, Form form)
    {
        handle.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            ReleaseCapture();
            SendMessage(form.Handle, 0xA1 /*WM_NCLBUTTONDOWN*/, (IntPtr)2 /*HTCAPTION*/, IntPtr.Zero);
        };
    }
}

/// <summary>
/// v5.7.1 — Grade de emojis nos menus (reações e botão de emojis): fundo próprio, diferente do menu,
/// e cada emoji num quadradinho arredondado que acende ao passar o mouse.
/// </summary>
internal sealed class EmojiGridRenderer : ToolStripProfessionalRenderer
{
    public static Color Back => ModernTheme.Input;   // v5.7.2: fundo mais claro (antes ficava quase preto)
    static Color Tile => ModernTheme.Blend(ModernTheme.Input, Color.White, .08f);

    public EmojiGridRenderer() : base(new ProfessionalColorTable()) { RoundedEdges = false; }

    /// <summary>Transforma o submenu numa grade de emojis com o fundo diferente.</summary>
    public static void Apply(ToolStripMenuItem parent, int columns = 8)
    {
        var dd = parent.DropDown;
        dd.Renderer = new EmojiGridRenderer(); dd.BackColor = Back; dd.Padding = new Padding(6);
        if (dd is ToolStripDropDownMenu m) { m.ShowImageMargin = false; m.ShowCheckMargin = false; m.LayoutStyle = ToolStripLayoutStyle.Table; }
        if (dd.LayoutSettings is TableLayoutSettings t) t.ColumnCount = columns;
        dd.Opened += (_, _) => dd.Invalidate(true);   // v5.7.2: desenha todos os emojis já ao abrir (antes só apareciam com o mouse em cima)
        foreach (ToolStripItem it in parent.DropDownItems) { it.AutoSize = false; it.Size = new Size(42, 40); it.Margin = new Padding(2); it.Padding = Padding.Empty; it.TextAlign = ContentAlignment.MiddleCenter; }
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) => e.Graphics.Clear(Back);

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var p = new Pen(ModernTheme.Separator);
        e.Graphics.DrawRectangle(p, 0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(1, 1, e.Item.Width - 2, e.Item.Height - 2);
        ModernTheme.FillRound(e.Graphics, e.Item.Selected ? ModernTheme.Selected : Tile, r, 6);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        // emoji centralizado no quadradinho
        TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, new Rectangle(0, 0, e.Item.Width, e.Item.Height), ModernTheme.TextNormal,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
    }
}

/// <summary>Menus de contexto escuros (#111214) com destaque blurple / vermelho para ações perigosas.</summary>
internal sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
{
    public DarkMenuRenderer() : base(new DarkMenuColors()) { RoundedEdges = false; }

    static bool Danger(ToolStripItem i) => i.Tag as string == "danger";

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) => e.Graphics.Clear(ModernTheme.MenuBg);

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var p = new Pen(ModernTheme.Rail);
        e.Graphics.DrawRectangle(p, 0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(2, 0, e.Item.Width - 4, e.Item.Height);
        ModernTheme.FillRound(e.Graphics, Danger(e.Item) ? ModernTheme.RedButton : ModernTheme.Accent, r, 3);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = !e.Item.Enabled ? ModernTheme.Offline
            : e.Item.Selected ? (Danger(e.Item) ? Color.White : ModernTheme.AccentText)   // v3.9: legível nos temas claros
            : Danger(e.Item) ? ModernTheme.Red
            : e.Item.ForeColor.ToArgb() != ModernTheme.TextNormal.ToArgb() ? e.Item.ForeColor // ex.: "Convidar pessoas" em lilás
            : ModernTheme.TextNormal;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var p = new Pen(ModernTheme.Separator);
        int y = e.Item.Height / 2;
        e.Graphics.DrawLine(p, 8, y, e.Item.Width - 8, y);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = ModernTheme.Interactive;
        base.OnRenderArrow(e);
    }

    sealed class DarkMenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => ModernTheme.MenuBg;
        public override Color ImageMarginGradientBegin => ModernTheme.MenuBg;
        public override Color ImageMarginGradientMiddle => ModernTheme.MenuBg;
        public override Color ImageMarginGradientEnd => ModernTheme.MenuBg;
        public override Color MenuBorder => ModernTheme.Rail;
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => ModernTheme.Accent;
        public override Color SeparatorDark => ModernTheme.Separator;
        public override Color SeparatorLight => ModernTheme.Separator;
    }
}
