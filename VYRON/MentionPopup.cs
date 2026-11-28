using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;

namespace Vyron;

/// <summary>v6.60: alguém que pode ser mencionado com "@" num canal.</summary>
public sealed record MentionUser(int UserId, string Username, string DisplayName, string? AvatarUrl);

/// <summary>
/// v6.60 — Lista flutuante de menção: ao digitar "@" no campo de mensagem de um canal, mostra quem tem acesso a ele e
/// vai filtrando a cada letra (primeiro quem começa com o texto, depois quem tem o texto no meio; sem diferença de
/// maiúsculas nem acentos). Setas escolhem, Enter/Tab insere "@usuario ", Esc fecha. A janelinha não rouba o foco do
/// campo de mensagem (o cursor continua lá).
/// </summary>
internal sealed class MentionPopup : Form
{
    const int RowH = 36, Pad = 6, MaxRows = 8;
    readonly TextBox _input;
    readonly Func<int> _channel;
    readonly Func<int, Task<List<MentionUser>>> _loader;
    readonly Dictionary<int, (DateTime At, List<MentionUser> List)> _cache = new();
    List<MentionUser> _items = new();
    int _sel, _start = -1, _seq, _hover = -1;
    /// <summary>v7.75: quem pode marcar todos (Gerenciar mensagens) vê "@all — Todos do canal" no topo.</summary>
    public Func<bool>? CanMentionAll { get; set; }
    Form? _owner;

    public MentionPopup(TextBox input, Func<int> channel, Func<int, Task<List<MentionUser>>> loader)
    {
        _input = input; _channel = channel; _loader = loader;
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
        BackColor = ModernTheme.Panel; DoubleBuffered = true; KeyPreview = false; TopMost = false;
        _input.TextChanged += (_, _) => _ = Update();
        _input.MouseUp += (_, _) => _ = Update();
        _input.KeyUp += (_, e) => { if (e.KeyCode is Keys.Left or Keys.Right or Keys.Home or Keys.End) _ = Update(); };
        _input.Leave += (_, _) => BeginHide();
        _input.KeyDown += OnInputKeyDown;
        _input.PreviewKeyDown += (_, e) => { if (Open && e.KeyCode is Keys.Tab or Keys.Up or Keys.Down or Keys.Enter) e.IsInputKey = true; };   // o Tab não sai do campo
        MouseMove += (_, e) => { int i = RowAt(e.Y); if (i != _hover) { _hover = i; Invalidate(); } };
        MouseLeave += (_, _) => { _hover = -1; Invalidate(); };
        MouseDown += (_, e) => { int i = RowAt(e.Y); if (i >= 0) { _sel = i; Pick(); } };
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 /* WS_EX_NOACTIVATE */ | 0x80 /* WS_EX_TOOLWINDOW */; cp.ClassStyle |= 0x20000 /* sombra */; return cp; }
    }

    public bool Open => Visible && _items.Count > 0;

    int RowAt(int y) { int i = (y - Pad) / RowH; return y >= Pad && i >= 0 && i < _items.Count ? i : -1; }

    void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (!Open) return;
        switch (e.KeyCode)
        {
            case Keys.Down: _sel = (_sel + 1) % _items.Count; Invalidate(); break;
            case Keys.Up: _sel = (_sel - 1 + _items.Count) % _items.Count; Invalidate(); break;
            case Keys.Enter: case Keys.Tab: Pick(); break;
            case Keys.Escape: HideNow(); break;
            default: return;
        }
        e.Handled = true; e.SuppressKeyPress = true;
    }

    static string Fold(string s)
    {
        var d = (s ?? "").Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    async Task Update()
    {
        int cid = _channel();
        int pos = _input.SelectionStart;
        if (cid == 0 || _input.ReadOnly || pos < 0 || pos > _input.TextLength) { HideNow(); return; }
        var before = _input.Text[..pos];
        int at = before.LastIndexOf('@');
        if (at < 0 || (at > 0 && !char.IsWhiteSpace(before[at - 1]) && before[at - 1] != '(')) { HideNow(); return; }
        var q = before[(at + 1)..];
        if (q.Length > 32 || q.Any(char.IsWhiteSpace) || q.Contains('@')) { HideNow(); return; }
        _start = at;
        int my = ++_seq;
        List<MentionUser> list;
        if (_cache.TryGetValue(cid, out var c) && DateTime.UtcNow - c.At < TimeSpan.FromSeconds(60)) list = c.List;
        else
        {
            try { list = await _loader(cid); _cache[cid] = (DateTime.UtcNow, list); }
            catch { list = c.List ?? new(); }
        }
        if (my != _seq || _channel() != cid) return;
        var fq = Fold(q);
        var starts = new List<MentionUser>(); var has = new List<MentionUser>();
        foreach (var u in list)
        {
            if (u.UserId == ClientSession.UserId) continue;
            var dn = Fold(u.DisplayName); var un = Fold(u.Username);
            if (fq.Length == 0 || dn.StartsWith(fq) || un.StartsWith(fq) || dn.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(w => w.StartsWith(fq))) starts.Add(u);
            else if (dn.Contains(fq) || un.Contains(fq)) has.Add(u);
        }
        _items = starts.Concat(has).Take(MaxRows).ToList();
        if (CanMentionAll?.Invoke() == true && (fq.Length == 0 || "all".StartsWith(fq) || "todos".StartsWith(fq)))
            _items = new[] { new MentionUser(0, "all", "Todos do canal", null) }.Concat(_items).Take(MaxRows).ToList();   // v7.75
        _sel = 0; _hover = -1;
        if (_items.Count == 0) { HideNow(); return; }
        ShowAbove();
    }

    void ShowAbove()
    {
        var box = _input.Parent ?? _input;
        var origin = box.PointToScreen(Point.Empty);
        int h = _items.Count * RowH + Pad * 2, w = Math.Max(260, box.Width);
        Bounds = new Rectangle(origin.X, origin.Y - h - 6, w, h);
        if (_owner == null && _input.FindForm() is Form f)
        {
            _owner = f; Owner = f;
            f.Move += (_, _) => HideNow(); f.Deactivate += (_, _) => BeginHide(); f.Resize += (_, _) => HideNow();
        }
        if (!Visible) Show(_owner);
        Invalidate();
    }

    void Pick()
    {
        if (_sel < 0 || _sel >= _items.Count || _start < 0) { HideNow(); return; }
        var u = _items[_sel];
        int end = _input.SelectionStart;
        var ins = "@" + u.Username + " ";
        _input.Text = _input.Text[.._start] + ins + _input.Text[end..];
        _input.SelectionStart = _start + ins.Length; _input.SelectionLength = 0;
        HideNow();
        _input.Focus();
    }

    void BeginHide() { var t = new System.Windows.Forms.Timer { Interval = 150 }; t.Tick += (_, _) => { t.Dispose(); if (!_input.Focused) HideNow(); }; t.Start(); }
    public void HideNow() { _seq++; _items = new(); _start = -1; if (Visible) Hide(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(ModernTheme.Panel);
        var nameFont = ModernTheme.Semibold(10f);   // fontes do tema são compartilhadas (não descartar)
        var userFont = ModernTheme.F(9f);
        for (int i = 0; i < _items.Count; i++)
        {
            var u = _items[i];
            var r = new Rectangle(Pad, Pad + i * RowH, Width - Pad * 2, RowH);
            if (i == _sel || i == _hover) ModernTheme.FillRound(g, i == _sel ? ModernTheme.Selected : ModernTheme.Hover, r, 6);
            var av = new Rectangle(r.X + 8, r.Y + 6, 24, 24);
            using (var b = new SolidBrush(ModernTheme.AvatarColor(u.UserId))) g.FillEllipse(b, av);
            var ini = u.UserId == 0 ? "@" : string.IsNullOrWhiteSpace(u.DisplayName) ? "?" : u.DisplayName.Trim()[..1].ToUpperInvariant();   // v7.75: @all
            TextRenderer.DrawText(g, ini, userFont, av, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            var nameSize = TextRenderer.MeasureText(g, u.DisplayName, nameFont);
            var nameR = new Rectangle(av.Right + 10, r.Y, Math.Min(nameSize.Width, r.Width - 160), r.Height);
            TextRenderer.DrawText(g, u.DisplayName, nameFont, nameR, ModernTheme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, "@" + u.Username, userFont, new Rectangle(nameR.Right + 8, r.Y, r.Right - nameR.Right - 12, r.Height), ModernTheme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }
}
