using System.Drawing.Imaging;
using System.IO;

namespace Vyron;

/// <summary>
/// v3.3 — Envio de arquivos no estilo Discord: botão "+", Ctrl+V de imagem (print) ou arquivos copiados,
/// arrastar para a conversa, vários arquivos de uma vez, comentário opcional e anexos também nas DMs.
/// </summary>
public sealed partial class ChatHomeForm
{
    static long MaxUploadBytes => ServerLimits.MaxUploadBytes;   // v5.10: definido no painel de administração
    const int MaxFilesPerSend = 10;

    void InitUploads()
    {
        _composer.PasteHandler = TryPaste;
        _composer.FilesDropped += files => BeginInvoke(new Action(async () => await ConfirmUploads(files, temp: false, direct: false)));
        _view.FilesDropped += (files, direct) => BeginInvoke(new Action(async () => await ConfirmUploads(files, temp: false, direct)));
        _view.PasteRequested += () =>
        {
            if (TryPaste()) return;
            if (!_composer.Visible || _composer.Input.ReadOnly) return;
            _composer.Input.Focus(); _composer.Input.Paste();
        };
    }

    bool CanUploadHere => InDm || (!_homeMode && _channelId != 0);
    string UploadTarget => InDm ? "@" + (_dm?.Name ?? "") : "#" + (_textChannel?.Name ?? "");

    /// <summary>Ctrl+V: imagem na área de transferência vira PNG; arquivos copiados no Explorer vão direto.</summary>
    bool TryPaste()
    {
        if (!CanUploadHere) return false;
        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                var files = Clipboard.GetFileDropList().Cast<string>().Where(File.Exists).ToList();
                if (files.Count > 0) { BeginInvoke(new Action(async () => await ConfirmUploads(files, temp: false, direct: false))); return true; }
            }
            if (Clipboard.ContainsImage())
            {
                using var img = Clipboard.GetImage();
                if (img != null)
                {
                    var dir = Path.Combine(Path.GetTempPath(), "VYRON");
                    Directory.CreateDirectory(dir);
                    var path = Path.Combine(dir, $"imagem-{DateTime.Now:yyyyMMdd-HHmmss}.png");
                    img.Save(path, ImageFormat.Png);
                    BeginInvoke(new Action(async () => await ConfirmUploads(new List<string> { path }, temp: true, direct: false)));
                    return true;
                }
            }
        }
        catch { /* área de transferência ocupada por outro programa */ }
        return false;
    }

    async Task Upload()
    {
        if (!CanUploadHere) { ModernDialog.ShowInfo(this, "Enviar arquivo", "Abra um canal de texto ou uma conversa primeiro."); return; }
        using var d = new OpenFileDialog { Title = $"Enviar para {UploadTarget}", Filter = "Todos os arquivos|*.*", Multiselect = true };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        await ConfirmUploads(d.FileNames.ToList(), temp: false, direct: false);
    }

    /// <summary>Mostra a prévia (com comentário opcional) e envia para o canal ou DM abertos.</summary>
    async Task ConfirmUploads(List<string> files, bool temp, bool direct)
    {
        try
        {
            if (!CanUploadHere || files.Count == 0) return;
            files = files.Where(File.Exists).Distinct().ToList();
            if (files.Count > MaxFilesPerSend)
            {
                ModernDialog.ShowInfo(this, "Muitos arquivos", $"Dá para enviar até {MaxFilesPerSend} arquivos por vez. Os {MaxFilesPerSend} primeiros serão usados.");
                files = files.Take(MaxFilesPerSend).ToList();
            }
            var big = files.Where(f => new FileInfo(f).Length > MaxUploadBytes).ToList();
            if (big.Count > 0)
            {
                ModernDialog.ShowError(this, "Arquivo grande demais", $"O limite é {MaxUploadBytes / 1024 / 1024} MB por arquivo:\n\n" + string.Join("\n", big.Select(Path.GetFileName)));
                files = files.Except(big).ToList();
            }
            if (files.Count == 0) return;

            string comment = "";
            int? expire = null; string deleteAfter = "";   // v6.22
            if (!direct)
            {
                using var dlg = new UploadDialog(files, UploadTarget, _composer.Input.Text.Trim(), InDm, InDm ? 0 : _server?.FileRetentionDays ?? 0);
                if (dlg.ShowModal(this) != DialogResult.OK) return;
                comment = dlg.Comment; expire = dlg.ExpireMinutes; deleteAfter = dlg.DeleteAfter;
                if (comment.Length > 0) _composer.Clear();
            }

            // destino fixado antes dos awaits (o usuário pode trocar de conversa durante o envio)
            bool dm = InDm; long dmId = _dmId; int channelId = _channelId;
            var reply = TakeReply();
            if (comment.Length > 0)
            {
                try { if (dm) await _api.SendDm(dmId, comment, "Text", reply); else await _api.Send(channelId, comment, DetectType(comment), reply); }
                catch (Exception ex) { ModernDialog.ShowError(this, "Mensagem não enviada", ex.Message); }
            }
            for (int i = 0; i < files.Count; i++)
            {
                var name = Path.GetFileName(files[i]);
                var label = files.Count > 1 ? $"Enviando {name} ({i + 1} de {files.Count})" : $"Enviando {name}";
                try
                {
                    _transfer.SetProgress(label, 0);
                    var p = new Progress<int>(v => { _transfer.SetProgress(label, v); TaskbarAttention.SetProgress(this, v); });
                    if (dm) await _api.UploadDmFile(dmId, files[i], p, default, expire, deleteAfter);
                    else await _api.UploadFile(channelId, files[i], p, default, expire, deleteAfter);
                    _transfer.SetProgress($"{name} enviado", 100);
                }
                catch (Exception ex) { ModernDialog.ShowError(this, "Upload", $"{name}: {ex.Message}"); }
            }
            await Task.Delay(600);
            _transfer.Visible = false;
            TaskbarAttention.SetProgress(this, -1);
        }
        finally
        {
            if (temp) foreach (var f in files) { try { File.Delete(f); } catch { } }
        }
    }
}

/// <summary>v3.3: prévia do envio ("Enviar para #canal") com imagem ou lista de arquivos e comentário.</summary>
internal sealed class UploadDialog : ModernModal
{
    static readonly string[] ImageExt = { ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp" };
    readonly InputBox _comment = new("Adicione um comentário (opcional)");
    Image? _preview;

    public string Comment => _comment.Text.Trim();
    // v6.22: quando o arquivo some (escolha de quem envia; o prazo do servidor também vale)
    readonly ComboBox _delete = SettingsDialog.Combo();
    readonly (string Label, int? Minutes, string Mode)[] _deleteOptions;
    public int? ExpireMinutes => _deleteOptions[Math.Max(0, _delete.SelectedIndex)].Minutes;
    public string DeleteAfter => _deleteOptions[Math.Max(0, _delete.SelectedIndex)].Mode;

    public UploadDialog(IReadOnlyList<string> files, string target, string initialComment, bool dm = false, int retentionDays = 0) : base($"Enviar para {target}", files.Count == 1 ? Path.GetFileName(files[0]) : $"{files.Count} arquivos", 520)
    {
        _deleteOptions = new (string, int?, string)[]
        {
            ("Como nas suas configurações", null, ""), ("Não apagar", 0, ""), ("Apagar em 1 hora", 60, ""), ("Apagar em 1 dia", 1440, ""), ("Apagar em 1 semana", 10080, ""),
            ("Apagar depois que " + (dm ? "a pessoa baixar" : "a primeira pessoa baixar"), 0, "first"),
        };
        if (!dm) _deleteOptions = _deleteOptions.Append(("Apagar depois que todos do canal baixarem", (int?)0, "all")).ToArray();
        int y = 0, w = Width - 32;
        bool singleImage = files.Count == 1 && ImageExt.Contains(Path.GetExtension(files[0]).ToLowerInvariant());
        if (singleImage)
        {
            try
            {
                using (var fs = File.OpenRead(files[0]))
                using (var tmp = Image.FromStream(fs)) _preview = new Bitmap(tmp);   // cópia: não deixa o arquivo travado
                var box = new PictureBox { Image = _preview, SizeMode = PictureBoxSizeMode.Zoom, Bounds = new Rectangle(16, y, w, 240), BackColor = ModernTheme.Panel };
                Body.Controls.Add(box);
                y += 252;
            }
            catch { singleImage = false; }
        }
        if (!singleImage)
        {
            foreach (var f in files.Take(6))
            {
                var row = new Panel { Bounds = new Rectangle(16, y, w, 48), BackColor = ModernTheme.Bg };
                var info = new FileInfo(f);
                row.Paint += (_, e) =>
                {
                    var g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    ModernTheme.FillRound(g, ModernTheme.Panel, new RectangleF(0, 0, row.Width - 1, row.Height - 1), 8);
                    ModernTheme.DrawCenter(g, "\uE8A5", ModernTheme.Icon(18f), new Rectangle(8, 0, 36, row.Height), ModernTheme.Interactive);
                    ModernTheme.DrawText(g, info.Name, ModernTheme.Semibold(10f), new Rectangle(52, 6, row.Width - 60, 18), ModernTheme.Text);
                    ModernTheme.DrawText(g, FormatSize(info.Length), ModernTheme.F(8.5f), new Rectangle(52, 25, row.Width - 60, 16), ModernTheme.Muted);
                };
                Body.Controls.Add(row);
                y += 54;
            }
            if (files.Count > 6)
            {
                Body.Controls.Add(new Label { Text = $"e mais {files.Count - 6} arquivo(s)", Font = ModernTheme.F(9.5f), ForeColor = ModernTheme.Muted, Bounds = new Rectangle(16, y, w, 20), BackColor = Color.Transparent });
                y += 24;
            }
        }
        var cap = ModernTheme.Caption("Comentário"); cap.Location = new Point(16, y + 6); Body.Controls.Add(cap);
        _comment.SetBounds(16, y + 30, w, 40); _comment.Text = initialComment;
        Body.Controls.Add(_comment);
        y += 74;
        var capDel = ModernTheme.Caption("Apagar o arquivo"); capDel.Location = new Point(16, y + 4); Body.Controls.Add(capDel);
        _delete.SetBounds(16, y + 28, w, 30);
        foreach (var o in _deleteOptions) _delete.Items.Add(o.Label);
        _delete.SelectedIndex = 0;
        Body.Controls.Add(_delete);
        y += 64;
        if (retentionDays > 0)
        {
            Body.Controls.Add(new Label { Text = $"Neste servidor, arquivos com mais de {retentionDays} dia(s) são apagados (regra do dono).", Font = ModernTheme.F(9f), ForeColor = ModernTheme.Muted, Bounds = new Rectangle(16, y, w, 20), BackColor = Color.Transparent });
            y += 24;
        }
        AddFooterButton("Enviar", ButtonKind.Primary, DialogResult.OK);
        AddFooterButton("Cancelar", ButtonKind.Link, DialogResult.Cancel);
        SetBodyHeight(y);
        Shown += (_, _) => { _comment.Box.Focus(); _comment.Box.SelectionStart = _comment.Box.TextLength; };
    }

    static string FormatSize(long n)
    {
        string[] u = { "B", "KB", "MB", "GB" }; double v = n; int i = 0;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        return $"{v:0.##} {u[i]}";
    }

    protected override void Dispose(bool disposing) { if (disposing) _preview?.Dispose(); base.Dispose(disposing); }
}
