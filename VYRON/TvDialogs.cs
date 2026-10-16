namespace Vyron;

/// <summary>
/// v6.23 — "Minha lista IPTV": servidor IPTV (endereço + porta + usuário + senha, padrão Xtream) ou uma lista M3U.
/// Testa antes de salvar. Fica só neste computador (criptografada); o VYRON não recebe o login.
/// </summary>
internal sealed class TvAccountDialog : ModernModal
{
    readonly OptionCard _xtream = new(ModernTheme.Glyph.Tv, "Servidor IPTV", "Endereço, porta, usuário e senha da sua assinatura");
    readonly OptionCard _m3u = new(ModernTheme.Glyph.Link, "Lista M3U", "Um endereço de lista (.m3u / .m3u8)");
    readonly InputBox _name = new("Minha TV");
    readonly InputBox _server = new("http://exemplo.com");
    readonly InputBox _port = new("8080");
    readonly InputBox _user = new("usuário");
    readonly InputBox _pass = new("senha", password: true);
    readonly ModernCombo _format = new();
    readonly InputBox _url = new("https://…/lista.m3u");
    readonly Label _err = new() { AutoSize = false, ForeColor = ModernTheme.Red, BackColor = Color.Transparent };
    readonly List<Control> _xtreamOnly = new(), _m3uOnly = new();
    readonly ModernButton _save;
    readonly TvStore.Account? _edit;
    string _failedFor = "";

    public TvStore.Account? Result { get; private set; }

    public TvAccountDialog(TvStore.Account? edit) : base(edit == null ? "Adicionar minha lista" : "Editar minha lista", "Fica só neste computador, criptografada. O VYRON não recebe o seu login.", 540)
    {
        _edit = edit;
        int w = Width - 32;
        var capType = ModernTheme.Caption("Tipo"); capType.Location = new Point(16, 0);
        _xtream.Location = new Point(16, 24); _xtream.Width = w;
        _m3u.Location = new Point(16, 94); _m3u.Width = w;
        var capName = ModernTheme.Caption("Nome (só para você)"); capName.Location = new Point(16, 168);
        _name.Location = new Point(16, 192); _name.Width = w;

        var capServer = ModernTheme.Caption("Servidor"); capServer.Location = new Point(16, 244);
        _server.Location = new Point(16, 268); _server.Width = w - 130;
        var capPort = ModernTheme.Caption("Porta"); capPort.Location = new Point(16 + w - 118, 244);
        _port.Location = new Point(16 + w - 118, 268); _port.Width = 118;
        var capUser = ModernTheme.Caption("Usuário"); capUser.Location = new Point(16, 320);
        _user.Location = new Point(16, 344); _user.Width = w / 2 - 6;
        var capPass = ModernTheme.Caption("Senha"); capPass.Location = new Point(16 + w / 2 + 6, 320);
        _pass.Location = new Point(16 + w / 2 + 6, 344); _pass.Width = w / 2 - 6;
        var capFmt = ModernTheme.Caption("Formato dos canais ao vivo"); capFmt.Location = new Point(16, 396);
        _format.Location = new Point(16, 420); _format.Width = w;
        _format.Items.AddRange(new object[] { "TS (recomendado)", "HLS (m3u8) — se o TS não abrir" });
        _xtreamOnly.AddRange(new Control[] { capServer, _server, capPort, _port, capUser, _user, capPass, _pass, capFmt, _format });

        var capUrl = ModernTheme.Caption("Endereço da lista"); capUrl.Location = new Point(16, 244);
        _url.Location = new Point(16, 268); _url.Width = w;
        var hint = new Label
        {
            Text = "A lista é baixada direto por este computador. Canais ao vivo ficam em \"Ao vivo\" e arquivos de vídeo (.mp4/.mkv) em \"Filmes\".",
            Font = ModernTheme.F(9.5f), ForeColor = ModernTheme.Muted, BackColor = Color.Transparent, AutoSize = false, Location = new Point(16, 316), Size = new Size(w, 44)
        };
        _m3uOnly.AddRange(new Control[] { capUrl, _url, hint });

        _err.Font = ModernTheme.F(9.5f); _err.Location = new Point(16, 462); _err.Size = new Size(w, 44);
        Body.Controls.AddRange(new Control[] { capType, _xtream, _m3u, capName, _name, _err });
        Body.Controls.AddRange(_xtreamOnly.ToArray());
        Body.Controls.AddRange(_m3uOnly.ToArray());

        void select(bool m3u)
        {
            _xtream.Selected = !m3u; _m3u.Selected = m3u;
            foreach (var c in _xtreamOnly) c.Visible = !m3u;
            foreach (var c in _m3uOnly) c.Visible = m3u;
            _err.Text = "";
        }
        _xtream.Click += (_, _) => select(false);
        _m3u.Click += (_, _) => select(true);

        if (edit != null)
        {
            _name.Text = edit.Name; _server.Text = edit.Server; _port.Text = edit.Port > 0 ? edit.Port.ToString() : "";
            _user.Text = edit.User; _pass.Text = edit.Pass; _url.Text = edit.M3uUrl;
        }
        _format.SelectedIndex = edit?.LiveFormat == "m3u8" ? 1 : 0;
        select(edit?.Kind == "m3u");

        _save = AddFooterButton(edit == null ? "Testar e salvar" : "Testar e salvar", ButtonKind.Primary, DialogResult.None);
        AddFooterButton("Cancelar", ButtonKind.Link, DialogResult.Cancel);
        _save.Click += async (_, _) => await Save();
        AcceptButton = _save;
        SetBodyHeight(510);
        Shown += (_, _) => (_m3u.Selected ? _url.Box : _server.Box).Focus();
    }

    TvStore.Account? Build(out string? problem)
    {
        problem = null;
        var a = new TvStore.Account { Id = _edit?.Id ?? Guid.NewGuid().ToString("N") };
        a.Kind = _m3u.Selected ? "m3u" : "xtream";
        if (a.Kind == "m3u")
        {
            a.M3uUrl = _url.Text.Trim();
            if (!Uri.TryCreate(a.M3uUrl, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) { problem = "Coloque o endereço completo da lista (começando com http:// ou https://)."; _url.Error = true; return null; }
            a.Name = _name.Text.Trim().Length > 0 ? _name.Text.Trim() : u.Host;
            return a;
        }
        var portText = _port.Text.Trim();
        if (portText.Length > 0 && (!int.TryParse(portText, out var port) || port is < 1 or > 65535)) { problem = "A porta é um número (ex.: 8080)."; _port.Error = true; return null; }
        a.Port = portText.Length > 0 ? int.Parse(portText) : 0;
        a.Server = _server.Text.Trim();
        var b = XtreamProvider.BaseOf(a.Server, a.Port);
        if (b == null) { problem = "Coloque o endereço do servidor (ex.: http://exemplo.com)."; _server.Error = true; return null; }
        a.User = _user.Text.Trim(); a.Pass = _pass.Text;
        if (a.User.Length == 0) { problem = "Coloque o usuário."; _user.Error = true; return null; }
        if (a.Pass.Length == 0) { problem = "Coloque a senha."; _pass.Error = true; return null; }
        a.LiveFormat = _format.SelectedIndex == 1 ? "m3u8" : "ts";
        a.Name = _name.Text.Trim().Length > 0 ? _name.Text.Trim() : b.Host;
        return a;
    }

    async Task Save()
    {
        if (_save.Busy) return;
        _err.ForeColor = ModernTheme.Red;
        var a = Build(out var problem);
        if (a == null) { _err.Text = problem ?? ""; return; }
        var fingerprint = $"{a.Kind}|{a.Server}|{a.Port}|{a.User}|{a.Pass}|{a.M3uUrl}";
        if (_failedFor == fingerprint) { Result = a; DialogResult = DialogResult.OK; Close(); return; }   // "salvar mesmo assim"
        _save.Busy = true; _save.BusyText = "Testando…"; _err.Text = "";
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            TvProvider p = a.Kind == "m3u" ? new M3uProvider("teste", a.M3uUrl, false) : new XtreamProvider(a);
            await p.Login(cts.Token);
            Result = a; DialogResult = DialogResult.OK; Close();
        }
        catch (Exception ex)
        {
            _failedFor = fingerprint;
            _err.Text = TvProvider.Friendly(ex) + " Confira e tente de novo, ou clique em \"Salvar mesmo assim\".";
            _save.Text = "Salvar mesmo assim";
        }
        finally { if (!IsDisposed) _save.Busy = false; }
    }
}

/// <summary>
/// v6.23 — Configuração do canal de TV (quem pode gerenciar canais): esconder categorias +18 para todos e listas
/// PÚBLICAS para todos (sem login). Assinatura é pessoal: cada um coloca a sua no app.
/// </summary>
internal sealed class TvConfigDialog : ModernModal
{
    readonly ApiClient _api;
    readonly int _serverId, _channelId;
    readonly ToggleSwitch _adult = new();
    readonly InputBox _lists = new("Canais abertos | https://exemplo.com/lista.m3u", multiline: true);
    readonly Label _err = new() { AutoSize = false, ForeColor = ModernTheme.Red, BackColor = Color.Transparent };
    readonly ModernButton _save;

    public TvConfigInfo? Result { get; private set; }

    public TvConfigDialog(ApiClient api, int serverId, int channelId, TvConfigInfo cfg) : base("Configurar canal de TV", "Vale para todos que abrirem este canal", 580)
    {
        _api = api; _serverId = serverId; _channelId = channelId;
        int w = Width - 32;
        var adultTitle = new Label { Text = "Esconder categorias +18", Font = ModernTheme.Semibold(11f), ForeColor = ModernTheme.Text, Location = new Point(16, 4), AutoSize = true, BackColor = Color.Transparent };
        var adultDesc = new Label { Text = "Ninguém vê categorias adultas neste canal, mesmo que a lista da pessoa tenha.", Font = ModernTheme.F(9.5f), ForeColor = ModernTheme.Muted, Location = new Point(16, 30), Size = new Size(w - 60, 36), BackColor = Color.Transparent };
        _adult.Location = new Point(16 + w - _adult.Width, 8);
        _adult.Checked = cfg.HideAdult;

        var capLists = ModernTheme.Caption("Listas públicas para todos — uma por linha: Nome | endereço"); capLists.Location = new Point(16, 80);
        _lists.Location = new Point(16, 104); _lists.Width = w; _lists.Height = 150;
        _lists.Text = string.Join(Environment.NewLine, (cfg.Lists ?? new()).Select(l => $"{l.Name} | {l.Url}"));
        var hint = new Label
        {
            Text = "Só listas abertas, em https (ex.: canais que transmitem de graça pela internet). Assinatura é pessoal: cada um coloca a sua no app, e o VYRON recusa listas com usuário e senha.",
            Font = ModernTheme.F(9.5f), ForeColor = ModernTheme.Muted, BackColor = Color.Transparent, AutoSize = false, Location = new Point(16, 262), Size = new Size(w, 54)
        };
        _err.Font = ModernTheme.F(9.5f); _err.Location = new Point(16, 320); _err.Size = new Size(w, 44);
        Body.Controls.AddRange(new Control[] { adultTitle, adultDesc, _adult, capLists, _lists, hint, _err });

        _save = AddFooterButton("Salvar", ButtonKind.Primary, DialogResult.None);
        AddFooterButton("Cancelar", ButtonKind.Link, DialogResult.Cancel);
        _save.Click += async (_, _) => await Save();
        SetBodyHeight(368);
    }

    async Task Save()
    {
        if (_save.Busy) return;
        var lists = new List<TvListInfo>();
        foreach (var raw in _lists.Text.Split('\n'))
        {
            var line = raw.Trim(); if (line.Length == 0) continue;
            string name, url;
            var bar = line.IndexOf('|');
            if (bar >= 0) { name = line[..bar].Trim(); url = line[(bar + 1)..].Trim(); }
            else { url = line; name = Uri.TryCreate(line, UriKind.Absolute, out var u) ? u.Host : "Lista"; }
            if (name.Length == 0) name = "Lista";
            lists.Add(new TvListInfo(name, url));
        }
        _save.Busy = true; _err.Text = "";
        try
        {
            Result = await _api.SetTvConfig(_serverId, _channelId, _adult.Checked, lists);
            DialogResult = DialogResult.OK; Close();
        }
        catch (Exception ex) { _err.Text = ex.Message; }
        finally { if (!IsDisposed) _save.Busy = false; }
    }
}
