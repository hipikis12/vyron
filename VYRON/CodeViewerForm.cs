using System.IO;

namespace Vyron;

public sealed class CodeViewerForm : Form
{
    public CodeViewerForm(string fileName, string language, string code, Func<Task> download)
    {
        Text = $"{fileName} - {language}";
        Width = 1000; Height = 720; StartPosition = FormStartPosition.CenterParent;
        BackColor = ModernTheme.Bg; ForeColor = ModernTheme.TextNormal; Font = ModernTheme.F(10f);
        DarkWindow.Apply(this);
        var header = new Label { Dock = DockStyle.Top, Height = 48, Text = $"{fileName}   •   {language}", Font = ModernTheme.Semibold(11.5f), ForeColor = ModernTheme.Text, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(16, 0, 0, 0), BackColor = ModernTheme.Bg };
        var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 0, 16, 0), BackColor = ModernTheme.Bg };
        var box = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, WordWrap = false, ScrollBars = ScrollBars.Both, Font = ModernTheme.Mono(10.5f), Text = code, AcceptsTab = true, BackColor = ModernTheme.Panel, ForeColor = ModernTheme.TextNormal, BorderStyle = BorderStyle.None };
        DarkWindow.DarkScroll(box);
        host.Controls.Add(box);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 64, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(16, 14, 16, 14), BackColor = ModernTheme.Panel };
        var down = new ModernButton($"Baixar {fileName}", ButtonKind.Primary) { AutoSize = true, Margin = new Padding(8, 0, 0, 0) };
        var copy = new ModernButton("Copiar tudo") { AutoSize = true, Margin = new Padding(8, 0, 0, 0) };
        down.ClickBusy(download, "Baixando...");
        copy.Click += (_, __) => { if (box.TextLength > 0) { Clipboard.SetText(box.Text); copy.Text = "Copiado!"; } };
        actions.Controls.Add(down); actions.Controls.Add(copy);
        Controls.Add(host); Controls.Add(actions); Controls.Add(header);
        KeyPreview = true; KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
    }
}
