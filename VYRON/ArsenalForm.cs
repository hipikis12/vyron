using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Vyron;

/// <summary>
/// v7.06 — Arsenal Abissal DENTRO do app: a loja, o inventário, o extrato e os certificados abrem numa janela do VYRON
/// (a mesma tela da versão web, em modo "embed" — só o Arsenal, sem a barra de servidores). Entra com a sua sessão do
/// app (só nesta janela e só no endereço do servidor VYRON). Pagamentos (Mercado Pago) abrem no navegador.
/// </summary>
internal sealed class ArsenalForm : Form
{
    static ArsenalForm? _open;
    readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = ModernTheme.Bg };
    readonly string _tab;
    bool _closing;

    /// <summary>Abre (ou traz para frente) o Arsenal. tab: loja | inventario | extrato</summary>
    public static void Open(IWin32Window? owner, string tab = "loja")
    {
        if (_open is { IsDisposed: false }) { if (_open.WindowState == FormWindowState.Minimized) _open.WindowState = FormWindowState.Normal; _open.Activate(); return; }
        _open = new ArsenalForm(tab);
        if (owner is Form f) { _open.StartPosition = FormStartPosition.Manual; var b = f.Bounds; _open.Location = new Point(b.X + Math.Max(0, (b.Width - _open.Width) / 2), b.Y + Math.Max(0, (b.Height - _open.Height) / 2)); }
        _open.Show();
    }

    ArsenalForm(string tab)
    {
        _tab = tab is "inventario" or "extrato" ? tab : "loja";
        Text = "Arsenal Abissal — VYRON";
        Size = new Size(1180, 780); MinimumSize = new Size(520, 480);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = ModernTheme.Bg; ShowInTaskbar = true;
        try { using var s = typeof(ArsenalForm).Assembly.GetManifestResourceStream("app.ico"); if (s != null) Icon = new Icon(s); } catch { }
        DarkWindow.Apply(this);
        Controls.Add(_web);
        HandleCreated += async (_, _) => await InitAsync();
        FormClosing += (_, _) => _closing = true;
    }

    static Uri Base => new(ServerConfig.Url.TrimEnd('/') + "/");

    static bool OurSite(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == "https" || u.Scheme == "http") &&
        u.Host.Equals(Base.Host, StringComparison.OrdinalIgnoreCase) && u.Port == Base.Port;

    static void OpenOutside(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != "https") return;   // só https (Mercado Pago, ajuda...)
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true }); } catch { }
    }

    async Task InitAsync()
    {
        try
        {
            var env = await MessageView.SharedEnvironment();
            await _web.EnsureCoreWebView2Async(env);
            if (_closing) return;
            var core = _web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.PermissionRequested += (_, e) => { e.State = CoreWebView2PermissionState.Deny; e.Handled = true; };
            core.DownloadStarting += (_, e) => { e.Cancel = true; e.Handled = true; };
            // pagamento e qualquer link de fora: no navegador do Windows
            core.NewWindowRequested += (_, e) => { e.Handled = true; if (OurSite(e.Uri)) core.Navigate(e.Uri); else OpenOutside(e.Uri); };
            core.NavigationStarting += (_, e) => { if (!OurSite(e.Uri) && e.Uri != "about:blank") { e.Cancel = true; OpenOutside(e.Uri); } };
            // a sessão do app vale só nesta janela, só na aba (sessionStorage) e só no endereço do servidor VYRON
            var session = JsonSerializer.Serialize(new { token = ClientSession.Token, userId = ClientSession.UserId, username = ClientSession.Username, remember = false });
            var origin = JsonSerializer.Serialize(Base.GetLeftPart(UriPartial.Authority));
            await core.AddScriptToExecuteOnDocumentCreatedAsync(
                "(function(){try{if(location.origin!==" + origin + ")return;var k='vyron.session';var o=null;try{o=JSON.parse(sessionStorage.getItem(k)||'null')}catch(e){}" +
                "if(!o||o.userId!==" + ClientSession.UserId + "){localStorage.removeItem(k);sessionStorage.setItem(k," + JsonSerializer.Serialize(session) + ");}}catch(e){}})();");
            core.Navigate(new Uri(Base, "app/?embed=arsenal#/arsenal/" + _tab).AbsoluteUri);
        }
        catch (Exception ex)
        {
            if (_closing) return;
            ModernDialog.ShowError(this, "Arsenal Abissal", "Não deu para abrir o Arsenal aqui: " + ex.Message + "\nVamos abrir na versão web.");
            OpenOutside(new Uri(Base, "app/#/arsenal").AbsoluteUri);
            Close();
        }
    }

    protected override void Dispose(bool disposing) { if (disposing) _web.Dispose(); if (ReferenceEquals(_open, this)) _open = null; base.Dispose(disposing); }
}
