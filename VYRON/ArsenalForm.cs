using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Vyron;

/// <summary>
/// v7.06 — Arsenal Abissal DENTRO do app: a loja, o inventário, o extrato e os certificados abrem numa janela do VYRON
/// (a mesma tela da versão web, em modo "embed" — só o Arsenal, sem a barra de servidores). Entra com a sua sessão do
/// app (só nesta janela e só no endereço do servidor VYRON). Pagamentos (Mercado Pago) abrem no navegador.
/// v7.15 — a mesma janela também abre a tela 🎮 Steam (?embed=steam): conectar e escolher o que aparece no perfil.
/// O "Entrar com a Steam" abre no navegador do Windows (a senha é digitada só no site da Steam).
/// </summary>
internal sealed class ArsenalForm : Form
{
    static ArsenalForm? _open, _steamOpen, _gamesOpen, _buyOpen, _shopOpen, _playOpen;
    /// <summary>v7.43: a janela dos 🕹️ Jogos está aberta (as cobranças de pérolas do jogo não viram aviso a cada uma).</summary>
    public static bool Playing => _playOpen is { IsDisposed: false, Visible: true };
    string? _embedPath;   // v7.31: Minhas compras (?embed=compras) e a loja do servidor (?embed=loja&s=N)
    readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = ModernTheme.Bg };
    readonly string _tab;
    readonly bool _steam;
    readonly int _gamesServer;   // v7.16: > 0 = tela 🎮 Jogos e ranking deste servidor
    bool _closing;

    /// <summary>Abre (ou traz para frente) o Arsenal. tab: loja | inventario | extrato</summary>
    public static void Open(IWin32Window? owner, string tab = "loja")
    {
        if (_open is { IsDisposed: false }) { if (_open.WindowState == FormWindowState.Minimized) _open.WindowState = FormWindowState.Normal; _open.Activate(); return; }
        _open = new ArsenalForm(tab, false);
        Center(_open, owner);
        _open.Show();
    }

    /// <summary>v7.15: abre (ou traz para frente) a tela da Steam.</summary>
    public static void OpenSteam(IWin32Window? owner)
    {
        if (_steamOpen is { IsDisposed: false }) { if (_steamOpen.WindowState == FormWindowState.Minimized) _steamOpen.WindowState = FormWindowState.Normal; _steamOpen.Activate(); return; }
        _steamOpen = new ArsenalForm("", true);
        Center(_steamOpen, owner);
        _steamOpen.Show();
    }

    /// <summary>v7.16: 🎮 Jogos e ranking de um servidor (quem joga o quê, ranking da temporada, desafios).</summary>
    public static void OpenGames(IWin32Window? owner, int serverId, string serverName)
    {
        if (_gamesOpen is { IsDisposed: false } && _gamesOpen._gamesServer == serverId) { if (_gamesOpen.WindowState == FormWindowState.Minimized) _gamesOpen.WindowState = FormWindowState.Normal; _gamesOpen.Activate(); return; }
        try { _gamesOpen?.Close(); } catch { }
        _gamesOpen = new ArsenalForm("", true, serverId) { Text = "🎮 Jogos — " + serverName + " — VYRON" };
        Center(_gamesOpen, owner);
        _gamesOpen.Show();
    }

    /// <summary>v7.43: 🕹️ Jogos (a mesma tela da web: catálogo e o jogo numa janela isolada). channelId = jogar com a sala de voz.
    /// Fechar a janela fecha o jogo de verdade (a memória volta para o PC).</summary>
    public static void OpenPlay(IWin32Window? owner, int? channelId = null, string? slug = null)
    {
        try { _playOpen?.Close(); } catch { }
        var path = "app/?embed=jogar" + (slug != null ? "&g=" + Uri.EscapeDataString(slug) : "") + (channelId is int c && c > 0 ? "&c=" + c : "");
        _playOpen = new ArsenalForm("", true) { Text = "🕹️ Jogos — VYRON", _embedPath = path };
        Center(_playOpen, owner);
        _playOpen.WindowState = FormWindowState.Maximized;
        _playOpen.Show();
    }

    /// <summary>v7.31: 🛍️ Minhas compras (pedidos nas lojas, conversa do ticket, avaliar).</summary>
    public static void OpenPurchases(IWin32Window? owner)
    {
        if (_buyOpen is { IsDisposed: false }) { if (_buyOpen.WindowState == FormWindowState.Minimized) _buyOpen.WindowState = FormWindowState.Normal; _buyOpen.Activate(); return; }
        _buyOpen = new ArsenalForm("", true) { Text = "🛍️ Minhas compras — VYRON", _embedPath = "app/?embed=compras" };
        Center(_buyOpen, owner);
        _buyOpen.Show();
    }

    /// <summary>v7.31: 🛍️ Loja de um servidor (ligar, produtos, publicar, termos, tickets abertos).</summary>
    public static void OpenShop(IWin32Window? owner, int serverId, string serverName)
    {
        try { _shopOpen?.Close(); } catch { }
        _shopOpen = new ArsenalForm("", true) { Text = "🛍️ Loja — " + serverName + " — VYRON", _embedPath = "app/?embed=loja&s=" + serverId };
        Center(_shopOpen, owner);
        _shopOpen.Show();
    }

    static void Center(Form w, IWin32Window? owner)
    {
        if (owner is Form f) { w.StartPosition = FormStartPosition.Manual; var b = f.Bounds; w.Location = new Point(b.X + Math.Max(0, (b.Width - w.Width) / 2), b.Y + Math.Max(0, (b.Height - w.Height) / 2)); }
    }

    ArsenalForm(string tab, bool steam, int gamesServer = 0)
    {
        _steam = steam; _gamesServer = gamesServer;
        _tab = tab is "inventario" or "extrato" ? tab : "loja";
        Text = steam ? "Steam — VYRON" : "Arsenal Abissal — VYRON";
        Size = steam ? new Size(820, 760) : new Size(1180, 780); MinimumSize = new Size(520, 480);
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
            core.Navigate(new Uri(Base, _embedPath != null ? _embedPath : _gamesServer > 0 ? "app/?embed=jogos&s=" + _gamesServer : _steam ? "app/?embed=steam" : "app/?embed=arsenal#/arsenal/" + _tab).AbsoluteUri);
        }
        catch (Exception ex)
        {
            if (_closing) return;
            ModernDialog.ShowError(this, _steam ? "Steam" : "Arsenal Abissal", "Não deu para abrir aqui: " + ex.Message + "\nVamos abrir na versão web.");
            OpenOutside(new Uri(Base, _steam ? "app/#/steam" : "app/#/arsenal").AbsoluteUri);
            Close();
        }
    }

    protected override void Dispose(bool disposing) { if (disposing) _web.Dispose(); if (ReferenceEquals(_open, this)) _open = null; if (ReferenceEquals(_steamOpen, this)) _steamOpen = null; if (ReferenceEquals(_gamesOpen, this)) _gamesOpen = null; base.Dispose(disposing); }
}
