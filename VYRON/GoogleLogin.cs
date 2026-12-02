using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Vyron;

/// <summary>
/// v7.78 — "Entrar com Google" no app do Windows, do jeito recomendado para apps instalados (RFC 8252):
///  • o login acontece no NAVEGADOR do sistema (o app nunca vê a senha do Google nem usa um navegador embutido);
///  • a volta chega num endereço local só deste app (http://127.0.0.1:porta-aleatória/google), aberto só durante o login;
///  • o app cria um verificador secreto (PKCE): o servidor só entrega a sessão a quem mostrar o verificador, então mesmo que
///    outro programa veja o código da volta, ele não serve para nada; o código vale 2 minutos e uma vez só.
/// Quem ainda não tem conta completa o cadastro numa janelinha do app (nome de usuário, nascimento e termos).
/// </summary>
internal static class GoogleLogin
{
    public sealed record Outcome(AuthResponse? Auth, string? SignupCode, string? Verifier, string? Error);

    static string B64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    static readonly Dictionary<string, string> Messages = new()
    {
        ["cancel"] = "Você cancelou o login com Google.",
        ["state"] = "O login com Google venceu ou foi aberto em outra aba. Tente de novo.",
        ["token"] = "O Google não confirmou o login. Tente de novo.",
        ["off"] = "O login com Google está desligado agora.",
        ["unverified"] = "O e-mail dessa conta Google não está verificado no Google. Use outra conta ou entre com usuário e senha.",
        ["unconfirmed"] = "Já existe uma conta do VYRON com esse e-mail, mas ele ainda não foi confirmado. Entre com usuário e senha (ou \"Esqueci a senha\"), confirme o e-mail e depois conecte o Google em Configurações › Minha conta na versão web.",
        ["other"] = "A conta do VYRON com esse e-mail já está ligada a outra conta Google.",
        ["disabled"] = "Esta conta foi desativada.",
        ["closed"] = "O cadastro de novas contas está fechado agora."
    };

    /// <summary>Abre o navegador e espera a volta (até 5 minutos). Devolve o login pronto, o cadastro a completar ou o erro.</summary>
    public static async Task<Outcome> Run(bool remember, CancellationToken ct)
    {
        var verifier = B64Url(RandomNumberGenerator.GetBytes(48));
        var challenge = B64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var listener = new TcpListener(IPAddress.Loopback, 0);   // só esta máquina; porta escolhida pelo Windows
        listener.Start();
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var url = ClientSession.ServerUrl.TrimEnd('/') + "/api/auth/google/app?port=" + port + "&ac=" + challenge + "&remember=" + (remember ? "true" : "false");
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
            catch { return new(null, null, null, "Não deu para abrir o navegador. Confira se há um navegador padrão no Windows."); }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(5));
            while (true)
            {
                TcpClient client;
                try { client = await listener.AcceptTcpClientAsync(timeout.Token); }
                catch (OperationCanceledException) { return new(null, null, null, ct.IsCancellationRequested ? "Login com Google cancelado." : "O login com Google demorou demais. Tente de novo."); }
                using (client)
                {
                    client.ReceiveTimeout = 5000;
                    var stream = client.GetStream();
                    var buf = new byte[8192]; int n;
                    try { n = await stream.ReadAsync(buf, timeout.Token); } catch { continue; }
                    var line = Encoding.ASCII.GetString(buf, 0, n).Split("\r\n")[0];   // "GET /google?code=... HTTP/1.1"
                    var parts = line.Split(' ');
                    if (parts.Length < 2 || parts[0] != "GET" || !parts[1].StartsWith("/google?", StringComparison.Ordinal))
                    {
                        await Reply(stream, 404, "Não encontrado.");
                        continue;   // favicon e afins: espera a volta de verdade
                    }
                    var q = System.Web.HttpUtility.ParseQueryString(parts[1][(parts[1].IndexOf('?') + 1)..]);
                    string? code = q["code"], signup = q["signup"], r = q["r"];
                    bool ok = !string.IsNullOrEmpty(code) || !string.IsNullOrEmpty(signup);
                    await Reply(stream, 200, ok ? "Pronto! Pode fechar esta aba e voltar para o VYRON." : (r != null && Messages.TryGetValue(r, out var m) ? m : "Não deu certo. Volte para o VYRON e tente de novo."));
                    if (!string.IsNullOrEmpty(code))
                    {
                        try { return new(await new ApiClient().GoogleAppToken(code!, verifier), null, null, null); }
                        catch (Exception ex) { return new(null, null, null, ex.Message); }
                    }
                    if (!string.IsNullOrEmpty(signup)) return new(null, signup, verifier, null);
                    return new(null, null, null, r != null && Messages.TryGetValue(r, out var msg) ? msg : "O Google não confirmou o login. Tente de novo.");
                }
            }
        }
        finally { listener.Stop(); }
    }

    static async Task Reply(NetworkStream s, int status, string text)
    {
        var html = "<!doctype html><html lang=\"pt-BR\"><meta charset=\"utf-8\"><title>VYRON</title><body style=\"font-family:Segoe UI,sans-serif;background:#0a0b0e;color:#e6e9ef;display:flex;min-height:90vh;align-items:center;justify-content:center;text-align:center;padding:24px\"><div><h1 style=\"letter-spacing:.12em;color:#e5222e\">VYRON</h1><p style=\"font-size:17px\">" +
                   WebUtility.HtmlEncode(text) + "</p></div></body></html>";
        var body = Encoding.UTF8.GetBytes(html);
        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {status} {(status == 200 ? "OK" : "Not Found")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n");
        try { await s.WriteAsync(head); await s.WriteAsync(body); await s.FlushAsync(); } catch { }
    }
}

/// <summary>v7.78: primeira vez com o Google no app — escolher o nome de usuário, a data de nascimento e aceitar os termos.</summary>
internal sealed class GoogleSignupDialog : Form
{
    readonly InputBox _user = new();
    readonly ModernCombo _bDay = new(), _bMonth = new(), _bYear = new();
    readonly CheckBox _terms = new() { Text = "Li e aceito os", AutoSize = true, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
    readonly LinkLabel _termsLink = new() { Text = "Termos de uso", AutoSize = true, LinkBehavior = LinkBehavior.HoverUnderline };
    readonly Label _status = new() { ForeColor = ModernTheme.Red, AutoEllipsis = true };
    readonly ModernButton _ok = new("Criar conta", ButtonKind.Primary) { Height = 42 };
    readonly ModernButton _cancel = new("Cancelar", ButtonKind.Secondary) { Height = 42 };
    readonly string _code, _verifier;
    static readonly string[] Months = { "janeiro", "fevereiro", "março", "abril", "maio", "junho", "julho", "agosto", "setembro", "outubro", "novembro", "dezembro" };
    public AuthResponse? Result { get; private set; }

    public GoogleSignupDialog(string code, string verifier, GooglePendingInfo info)
    {
        _code = code; _verifier = verifier;
        Text = "Criar conta com Google"; ClientSize = new Size(460, 400); StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        BackColor = ModernTheme.Bg; ForeColor = ModernTheme.Text; Font = ModernTheme.F(10f);
        DarkWindow.Apply(this);
        int x = 28, w = ClientSize.Width - 56, y = 22;
        var title = new Label { Text = "Quase lá!", Font = ModernTheme.Bold(15f), AutoSize = true, Location = new Point(x, y) }; y += 36;
        var sub = new Label { Text = "Criando a sua conta com o Google " + info.Email + " (o e-mail já fica confirmado).", ForeColor = ModernTheme.Muted, Location = new Point(x, y), Size = new Size(w, 40) }; y += 48;
        var capU = ModernTheme.Caption("Nome de usuário *"); capU.Location = new Point(x, y); y += 22;
        _user.SetBounds(x, y, w, 40); _user.Box.MaxLength = 32; _user.Box.Text = info.Username; y += 54;
        var capB = ModernTheme.Caption("Data de nascimento *"); capB.Location = new Point(x, y); y += 22;
        _bDay.Items.Add("Dia"); for (int d = 1; d <= 31; d++) _bDay.Items.Add(d.ToString());
        _bMonth.Items.Add("Mês"); foreach (var m in Months) _bMonth.Items.Add(m);
        _bYear.Items.Add("Ano"); for (int yr = DateTime.Today.Year; yr >= DateTime.Today.Year - 110; yr--) _bYear.Items.Add(yr.ToString());
        foreach (var c in new[] { _bDay, _bMonth, _bYear }) { c.SelectedIndex = 0; c.MaxDropDownItems = 12; }
        int dw = 84, yw = 104, mw = w - dw - yw - 16;
        _bDay.SetBounds(x, y, dw, 36); _bMonth.SetBounds(x + dw + 8, y, mw, 36); _bYear.SetBounds(x + dw + 8 + mw + 8, y, yw, 36); y += 50;
        _terms.ForeColor = ModernTheme.Interactive; _terms.Location = new Point(x, y);
        _termsLink.LinkColor = _termsLink.ActiveLinkColor = _termsLink.VisitedLinkColor = ModernTheme.Link;
        _termsLink.Location = new Point(x + _terms.PreferredSize.Width - 2, y + 1);
        _termsLink.LinkClicked += (_, _) => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ClientSession.ServerUrl.TrimEnd('/') + "/termos/") { UseShellExecute = true }); } catch { } };
        y += 32;
        _status.SetBounds(x, y, w, 22); y += 28;
        _cancel.SetBounds(x, y, 130, 42); _ok.SetBounds(x + w - 170, y, 170, 42);
        _cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        _ok.Click += async (_, _) => await Create();
        AcceptButton = _ok; CancelButton = _cancel;
        Controls.AddRange(new Control[] { title, sub, capU, _user, capB, _bDay, _bMonth, _bYear, _terms, _termsLink, _status, _cancel, _ok });
    }

    async Task Create()
    {
        _status.Text = "";
        var name = _user.Text.Trim();
        if (PasswordRules.UsernameProblem(name) is string un) { _status.Text = un; return; }
        if (_bDay.SelectedIndex <= 0 || _bMonth.SelectedIndex <= 0 || _bYear.SelectedIndex <= 0) { _status.Text = "Informe a sua data de nascimento (dia, mês e ano)."; return; }
        int by = int.Parse((string)_bYear.SelectedItem!), bm = _bMonth.SelectedIndex, bd = _bDay.SelectedIndex;
        if (bd > DateTime.DaysInMonth(by, bm)) { _status.Text = "Essa data não existe. Confira o dia."; return; }
        if (!_terms.Checked) { _status.Text = "Para criar a conta, leia e aceite os Termos de uso."; return; }
        _ok.Busy = true;
        try
        {
            Result = await new ApiClient().GoogleAppComplete(_code, _verifier, name, new DateTime(by, bm, bd).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), true);
            DialogResult = DialogResult.OK; Close();
        }
        catch (Exception ex) { _status.Text = ex.Message; }
        finally { if (!IsDisposed) _ok.Busy = false; }
    }
}
