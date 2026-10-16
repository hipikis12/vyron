using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using trtc;

namespace Vyron;

internal sealed class ScreenSharePickerForm : Form
{
    private readonly FlowLayoutPanel screens = MakeFlow();
    private readonly FlowLayoutPanel windows = MakeFlow();
    public TRTCScreenCaptureSourceInfo? SelectedSource { get; private set; }
    /// <summary>v4.2: transmitir também o som do PC (sem o som do próprio VYRON).</summary>
    public bool ShareAudio => _audio.Checked && _audio.Enabled;
    readonly CheckBox _audio = new() { Text = "Compartilhar o som do PC", Checked = true, AutoSize = true, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
    /// <summary>A captura de som por processo do Windows (usada para não mandar a voz da sala de volta) existe a partir do Windows 10 20H2.</summary>
    public static bool AudioSupported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19042);
    /// <summary>v5.6: qualidade escolhida (fica salva para a próxima vez).</summary>
    public ScreenQuality Quality => _allowed[Math.Clamp(_quality.SelectedIndex, 0, _allowed.Length - 1)];
    readonly ComboBox _quality = SettingsDialog.Combo();
    readonly ScreenQuality[] _allowed;

    /// <param name="maxQuality">v6.0: qualidade máxima do plano (null = todas).</param>
    public ScreenSharePickerForm(TRTCScreenCaptureSourceInfo[] sources, string? maxQuality = null)
    {
        int maxIdx = maxQuality == null ? -1 : Array.FindIndex(ScreenQuality.All, q => q.Id == maxQuality);
        _allowed = maxIdx < 0 ? ScreenQuality.All : ScreenQuality.All.Take(maxIdx + 1).ToArray();
        Text = "Compartilhar tela"; Width = 900; Height = 620; MinimumSize = new Size(720, 480);
        StartPosition = FormStartPosition.CenterParent; BackColor = ModernTheme.Bg; ForeColor = ModernTheme.TextNormal;
        Font = ModernTheme.F(10f); FormBorderStyle = FormBorderStyle.Sizable;
        DarkWindow.Apply(this);

        var title = new Label { Text = "Escolha o que deseja compartilhar", Dock = DockStyle.Top, Height = 58, Padding = new Padding(18,18,0,0), Font = ModernTheme.Bold(15f), ForeColor = ModernTheme.Text };
        // v2.8: abas no estilo Discord (o TabControl nativo não aceita tema escuro)
        var tabs = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 48, Padding = new Padding(16, 6, 16, 6), BackColor = ModernTheme.Bg };
        var tabScreens = new ModernButton("Telas", ButtonKind.Primary) { AutoSize = true, Height = 34, Margin = new Padding(0, 0, 8, 0) };
        var tabWindows = new ModernButton("Janelas", ButtonKind.Secondary) { AutoSize = true, Height = 34 };
        tabs.Controls.Add(tabScreens); tabs.Controls.Add(tabWindows);
        var host = new Panel { Dock = DockStyle.Fill, BackColor = ModernTheme.Panel };
        host.Controls.Add(windows); host.Controls.Add(screens);
        windows.Visible = false;
        void show(bool screen)
        {
            screens.Visible = screen; windows.Visible = !screen;
            tabScreens.Kind = screen ? ButtonKind.Primary : ButtonKind.Secondary;
            tabWindows.Kind = screen ? ButtonKind.Secondary : ButtonKind.Primary;
        }
        tabScreens.Click += (_, _) => show(true);
        tabWindows.Click += (_, _) => show(false);
        // v4.2: som do PC junto com a tela
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 92, BackColor = ModernTheme.Bg, Padding = new Padding(18, 12, 18, 8) };
        _audio.Font = ModernTheme.F(10f); _audio.ForeColor = ModernTheme.TextNormal; _audio.BackColor = ModernTheme.Bg;
        _audio.FlatAppearance.BorderColor = ModernTheme.Separator; _audio.FlatAppearance.CheckedBackColor = ModernTheme.Accent;
        _audio.Location = new Point(18, 12);
        var note = new Label
        {
            AutoSize = true, Font = ModernTheme.F(9f), ForeColor = ModernTheme.Muted, BackColor = ModernTheme.Bg, Location = new Point(250, 14),
            Text = AudioSupported ? "Tela: só os programas abertos nela.  Janela: só o som desse programa."
                                  : "O som do PC precisa do Windows 10 versão 20H2 ou mais novo."
        };
        _audio.Checked = AppSettings.Current.ShareScreenAudio;
        if (!AudioSupported) { _audio.Checked = false; _audio.Enabled = false; }
        bottom.Controls.Add(_audio); bottom.Controls.Add(note);
        // v5.6: qualidade da transmissão (até 1080p a 30 quadros por segundo)
        var qcap = new Label { AutoSize = true, Text = "Qualidade:", Font = ModernTheme.F(10f), ForeColor = ModernTheme.TextNormal, BackColor = ModernTheme.Bg, Location = new Point(18, 54) };
        _quality.Width = 190; _quality.Location = new Point(104, 50);
        foreach (var q in _allowed) _quality.Items.Add(q.Label);
        var qhint = new Label { AutoSize = true, Font = ModernTheme.F(9f), ForeColor = ModernTheme.Muted, BackColor = ModernTheme.Bg, Location = new Point(306, 55) };
        _quality.SelectedIndexChanged += (_, _) => qhint.Text = Quality.Hint + (Quality.Height >= 1080 ? "  •  quem assiste precisa de internet boa" : "");
        { int si = Array.FindIndex(_allowed, q => q.Id == ScreenQuality.Normalize(AppSettings.Current.ScreenQuality)); _quality.SelectedIndex = si >= 0 ? si : _allowed.Length - 1; }
        bottom.Controls.Add(qcap); bottom.Controls.Add(_quality); bottom.Controls.Add(qhint);
        if (_allowed.Length < ScreenQuality.All.Length)   // v6.0: qualidades acima do plano
            bottom.Controls.Add(new Label { AutoSize = true, Font = ModernTheme.F(9f), ForeColor = Color.FromArgb(190, 160, 255), BackColor = ModernTheme.Bg, Location = new Point(18, 74), Text = "💎 Qualidades maiores no Premium" });
        Controls.Add(host); Controls.Add(bottom); Controls.Add(tabs); Controls.Add(title);
        DarkWindow.DarkScroll(screens); DarkWindow.DarkScroll(windows);
        KeyPreview = true; KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };

        foreach (var source in sources)
        {
            if (source.type == TRTCScreenCaptureSourceType.TRTCScreenCaptureSourceTypeScreen) AddSourceCard(screens, source, source.isMainScreen ? "Monitor principal" : "Monitor");
            else if (source.type == TRTCScreenCaptureSourceType.TRTCScreenCaptureSourceTypeWindow && !source.isMinimizeWindow) AddSourceCard(windows, source, "Janela");
        }
    }

    /// <summary>v5.6: a qualidade escolhida vira a padrão (também nas Configurações › Voz e vídeo).</summary>
    void SaveQuality()
    {
        if (AppSettings.Current.ScreenQuality == Quality.Id) return;
        var s = AppSettings.Current.Clone(); s.ScreenQuality = Quality.Id; AppSettings.Save(s);
    }

    private static FlowLayoutPanel MakeFlow() => new() { Dock = DockStyle.Fill, AutoScroll = true, WrapContents = true, Padding = new Padding(10), BackColor = ModernTheme.Panel };

    private void AddSourceCard(FlowLayoutPanel parent, TRTCScreenCaptureSourceInfo source, string kind)
    {
        var card = new Panel { Width = 250, Height = 190, Margin = new Padding(8), Padding = new Padding(6), BackColor = ModernTheme.Bg, Cursor = Cursors.Hand };
        var preview = new PictureBox { Dock = DockStyle.Top, Height = 135, SizeMode = PictureBoxSizeMode.Zoom, BackColor = ModernTheme.Rail, Image = ToBitmap(source.thumbBGRA) };
        var name = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, ForeColor = ModernTheme.TextNormal, Text = $"{kind}  •  {source.sourceName}" };
        card.Controls.Add(name); card.Controls.Add(preview);
        void choose(object? _, EventArgs __) { SelectedSource = source; SaveQuality(); DialogResult = DialogResult.OK; Close(); }
        card.Click += choose; preview.Click += choose; name.Click += choose;
        card.MouseEnter += (_,_) => card.BackColor = ModernTheme.Selected;
        card.MouseLeave += (_,_) => card.BackColor = ModernTheme.Bg;
        parent.Controls.Add(card);
    }

    private static Bitmap? ToBitmap(TRTCImageBuffer img)
    {
        if (img.buffer == null || img.buffer.Length == 0 || img.width <= 0 || img.height <= 0) return null;
        try
        {
            var bmp = new Bitmap(img.width, img.height, PixelFormat.Format32bppArgb);
            var data = bmp.LockBits(new Rectangle(0,0,img.width,img.height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            int bytes = Math.Min(img.buffer.Length, Math.Abs(data.Stride) * img.height);
            Marshal.Copy(img.buffer, 0, data.Scan0, bytes); bmp.UnlockBits(data); return bmp;
        }
        catch { return null; }
    }
}
