namespace Vyron;

/// <summary>v2.8 — linha de participante com avatar, nome e ícones (mic / transmissão) no estilo Discord.</summary>
public sealed class ParticipantRow : UserControl
{
    private readonly IconButton _mic = new(ModernTheme.Glyph.Mic, "Silenciar para você") { GlyphSize = 12f };
    private readonly IconButton _stream = new(ModernTheme.Glyph.Screen, "Sem transmissão") { GlyphSize = 12f, Enabled = false };
    private bool _hover, _streaming;
    public string UserId { get; }
    public bool IsLocal { get; }
    public event EventHandler? MicClicked;
    public event EventHandler? StreamClicked;

    public ParticipantRow(string userId, bool local)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        UserId = userId; IsLocal = local; Height = 42; Width = 265; Margin = new Padding(2);
        BackColor = ModernTheme.Panel;
        _mic.Location = new Point(Width - 76, 5); _stream.Location = new Point(Width - 40, 5);
        _mic.HoverBack = _stream.HoverBack = ModernTheme.Selected;
        _mic.Click += (_,_) => MicClicked?.Invoke(this,EventArgs.Empty);
        _stream.Click += (_,_) => StreamClicked?.Invoke(this,EventArgs.Empty);
        Controls.AddRange(new Control[]{_mic,_stream});
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; BackColor = ModernTheme.Hover; Invalidate(true); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e)
    {
        if (ClientRectangle.Contains(PointToClient(Cursor.Position))) return;
        _hover = false; BackColor = ModernTheme.Panel; Invalidate(true); base.OnMouseLeave(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(_hover ? ModernTheme.Hover : ModernTheme.Panel);
        Avatar.Draw(g, new Rectangle(8, 7, 28, 28), DisplayName, UserId.GetHashCode());
        ModernTheme.DrawText(g, IsLocal ? $"{DisplayName} (você)" : DisplayName, ModernTheme.Semibold(10f), new Rectangle(44, 0, Width - 128, Height), _hover ? ModernTheme.Text : ModernTheme.Interactive);
        if (_streaming)
        {
            var live = new Rectangle(Width - 120, 13, 38, 16);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            ModernTheme.FillRound(g, ModernTheme.Red, live, 3);
            ModernTheme.DrawCenter(g, "AO VIVO", ModernTheme.Bold(6.5f), live, Color.White);
        }
    }

    /// <summary>O userId TRTC vem como "u{id}_{username}"; mostra só o username.</summary>
    string DisplayName
    {
        get
        {
            var i = UserId.IndexOf('_');
            return UserId.StartsWith('u') && i > 1 && int.TryParse(UserId[1..i], out _) ? UserId[(i + 1)..] : UserId;
        }
    }

    public void SetMicMuted(bool muted)
    {
        _mic.Glyph = muted ? ModernTheme.Glyph.MicOff : ModernTheme.Glyph.Mic; _mic.Strike = muted;
        _mic.SetTooltip(muted ? "Reativar áudio" : "Silenciar para você");
        _mic.AccessibleName = muted ? "Ativar áudio" : "Silenciar áudio";
    }

    public void SetStreaming(bool available)
    {
        _streaming = available; _stream.Enabled = available;
        _stream.GlyphColor = available ? ModernTheme.Green : null;
        _stream.SetTooltip(available ? "Assistir transmissão" : "Sem transmissão");
        _stream.AccessibleName = available ? "Abrir transmissão" : "Sem transmissão";
        Invalidate();
    }
}
