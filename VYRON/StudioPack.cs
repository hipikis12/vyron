using System.IO;
using System.Net.Http;

namespace Vyron;

/// <summary>
/// v6.72 — O Estúdio como complemento: o VYRON vem sem ele e baixa quando a pessoa quiser usar.
/// O .zip fica no servidor em {Url}/updates/studio/studio-{id}.zip (id = começo do SHA-256, que o app já sabe).
/// Quando o VYRON atualiza, o Estúdio novo é baixado sozinho na próxima vez que abrir (a pessoa já tinha escolhido).
/// Ao compilar no PC (Visual Studio), o .zip vai junto do VYRON.exe e é usado direto, sem baixar.
/// Sha256 vem do arquivo gerado na compilação (obj/…/StudioPack.g.cs).
/// </summary>
internal static partial class StudioPack
{
    static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VYRON", "studio");
    public static string Id => StudioPackCore.Id(Sha256);
    public static string Dir => Path.Combine(Root, Id);
    public static string Url => ServerConfig.UpdatesUrl + "/studio/studio-" + Id + ".zip";
    static string LocalZip => Path.Combine(AppContext.BaseDirectory, "studio-pack.zip");

    public static bool Installed => StudioPackCore.IsInstalled(Root, Sha256);
    /// <summary>Já teve um Estúdio (de uma versão anterior): atualiza sem perguntar.</summary>
    public static bool HadBefore { get { try { return Directory.Exists(Root) && Directory.GetDirectories(Root).Any(d => File.Exists(Path.Combine(d, "ok.txt"))); } catch { return false; } } }
    /// <summary>Já usou o Estúdio quando ele vinha dentro do VYRON (até a v6.71): também não pergunta.</summary>
    public static bool UsedBefore { get { try { return File.Exists(Path.Combine(MessageView.WebDir(), "studio.html")); } catch { return false; } } }
    /// <summary>O .zip certo está do lado do VYRON.exe (compilado no PC).</summary>
    public static bool LocalAvailable { get { try { return File.Exists(LocalZip) && StudioPackCore.FileHash(LocalZip) == Sha256.ToLowerInvariant(); } catch { return false; } } }

    /// <summary>Instala (do lado do .exe ou baixando). Devolve null, "" (cancelado) ou o erro.</summary>
    public static async Task<string?> Install(IProgress<int>? progress, CancellationToken ct)
    {
        if (LocalAvailable) return await Task.Run(() => StudioPackCore.InstallFromZip(LocalZip, Sha256, Root));
        try { Directory.CreateDirectory(Root); } catch (Exception ex) { return "Não deu para criar a pasta do Estúdio: " + ex.Message; }
        var part = Path.Combine(Root, "baixando-" + Id + ".part");
        try
        {
            using var http = NetFix.Client(TimeSpan.FromMinutes(5), decompress: false);
            var err = await StudioPackCore.Download(http, Url, part, progress, ct);
            if (err != null) return err;
            return await Task.Run(() => StudioPackCore.InstallFromZip(part, Sha256, Root));
        }
        catch (OperationCanceledException) { return ""; }
        finally { try { File.Delete(part); } catch { } }
    }

    /// <summary>Um arquivo do Estúdio instalado (caminho relativo, só dentro da pasta), ou null.</summary>
    public static string? FilePath(string rel)
    {
        if (!Installed || string.IsNullOrEmpty(rel) || rel.Contains("..")) return null;
        var p = Path.GetFullPath(Path.Combine(Dir, rel.Replace('/', Path.DirectorySeparatorChar)));
        return p.StartsWith(Path.GetFullPath(Dir) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && File.Exists(p) ? p : null;
    }
    public static string? ReadText(string rel) { var p = FilePath(rel); try { return p == null ? null : File.ReadAllText(p); } catch { return null; } }

    /// <summary>Tira o Estúdio deste PC (as configurações e chaves ficam; dá para baixar de novo).</summary>
    public static void Remove()
    {
        try { if (Directory.Exists(Root)) Directory.Delete(Root, true); } catch { }
        try
        {
            var web = MessageView.WebDir();
            foreach (var f in new[] { "studio.html", "vendor3d.js" }) try { File.Delete(Path.Combine(web, f)); } catch { }
            try { var c = Path.Combine(web, "city"); if (Directory.Exists(c)) Directory.Delete(c, true); } catch { }
        }
        catch { }
    }
}

/// <summary>v6.72: a janelinha "Baixando o Estúdio…" (com Cancelar).</summary>
internal sealed class StudioPackDialog : Form
{
    readonly Label _msg = new() { AutoSize = false, Dock = DockStyle.Top, Height = 48, TextAlign = ContentAlignment.MiddleLeft };
    readonly ProgressBar _bar = new() { Dock = DockStyle.Top, Height = 14, Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 30 };
    readonly Button _cancel = new() { Text = "Cancelar", Width = 110, Height = 32, FlatStyle = FlatStyle.Flat };
    readonly CancellationTokenSource _cts = new();

    public StudioPackDialog(bool update)
    {
        Text = "Estúdio — VYRON";
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen; ClientSize = new Size(420, 150); Padding = new Padding(18);
        BackColor = ModernTheme.Bg; ForeColor = ModernTheme.TextNormal; Font = ModernTheme.F(10f);
        DarkWindow.Apply(this);
        _msg.Text = update ? "Atualizando o Estúdio para esta versão do VYRON…" : "Baixando o Estúdio…";
        _cancel.BackColor = ModernTheme.Secondary; _cancel.ForeColor = ModernTheme.Text; _cancel.FlatAppearance.BorderSize = 0;
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 36 };
        _cancel.Dock = DockStyle.Right; bottom.Controls.Add(_cancel);
        Controls.Add(bottom); Controls.Add(_bar); Controls.Add(_msg);
        _cancel.Click += (_, _) => { _cancel.Enabled = false; _msg.Text = "Cancelando…"; _cts.Cancel(); };
        FormClosing += (_, e) => { if (!_done) { e.Cancel = true; _cts.Cancel(); } };
    }

    bool _done;

    /// <summary>Mostra, instala e fecha. Devolve null, "" (cancelado) ou o erro.</summary>
    public async Task<string?> Run(IWin32Window? owner)
    {
        if (owner != null) Show(owner); else Show();
        var progress = new Progress<int>(p =>
        {
            if (IsDisposed) return;
            if (_bar.Style != ProgressBarStyle.Continuous) _bar.Style = ProgressBarStyle.Continuous;
            _bar.Value = Math.Clamp(p, 0, 100);
        });
        string? err;
        try { err = await StudioPack.Install(progress, _cts.Token); }
        catch (Exception ex) { err = "Não deu para instalar o Estúdio: " + ex.Message; }
        _done = true;
        if (!IsDisposed) Close();
        return err;
    }

    protected override void Dispose(bool disposing) { if (disposing) _cts.Dispose(); base.Dispose(disposing); }
}
