using System.Drawing.Drawing2D;

namespace Vyron;

/// <summary>v6.23 — Barra deslizante do tocador (posição do filme e volume).</summary>
internal sealed class TvSlider : Control
{
    long _value, _max = 100;
    bool _drag, _hover;
    public long Maximum { get => _max; set { _max = Math.Max(1, value); if (_value > _max) _value = _max; Invalidate(); } }
    public long Value { get => _value; set { if (_drag) return; var v = Math.Clamp(value, 0, _max); if (v == _value) return; _value = v; Invalidate(); } }
    public bool Dragging => _drag;
    /// <summary>Só quando a pessoa mexe (soltou o botão, ou a cada passo se <see cref="Live"/>).</summary>
    public event EventHandler? UserChanged;
    public bool Live { get; set; }

    public TvSlider()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Height = 20; Cursor = Cursors.Hand;
    }

    void SetFromMouse(int x)
    {
        int pad = 7;
        double t = Math.Clamp((x - pad) / (double)Math.Max(1, Width - pad * 2), 0, 1);
        _value = (long)Math.Round(t * _max);
        Invalidate();
        if (Live) UserChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button != MouseButtons.Left || !Enabled) return; _drag = true; Capture = true; SetFromMouse(e.X); }
    protected override void OnMouseMove(MouseEventArgs e) { if (_drag) SetFromMouse(e.X); base.OnMouseMove(e); }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (!_drag) { base.OnMouseUp(e); return; }
        _drag = false; Capture = false; SetFromMouse(e.X);
        if (!Live) UserChanged?.Invoke(this, EventArgs.Empty);
        base.OnMouseUp(e);
    }
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(ModernTheme.BackOf(Parent));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int pad = 7; float y = Height / 2f;
        var track = new RectangleF(pad, y - 2, Width - pad * 2, 4);
        ModernTheme.FillRound(g, ModernTheme.Blend(ModernTheme.Muted, ModernTheme.BackOf(Parent), .55f), track, 2);
        float x = pad + (float)(_value / (double)_max) * (Width - pad * 2);
        var col = Enabled ? ModernTheme.Accent : ModernTheme.Muted;
        ModernTheme.FillRound(g, col, new RectangleF(pad, y - 2, Math.Max(0, x - pad), 4), 2);
        if (Enabled && (_hover || _drag)) using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, x - 6, y - 6, 12, 12);
    }
}

/// <summary>v6.23 — Abas "Ao vivo / Filmes / Séries / Favoritos".</summary>
internal sealed class TvTabs : Control
{
    readonly string[] _tabs;
    int _index, _hover = -1;
    public event EventHandler? Changed;
    public int Index { get => _index; set { if (_index == value) return; _index = value; Invalidate(); Changed?.Invoke(this, EventArgs.Empty); } }

    public TvTabs(params string[] tabs)
    {
        _tabs = tabs;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Height = 34; Cursor = Cursors.Hand;
    }

    Rectangle TabRect(int i) { int w = Width / _tabs.Length; return new Rectangle(i * w, 0, i == _tabs.Length - 1 ? Width - i * w : w, Height); }
    int At(Point p) { for (int i = 0; i < _tabs.Length; i++) if (TabRect(i).Contains(p)) return i; return -1; }
    protected override void OnMouseMove(MouseEventArgs e) { var h = At(e.Location); if (h != _hover) { _hover = h; Invalidate(); } base.OnMouseMove(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseClick(MouseEventArgs e) { var i = At(e.Location); if (i >= 0) Index = i; base.OnMouseClick(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(ModernTheme.BackOf(Parent));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        for (int i = 0; i < _tabs.Length; i++)
        {
            var r = TabRect(i);
            bool sel = i == _index;
            if (sel || i == _hover) ModernTheme.FillRound(g, sel ? ModernTheme.Selected : ModernTheme.Hover, new RectangleF(r.X + 2, r.Y + 3, r.Width - 4, r.Height - 6), 4);
            ModernTheme.DrawCenter(g, _tabs[i], sel ? ModernTheme.Semibold(9.5f) : ModernTheme.F(9.5f), r, sel ? ModernTheme.Text : ModernTheme.Muted);
        }
    }
}

/// <summary>v6.23 — Lista grande (dezenas de milhares de canais/filmes) sem travar: ListView virtual pintada no tema.</summary>
internal sealed class TvListView : ListView
{
    public sealed class Row
    {
        public string Text = "";
        public string Sub = "";
        public TvItem? Item;
        public bool Back;
        public bool Fav;
        public bool Playing;
        public string Icon = "";   // v6.24: logo do canal
    }

    List<Row> _rows = new();
    int _hover = -1;
    public IReadOnlyList<Row> Rows => _rows;
    public event Action<Row>? RowClicked;
    public event Action<Row, Point>? RowMenu;
    public string Empty { get; set; } = "";

    public TvListView()
    {
        View = View.Details; HeaderStyle = ColumnHeaderStyle.None; FullRowSelect = true; MultiSelect = false; HideSelection = false;
        VirtualMode = true; OwnerDraw = true; BorderStyle = BorderStyle.None;
        BackColor = ModernTheme.Panel; ForeColor = ModernTheme.TextNormal; Font = ModernTheme.F(10f);
        SmallImageList = new ImageList { ImageSize = new Size(1, 46) };   // altura da linha (v6.24: com logo)
        Columns.Add("", 280);
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        RetrieveVirtualItem += (_, e) => e.Item = new ListViewItem(e.ItemIndex < _rows.Count ? _rows[e.ItemIndex].Text : "");
        DrawColumnHeader += (_, e) => e.DrawDefault = false;
        DrawSubItem += (_, e) => e.DrawDefault = false;
        DrawItem += (_, e) => PaintRow(e);
        DarkWindow.DarkScroll(this);
        TvImages.Arrived += OnImage;
        Disposed += (_, _) => TvImages.Arrived -= OnImage;
    }

    public void SetRows(List<Row> rows, string empty = "")
    {
        _rows = rows; Empty = empty;
        try { SelectedIndices.Clear(); } catch { }
        VirtualListSize = rows.Count;
        if (rows.Count > 0) try { EnsureVisible(0); } catch { }
        Invalidate();
    }

    // imagens que chegam: redesenha no máximo a cada 150 ms
    System.Windows.Forms.Timer? _imgTimer;
    void OnImage()
    {
        if (IsDisposed || !IsHandleCreated) return;
        try
        {
            BeginInvoke(new Action(() =>
            {
                if (IsDisposed) return;
                _imgTimer ??= new System.Windows.Forms.Timer { Interval = 150 };
                if (_imgTimer.Enabled) return;
                _imgTimer.Tick -= ImgTick; _imgTimer.Tick += ImgTick; _imgTimer.Start();
            }));
        }
        catch { }
    }
    void ImgTick(object? s, EventArgs e) { _imgTimer?.Stop(); Invalidate(); }

    public void Refresh(Row r) { var i = _rows.IndexOf(r); if (i >= 0) try { RedrawItems(i, i, true); } catch { Invalidate(); } }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (Columns.Count > 0) Columns[0].Width = Math.Max(50, ClientSize.Width);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var h = HitTest(e.Location).Item?.Index ?? -1;
        if (h != _hover) { var old = _hover; _hover = h; if (old >= 0 && old < _rows.Count) try { RedrawItems(old, old, true); } catch { } if (h >= 0) try { RedrawItems(h, h, true); } catch { } }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e) { var old = _hover; _hover = -1; if (old >= 0 && old < _rows.Count) try { RedrawItems(old, old, true); } catch { } base.OnMouseLeave(e); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        var i = HitTest(e.Location).Item?.Index ?? -1;
        if (i < 0 || i >= _rows.Count) return;
        if (e.Button == MouseButtons.Left) RowClicked?.Invoke(_rows[i]);
        else if (e.Button == MouseButtons.Right) RowMenu?.Invoke(_rows[i], e.Location);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter && SelectedIndices.Count > 0 && SelectedIndices[0] < _rows.Count) { RowClicked?.Invoke(_rows[SelectedIndices[0]]); e.Handled = true; return; }
        base.OnKeyDown(e);
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == 0x000F /* WM_PAINT */ && _rows.Count == 0 && Empty.Length > 0 && IsHandleCreated)
        {
            try
            {
                using var g = CreateGraphics();
                TextRenderer.DrawText(g, Empty, ModernTheme.F(10f), new Rectangle(16, 24, Math.Max(10, ClientSize.Width - 32), 120), ModernTheme.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            }
            catch { }
        }
    }

    void PaintRow(DrawListViewItemEventArgs e)
    {
        var g = e.Graphics;
        var b = new Rectangle(0, e.Bounds.Y, ClientSize.Width, e.Bounds.Height);
        using (var bg = new SolidBrush(BackColor)) g.FillRectangle(bg, b);
        if (e.ItemIndex < 0 || e.ItemIndex >= _rows.Count) return;
        var r = _rows[e.ItemIndex];
        bool sel = e.Item.Selected, hov = e.ItemIndex == _hover;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (r.Playing || sel || hov) ModernTheme.FillRound(g, r.Playing ? ModernTheme.SelectedChannel : sel ? ModernTheme.Selected : ModernTheme.Hover, new RectangleF(b.X + 4, b.Y + 1, b.Width - 8, b.Height - 2), 4);
        if (r.Playing) ModernTheme.FillRound(g, ModernTheme.Accent, new RectangleF(b.X + 4, b.Y + 6, 3, b.Height - 12), 1.5f);
        int x = b.X + 12;
        if (r.Back)
        {
            ModernTheme.DrawCenter(g, ModernTheme.Glyph.Back, ModernTheme.Icon(10f), new Rectangle(x, b.Y, 18, b.Height), ModernTheme.Interactive);
            x += 24;
        }
        else if (r.Item != null)
        {
            var logo = new Rectangle(x, b.Y + 5, 56, b.Height - 10);
            TvImages.Draw(g, TvImages.Get(r.Icon, new Size(112, 72)), logo, r.Text, cover: false);
            x += 64;
            if (r.Fav) { ModernTheme.DrawCenter(g, ModernTheme.Glyph.StarFilled, ModernTheme.Icon(9f), new Rectangle(x, b.Y, 16, b.Height), Color.Gold); x += 20; }
        }
        int subW = r.Sub.Length > 0 ? Math.Min(110, TextRenderer.MeasureText(r.Sub, ModernTheme.F(8.5f)).Width + 6) : 0;
        TextRenderer.DrawText(g, r.Text, r.Playing ? ModernTheme.Semibold(10f) : ModernTheme.F(10f), new Rectangle(x, b.Y, b.Right - x - subW - 10, b.Height),
            r.Playing || sel ? ModernTheme.Text : ModernTheme.TextNormal, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        if (subW > 0)
            TextRenderer.DrawText(g, r.Sub, ModernTheme.F(8.5f), new Rectangle(b.Right - subW - 10, b.Y, subW, b.Height), ModernTheme.Muted,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }
}

/// <summary>v6.24 — Grade de capas (filmes e séries), desenhando só o que aparece na tela (dezenas de milhares sem travar).</summary>
internal sealed class TvGrid : ScrollCanvas
{
    List<TvItem> _items = new();
    int _hover = -1;
    bool _dragThumb; int _dragStartY, _dragStartScroll;
    readonly System.Windows.Forms.Timer _imgTimer = new() { Interval = 150 };
    public Func<TvItem, bool>? IsFav;
    public Func<TvItem, bool>? IsPlaying;
    public event Action<TvItem>? ItemClicked;
    public event Action<TvItem, Point>? ItemMenu;
    public string Empty { get; private set; } = "";

    const int CardW = 150, PosterH = 222, TextH = 42, Gap = 16, Pad = 18;
    static readonly Size Thumb = new(CardW * 2, PosterH * 2);

    public TvGrid()
    {
        BackColor = ModernTheme.Bg; Cursor = Cursors.Default;
        _imgTimer.Tick += (_, _) => { _imgTimer.Stop(); Invalidate(); };
        TvImages.Arrived += OnImage;
        Disposed += (_, _) => { TvImages.Arrived -= OnImage; _imgTimer.Dispose(); };
    }

    void OnImage()
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(new Action(() => { if (!IsDisposed && !_imgTimer.Enabled) _imgTimer.Start(); })); } catch { }
    }

    public IReadOnlyList<TvItem> Items => _items;

    public void SetItems(List<TvItem> items, string empty)
    {
        _items = items; Empty = empty; ScrollY = 0; _hover = -1;
        Recalc(); Invalidate();
    }

    int Cols => Math.Max(1, (Width - Pad * 2 + Gap) / (CardW + Gap));
    int RowH => PosterH + TextH + Gap;
    void Recalc() { int rows = (_items.Count + Cols - 1) / Cols; ContentHeight = Pad * 2 + rows * RowH; ClampScroll(); }
    protected override void OnResize(EventArgs e) { Recalc(); base.OnResize(e); Invalidate(); }

    Rectangle CardRect(int i)
    {
        int c = Cols, total = c * CardW + (c - 1) * Gap, left = Math.Max(Pad, (Width - total) / 2);
        return new Rectangle(left + (i % c) * (CardW + Gap), Pad + (i / c) * RowH - ScrollY, CardW, PosterH + TextH);
    }

    int At(Point p)
    {
        if (_items.Count == 0) return -1;
        int c = Cols, total = c * CardW + (c - 1) * Gap, left = Math.Max(Pad, (Width - total) / 2);
        int col = (p.X - left) / (CardW + Gap), row = (p.Y + ScrollY - Pad) / RowH;
        if (p.X < left || col >= c || row < 0) return -1;
        int i = row * c + col;
        return i < _items.Count && CardRect(i).Contains(p) ? i : -1;
    }

    protected override void OnMouseWheel(MouseEventArgs e) { ScrollBy(-e.Delta / 120 * (RowH / 2)); UpdateHover(PointToClient(Cursor.Position)); }

    bool OnThumbZone(Point p) => ContentHeight > Height && p.X >= Width - 12;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && OnThumbZone(e.Location)) { _dragThumb = true; _dragStartY = e.Y; _dragStartScroll = ScrollY; Capture = true; return; }
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e) { if (_dragThumb) { _dragThumb = false; Capture = false; return; } base.OnMouseUp(e); }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragThumb)
        {
            float ratio = ContentHeight / (float)Math.Max(1, Height);
            ScrollBy(_dragStartScroll + (int)((e.Y - _dragStartY) * ratio) - ScrollY);
            return;
        }
        UpdateHover(e.Location);
        base.OnMouseMove(e);
    }

    void UpdateHover(Point p)
    {
        var h = At(p);
        if (h != _hover) { _hover = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e) { if (_hover != -1) { _hover = -1; Invalidate(); } base.OnMouseLeave(e); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (_dragThumb || OnThumbZone(e.Location)) return;
        var i = At(e.Location); if (i < 0) return;
        if (e.Button == MouseButtons.Left) ItemClicked?.Invoke(_items[i]);
        else if (e.Button == MouseButtons.Right) ItemMenu?.Invoke(_items[i], e.Location);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        if (_items.Count == 0)
        {
            if (Empty.Length > 0)
                TextRenderer.DrawText(g, Empty, ModernTheme.F(10.5f), new Rectangle(40, 40, Math.Max(10, Width - 80), 200), ModernTheme.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            return;
        }
        int c = Cols;
        int firstRow = Math.Max(0, (ScrollY - Pad) / RowH), lastRow = (ScrollY + Height - Pad) / RowH + 1;
        for (int row = firstRow; row <= lastRow; row++)
            for (int col = 0; col < c; col++)
            {
                int i = row * c + col;
                if (i >= _items.Count) break;
                var it = _items[i];
                var r = CardRect(i);
                var poster = new Rectangle(r.X, r.Y, CardW, PosterH);
                bool hov = i == _hover, playing = IsPlaying?.Invoke(it) == true;
                TvImages.Draw(g, TvImages.Get(it.Icon, Thumb), poster, it.Name, cover: true);
                if (hov || playing)
                {
                    using var pen = new Pen(playing ? ModernTheme.Accent : ModernTheme.Interactive, 2f);
                    using var path = ModernTheme.RoundRect(new RectangleF(poster.X + 1, poster.Y + 1, poster.Width - 2, poster.Height - 2), 6);
                    g.DrawPath(pen, path);
                }
                if (hov)
                {
                    var play = new Rectangle(poster.X + poster.Width / 2 - 26, poster.Y + poster.Height / 2 - 26, 52, 52);
                    using (var bb = new SolidBrush(Color.FromArgb(190, 0, 0, 0))) g.FillEllipse(bb, play);
                    ModernTheme.DrawCenter(g, it.Kind == "series" ? ModernTheme.Glyph.More : ModernTheme.Glyph.Play, ModernTheme.Icon(16f), play, Color.White);
                }
                if (IsFav?.Invoke(it) == true)
                {
                    var fr = new Rectangle(poster.Right - 30, poster.Y + 6, 24, 24);
                    using (var bb = new SolidBrush(Color.FromArgb(170, 0, 0, 0))) g.FillEllipse(bb, fr);
                    ModernTheme.DrawCenter(g, ModernTheme.Glyph.StarFilled, ModernTheme.Icon(9f), fr, Color.Gold);
                }
                TextRenderer.DrawText(g, it.Name, ModernTheme.F(9.5f), new Rectangle(r.X, r.Y + PosterH + 4, CardW, TextH - 4), hov ? ModernTheme.Text : ModernTheme.TextNormal,
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        DrawScrollThumb(g, ModernTheme.Selected);
    }
}
