using System.Drawing.Drawing2D;

namespace Vyron;

/// <summary>
/// v4.0 — Início do app:
///  1. Se a conta foi lembrada neste computador ("manter conectado"), entra direto (renova o token no servidor);
///     senão mostra o login.
///  2. Mostra a tela de carregamento da VYRON enquanto a janela principal carrega servidores, canais,
///     mensagens, DMs e amigos fora da tela, e só então abre a janela já pronta.
/// </summary>
internal sealed class StartupContext : ApplicationContext
{
    public StartupContext()
    {
        if (SavedSession.TryRestore()) _ = StartAsync(auto: true);
        else ShowLogin(null);
    }

    void ShowLogin(string? notice)
    {
        var login = new LoginForm(notice);
        login.FormClosed += (_, _) =>
        {
            if (login.DialogResult == DialogResult.OK) _ = StartAsync(auto: false);
            else ExitThread();
        };
        login.Show();
    }

    async Task StartAsync(bool auto)
    {
        SplashForm? splash = null;
        try { splash = new SplashForm(); await StartCore(auto, splash); }
        catch (Exception ex)
        {
            // algo deu muito errado ao abrir: avisa e fecha (não deixa o processo preso na tela de carregamento)
            try { if (splash != null && !splash.IsDisposed) splash.Close(); } catch { }
            ModernDialog.ShowError(null, "VYRON", "Não foi possível abrir o VYRON: " + ex.Message);
            ExitThread();
        }
    }

    async Task StartCore(bool auto, SplashForm splash)
    {
        // v7.42: abriu sozinho com o Windows → carrega escondido e fica na bandeja (sem tela de carregamento)
        bool tray = auto && AutoStart.StartedAtLogon;
        if (tray) splash.Opacity = 0;
        splash.Show();
        splash.Refresh();
        StartupTrace.Mark("tela");

        // v7.92: "saiu versão nova?" pergunta junto com a renovação do login (antes: uma depois da outra). Baixar e instalar
        // continua só depois do login aceito, como antes.
        var updateCheck = AppUpdater.BeginStartupCheck();
        if (auto)
        {
            splash.SetStatus("Entrando na sua conta...");
            try
            {
                var a = await new ApiClient().RefreshToken();   // renova os 30 dias a cada abertura
                ClientSession.Token = a.Token; ClientSession.UserId = a.UserId; ClientSession.Username = a.Username;
                SavedSession.Save();
            }
            catch (UnauthorizedAccessException ex)
            {
                // "sair de todos", senha trocada, conta desativada ou mais de 30 dias sem abrir
                SavedSession.Clear(); ClientSession.Token = "";
                splash.Close();
                ShowLogin(ex.Message);
                return;
            }
            catch { /* sem internet ou servidor fora do ar: segue com o token salvo; o app mostra o aviso */ }
        }

        StartupTrace.Mark("login");
        // v5.4: sempre na última versão — se saiu uma nova, baixa e reinicia já nela
        if (await AppUpdater.UpdateOnStartupAsync(t => { if (!splash.IsDisposed) splash.BeginInvoke(() => splash.SetStatus(t)); }, updateCheck)) return;

        StartupTrace.Mark("atualização");
        splash.SetStatus("Carregando...");
        var main = new ChatHomeForm();
        StartupTrace.Mark("janela criada");
        main.LoadStatus += t => { if (!splash.IsDisposed) splash.SetStatus(t); };
        main.FormClosed += (_, _) => { if (!splash.IsDisposed) splash.Close(); ExitThread(); };

        // carrega fora da tela (a lista de mensagens usa WebView2, que precisa de uma janela visível de verdade)
        main.WindowState = FormWindowState.Normal;
        main.StartPosition = FormStartPosition.Manual;
        main.Bounds = new Rectangle(-32000, -32000, 1280, 800);
        main.Show();
        splash.Activate();

        await Task.WhenAny(main.Loaded, Task.Delay(30000));   // no máximo 30 s de tela de carregamento
        if (main.IsDisposed) return;
        StartupTrace.Done("aberto");

        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        int w = Math.Min(1280, area.Width), h = Math.Min(800, area.Height);
        main.Bounds = new Rectangle(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);   // tamanho ao sair do maximizado
        if (tray) { main.HideToTrayAtStartup(); splash.Close(); return; }   // v7.42
        main.WindowState = FormWindowState.Maximized;
        main.Activate();
        splash.Close();
    }
}

/// <summary>v4.0 — Tela de carregamento: logo V, VYRON, slogan, o que está carregando e uma barra animada.</summary>
internal sealed class SplashForm : Form
{
    readonly System.Windows.Forms.Timer _anim = new() { Interval = 16 };
    string _status = "Iniciando...";
    float _phase;

    public SplashForm()
    {
        FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(460, 320); ShowInTaskbar = false; BackColor = ModernTheme.Rail;
        Text = VyronLogo.Name; DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        DarkWindow.Apply(this);
        DarkWindow.RoundCorners(this);
        _anim.Tick += (_, _) => { _phase = (_phase + 0.012f) % 1.4f; Invalidate(new Rectangle(0, Height - 40, Width, 40)); };
        Shown += (_, _) => { if (!Motion.Reduced) _anim.Start(); };   // v7.92: reduzir animações — a barra fica parada
        FormClosed += (_, _) => _anim.Dispose();
    }

    public void SetStatus(string text)
    {
        if (IsDisposed) return;
        _status = text;
        Invalidate(new Rectangle(0, 228, Width, 30));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(ModernTheme.Rail);
        using (var path = new GraphicsPath())
        {
            path.AddEllipse(Width / 2 - 220, -150, 440, 360);
            using var glow = new PathGradientBrush(path) { CenterColor = Color.FromArgb(95, ModernTheme.Accent), SurroundColors = new[] { Color.FromArgb(0, ModernTheme.Accent) } };
            g.FillPath(glow, path);
        }
        VyronLogo.DrawMark(g, new RectangleF(Width / 2f - 48, 34, 96, 88), glow: true);
        VyronLogo.DrawWordmark(g, new Rectangle(0, 130, Width, 44), 22f);
        VyronLogo.DrawSpaced(g, VyronLogo.Tagline, new Rectangle(0, 176, Width, 20), ModernTheme.F(8f), ModernTheme.Muted, 3);
        TextRenderer.DrawText(g, _status, ModernTheme.F(9.5f), new Rectangle(20, 228, Width - 40, 26), ModernTheme.Interactive,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        // barra indeterminada na cor do tema
        var track = new RectangleF(60, Height - 30, Width - 120, 4);
        ModernTheme.FillRound(g, ModernTheme.Hover, track, 2);
        float seg = track.Width * .35f;
        float x = track.X - seg + _phase * (track.Width + seg) / 1.4f * 1.4f;
        var bar = RectangleF.Intersect(new RectangleF(x, track.Y, seg, track.Height), track);
        if (bar.Width > 1) ModernTheme.FillRound(g, ModernTheme.Accent, bar, 2);
    }
}
