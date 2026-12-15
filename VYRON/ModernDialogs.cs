using System.Drawing.Drawing2D;

namespace Vyron;

/// <summary>
/// Base dos modais no estilo Discord: janela sem borda, cantos arredondados (Win11), sombra,
/// fundo escurecido atrás, cabeçalho com X, corpo e rodapé #2B2D31 com botões à direita.
/// </summary>
internal class ModernModal : Form
{
    protected const int HeaderHeight = 72, FooterHeight = 70;
    protected readonly Panel Body = new() { Dock = DockStyle.Fill, Padding = new Padding(16, 0, 16, 12), BackColor = ModernTheme.Bg };
    protected readonly FlowLayoutPanel Footer = new() { Dock = DockStyle.Bottom, Height = FooterHeight, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12, 16, 12, 16), BackColor = ModernTheme.Panel, WrapContents = false };
    readonly Panel _header = new() { Dock = DockStyle.Top, Height = HeaderHeight, BackColor = ModernTheme.Bg };

    public ModernModal(string title, string? subtitle = null, int width = 460)
    {
        FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
        BackColor = ModernTheme.Bg; ForeColor = ModernTheme.TextNormal; Font = ModernTheme.F(10.5f); KeyPreview = true;
        Width = width; Text = title;
        if (subtitle == null) _header.Height = 58;

        var t = new Label { Text = title, Font = ModernTheme.Bold(15f), ForeColor = ModernTheme.Text, AutoSize = false, Location = new Point(16, 18), Size = new Size(width - 70, 30), BackColor = Color.Transparent, AutoEllipsis = true };
        _header.Controls.Add(t);
        if (subtitle != null)
            _header.Controls.Add(new Label { Text = subtitle, Font = ModernTheme.F(10f), ForeColor = ModernTheme.Muted, AutoSize = false, Location = new Point(16, 46), Size = new Size(width - 70, 20), BackColor = Color.Transparent, AutoEllipsis = true });
        var close = new IconButton(ModernTheme.Glyph.Close, null, 28) { GlyphSize = 11f, Location = new Point(width - 44, 14), HoverBack = ModernTheme.Bg };
        close.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        _header.Controls.Add(close);
        DarkWindow.MakeDraggable(_header, this); DarkWindow.MakeDraggable(t, this);

        Controls.Add(Body); Controls.Add(Footer); Controls.Add(_header);
        DarkWindow.RoundCorners(this);
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape && CloseOnEscape) { DialogResult = DialogResult.Cancel; Close(); } };
    }

    /// <summary>v3.3: falso enquanto o modal usa o Esc para outra coisa (ex.: gravar atalho).</summary>
    protected virtual bool CloseOnEscape => true;

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; /* CS_DROPSHADOW */ return cp; }
    }

    bool _noFooter;

    /// <summary>Modais sem botões no rodapé (ex.: convite), como no Discord.</summary>
    protected void HideFooter() { Footer.Visible = false; _noFooter = true; }

    /// <summary>Ajusta a altura da janela para um corpo com a altura informada.</summary>
    protected void SetBodyHeight(int bodyHeight) => ClientSize = new Size(Width, _header.Height + bodyHeight + Body.Padding.Vertical + (_noFooter ? 0 : FooterHeight));

    protected ModernButton AddFooterButton(string text, ButtonKind kind, DialogResult result)
    {
        var b = new ModernButton(text, kind) { DialogResult = result, AutoSize = true, Height = 38, Margin = new Padding(8, 0, 0, 0), MinimumSize = new Size(96, 38) };
        Footer.Controls.Add(b);
        if (result == DialogResult.OK || result == DialogResult.Yes) AcceptButton = b;
        if (result == DialogResult.Cancel || result == DialogResult.No) CancelButton = b;
        return b;
    }

    /// <summary>Mostra o modal centralizado sobre a janela dona, escurecendo o fundo como no Discord.</summary>
    public DialogResult ShowModal(IWin32Window? owner)
    {
        // v6.18: dona já fechada (ex.: aviso que chega depois de fechar as Configurações) → abre sem dona, em vez de dar erro
        static bool Usable(Control? c) => c != null && !c.IsDisposed && !c.Disposing && c.IsHandleCreated;
        if (owner is Control oc && !Usable(oc)) owner = null;
        var top = (owner as Control)?.TopLevelControl as Form ?? Form.ActiveForm;
        if (!Usable(top)) top = null;
        Form? dim = null;
        // v4.0: janela ainda carregando fora da tela (tela de carregamento): o aviso aparece no centro da tela
        bool onScreen = top != null && Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(top.Bounds));
        if (top != null && !onScreen) StartPosition = FormStartPosition.CenterScreen;
        if (top != null && onScreen && top.Visible && top.WindowState != FormWindowState.Minimized)
        {
            dim = new Form
            {
                FormBorderStyle = FormBorderStyle.None, BackColor = Color.Black, Opacity = .6, ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual, Bounds = top.Bounds
            };
            dim.Show(top);
        }
        try { var o = (IWin32Window?)dim ?? top ?? owner; return o != null ? ShowDialog(o) : ShowDialog(); }
        finally { if (dim != null) { dim.Close(); dim.Dispose(); } if (Usable(top)) top!.Activate(); }
    }
}

/// <summary>Substitui o MessageBox: erros, avisos e confirmações no tema escuro.</summary>
internal static class ModernDialog
{
    sealed class MessageModal : ModernModal
    {
        public MessageModal(string title, string message, string? icon, Color iconColor, string ok, ButtonKind okKind, string? cancel) : base(title, null, 460)
        {
            int textLeft = icon != null ? 40 : 0;
            var font = ModernTheme.F(10.5f);
            var size = TextRenderer.MeasureText(message, font, new Size(Width - 32 - textLeft, int.MaxValue), TextFormatFlags.WordBreak);
            if (icon != null)
                Body.Controls.Add(new Label { Text = icon, Font = ModernTheme.Icon(18f), ForeColor = iconColor, Location = new Point(16, 0), Size = new Size(30, 30), BackColor = Color.Transparent });
            Body.Controls.Add(new Label { Text = message, Font = font, ForeColor = ModernTheme.TextNormal, Location = new Point(16 + textLeft, 4), Size = new Size(Width - 32 - textLeft, size.Height + 4), BackColor = Color.Transparent });
            AddFooterButton(ok, okKind, DialogResult.OK);
            if (cancel != null) AddFooterButton(cancel, ButtonKind.Link, DialogResult.Cancel);
            SetBodyHeight(Math.Max(34, size.Height + 10));
        }
    }

    public static void ShowError(IWin32Window? owner, string title, string message)
    {
        using var m = new MessageModal(title, message, ModernTheme.Glyph.Error, ModernTheme.Red, "Ok", ButtonKind.Primary, null);
        m.ShowModal(owner);
    }

    public static void ShowInfo(IWin32Window? owner, string title, string message)
    {
        using var m = new MessageModal(title, message, null, ModernTheme.Accent, "Ok", ButtonKind.Primary, null);
        m.ShowModal(owner);
    }

    public static bool Confirm(IWin32Window? owner, string title, string message, string confirmText = "Confirmar", bool danger = false)
    {
        using var m = new MessageModal(title, message, null, ModernTheme.Accent, confirmText, danger ? ButtonKind.Danger : ButtonKind.Primary, "Cancelar");
        return m.ShowModal(owner) == DialogResult.OK;
    }

    /// <summary>Mostra um valor para copiar (ex.: código de convite), no estilo "Convidar amigos".</summary>
    public static void ShowCopy(IWin32Window? owner, string title, string caption, string value, string? note = null)
    {
        using var m = new CopyModal(title, caption, value, note);
        m.ShowModal(owner);
    }

    sealed class CopyModal : ModernModal
    {
        public CopyModal(string title, string caption, string value, string? note) : base(title, null, 460)
        {
            var cap = ModernTheme.Caption(caption); cap.Location = new Point(16, 0); cap.Margin = Padding.Empty;
            var box = new InputBox { Location = new Point(16, 26), Width = Width - 32, Text = value };
            box.Box.ReadOnly = true;
            var copy = new ModernButton("Copiar", ButtonKind.Primary) { Height = 30, Width = 76, Radius = 3 };
            copy.Click += (_, _) => { try { Clipboard.SetText(value); copy.Text = "Copiado"; copy.Kind = ButtonKind.Success; } catch { } };
            box.SetTrailing(copy);
            Body.Controls.Add(cap); Body.Controls.Add(box);
            int h = 72;
            if (note != null)
            {
                Body.Controls.Add(new Label { Text = note, Font = ModernTheme.F(9f), ForeColor = ModernTheme.Muted, Location = new Point(16, 74), Size = new Size(Width - 32, 20), BackColor = Color.Transparent });
                h = 96;
            }
            AddFooterButton("Pronto", ButtonKind.Primary, DialogResult.OK);
            SetBodyHeight(h);
        }
    }
}

/// <summary>Pergunta um texto (nome do servidor, código de convite...).</summary>
internal sealed class ModernPromptDialog : ModernModal
{
    readonly InputBox _value;

    ModernPromptDialog(string title, string placeholder, string? caption, string? initial, string? subtitle) : base(title, subtitle, 460)
    {
        var cap = ModernTheme.Caption(caption ?? title); cap.Location = new Point(16, 0);
        _value = new InputBox(placeholder) { Location = new Point(16, 26), Width = Width - 32, Text = initial ?? "" };
        Body.Controls.Add(cap); Body.Controls.Add(_value);
        AddFooterButton("Confirmar", ButtonKind.Primary, DialogResult.OK);
        AddFooterButton("Cancelar", ButtonKind.Link, DialogResult.Cancel);
        SetBodyHeight(70);
        Shown += (_, _) => _value.Box.Focus();
    }

    public static string? Show(IWin32Window? owner, string title, string placeholder = "Digite aqui...", string? caption = null, string? initial = null, string? subtitle = null)
    {
        using var f = new ModernPromptDialog(title, placeholder, caption, initial, subtitle);
        return f.ShowModal(owner) == DialogResult.OK && f._value.Text.Trim().Length > 0 ? f._value.Text.Trim() : null;
    }
}

/// <summary>Cartão selecionável com ícone, título, descrição e "radio" à direita.</summary>
internal sealed class OptionCard : Control
{
    bool _selected, _hover;
    public string Glyph { get; }
    public string Title { get; }
    public string Description { get; }
    public bool GlyphIsText { get; init; }
    public bool Selected { get => _selected; set { _selected = value; Invalidate(); } }

    public OptionCard(string glyph, string title, string description)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Glyph = glyph; Title = title; Description = description; Height = 64; Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(ModernTheme.BackOf(Parent));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var bg = _selected ? ModernTheme.Selected : _hover ? ModernTheme.Hover : ModernTheme.Panel;
        ModernTheme.FillRound(g, bg, new RectangleF(0, 0, Width - 1, Height - 1), 4);
        var glyphFont = GlyphIsText ? ModernTheme.F(20f) : ModernTheme.Icon(18f);
        ModernTheme.DrawCenter(g, Glyph, glyphFont, new Rectangle(8, 0, 40, Height), ModernTheme.Interactive);
        ModernTheme.DrawText(g, Title, ModernTheme.Semibold(11f), new Rectangle(56, 10, Width - 100, 22), ModernTheme.Text);
        ModernTheme.DrawText(g, Description, ModernTheme.F(9.5f), new Rectangle(56, 32, Width - 100, 20), ModernTheme.Muted);
        // radio
        var rr = new Rectangle(Width - 36, Height / 2 - 10, 20, 20);
        using var pen = new Pen(_selected ? Color.White : ModernTheme.Interactive, 2f);
        g.DrawEllipse(pen, rr);
        if (_selected) { using var b = new SolidBrush(Color.White); g.FillEllipse(b, Rectangle.Inflate(rr, -5, -5)); }
    }
}

/// <summary>Escolha única entre opções (ex.: alterar cargo).</summary>
internal sealed class ModernChoiceDialog : ModernModal
{
    readonly List<OptionCard> _cards = new();
    string? _value;

    ModernChoiceDialog(string title, string? subtitle, IReadOnlyList<(string Value, string Glyph, string Title, string Description)> options, string? selected) : base(title, subtitle, 460)
    {
        int y = 0;
        foreach (var o in options)
        {
            var card = new OptionCard(o.Glyph, o.Title, o.Description) { Location = new Point(16, y), Width = Width - 32, Tag = o.Value, Selected = o.Value == selected };
            card.Click += (_, _) => { foreach (var c in _cards) c.Selected = ReferenceEquals(c, card); _value = (string)card.Tag!; };
            _cards.Add(card); Body.Controls.Add(card); y += card.Height + 8;
        }
        _value = selected;
        AddFooterButton("Salvar", ButtonKind.Primary, DialogResult.OK);
        AddFooterButton("Cancelar", ButtonKind.Link, DialogResult.Cancel);
        SetBodyHeight(y);
    }

    public static string? Show(IWin32Window? owner, string title, string? subtitle, IReadOnlyList<(string Value, string Glyph, string Title, string Description)> options, string? selected)
    {
        using var f = new ModernChoiceDialog(title, subtitle, options, selected);
        return f.ShowModal(owner) == DialogResult.OK ? f._value : null;
    }
}

/// <summary>Modal "Criar canal": tipo (texto/voz) em cartões, nome com prefixo e interruptor de canal privado.</summary>
internal sealed class ChannelCreateDialog : ModernModal
{
    readonly InputBox _name = new("novo-canal");
    readonly OptionCard _text = new("#", "Texto", "Envie mensagens, imagens, links e código") { GlyphIsText = true };
    readonly OptionCard _voice = new(ModernTheme.Glyph.Volume, "Voz", "Converse com voz, vídeo e compartilhamento de tela");
    readonly OptionCard _tv = new(ModernTheme.Glyph.Tv, "TV", "Assista canais e filmes da sua lista IPTV com chat ao lado");   // v6.23
    readonly ToggleSwitch _private = new();
    readonly Label _prefix = new() { Text = "#", ForeColor = ModernTheme.Interactive, Size = new Size(22, 24), TextAlign = ContentAlignment.MiddleCenter, BackColor = ModernTheme.InputDark };

    public string ChannelType => _voice.Selected ? "Voice" : _tv.Selected ? "Tv" : "Text";
    public bool IsPrivate => _private.Checked;
    public string ChannelName
    {
        get
        {
            var n = _name.Text.Trim();
            return ChannelType == "Text" ? string.Join('-', n.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries)) : n;
        }
    }

    public ChannelCreateDialog(string defaultType = "Text") : base("Criar canal", defaultType == "Voice" ? "em Canais de voz" : "em Canais de texto", 480)
    {
        int w = Width - 32;
        var capType = ModernTheme.Caption("Tipo de canal"); capType.Location = new Point(16, 0);
        _text.Location = new Point(16, 26); _text.Width = w;
        _voice.Location = new Point(16, 98); _voice.Width = w;
        _tv.Location = new Point(16, 170); _tv.Width = w;
        const int dy = 72;   // v6.23: cartão "TV"
        var capName = ModernTheme.Caption("Nome do canal"); capName.Location = new Point(16, 178 + dy);
        _name.Location = new Point(16, 204 + dy); _name.Width = w;
        _prefix.Font = ModernTheme.F(14f);

        var privTitle = new Label { Text = "Canal privado", Font = ModernTheme.Semibold(11f), ForeColor = ModernTheme.Text, Location = new Point(44, 262 + dy), AutoSize = true, BackColor = Color.Transparent };
        var privLock = new Label { Text = ModernTheme.Glyph.Lock, Font = ModernTheme.Icon(13f), ForeColor = ModernTheme.Interactive, Location = new Point(16, 264 + dy), Size = new Size(22, 22), BackColor = Color.Transparent };
        var privDesc = new Label { Text = "Só membros e cargos selecionados poderão ver este canal.", Font = ModernTheme.F(9.5f), ForeColor = ModernTheme.Muted, Location = new Point(16, 290 + dy), Size = new Size(w - 60, 20), BackColor = Color.Transparent };
        _private.Location = new Point(16 + w - _private.Width, 266 + dy);

        Body.Controls.AddRange(new Control[] { capType, _text, _voice, _tv, capName, _name, privLock, privTitle, privDesc, _private });
        _name.Controls.Add(_prefix);

        void select(string type)
        {
            bool voice = type == "Voice", tv = type == "Tv";
            _text.Selected = !voice && !tv; _voice.Selected = voice; _tv.Selected = tv;
            _prefix.Text = voice ? ModernTheme.Glyph.Volume : tv ? ModernTheme.Glyph.Tv : "#";
            _prefix.Font = voice || tv ? ModernTheme.Icon(12f) : ModernTheme.F(14f);
            _name.Box.PlaceholderText = voice ? "Novo canal de voz" : tv ? "TV" : "novo-canal";
        }
        _text.Click += (_, _) => select("Text");
        _voice.Click += (_, _) => select("Voice");
        _tv.Click += (_, _) => select("Tv");
        select(defaultType == "Voice" ? "Voice" : "Text");

        _name.LeftInset = 34;
        _name.Layout += (_, _) => _prefix.Location = new Point(8, (_name.Height - _prefix.Height) / 2);

        var create = AddFooterButton("Criar canal", ButtonKind.Primary, DialogResult.OK);
        AddFooterButton("Cancelar", ButtonKind.Link, DialogResult.Cancel);
        create.Enabled = false;
        _name.Box.TextChanged += (_, _) => create.Enabled = _name.Text.Trim().Length > 0;
        SetBodyHeight(316 + dy);
        Shown += (_, _) => _name.Box.Focus();
    }
}
