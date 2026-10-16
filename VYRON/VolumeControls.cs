namespace Vyron;

/// <summary>
/// v5.0.1 — Barra de volume dentro dos menus (botão direito em alguém): arrastar aumenta ou diminui na hora.
/// Duplo clique na barra volta para 100%.
/// </summary>
internal sealed class VolumeSliderItem : ToolStripControlHost
{
    public VolumeSliderItem(string title, int value, int max, Action<int> changed) : base(Build(title, value, max, changed))
    {
        AutoSize = false;
        Size = new Size(250, 54);
        Margin = new Padding(0, 2, 0, 2);
        Padding = Padding.Empty;
    }

    static Control Build(string title, int value, int max, Action<int> changed)
    {
        var host = new Panel { Size = new Size(250, 54), BackColor = ModernTheme.MenuBg, Padding = new Padding(12, 4, 10, 2) };
        var label = new Label
        {
            Text = title, Dock = DockStyle.Top, Height = 20, ForeColor = ModernTheme.Interactive, BackColor = ModernTheme.MenuBg,
            Font = ModernTheme.Semibold(9f), TextAlign = ContentAlignment.MiddleLeft
        };
        var slider = new ModernSlider { Dock = DockStyle.Top, Minimum = 0, Maximum = max, Step = 1, Format = v => v + "%" };
        slider.Value = Math.Clamp(value, 0, max);
        slider.ValueChanged += v => { try { changed(v); } catch { } };
        slider.DoubleClick += (_, _) => slider.Value = 100;
        host.Controls.Add(slider);
        host.Controls.Add(label);
        return host;
    }
}

/// <summary>
/// v5.0.1 — Controles de som sobre a tela transmitida (aparecem com o mouse em cima):
/// botão silenciar/ativar e barra de volume.
/// </summary>
internal sealed class TileAudioBar : Panel
{
    readonly Label _mute = new()
    {
        Size = new Size(30, 30), Dock = DockStyle.Left, TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand,
        ForeColor = Color.White, BackColor = ModernTheme.MenuBg
    };
    readonly ModernSlider _slider = new() { Dock = DockStyle.Fill, Minimum = 0, Maximum = 150, Step = 1, Format = v => v + "%" };
    readonly ToolTip _tip = new();
    bool _muted, _syncing;

    public event Action<bool>? MuteToggled;
    public event Action<int>? VolumeChanged;

    public TileAudioBar()
    {
        Size = new Size(230, 34); BackColor = ModernTheme.MenuBg; Padding = new Padding(4, 2, 8, 2);
        _mute.Font = ModernTheme.Icon(12f);
        Controls.Add(_slider); Controls.Add(_mute);
        _mute.Click += (_, _) => MuteToggled?.Invoke(!_muted);
        _slider.ValueChanged += v => { if (!_syncing) VolumeChanged?.Invoke(v); };
        _slider.DoubleClick += (_, _) => _slider.Value = 100;
        SetState(false, 100, 150);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        using var path = ModernTheme.RoundRect(new RectangleF(0, 0, Width, Height), 6);
        Region?.Dispose(); Region = new Region(path);
    }

    public void SetState(bool muted, int volume, int max)
    {
        _syncing = true;
        try
        {
            _muted = muted;
            _mute.Text = muted ? ModernTheme.Glyph.Mute : ModernTheme.Glyph.Volume;
            _mute.ForeColor = muted ? ModernTheme.Red : Color.White;
            _tip.SetToolTip(_mute, muted ? "Ativar som da transmissão" : "Silenciar som da transmissão");
            _slider.Maximum = max;
            _slider.Value = Math.Clamp(volume, 0, max);
            _slider.Enabled = !muted;
        }
        finally { _syncing = false; }
    }

    protected override void Dispose(bool disposing) { if (disposing) _tip.Dispose(); base.Dispose(disposing); }
}
