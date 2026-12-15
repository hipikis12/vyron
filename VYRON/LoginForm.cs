using System.Drawing.Drawing2D;
using System.Net.Http;

namespace Vyron;

/// <summary>v2.8 — Login/registro: cartão central, rótulos em caixa alta e alternância Entrar/Registrar.
/// v3.9: identidade VYRON — fundo escuro com brilho na cor do tema, logo V, nome e slogan acima do cartão.</summary>
public sealed class LoginForm : Form
{
    readonly InputBox _user = new();
    readonly InputBox _email = new();   // v5.8: e-mail no cadastro
    Label _capEmail = null!, _capUser = null!, _capPass = null!, _capBirth = null!;
    // v6.2: data de nascimento no cadastro (idade mínima) — dia, mês e ano em listas no estilo do app
    readonly ModernCombo _bDay = new(), _bMonth = new(), _bYear = new();
    static readonly string[] Months = { "janeiro", "fevereiro", "março", "abril", "maio", "junho", "julho", "agosto", "setembro", "outubro", "novembro", "dezembro" };
    Label? _httpWarn;
    readonly InputBox _pass = new(password: true);
    readonly IconButton _eye = new(ModernTheme.Glyph.Eye, "Mostrar senha", 28) { GlyphSize = 12f };
    readonly Label _title = new() { TextAlign = ContentAlignment.MiddleCenter, ForeColor = ModernTheme.Text, BackColor = ModernTheme.Bg };
    readonly Label _subtitle = new() { TextAlign = ContentAlignment.MiddleCenter, ForeColor = ModernTheme.Muted, BackColor = ModernTheme.Bg };
    readonly Label _status = new() { ForeColor = ModernTheme.Red, BackColor = ModernTheme.Bg, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    readonly Label _switchText = new() { AutoSize = true, ForeColor = ModernTheme.Muted, BackColor = ModernTheme.Bg };
    readonly LinkLabel _switch = new() { AutoSize = true, BackColor = ModernTheme.Bg, LinkBehavior = LinkBehavior.HoverUnderline };
    readonly ModernButton _login = new("Entrar", ButtonKind.Primary) { Height = 44 };
    // v7.78: entrar (ou criar a conta) com o Google — abre o navegador do sistema; aparece se o servidor tiver o Google ligado
    readonly ModernButton _google = new("G   Entrar com Google", ButtonKind.Secondary) { Height = 44, Visible = false };
    CancellationTokenSource? _gCts;
    readonly Panel _card = new() { BackColor = ModernTheme.Bg, Size = new Size(480, 520) };
    readonly ApiClient _api = new();
    // v4.0: lembra a conta neste computador (token criptografado pelo Windows; a senha nunca é salva)
    readonly CheckBox _remember = new() { Text = "Manter conectado neste computador", Checked = true, AutoSize = true, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
    bool _register;
    // v5.9: aceite dos Termos de uso no cadastro (o texto abre no navegador)
    readonly CheckBox _terms = new() { Text = "Li e aceito os", AutoSize = true, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
    readonly LinkLabel _termsLink = new() { Text = "Termos de uso", AutoSize = true, LinkBehavior = LinkBehavior.HoverUnderline };
    readonly LinkLabel _help = new() { Text = "Central de ajuda", AutoSize = true, LinkBehavior = LinkBehavior.HoverUnderline };
    readonly LinkLabel _forgot = new() { Text = "Esqueci a senha", AutoSize = true, LinkBehavior = LinkBehavior.HoverUnderline };   // v6.4: abre a página no navegador
    readonly LinkLabel _netTest = new() { Text = "Não conecta? Testar conexão", AutoSize = true, LinkBehavior = LinkBehavior.HoverUnderline };   // v6.13

    public LoginForm(string? notice = null)
    {
        Text = VyronLogo.Name; ClientSize = new Size(680, 690); StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; BackColor = ModernTheme.Rail; ForeColor = ModernTheme.Text; Font = ModernTheme.F(10f);
        DoubleBuffered = true;
        DarkWindow.Apply(this);

        _title.Font = ModernTheme.Bold(17f); _subtitle.Font = ModernTheme.F(10.5f); _status.Font = ModernTheme.F(9.5f);
        _switchText.Font = ModernTheme.F(9.5f); _switch.Font = ModernTheme.Semibold(9.5f);
        _switch.LinkColor = _switch.ActiveLinkColor = _switch.VisitedLinkColor = ModernTheme.Link;
        _login.Font = ModernTheme.Semibold(11f);
        _user.Box.PlaceholderText = ""; _pass.Box.PlaceholderText = "";
        _eye.HoverBack = ModernTheme.InputDark; _eye.GlyphColor = ModernTheme.Muted;
        _pass.SetTrailing(_eye);

        Label cap(string text) { var c = ModernTheme.Caption(text); c.BackColor = ModernTheme.Bg; _card.Controls.Add(c); return c; }
        _capEmail = cap("E-mail *"); _capUser = cap("Usuário *"); _capPass = cap("Senha *"); _capBirth = cap("Data de nascimento *");
        _bDay.Items.Add("Dia"); for (int d = 1; d <= 31; d++) _bDay.Items.Add(d.ToString());
        _bMonth.Items.Add("Mês"); foreach (var m in Months) _bMonth.Items.Add(m);
        _bYear.Items.Add("Ano"); for (int yr = DateTime.Today.Year; yr >= DateTime.Today.Year - 110; yr--) _bYear.Items.Add(yr.ToString());
        foreach (var c in new[] { _bDay, _bMonth, _bYear }) { c.SelectedIndex = 0; c.MaxDropDownItems = 12; _card.Controls.Add(c); }
        _email.Box.MaxLength = 254; _user.Box.MaxLength = 254; _pass.Box.MaxLength = 72;
        _card.Controls.Add(_title); _card.Controls.Add(_subtitle);
        _card.Controls.Add(_email); _card.Controls.Add(_user); _card.Controls.Add(_pass);
        _remember.Font = ModernTheme.F(9.5f); _remember.ForeColor = ModernTheme.Interactive; _remember.BackColor = ModernTheme.Bg;
        _remember.FlatAppearance.BorderColor = ModernTheme.Separator; _remember.FlatAppearance.CheckedBackColor = ModernTheme.Accent;
        _card.Controls.Add(_remember); _card.Controls.Add(_status); _card.Controls.Add(_login); _card.Controls.Add(_google);
        _google.Font = ModernTheme.Semibold(10.5f);
        _google.Click += async (_, __) => { if (_gCts != null) { _gCts.Cancel(); return; } await GoGoogle(); };
        _terms.Font = ModernTheme.F(9.5f); _terms.ForeColor = ModernTheme.Interactive; _terms.BackColor = ModernTheme.Bg;
        _terms.FlatAppearance.BorderColor = ModernTheme.Separator; _terms.FlatAppearance.CheckedBackColor = ModernTheme.Accent;
        foreach (var l in new[] { _termsLink, _help, _forgot, _netTest })
        {
            l.Font = ModernTheme.Semibold(9.5f); l.BackColor = ModernTheme.Bg;
            l.LinkColor = l.ActiveLinkColor = l.VisitedLinkColor = ModernTheme.Link;
        }
        _termsLink.LinkClicked += (_, _) => OpenSite("/termos/");
        _help.LinkClicked += (_, _) => OpenSite("/ajuda/");
        _forgot.LinkClicked += (_, _) => OpenSite("/app/#forgot");   // v6.4: link por e-mail para criar uma senha nova
        _card.Controls.Add(_forgot);
        _netTest.LinkClicked += (_, _) => { using var d = new ConnectionTestDialog(); d.ShowModal(this); };   // v6.13
        _card.Controls.Add(_netTest);
        _card.Controls.Add(_terms); _card.Controls.Add(_termsLink); _card.Controls.Add(_help);
        _card.Controls.Add(_switchText); _card.Controls.Add(_switch);
        // v3.5: aviso quando o endereço do servidor não usa HTTPS (a senha iria sem criptografia)
        if (Uri.TryCreate(ServerConfig.Url, UriKind.Absolute, out var su) && su.Scheme == Uri.UriSchemeHttp && !su.IsLoopback)
        {
            _httpWarn = new Label { Text = "⚠ Conexão sem criptografia (http). Peça ao administrador para usar https.", Font = ModernTheme.F(8.75f), ForeColor = ModernTheme.Yellow, BackColor = ModernTheme.Bg };
            _card.Controls.Add(_httpWarn);
        }
        Controls.Add(_card);

        _card.Resize += (_, _) => RoundCard();
        Resize += (_, _) => CenterCard();
        _eye.Click += (_, _) => { _pass.Box.UseSystemPasswordChar = !_pass.Box.UseSystemPasswordChar; _eye.GlyphColor = _pass.Box.UseSystemPasswordChar ? ModernTheme.Muted : ModernTheme.Text; };
        _login.Click += async (_, __) => await Go();
        _switch.LinkClicked += (_, __) => SetMode(!_register);
        AcceptButton = _login;
        SetMode(false);
        CenterCard(); RoundCard();
        Shown += (_, _) => _user.Box.Focus();
        Shown += async (_, _) =>   // v7.78: o botão do Google só aparece se o servidor tiver o login com Google ligado
        {
            ClientSession.ServerUrl = ServerConfig.Url;
            if (await _api.GoogleEnabled() && !IsDisposed) { _google.Visible = true; LayoutCard(); }
        };
        if (!string.IsNullOrWhiteSpace(notice)) { _status.ForeColor = ModernTheme.Yellow; _status.Text = notice; }
    }

    /// <summary>v5.8: posições do cartão (o campo de e-mail só aparece no cadastro).</summary>
    void LayoutCard()
    {
        int x = 32, w = _card.Width - 64, y = 32;
        _title.SetBounds(x, y, w, 34); y += 36;
        _subtitle.SetBounds(x, y, w, 22); y += 40;
        void field(Label cap, InputBox box, bool visible)
        {
            cap.Visible = box.Visible = visible;
            if (!visible) return;
            cap.Location = new Point(x, y); y += 22;
            box.SetBounds(x, y, w, 40); y += 56;
        }
        field(_capEmail, _email, _register);
        // v6.2: data de nascimento (só no cadastro)
        _capBirth.Visible = _bDay.Visible = _bMonth.Visible = _bYear.Visible = _register;
        if (_register)
        {
            _capBirth.Location = new Point(x, y); y += 22;
            int dw = 92, yw = 112, mw = w - dw - yw - 16;
            _bDay.SetBounds(x, y, dw, 36); _bMonth.SetBounds(x + dw + 8, y, mw, 36); _bYear.SetBounds(x + dw + 8 + mw + 8, y, yw, 36);
            y += 52;
        }
        field(_capUser, _user, true);
        field(_capPass, _pass, true);
        _remember.Location = new Point(x, y - 14); y += 20;
        _terms.Visible = _termsLink.Visible = _register;
        if (_register)
        {
            _terms.Location = new Point(x, y - 10);
            _termsLink.Location = new Point(x + _terms.PreferredSize.Width - 2, y - 9);
            y += 26;
        }
        _forgot.Visible = !_register;   // v6.4
        if (!_register) { _forgot.Location = new Point(x + w - _forgot.PreferredWidth, y - 14); y += 10; }
        _status.SetBounds(x, y - 12, w, 22); y += 14;
        _login.SetBounds(x, y, w, 44); y += 56;
        if (_google.Visible) { _google.Text = _gCts != null ? "Cancelar o login com Google" : _register ? "G   Criar conta com Google" : "G   Entrar com Google"; _google.SetBounds(x, y - 4, w, 44); y += 52; }
        _switchText.Location = new Point(x, y);
        _switch.Location = new Point(_switchText.Right + 2, _switchText.Top);
        _help.Location = new Point(x + w - _help.PreferredWidth, y);
        y += 30;
        _netTest.Location = new Point(x, y - 4); y += 22;   // v6.13
        if (_httpWarn != null) { _httpWarn.SetBounds(x, y, w, 20); y += 24; }
        _card.Height = y + 20;
        // v6.2: o cadastro ficou mais alto — a janela cresce o necessário (sem passar da tela)
        int need = LogoArea + _card.Height + 24, max = (Screen.PrimaryScreen?.WorkingArea.Height ?? 900) - 40;
        ClientSize = new Size(ClientSize.Width, Math.Min(Math.Max(690, need), Math.Max(690, max)));
        CenterCard();
    }

    void SetMode(bool register)
    {
        _register = register;
        _capUser.Text = register ? "Usuário *" : "Usuário ou e-mail *";
        _title.Text = register ? "Criar uma conta" : "Boas-vindas de volta!";
        _subtitle.Text = register ? "Escolha um usuário (mín. 3) e uma senha (mín. 8)." : "Estamos muito animados em ver você novamente!";
        _login.Text = register ? "Continuar" : "Entrar";
        _switchText.Text = register ? "Já tem uma conta?" : "Precisando de uma conta?";
        _switch.Text = register ? "Entrar" : "Registre-se";
        _status.Text = "";
        LayoutCard();
        (register ? _email : _user).Box.Focus();
    }

    const int LogoArea = 210;   // v3.9: logo, nome e slogan acima do cartão
    void CenterCard() => _card.Location = new Point((ClientSize.Width - _card.Width) / 2, Math.Max(LogoArea, LogoArea + (ClientSize.Height - LogoArea - _card.Height) / 2 - 10));

    void RoundCard()
    {
        using var path = ModernTheme.RoundRect(new RectangleF(0, 0, _card.Width, _card.Height), 8);
        _card.Region?.Dispose();
        _card.Region = new Region(path);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(ModernTheme.Rail);
        // brilho na cor do tema atrás do logo e no canto de baixo
        using (var path = new GraphicsPath())
        {
            path.AddEllipse(ClientSize.Width / 2 - 300, -170, 600, 420);
            using var glow = new PathGradientBrush(path) { CenterColor = Color.FromArgb(110, ModernTheme.Accent), SurroundColors = new[] { Color.FromArgb(0, ModernTheme.Accent) } };
            g.FillPath(glow, path);
        }
        using (var path = new GraphicsPath())
        {
            path.AddEllipse(-220, ClientSize.Height - 260, 520, 420);
            using var glow = new PathGradientBrush(path) { CenterColor = Color.FromArgb(55, ModernTheme.Accent), SurroundColors = new[] { Color.FromArgb(0, ModernTheme.Accent) } };
            g.FillPath(glow, path);
        }
        // logo V, nome e slogan
        int cx = ClientSize.Width / 2;
        VyronLogo.DrawMark(g, new RectangleF(cx - 52, 22, 104, 96), glow: true);
        VyronLogo.DrawWordmark(g, new Rectangle(0, 124, ClientSize.Width, 44), 24f);
        VyronLogo.DrawSpaced(g, VyronLogo.Tagline, new Rectangle(0, 170, ClientSize.Width, 20), ModernTheme.F(8.25f), ModernTheme.Muted, 3);
    }

    async Task Go()
    {
        var user = _user.Text.Trim(); var pass = _pass.Text; var email = _email.Text.Trim();
        // v5.8: e-mail obrigatório para criar conta
        if (_register && !_terms.Checked) { _status.ForeColor = ModernTheme.Red; _status.Text = "Para criar a conta, leia e aceite os Termos de uso."; _terms.Focus(); return; }
        if (_register && (email.Length < 6 || email.Length > 254 || !System.Text.RegularExpressions.Regex.IsMatch(email, @"^[^\s@]+@[^\s@]+\.[^\s@]+$"))) { Fail("Informe um e-mail válido (ex.: nome@exemplo.com).", _email); return; }
        // v6.2: data de nascimento válida e idade mínima (o servidor confere de novo)
        string? birth = null;
        if (_register)
        {
            if (_bDay.SelectedIndex <= 0 || _bMonth.SelectedIndex <= 0 || _bYear.SelectedIndex <= 0) { _status.ForeColor = ModernTheme.Red; _status.Text = "Informe a sua data de nascimento (dia, mês e ano)."; _bDay.Focus(); return; }
            int by = int.Parse((string)_bYear.SelectedItem!), bm = _bMonth.SelectedIndex, bd = _bDay.SelectedIndex;
            if (bd > DateTime.DaysInMonth(by, bm)) { _status.ForeColor = ModernTheme.Red; _status.Text = "Essa data não existe. Confira o dia."; _bDay.Focus(); return; }
            var date = new DateTime(by, bm, bd);
            int age = DateTime.Today.Year - by - (date > DateTime.Today.AddYears(-(DateTime.Today.Year - by)) ? 1 : 0);
            if (date > DateTime.Today) { _status.ForeColor = ModernTheme.Red; _status.Text = "Essa data ainda não chegou."; return; }
            if (age < 13) { _status.ForeColor = ModernTheme.Red; _status.Text = "Para criar uma conta no VYRON você precisa ter pelo menos 13 anos."; return; }
            birth = date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        }
        // v3.5: mesmas regras do servidor no cadastro (avisa antes de enviar)
        if (_register && PasswordRules.UsernameProblem(user) is string un) { Fail(un, _user); return; }
        if (_register && PasswordRules.Problem(pass, user) is string pw) { Fail(pw, _pass); return; }
        if (user.Length < 3) { Fail("O usuário precisa ter pelo menos 3 caracteres.", _user); return; }
        if (pass.Length < 8) { Fail("A senha precisa ter pelo menos 8 caracteres.", _pass); return; }
        try
        {
            SetBusy(true); _status.ForeColor = ModernTheme.Muted; _status.Text = _register ? "Criando sua conta..." : "Conectando...";
            ClientSession.ServerUrl = ServerConfig.Url;   // v3.4: endereço fixo no código (ServerConfig.cs)
            var a = await _api.AuthAsync(user, pass, _register, _remember.Checked, _register ? email : null, _register && _terms.Checked, birth);
            if (string.IsNullOrWhiteSpace(a.Token)) throw new Exception("O servidor respondeu sem um token de autenticação.");
            ClientSession.Token = a.Token; ClientSession.UserId = a.UserId; ClientSession.Username = a.Username;
            if (_remember.Checked) SavedSession.Save(); else SavedSession.Clear();   // v4.0
            DialogResult = DialogResult.OK; Close();
        }
        catch (HttpRequestException) { _status.ForeColor = ModernTheme.Red; _status.Text = "Não foi possível falar com o servidor. Verifique sua internet e tente de novo."; }
        catch (TaskCanceledException) { _status.ForeColor = ModernTheme.Red; _status.Text = "O servidor demorou para responder. Tente de novo em instantes."; }
        catch (Exception ex) { _status.ForeColor = ModernTheme.Red; _status.Text = ex.Message; _user.Error = _pass.Error = true; if (_register && ex.Message.Contains("e-mail", StringComparison.OrdinalIgnoreCase)) _email.Error = true; }
        finally { SetBusy(false); }
    }

    /// <summary>v7.78: login com Google pelo navegador do sistema (ver GoogleLogin).</summary>
    async Task GoGoogle()
    {
        ClientSession.ServerUrl = ServerConfig.Url;
        _gCts = new CancellationTokenSource();
        SetBusy(true); UseWaitCursor = false; _google.Enabled = true; LayoutCard();   // espera no navegador: sem cursor de espera
        _status.ForeColor = ModernTheme.Muted; _status.Text = "Continue no navegador que abriu (escolha a sua conta Google)...";
        try
        {
            var o = await GoogleLogin.Run(_remember.Checked, _gCts.Token);
            if (IsDisposed) return;
            try { Activate(); } catch { }
            var a = o.Auth;
            if (o.SignupCode != null)
            {
                var info = await _api.GoogleAppPending(o.SignupCode);
                using var d = new GoogleSignupDialog(o.SignupCode, o.Verifier!, info);
                if (d.ShowDialog(this) != DialogResult.OK) { _status.ForeColor = ModernTheme.Muted; _status.Text = "Cadastro com Google cancelado."; return; }
                a = d.Result;
            }
            if (a == null || string.IsNullOrWhiteSpace(a.Token)) { _status.ForeColor = ModernTheme.Red; _status.Text = o.Error ?? "Não deu para entrar com o Google. Tente de novo."; return; }
            ClientSession.Token = a.Token; ClientSession.UserId = a.UserId; ClientSession.Username = a.Username;
            if (_remember.Checked) SavedSession.Save(); else SavedSession.Clear();
            DialogResult = DialogResult.OK; Close();
        }
        catch (HttpRequestException) { _status.ForeColor = ModernTheme.Red; _status.Text = "Não foi possível falar com o servidor. Verifique sua internet e tente de novo."; }
        catch (Exception ex) { _status.ForeColor = ModernTheme.Red; _status.Text = ex.Message; }
        finally
        {
            _gCts?.Dispose(); _gCts = null;
            if (!IsDisposed) { SetBusy(false); LayoutCard(); }
        }
    }

    static void OpenSite(string path)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ServerConfig.Url.TrimEnd('/') + path) { UseShellExecute = true }); } catch { }
    }

    void Fail(string message, InputBox focus) { _status.ForeColor = ModernTheme.Red; _status.Text = message; focus.Error = true; focus.Box.Focus(); }

    void SetBusy(bool busy) { _login.BusyText = _register ? "Criando conta..." : "Entrando..."; _login.Busy = busy; _user.Enabled = _email.Enabled = _pass.Enabled = _switch.Enabled = _remember.Enabled = _bDay.Enabled = _bMonth.Enabled = _bYear.Enabled = !busy; UseWaitCursor = busy; }
}
