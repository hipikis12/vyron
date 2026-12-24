using System.IO;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using trtc;

namespace Vyron;

/// <summary>
/// v3.3 — Configurações de usuário no estilo Discord: navegação à esquerda e páginas
/// "Minha conta", "Voz e vídeo" (dispositivos, volumes, teste de microfone, detecção de voz /
/// pressionar para falar, supressão de ruído) e "Notificações".
/// </summary>
internal sealed class SettingsDialog : ModernModal
{
    public AppSettings Result { get; }
    /// <summary>v3.5: botão da página "Minha conta" que fechou a janela (profile, password, logout, logoutAll, deactivate).</summary>
    public string AccountAction { get; private set; } = "";
    readonly bool _inCall;
    readonly Panel _nav = new() { Dock = DockStyle.Left, Width = 190, BackColor = ModernTheme.Panel, Padding = new Padding(10, 12, 8, 12) };
    readonly Panel _pages = new() { Dock = DockStyle.Fill, BackColor = ModernTheme.Bg };
    readonly Dictionary<string, (NavItem Item, Panel Page)> _sections = new();

    // voz
    readonly ComboBox _mic = Combo(), _speaker = Combo();
    readonly ComboBox _expChannels = Combo(), _expDms = Combo();   // v5.5: mensagens temporárias
    static readonly (int Minutes, string Label)[] Expiries = { (0, "Nunca"), (60, "1 hora"), (1440, "1 dia"), (10080, "1 semana") };
    readonly ModernSlider _inVol = new() { Maximum = 150 }, _outVol = new() { Maximum = 150 }, _release = new() { Maximum = 2000, Step = 20 };
    readonly LevelMeter _meter = new();
    readonly ModernButton _test = new("Vamos verificar", ButtonKind.Primary) { Height = 32, Width = 150 };
    readonly RadioRow _vad = new("Detecção de voz", "O microfone abre sozinho quando você fala."), _ptt = new("Pressionar para falar", "Segure a tecla de atalho para falar (funciona com o app em segundo plano).");
    readonly KeyCaptureButton _pttKey = new();
    readonly Panel _pttBox = new() { BackColor = ModernTheme.Bg };
    readonly ToggleSwitch _ns = new(), _aec = new(), _agc = new(), _ai = new(), _game = new(), _hideIp = new(), _roomSounds = new();
    bool _hideIpLoading;   // v6.3
    // v4.2: corte de sons de fundo e áudio da transmissão
    readonly ToggleSwitch _gate = new(), _gateAuto = new(), _screenAudio = new(), _nativeScreen = new(), _showCursor = new(), _windowCrop = new(), _lightScreen = new(), _bgSaver = new();   // v7.17: PC fraco e economia em segundo plano   // v6.55: tela nativa; v6.57: cursor
    readonly ToggleSwitch _reports = new();   // v5.6: relatórios de erro
    readonly ModernSlider _gateDb = new() { Maximum = 100 };   // 0..100 = -100..0 dB
    // v7.37: anti-vazamento do som do PC, IA forte, atenuação do Windows e "abaixar os outros sons"
    readonly ToggleSwitch _pcEcho = new(), _strongNs = new(), _winDuck = new(), _duckOthers = new();
    readonly ToggleSwitch _calm = new();   // v7.91: reduzir animações
    readonly ModernSlider _duckPct = new() { Minimum = 10, Maximum = 95, Step = 5 };
    bool _winDuckLoading;
    // notificações
    readonly ToggleSwitch _desktop = new(), _sound = new(), _flash = new(), _tray = new(), _autoStart = new();   // v7.42
    // v3.9: aparência
    readonly List<ThemeCard> _themeCards = new();
    string _theme = "red";

    // teste de microfone (usa o TRTC compartilhado)
    ITRTCCloud? _cloud;
    bool _testing;
    List<TXDeviceInfo> _mics = new(), _speakers = new();

    protected override bool CloseOnEscape => !_pttKey.Capturing;
    /// <summary>Enquanto grava o atalho, Enter/Esc não acionam Salvar/fechar.</summary>
    protected override bool ProcessDialogKey(Keys keyData) => _pttKey.Capturing || base.ProcessDialogKey(keyData);

    public SettingsDialog(bool inCall, string section = "voice") : base("Configurações de usuário", null, 820)
    {
        _inCall = inCall;
        Result = AppSettings.Current.Clone();
        Body.Padding = new Padding(0);
        Body.Controls.Add(_pages);
        Body.Controls.Add(_nav);

        AddSection("account", "Minha conta", BuildAccount());
        AddSection("voice", "Voz e vídeo", BuildVoice());
        AddSection("notify", "Notificações", BuildNotifications());
        AddSection("messages", "Mensagens", BuildMessages());   // v5.5
        AddSection("look", "Aparência", BuildAppearance());
        AddSection("diag", "Diagnóstico", BuildDiagnostics());   // v5.6
        var hint = new Label { Text = "As configurações ficam salvas neste computador.", Font = ModernTheme.F(8.5f), ForeColor = ModernTheme.Muted, Dock = DockStyle.Bottom, Height = 40, BackColor = Color.Transparent };
        _nav.Controls.Add(hint);

        AddFooterButton("Salvar", ButtonKind.Primary, DialogResult.OK);
        AddFooterButton("Cancelar", ButtonKind.Link, DialogResult.Cancel);
        CancelButton = null;    // Esc é tratado pelo modal (e pelo gravador de atalho)
        SetBodyHeight(540);
        ShowSection(_sections.ContainsKey(section) ? section : "voice");

        LoadValues();
        FormClosing += (_, e) => { StopTest(); if (DialogResult == DialogResult.OK || DialogResult == DialogResult.Retry) Collect(); };
        FormClosed += (_, _) => ReleaseCloud();
    }

    internal static ComboBox Combo() => new ModernCombo { Width = 270 };   // v5.9.1: select no tema do app

    // ── navegação ──────────────────────────────────────────────
    void AddSection(string key, string title, Panel page)
    {
        var item = new NavItem(title) { Dock = DockStyle.Top };
        item.Click += (_, _) => ShowSection(key);
        _nav.Controls.Add(item);
        _nav.Controls.SetChildIndex(item, 0);
        page.Dock = DockStyle.Fill; page.Visible = false;
        _pages.Controls.Add(page);
        _sections[key] = (item, page);
        if (_sections.Count == 1)
        {
            var cap = new Label { Text = "CONFIGURAÇÕES DE USUÁRIO", Font = ModernTheme.Bold(7.75f), ForeColor = ModernTheme.Muted, Dock = DockStyle.Top, Height = 26, Padding = new Padding(8, 6, 0, 0), BackColor = Color.Transparent };
            _nav.Controls.Add(cap); _nav.Controls.SetChildIndex(cap, _nav.Controls.Count - 1);
        }
    }

    void ShowSection(string key)
    {
        foreach (var (k, v) in _sections) { v.Item.Selected = k == key; v.Page.Visible = k == key; }
        if (key != "voice") StopTest();
    }

    static Panel Page(string title)
    {
        var p = new Panel { AutoScroll = true, BackColor = ModernTheme.Bg, Padding = new Padding(28, 18, 28, 24) };
        DarkWindow.DarkScroll(p);
        p.Controls.Add(new Label { Text = title, Font = ModernTheme.Bold(14f), ForeColor = ModernTheme.Text, AutoSize = false, Bounds = new Rectangle(28, 16, 520, 30), BackColor = Color.Transparent });
        return p;
    }

    static Label Cap(Panel p, string text, int x, int y) { var c = ModernTheme.Caption(text); c.Location = new Point(x, y); p.Controls.Add(c); return c; }

    static Label Note(Panel p, string text, int x, int y, int w, int h = 20)
    {
        var l = new Label { Text = text, Font = ModernTheme.F(9.5f), ForeColor = ModernTheme.Muted, AutoSize = false, Bounds = new Rectangle(x, y, w, h), BackColor = Color.Transparent };
        p.Controls.Add(l); return l;
    }

    static void Separator(Panel p, int y, int w)
    {
        var line = new Panel { Bounds = new Rectangle(28, y, w, 1), BackColor = ModernTheme.Separator };
        p.Controls.Add(line);
    }

    /// <summary>Linha com título, descrição e interruptor à direita.</summary>
    static int ToggleRow(Panel p, ToggleSwitch t, string title, string description, int y, int w)
    {
        p.Controls.Add(new Label { Text = title, Font = ModernTheme.Semibold(10.5f), ForeColor = ModernTheme.Text, AutoSize = false, Bounds = new Rectangle(28, y, w - 70, 22), BackColor = Color.Transparent });
        p.Controls.Add(new Label { Text = description, Font = ModernTheme.F(9.5f), ForeColor = ModernTheme.Muted, AutoSize = false, Bounds = new Rectangle(28, y + 24, w - 70, 36), BackColor = Color.Transparent });
        t.Location = new Point(28 + w - t.Width, y + 4);
        p.Controls.Add(t);
        return y + 72;
    }

    // ── Minha conta ────────────────────────────────────────────
    Panel BuildAccount()
    {
        var p = Page("Minha conta");
        Note(p, $"Conectado como @{ClientSession.Username}", 28, 60, 540);   // v5.8.1: sem o endereço do site
        Note(p, "Nome de exibição, bio, avatar e status ficam no seu perfil.", 28, 92, 540);
        void action(ModernButton b, string what) { b.Click += (_, _) => { AccountAction = what; DialogResult = DialogResult.Retry; Close(); }; p.Controls.Add(b); }
        action(new ModernButton("Editar perfil", ButtonKind.Primary) { Location = new Point(28, 126), Height = 34, Width = 140 }, "profile");

        // v5.8: e-mail da conta (obrigatório para contas novas; contas antigas podem colocar aqui)
        int y = 178;
        Separator(p, y, 560);
        Cap(p, "E-mail", 28, y + 10);
        var email = new Label { Text = "carregando...", Font = ModernTheme.F(10.5f), ForeColor = ModernTheme.Muted, BackColor = Color.Transparent, Bounds = new Rectangle(28, y + 36, 360, 24), AutoEllipsis = true };
        var change = new ModernButton("Adicionar e-mail", ButtonKind.Secondary) { Location = new Point(400, y + 30), Height = 32, Width = 170, Enabled = false };
        p.Controls.Add(email); p.Controls.Add(change);
        string current = "";
        async Task LoadEmail()
        {
            try
            {
                current = (await new ApiClient().Account()).Email ?? "";
                if (email.IsDisposed) return;
                email.Text = current.Length > 0 ? current : "Nenhum e-mail cadastrado — adicione para recuperar a conta se esquecer a senha.";
                email.ForeColor = current.Length > 0 ? ModernTheme.Text : ModernTheme.Yellow;
                change.Text = current.Length > 0 ? "Trocar e-mail" : "Adicionar e-mail";
                change.Enabled = true;
            }
            catch (Exception ex) { if (!email.IsDisposed) { email.Text = "Não foi possível carregar: " + ex.Message; change.Enabled = true; } }
        }
        change.Click += async (_, _) =>
        {
            using var d = new EmailDialog(current);
            if (d.ShowModal(this) == DialogResult.OK) await LoadEmail();
        };
        _ = LoadEmail();
        y += 82;

        // v3.5: segurança da conta
        Separator(p, y, 560);
        Cap(p, "Senha e sessões", 28, y + 10);
        action(new ModernButton("Alterar senha", ButtonKind.Primary) { Location = new Point(28, y + 38), Height = 34, Width = 140 }, "password");
        action(new ModernButton("Sair", ButtonKind.Secondary) { Location = new Point(176, y + 38), Height = 34, Width = 90 }, "logout");
        action(new ModernButton("Sair de todos os dispositivos", ButtonKind.Secondary) { Location = new Point(274, y + 38), Height = 34, Width = 230 }, "logoutAll");
        action(new ModernButton("Sessões ativas", ButtonKind.Secondary) { Location = new Point(28, y + 80), Height = 34, Width = 160 }, "sessions");   // v6.2
        Note(p, "Trocar a senha ou \"Sair de todos\" encerra a conta em todos os computadores onde ela estiver aberta. Em \"Sessões ativas\" você vê onde ela está conectada e encerra uma por uma.", 28, y + 120, 560, 36);
        y += 164;
        // v6.2: LGPD — baixar os dados e excluir a conta
        Separator(p, y, 560);
        Cap(p, "Seus dados (LGPD)", 28, y + 10);
        Note(p, "Baixe um arquivo com tudo o que o VYRON guarda sobre você, ou exclua a conta (apaga os dados pessoais e tira você dos servidores).", 28, y + 34, 560, 36);
        action(new ModernButton("Baixar os meus dados", ButtonKind.Secondary) { Location = new Point(28, y + 74), Height = 34, Width = 190 }, "mydata");
        action(new ModernButton("Excluir a conta", ButtonKind.Danger) { Location = new Point(226, y + 74), Height = 34, Width = 160 }, "deleteAccount");
        y += 126;
        Separator(p, y, 560);
        Cap(p, "Desativar conta", 28, y + 10);
        Note(p, "Ninguém mais consegue entrar nesta conta (nem você). Servidores dos quais você é dono precisam ser excluídos antes.", 28, y + 34, 560, 36);
        action(new ModernButton("Desativar conta", ButtonKind.Danger) { Location = new Point(28, y + 74), Height = 34, Width = 160 }, "deactivate");
        y += 126;

        Separator(p, y, 560);
        Note(p, $"Versão do app: {AppUpdater.CurrentVersion}", 28, y + 12, 540);
        var upd = new ModernButton("Procurar atualizações", ButtonKind.Secondary) { Location = new Point(28, y + 38), Height = 34, Width = 190 };
        upd.ClickBusy(() => AppUpdater.CheckAsync(this, userAsked: true), "Procurando...");   // v5.9.1: spinner e sem clique duplo
        p.Controls.Add(upd);
        // v5.9: ajuda e termos (abrem no navegador)
        void site(string text, string path, int left)
        {
            var b = new ModernButton(text, ButtonKind.Secondary) { Location = new Point(left, y + 38), Height = 34, Width = 160 };
            b.Click += (_, _) => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ServerConfig.Url.TrimEnd('/') + path) { UseShellExecute = true }); } catch { } };
            p.Controls.Add(b);
        }
        site("Central de ajuda", "/ajuda/", 226);
        site("Termos de uso", "/termos/", 394);
        p.AutoScroll = true;
        return p;
    }

    /// <summary>v5.8: colocar/trocar o e-mail da conta (pede a senha).</summary>
    internal sealed class EmailDialog : ModernModal
    {
        readonly InputBox _email = new("nome@exemplo.com");
        readonly InputBox _pass = new(password: true);
        readonly Label _err = new() { ForeColor = ModernTheme.Red, BackColor = Color.Transparent, AutoEllipsis = true };

        public EmailDialog(string current) : base(current.Length > 0 ? "Trocar e-mail" : "Adicionar e-mail", "Usado para recuperar a sua conta.", 460)
        {
            var c1 = ModernTheme.Caption("E-mail"); c1.Location = new Point(16, 0);
            _email.SetBounds(16, 24, Width - 32, 40); _email.Text = current; _email.Box.MaxLength = 254;
            var c2 = ModernTheme.Caption("Sua senha (para confirmar)"); c2.Location = new Point(16, 76);
            _pass.SetBounds(16, 100, Width - 32, 40); _pass.Box.MaxLength = 72;
            _err.SetBounds(16, 148, Width - 32, 22); _err.Font = ModernTheme.F(9.5f);
            Body.Controls.AddRange(new Control[] { c1, _email, c2, _pass, _err });
            var save = AddFooterButton("Salvar", ButtonKind.Primary, DialogResult.None);
            AddFooterButton("Cancelar", ButtonKind.Link, DialogResult.Cancel);
            SetBodyHeight(172);
            Shown += (_, _) => _email.Box.Focus();
            save.Click += async (_, _) =>
            {
                _err.Text = "";
                var e = _email.Text.Trim();
                if (!System.Text.RegularExpressions.Regex.IsMatch(e, @"^[^\s@]+@[^\s@]+\.[^\s@]+$")) { _err.Text = "Esse e-mail não parece válido."; _email.Error = true; return; }
                if (_pass.Text.Length == 0) { _err.Text = "Digite a sua senha."; _pass.Error = true; return; }
                if (save.Busy) return;
                save.BusyText = "Salvando..."; save.Busy = true;
                try { await new ApiClient().ChangeEmail(e, _pass.Text); DialogResult = DialogResult.OK; Close(); }
                catch (Exception ex) { _err.Text = ex.Message; }
                finally { if (!save.IsDisposed) save.Busy = false; }
            };
        }
    }

    // ── Voz e vídeo ────────────────────────────────────────────
    Panel BuildVoice()
    {
        var p = Page("Voz e vídeo");
        int w = 560, col2 = 28 + 290;
        Cap(p, "Dispositivo de entrada", 28, 52); _mic.Location = new Point(28, 78); p.Controls.Add(_mic);
        Cap(p, "Dispositivo de saída", col2, 52); _speaker.Location = new Point(col2, 78); p.Controls.Add(_speaker);
        Cap(p, "Volume de entrada", 28, 116); _inVol.SetBounds(28, 142, 270, 28); p.Controls.Add(_inVol);
        Cap(p, "Volume de saída", col2, 116); _outVol.SetBounds(col2, 142, 270, 28); p.Controls.Add(_outVol);
        _inVol.Format = v => $"{v}%"; _outVol.Format = v => $"{v}%";

        Cap(p, "Teste de microfone", 28, 184);
        Note(p, _inCall ? "Saia da sala de voz para testar o microfone. Na sala, o anel verde no seu bloco mostra quando você está falando."
                        : "Está com problemas no microfone? Comece um teste e fale algo — sua voz volta para você.", 28, 208, w, 36);
        _test.Location = new Point(28, 248); _test.Enabled = !_inCall; p.Controls.Add(_test);
        _meter.SetBounds(192, 256, w - 164, 16); p.Controls.Add(_meter);
        _test.Click += (_, _) => { if (_testing) StopTest(); else StartTest(); };
        _mic.SelectedIndexChanged += (_, _) => { if (_testing) ApplyDevice(TXMediaDeviceType.TXMediaDeviceTypeMic, _mic, _mics); };
        _speaker.SelectedIndexChanged += (_, _) => { if (_testing) ApplyDevice(TXMediaDeviceType.TXMediaDeviceTypeSpeaker, _speaker, _speakers); };

        Separator(p, 298, w);
        Cap(p, "Modo de entrada", 28, 308);
        _vad.SetBounds(28, 334, w, 52); _ptt.SetBounds(28, 392, w, 52);
        p.Controls.Add(_vad); p.Controls.Add(_ptt);
        _vad.Click += (_, _) => SetMode(false);
        _ptt.Click += (_, _) => SetMode(true);

        _pttBox.SetBounds(28, 452, w, 84);
        var c1 = ModernTheme.Caption("Atalho"); c1.Location = new Point(0, 0); _pttBox.Controls.Add(c1);
        _pttKey.SetBounds(0, 26, 260, 36); _pttBox.Controls.Add(_pttKey);
        var c2 = ModernTheme.Caption("Atraso para soltar"); c2.Location = new Point(290, 0); _pttBox.Controls.Add(c2);
        _release.SetBounds(290, 30, 270, 28); _release.Format = v => $"{v} ms"; _pttBox.Controls.Add(_release);
        p.Controls.Add(_pttBox);

        Separator(p, 548, w);
        Cap(p, "Processamento de voz", 28, 558);
        int y = 588;
        y = ToggleRow(p, _ns, "Supressão de ruído", "Remove ruídos de fundo constantes (ventilador, teclado, ar-condicionado).", y, w);
        y = ToggleRow(p, _ai, "Supressão de ruído com IA (RNNoise)", "Remove teclado, cliques, cachorro latindo e barulho da rua mantendo só a voz. Roda no seu computador (salas de áudio e DMs).", y, w);
        y = ToggleRow(p, _aec, "Cancelamento de eco", "Evita que o som dos seus alto-falantes volte pelo microfone.", y, w);
        y = ToggleRow(p, _agc, "Controle automático de ganho", "Ajusta o volume do microfone para você não ficar baixo nem estourado.", y, w);
        // v7.37: item 7 — vazamento do som do PC (cabo do fone/crosstalk ou alto-falante) e IA forte
        y = ToggleRow(p, _pcEcho, "Tirar do microfone o som do PC (anti-vazamento)",
            ProcessLoopbackCapture.IsSupported ? "Usa o que está tocando no PC (jogo, música, vídeo) como referência e remove esse som do seu microfone — resolve o vazamento pelo cabo do fone. Salas do servidor VYRON."
                                               : "Precisa do Windows 10 versão 2004 ou mais novo.", y, w);
        y = ToggleRow(p, _strongNs, "Supressão de ruído forte (DeepFilterNet)",
            WebVendor.HasDeepFilter || Vyron.NativeVoice.VyronCore.Available   // v7.92: embutida na voz nativa
                ? "IA mais forte que o RNNoise: separa a voz de música e de jogo. Usa mais processador (~6% de um núcleo) e soma ~20 ms à sua voz — em PC simples, deixe desligado."
                  + (WebVendor.HasDeepFilter ? "" : " Vale nas salas com a voz nativa.")
                : "Ainda não instalada neste servidor (o RNNoise continua valendo). Veja o LEIA-ME de tools/deepfilternet.", y, w);
        if (!WebVendor.HasDeepFilter && !Vyron.NativeVoice.VyronCore.Available) _strongNs.Enabled = false;
        if (MicDevices.NvidiaBroadcast() is string nv)
        { Note(p, "💚 NVIDIA Broadcast encontrado: escolha \"" + nv + "\" como microfone acima para usar a IA da sua placa RTX.", 28, y, w, 36); y += 42; }

        // v7.37: item 5 — o Windows abaixando o som do resto do PC nas chamadas
        Separator(p, y, w); y += 10;
        Cap(p, "Som dos outros programas nas chamadas", 28, y); y += 30;
        y = ToggleRow(p, _winDuck, "Não deixar o Windows abaixar o som dos outros programas",
            "O Windows reduz em 80% o jogo, a música e os vídeos quando percebe uma chamada (Painel de som › Comunicações). Ligado: \"Não fazer nada\" e o VYRON pede ao Windows para a sala não disparar isso (o microfone da sala é reaberto na hora). Se ainda abaixar, escolha \"Não fazer nada\" no painel de som — por lá vale na hora.", y, w);
        // v7.93: o painel de som do Windows na aba Comunicações (por ele a mudança vale na hora; gravada por programa, às vezes só depois de reiniciar)
        var soundPanel = new ModernButton("Abrir o painel de som (Comunicações)", ButtonKind.Secondary) { Location = new Point(28, y), Height = 30, Width = 280 };
        soundPanel.Click += (_, _) => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("rundll32.exe", "shell32.dll,Control_RunDLL mmsys.cpl,,3") { UseShellExecute = false }); } catch { } };
        p.Controls.Add(soundPanel); y += 42;
        y = ToggleRow(p, _duckOthers, "Abaixar os outros sons quando alguém falar",
            "Do VYRON: só enquanto alguém da sala fala, e volta sozinho. Bom para ouvir a call por cima do jogo.", y, w);
        Cap(p, "Quanto abaixar", 28, y); y += 26;
        _duckPct.SetBounds(28, y, w - 130, 28); _duckPct.Format = v => $"{v}%"; p.Controls.Add(_duckPct);
        // v7.93: testar na hora — abaixa os outros programas por 2 s com a intensidade escolhida e devolve
        var duckTest = new ModernButton("Testar", ButtonKind.Secondary) { Location = new Point(28 + w - 116, y - 2), Height = 30, Width = 116 };
        duckTest.Click += (_, _) => OtherAppsDucker.Test(_duckPct.Value);
        p.Controls.Add(duckTest); y += 40;
        _duckOthers.CheckedChanged += (_, _) => _duckPct.Enabled = _duckOthers.Checked;
        _winDuck.CheckedChanged += (_, _) =>
        {
            if (_winDuckLoading) return;
            if (!AudioDucking.SetWindowsDucking(_winDuck.Checked)) { _winDuckLoading = true; _winDuck.Checked = !AudioDucking.WindowsDucks; _winDuckLoading = false; }
        };

        // v4.2: o que toca no PC (jogo, música, vídeo) e vaza do alto-falante para o microfone
        Separator(p, y, w); y += 10;
        Cap(p, "Sons de fundo", 28, y); y += 30;
        y = ToggleRow(p, _gate, "Cortar sons de fundo quando você não está falando",
            "O microfone só transmite quando o som passa do limite. O som do jogo, da música ou do vídeo que vaza do alto-falante não chega aos outros enquanto você está calado.", y, w);
        y = ToggleRow(p, _gateAuto, "Ajustar a sensibilidade automaticamente", "O VYRON mede o ruído do seu ambiente e escolhe o limite sozinho.", y, w);
        Cap(p, "Sensibilidade (limite manual)", 28, y); y += 26;
        _gateDb.SetBounds(28, y, w, 28); _gateDb.Format = v => $"{v - 100} dB"; p.Controls.Add(_gateDb); y += 40;
        Note(p, "Vale nas salas de voz e nas chamadas diretas (DM).", 28, y, w, 20); y += 28;
        _gate.CheckedChanged += (_, _) => UpdateGateUi();
        _gateAuto.CheckedChanged += (_, _) => UpdateGateUi();

        Separator(p, y, w); y += 10;
        Cap(p, "Compartilhamento de tela", 28, y); y += 30;
        y = ToggleRow(p, _nativeScreen, "Transmitir a tela pela placa de vídeo (recomendado)",
            "Nas salas do servidor VYRON: mais leve e fluido, e a qualidade se ajusta sozinha ao que o seu PC aguenta (sem precisar escolher). Desligado: usa o jeito antigo (navegador interno).", y, w);   // v6.55
        y = ToggleRow(p, _showCursor, "Mostrar o cursor do mouse na transmissão",
            "Quem assiste vê a setinha do mouse se mexendo na sua tela (transmissão pela placa de vídeo).", y, w);   // v6.57
        if (!Vyron.NativeShare.NativeScreenShare.Win11)   // v6.60: no Windows 11 a janela já sai sem a borda
            y = ToggleRow(p, _windowCrop, "Transmitir janela sem a borda amarela (Windows 10)",
                "Recorta a janela da imagem da tela inteira: some a borda amarela, mas o que ficar por cima da janela (outra janela, um aviso) também aparece na transmissão.", y, w);
        y = ToggleRow(p, _screenAudio, "Enviar o som do computador junto com a tela",
            "Quem assiste ouve o jogo ou o vídeo. As vozes da chamada ficam de fora (ninguém se ouve de volta).", y, w);
        y = ToggleRow(p, _lightScreen, "Transmitir mais leve (PC fraco)",
            "Sempre em 720p e 30 quadros/s, sem a camada extra. Mesmo desligado, o VYRON já começa leve sozinho quando percebe que o PC é mais simples, e diminui a resolução se travar.", y, w);   // v7.17
        // v6.58.1: sem "Qualidade da transmissão": a tela pela placa de vídeo escolhe sozinha (pelo plano e pelo PC)
        Note(p, "A qualidade é automática: vai até o limite do seu plano e baixa sozinha se o seu PC ou a internet não aguentar. Quem assiste com PC fraco recebe uma versão mais leve.", 28, y, w, 36); y += 46;

        // v7.17: economia com o VYRON minimizado ou atrás de um jogo
        Separator(p, y, w); y += 10;
        Cap(p, "Desempenho nos jogos", 28, y); y += 30;
        y = ToggleRow(p, _bgSaver, "Economizar quando o VYRON estiver minimizado ou atrás de um jogo",
            "Pausa a imagem das telas e câmeras que você não está vendo, as animações e o chat, e deixa o jogo com a prioridade. A voz continua igual — você fala e ouve normalmente. Tudo volta na hora quando você abre o VYRON.", y, w);

        // v5.2: privacidade nas chamadas de DM
        Separator(p, y, w); y += 10;
        Cap(p, "Privacidade", 28, y); y += 30;
        y = ToggleRow(p, _hideIp, "Ocultar meu IP nas chamadas de DM" + (PlanState.PlansOn && !PlanState.Current.HideIp ? "  💎" : ""), "A chamada passa pelo servidor da VYRON e o outro lado nunca vê o seu IP. Com quem não é seu amigo isso já acontece sempre, de graça.", y, w);   // v5.2
        // v6.3: recurso de plano — sem o plano, avisa ANTES de ligar (e oferece o Premium)
        _hideIp.CheckedChanged += (_, _) =>
        {
            if (_hideIpLoading || !_hideIp.Checked || !PlanState.PlansOn || PlanState.Current.HideIp) return;
            _hideIpLoading = true; _hideIp.Checked = false; _hideIpLoading = false;
            if (ModernDialog.Confirm(this, "Recurso Premium 💎",
                "Ocultar o seu IP em TODAS as chamadas de DM faz parte do plano Premium: a chamada passa pelo servidor do VYRON e a outra pessoa nunca vê o seu endereço.\n\n" +
                "Com quem NÃO é seu amigo, o seu IP já fica oculto de graça, sempre.", "Conhecer o Premium"))
            { AccountAction = "premium"; DialogResult = DialogResult.Retry; Close(); }
        };
        p.Controls.Add(new Panel { Bounds = new Rectangle(28, y, 10, 16), BackColor = ModernTheme.Bg }); // margem no fim da rolagem
        return p;
    }

    void UpdateGateUi() { _gateAuto.Enabled = _gate.Checked; _gateDb.Enabled = _gate.Checked && !_gateAuto.Checked; }

    void SetMode(bool ptt)
    {
        _vad.Checked = !ptt; _ptt.Checked = ptt;
        _pttBox.Visible = true;
        _pttKey.Enabled = ptt; _release.Enabled = ptt;
        _pttBox.Invalidate(true);
    }

    // ── Notificações ───────────────────────────────────────────
    Panel BuildNotifications()
    {
        var p = Page("Notificações");
        int w = 560, y = 60;
        y = ToggleRow(p, _desktop, "Notificações na área de trabalho", "Aviso do Windows quando alguém menciona você, responde a você ou envia uma mensagem direta.", y, w);
        y = ToggleRow(p, _sound, "Som de notificação", "Toca um som curto para menções e mensagens diretas.", y, w);
        y = ToggleRow(p, _flash, "Piscar na barra de tarefas", "O botão do VYRON pisca e mostra o número de menções não lidas.", y, w);
        y = ToggleRow(p, _tray, "Fechar minimiza para a bandeja", "O X esconde a janela e o app continua recebendo mensagens e chamadas. Para sair, use o ícone da bandeja.", y, w);
        if (!AppPaths.Packaged) y = ToggleRow(p, _autoStart, "Abrir junto com o Windows (na bandeja)", "O VYRON abre escondido quando você liga o computador, para tocar nas chamadas e avisar de mensagens.", y, w);   // v7.42
        else
        {
            var st = new ModernButton("Abrir com o Windows…", ButtonKind.Secondary) { Location = new Point(28, y + 4), Height = 32, Width = 190 };
            st.Click += (_, _) => AutoStart.OpenWindowsStartupSettings();
            p.Controls.Add(st);
            Note(p, "O VYRON da Microsoft Store abre com o Windows (na bandeja) — ligue/desligue em Configurações do Windows › Apps › Inicialização.", 228, y + 2, w - 200, 40);
            y += 48;
        }
        y = ToggleRow(p, _roomSounds, "Sons de entrada e saída nas salas", "Toca um som quando alguém entra ou sai da sua sala de voz, e quando você conecta ou desconecta.", y, w);   // v5.3
        y = ToggleRow(p, _game, "Mostrar o jogo que estou jogando", "Aparece o ícone e o nome do jogo ao lado do seu nome nas salas, na lista de membros e para os seus amigos.", y, w);   // v5.1
        var test = new ModernButton("Testar som", ButtonKind.Secondary) { Location = new Point(28, y + 4), Height = 32, Width = 120 };
        test.Click += (_, _) => NotifySound.Play();
        p.Controls.Add(test);
        Note(p, "No status \"Não perturbe\" nenhuma notificação aparece nem toca.", 28, y + 48, w);
        return p;
    }

    // ── v5.5: mensagens temporárias ───────────────────────────
    Panel BuildMessages()
    {
        var p = Page("Mensagens");
        Cap(p, "Mensagens temporárias", 28, 56);
        Note(p, "As mensagens (e arquivos) que você enviar somem sozinhas para todo mundo depois do tempo escolhido. Vale para o que você mandar daqui pra frente; as antigas continuam.", 28, 82, 560, 40);
        Cap(p, "Canais de texto dos servidores", 28, 134);
        _expChannels.SetBounds(28, 160, 260, 30); p.Controls.Add(_expChannels);
        Cap(p, "Conversas privadas (DM)", 28, 206);
        _expDms.SetBounds(28, 232, 260, 30); p.Controls.Add(_expDms);
        foreach (var (_, label) in Expiries) { _expChannels.Items.Add(label); _expDms.Items.Add(label); }
        Note(p, "Mensagens temporárias aparecem com uma ampulheta; passe o mouse nela para ver quando somem.", 28, 280, 560, 20);
        return p;
    }

    // ── v5.6: Diagnóstico (relatórios de erro e logs) ─────────
    Panel BuildDiagnostics()
    {
        var p = Page("Diagnóstico");
        int w = 560, y = 60;
        y = ToggleRow(p, _reports, "Enviar relatórios de erro automaticamente",
            "Quando algo dá errado, o VYRON manda para o servidor o erro, a versão do app e o que estava acontecendo (ex.: \"entrando na sala de voz\"). Nenhuma mensagem, arquivo ou áudio vai junto.", y, w);
        Cap(p, "Logs deste computador", 28, y); y += 26;
        Note(p, "O VYRON guarda um registro por dia dos últimos 7 dias. Se algo deu errado, envie um relatório logo depois: ajuda muito a achar a causa.", 28, y, w, 36); y += 42;
        var open = new ModernButton("Abrir pasta de logs", ButtonKind.Secondary) { Location = new Point(28, y), Height = 34, Width = 170 };
        open.Click += (_, _) =>
        {
            try { System.IO.Directory.CreateDirectory(ErrorReporter.LogDir); System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + ErrorReporter.LogDir + "\"") { UseShellExecute = true }); }
            catch (Exception ex) { ModernDialog.ShowError(this, "Logs", ex.Message); }
        };
        var send = new ModernButton("Enviar relatório agora", ButtonKind.Primary) { Location = new Point(206, y), Height = 34, Width = 190 };
        send.Click += async (_, _) =>
        {
            var note = ModernPromptDialog.Show(this, "Enviar relatório", "O que aconteceu? (opcional)", "Descreva rapidinho", null, "Vai o rastro das últimas ações e o log de hoje — sem mensagens nem áudio.");
            if (note == null && !ModernDialog.Confirm(this, "Enviar relatório", "Enviar o relatório sem descrição?", "Enviar")) return;
            bool ok = await send.RunBusy(() => ErrorReporter.SendManualAsync(note ?? ""), "Enviando...");
            if (IsDisposed) return;
            if (ok) ModernDialog.ShowInfo(this, "Relatório enviado", "Obrigado! O relatório chegou ao servidor VYRON.");
            else ModernDialog.ShowError(this, "Relatório", "Não foi possível enviar agora (sem conexão com o servidor). Ele não se perde: tente de novo mais tarde ou mande os arquivos da pasta de logs.");
        };
        p.Controls.Add(open); p.Controls.Add(send); y += 54;

        // v6.12: o que está pesando no PC (app e cada parte do navegador embutido)
        Separator(p, y, w); y += 10;
        Cap(p, "Desempenho e conexão", 28, y); y += 26;
        // v7.80: o uso do processador e da memória ("Ver o que está pesando") é só para o admin do site
        bool staff = ChatHomeForm.StaffView;
        Note(p, staff ? "Mostra quanto processador e memória cada parte do VYRON está usando agora, e testa cada etapa da conexão até o servidor (DNS, IPv4/IPv6, antivírus, voz)."
                      : "Testa cada etapa da conexão até o servidor (DNS, IPv4/IPv6, antivírus, voz).", 28, y, w, 36); y += 42;
        int nx = 28;
        if (staff)
        {
            var perf = new ModernButton("Ver o que está pesando", ButtonKind.Secondary) { Location = new Point(28, y), Height = 34, Width = 210 };
            perf.Click += (_, _) => { using var d = new PerformanceDialog(); d.ShowModal(this); };
            p.Controls.Add(perf); nx = 246;
        }
        var net = new ModernButton("Testar conexão", ButtonKind.Secondary) { Location = new Point(nx, y), Height = 34, Width = 160 };   // v6.13
        net.Click += (_, _) => { using var d = new ConnectionTestDialog(); d.ShowModal(this); };
        p.Controls.Add(net); y += 54;

        Separator(p, y, w); y += 10;
        Cap(p, "Servidor VYRON (administrador)", 28, y); y += 26;
        Note(p, "Erros de todos os apps, das páginas de voz e do servidor, agrupados, com o estado do servidor (salas, pessoas online). Só o administrador do servidor consegue abrir.", 28, y, w, 36); y += 42;
        var view = new ModernButton("Ver erros do servidor", ButtonKind.Secondary) { Location = new Point(28, y), Height = 34, Width = 190 };
        view.Click += (_, _) => { using var d = new DiagnosticsDialog(); d.ShowModal(this); };
        p.Controls.Add(view);
        return p;
    }

    // ── v3.9: Aparência (temas VYRON) ──────────────────────────
    Panel BuildAppearance()
    {
        var p = Page("Aparência");
        Cap(p, "Tema", 28, 56);
        Note(p, "Abismo, Recife e Superfície mudam o VYRON inteiro (cores e a fonte Outfit). Os clássicos mudam só a cor de destaque.", 28, 80, 560, 20);   // v7.03
        const int cw = 176, ch = 132, gap = 12;
        for (int i = 0; i < ModernTheme.Themes.Length; i++)
        {
            var t = ModernTheme.Themes[i];
            var card = new ThemeCard(t) { Bounds = new Rectangle(28 + (i % 3) * (cw + gap), 112 + (i / 3) * (ch + gap), cw, ch) };
            card.Click += (_, _) => SelectTheme(t.Id);
            _themeCards.Add(card); p.Controls.Add(card);
        }
        int ny = 112 + (ModernTheme.Themes.Length + 2) / 3 * (ch + gap) + 8;   // v7.03: 3 linhas de temas
        Note(p, ModernTheme.PremiumActive ? "Seu visual personalizado (💎) está ativo e fica por cima destas cores. Para usá-las de novo, escolha \"Voltar ao padrão\" no editor abaixo."
            : "O novo tema é aplicado quando o VYRON reinicia (você escolhe reiniciar ao salvar).", 28, ny, 560, ModernTheme.PremiumActive ? 36 : 20);
        // v6.1: visual Premium — troca todas as cores e a fonte, no app e na web
        ny += ModernTheme.PremiumActive ? 48 : 32;
        Separator(p, ny, 560); ny += 12;
        Cap(p, "💎 Visual personalizado", 28, ny); ny += 26;
        Note(p, "Mude o VYRON por completo: fundo, colunas, texto, destaque, links e a fonte — com temas prontos (escuros e claros) e prévia ao vivo. Fica salvo na sua conta e vale no app e na web. É do Premium.", 28, ny, 560, 36); ny += 44;
        var edit = new ModernButton(ModernTheme.PremiumActive ? "Editar meu visual" : "Personalizar o visual", ButtonKind.Primary) { Location = new Point(28, ny), Height = 36, Width = 210 };
        edit.Click += (_, _) =>
        {
            using var d = new ThemeEditorDialog(new ApiClient());
            d.ShowModal(this);
            if (d.RestartWanted) { AccountAction = "theme"; DialogResult = DialogResult.Retry; Close(); }
        };
        p.Controls.Add(edit);
        // v7.91: reduzir animações (o que fica animando sem parar)
        ny += 52;
        Separator(p, ny, 560); ny += 16;
        ToggleRow(p, _calm, "Reduzir animações", "Tudo para: GIFs (fotos, ícones, emojis, figurinhas), nomes com efeito de cor, efeitos de entrada, transições e o círculo de carregando. Vale na hora. Menos processador. Liga sozinho se o Windows estiver com as animações desligadas.", ny, 560);
        return p;
    }

    void SelectTheme(string id)
    {
        _theme = id;
        foreach (var c in _themeCards) c.Selected = c.Theme.Id == id;
    }

    // ── valores ────────────────────────────────────────────────
    void LoadValues()
    {
        var s = Result;
        LoadDevices();
        _inVol.Value = s.InputVolume; _outVol.Value = s.OutputVolume; _release.Value = s.PushToTalkReleaseMs;
        _pttKey.Key = s.PushToTalkKey;
        SetMode(s.PushToTalk);
        _ns.Checked = s.NoiseSuppression; _aec.Checked = s.EchoCancellation; _agc.Checked = s.AutoGain; _ai.Checked = s.AiNoiseSuppression; _hideIpLoading = true; _hideIp.Checked = PrivacyState.HideIp; _hideIpLoading = false;   // v6.3: vem da conta
        _pcEcho.Checked = s.PcEchoCancel && ProcessLoopbackCapture.IsSupported; _strongNs.Checked = s.StrongNoiseSuppression && (WebVendor.HasDeepFilter || Vyron.NativeVoice.VyronCore.Available);   // v7.37
        _winDuckLoading = true; _winDuck.Checked = !AudioDucking.WindowsDucks; _winDuckLoading = false;
        _duckOthers.Checked = s.DuckOthers; _duckPct.Value = Math.Clamp(s.DuckOthersPct, 10, 95); _duckPct.Enabled = s.DuckOthers;
        _gate.Checked = s.NoiseGate; _gateAuto.Checked = s.NoiseGateAuto; _gateDb.Value = s.NoiseGateDb + 100; _screenAudio.Checked = s.ShareScreenAudio; _nativeScreen.Checked = s.ScreenEngine != "browser"; _showCursor.Checked = s.ScreenShowCursor; _windowCrop.Checked = s.ScreenWindowCrop; _lightScreen.Checked = s.ScreenLight; _bgSaver.Checked = s.BackgroundSaver;
        UpdateGateUi();
        _reports.Checked = s.SendErrorReports;   // v5.6
        _desktop.Checked = s.DesktopNotifications; _sound.Checked = s.NotificationSound; _flash.Checked = s.TaskbarFlash; _tray.Checked = s.CloseToTray; _autoStart.Checked = s.StartWithWindows; _game.Checked = s.ShowGameActivity; _roomSounds.Checked = s.VoiceRoomSounds;
        SelectTheme(ModernTheme.ThemeOf(s.Theme).Id);
        _calm.Checked = s.ReduceMotion;   // v7.91
        _expChannels.SelectedIndex = Math.Max(0, Array.FindIndex(Expiries, e => e.Minutes == s.ExpireChannelMinutes));
        _expDms.SelectedIndex = Math.Max(0, Array.FindIndex(Expiries, e => e.Minutes == s.ExpireDmMinutes));
    }

    void Collect()
    {
        var s = Result;
        s.MicDevice = SelectedId(_mic, _mics); s.SpeakerDevice = SelectedId(_speaker, _speakers);
        s.InputVolume = _inVol.Value; s.OutputVolume = _outVol.Value;
        s.PushToTalk = _ptt.Checked; s.PushToTalkKey = _pttKey.Key; s.PushToTalkReleaseMs = _release.Value;
        s.NoiseSuppression = _ns.Checked; s.EchoCancellation = _aec.Checked; s.AutoGain = _agc.Checked; s.AiNoiseSuppression = _ai.Checked; s.HideIpAlways = _hideIp.Checked;
        s.PcEchoCancel = _pcEcho.Checked; s.StrongNoiseSuppression = _strongNs.Checked; s.DuckOthers = _duckOthers.Checked; s.DuckOthersPct = _duckPct.Value; s.DuckingAsked = true;   // v7.37
        s.WindowsDuckingBefore = AppSettings.Current.WindowsDuckingBefore; s.WindowsDuckingWrittenUtc = AppSettings.Current.WindowsDuckingWrittenUtc;   // v7.93   // v7.92: guardado ao mexer na opção do Windows com esta janela aberta (a cópia de quando abriu não tem)
        s.NoiseGate = _gate.Checked; s.NoiseGateAuto = _gateAuto.Checked; s.NoiseGateDb = _gateDb.Value - 100; s.ShareScreenAudio = _screenAudio.Checked; s.ScreenEngine = _nativeScreen.Checked ? "" : "browser"; s.ScreenShowCursor = _showCursor.Checked; s.ScreenWindowCrop = _windowCrop.Checked; s.ScreenLight = _lightScreen.Checked; s.BackgroundSaver = _bgSaver.Checked;
        s.ExpireChannelMinutes = Expiries[Math.Max(0, _expChannels.SelectedIndex)].Minutes; s.ExpireDmMinutes = Expiries[Math.Max(0, _expDms.SelectedIndex)].Minutes;   // v5.5
        s.DesktopNotifications = _desktop.Checked; s.NotificationSound = _sound.Checked; s.TaskbarFlash = _flash.Checked; s.CloseToTray = _tray.Checked; s.StartWithWindows = _autoStart.Checked; s.ShowGameActivity = _game.Checked; s.VoiceRoomSounds = _roomSounds.Checked;
        s.Theme = _theme;
        s.ReduceMotion = _calm.Checked;   // v7.91
        s.SendErrorReports = _reports.Checked;   // v5.6
    }

    static string SelectedId(ComboBox c, List<TXDeviceInfo> list) => c.SelectedIndex > 0 && c.SelectedIndex - 1 < list.Count ? list[c.SelectedIndex - 1].devicePID ?? "" : "";

    ITRTCCloud? Cloud()
    {
        if (_cloud != null) return _cloud;
        _cloud = TrtcEngine.Cloud;   // v3.8: instância única do app (não é destruída aqui)
        return _cloud;
    }

    void LoadDevices()
    {
        void fill(ComboBox c, List<TXDeviceInfo> list, string current)
        {
            c.Items.Clear(); c.Items.Add("Padrão do Windows");
            foreach (var d in list) c.Items.Add(string.IsNullOrWhiteSpace(d.deviceName) ? d.devicePID : d.deviceName);
            var i = list.FindIndex(d => d.devicePID == current);
            c.SelectedIndex = i >= 0 ? i + 1 : 0;
        }
        try
        {
            var dm = Cloud()?.getDeviceManager();
            _mics = dm?.getDevicesList(TXMediaDeviceType.TXMediaDeviceTypeMic)?.ToList() ?? new();
            _speakers = dm?.getDevicesList(TXMediaDeviceType.TXMediaDeviceTypeSpeaker)?.ToList() ?? new();
        }
        catch { _mics = new(); _speakers = new(); }
        fill(_mic, _mics, Result.MicDevice);
        fill(_speaker, _speakers, Result.SpeakerDevice);
    }

    void ApplyDevice(TXMediaDeviceType type, ComboBox c, List<TXDeviceInfo> list)
    {
        var id = SelectedId(c, list);
        if (id.Length == 0) return;
        try { Cloud()?.getDeviceManager()?.setCurrentDevice(type, id); } catch { }
    }

    void StartTest()
    {
        if (_inCall || _testing) return;
        var cloud = Cloud();
        if (cloud == null) { ModernDialog.ShowError(this, "Teste de microfone", "Não foi possível iniciar o áudio (SDK do TRTC indisponível)."); return; }
        try
        {
            ApplyDevice(TXMediaDeviceType.TXMediaDeviceTypeMic, _mic, _mics);
            ApplyDevice(TXMediaDeviceType.TXMediaDeviceTypeSpeaker, _speaker, _speakers);
            TrtcCallback.MicTestVolume += OnTestVolume;
            cloud.getDeviceManager().startMicDeviceTest(100, true);
            _testing = true; _test.Text = "Parar teste"; _test.Kind = ButtonKind.Danger;
        }
        catch (Exception ex)
        {
            TrtcCallback.MicTestVolume -= OnTestVolume;
            ModernDialog.ShowError(this, "Teste de microfone", ex.Message);
        }
    }

    void StopTest()
    {
        if (!_testing) return;
        _testing = false;
        TrtcCallback.MicTestVolume -= OnTestVolume;
        try { _cloud?.getDeviceManager()?.stopMicDeviceTest(); } catch { }
        _test.Text = "Vamos verificar"; _test.Kind = ButtonKind.Primary;
        _meter.Level = 0;
    }

    void OnTestVolume(int volume)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(new Action(() => _meter.Level = volume)); } catch { }
    }

    void ReleaseCloud()
    {
        StopTest();
        _cloud = null;
    }
}

/// <summary>v3.9: cartão de tema (V na cor do tema, bolinha, nome e estilo), como na identidade VYRON.</summary>
internal sealed class ThemeCard : Control
{
    bool _selected, _hover;
    public ModernTheme.ThemeInfo Theme { get; }
    public bool Selected { get => _selected; set { _selected = value; Invalidate(); } }

    public ThemeCard(ModernTheme.ThemeInfo theme)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Theme = theme; Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(ModernTheme.BackOf(Parent));
        var r = new RectangleF(1, 1, Width - 3, Height - 3);
        var full = Theme.Full;   // v7.03: tema completo: o cartão mostra as cores dele
        ModernTheme.FillRound(g, full?.Rail ?? ModernTheme.Rail, r, 8);
        if (full != null) ModernTheme.FillRound(g, full.Panel, new RectangleF(10, Height - 58, Width - 21, 48), 6);
        // brilho suave da cor do tema
        using (var path = new GraphicsPath())
        {
            path.AddEllipse(Width / 2f - 70, -30, 140, 120);
            using var glow = new PathGradientBrush(path) { CenterColor = Color.FromArgb(_selected || _hover ? 70 : 40, Theme.Accent), SurroundColors = new[] { Color.FromArgb(0, Theme.Accent) } };
            g.FillPath(glow, path);
        }
        VyronLogo.DrawMark(g, new RectangleF(Width / 2f - 30, 14, 60, 56), Theme.Accent);
        using (var dot = new SolidBrush(Theme.Accent)) g.FillEllipse(dot, 12, Height - 42, 14, 14);
        ModernTheme.DrawText(g, Theme.Name, ModernTheme.Semibold(10f), new Rectangle(32, Height - 50, Width - 36, 18), full?.Text ?? ModernTheme.Text);
        ModernTheme.DrawText(g, Theme.Subtitle, ModernTheme.F(8.75f), new Rectangle(32, Height - 31, Width - 36, 18), full?.Muted ?? ModernTheme.Muted);
        if (_selected || _hover)
        {
            using var path = ModernTheme.RoundRect(r, 8);
            using var pen = new Pen(_selected ? Theme.Accent : ModernTheme.SecondaryHover, _selected ? 2f : 1f);
            g.DrawPath(pen, path);
        }
    }
}

/// <summary>Item da navegação lateral das configurações.</summary>
internal sealed class NavItem : Control
{
    bool _selected, _hover;
    public bool Selected { get => _selected; set { _selected = value; Invalidate(); } }
    /// <summary>v3.4: cor fixa do texto (ex.: vermelho em "Excluir servidor").</summary>
    public Color? TextColor { get; set; }

    public NavItem(string text)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Text = text; Height = 36; Cursor = Cursors.Hand; Margin = new Padding(0, 0, 0, 2);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(ModernTheme.Panel);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0, 2, Width - 1, Height - 5);
        if (_selected) ModernTheme.FillRound(g, ModernTheme.Selected, r, 4);
        else if (_hover) ModernTheme.FillRound(g, ModernTheme.Hover, r, 4);
        ModernTheme.DrawText(g, Text, ModernTheme.F(10.5f), new Rectangle(10, 2, Width - 14, Height - 5), TextColor ?? (_selected || _hover ? ModernTheme.Text : ModernTheme.Interactive));
    }
}

/// <summary>Controle deslizante (trilho azul + alça branca) como os de volume do Discord.</summary>
internal sealed class ModernSlider : Control
{
    int _value, _max = 100;
    bool _drag;
    public int Minimum { get; set; }
    public int Maximum { get => _max; set { _max = Math.Max(1, value); Invalidate(); } }
    public int Step { get; set; } = 1;
    public Func<int, string>? Format { get; set; }
    public event Action<int>? ValueChanged;
    public int Value
    {
        get => _value;
        set { var v = Math.Clamp(value, Minimum, Maximum); if (v == _value) return; _value = v; Invalidate(); ValueChanged?.Invoke(v); }
    }

    public ModernSlider()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Height = 28; Cursor = Cursors.Hand; TabStop = true;
    }

    const int LabelW = 62;
    Rectangle Track => new(6, Height / 2 - 4, Width - LabelW - 12, 8);

    void SetFrom(int x)
    {
        var t = Track;
        double f = Math.Clamp((x - t.X) / (double)Math.Max(1, t.Width), 0, 1);
        int v = Minimum + (int)Math.Round(f * (Maximum - Minimum));
        Value = (int)(Math.Round(v / (double)Step) * Step);
    }

    protected override void OnMouseDown(MouseEventArgs e) { if (!Enabled) return; _drag = true; Focus(); SetFrom(e.X); base.OnMouseDown(e); }
    protected override void OnMouseMove(MouseEventArgs e) { if (_drag) SetFrom(e.X); base.OnMouseMove(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _drag = false; base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Left) Value -= Step * 5; else if (e.KeyCode == Keys.Right) Value += Step * 5;
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var back = ModernTheme.BackOf(Parent);
        g.Clear(back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var t = Track;
        float f = (Value - Minimum) / (float)Math.Max(1, Maximum - Minimum);
        Color fill = Enabled ? ModernTheme.Accent : ModernTheme.Secondary, rail = ModernTheme.Secondary;
        ModernTheme.FillRound(g, rail, t, 4);
        ModernTheme.FillRound(g, fill, new RectangleF(t.X, t.Y, Math.Max(8, t.Width * f), t.Height), 4);
        float x = t.X + t.Width * f;
        var knob = new RectangleF(x - 5, 2, 10, Height - 5);
        ModernTheme.FillRound(g, Enabled ? Color.White : ModernTheme.Interactive, knob, 3);
        using (var pen = new Pen(Color.FromArgb(60, 0, 0, 0))) using (var path = ModernTheme.RoundRect(knob, 3)) g.DrawPath(pen, path);
        ModernTheme.DrawText(g, Format?.Invoke(Value) ?? Value.ToString(), ModernTheme.Semibold(9.5f), new Rectangle(Width - LabelW, 0, LabelW, Height),
            Enabled ? ModernTheme.TextNormal : ModernTheme.Muted, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }
}

/// <summary>Medidor de volume do microfone em segmentos (verde até 70%, amarelo depois).</summary>
internal sealed class LevelMeter : Control
{
    int _level;
    public int Level { get => _level; set { var v = Math.Clamp(value, 0, 100); if (v == _level) return; _level = v; Invalidate(); } }

    public LevelMeter()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Height = 16;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(ModernTheme.BackOf(Parent));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        const int seg = 4, gap = 3;
        int count = Math.Max(1, (Width + gap) / (seg + gap));
        int lit = (int)Math.Round(count * _level / 100.0);
        for (int i = 0; i < count; i++)
        {
            var c = i >= lit ? ModernTheme.Secondary : i < count * .7 ? ModernTheme.Green : ModernTheme.Yellow;
            ModernTheme.FillRound(g, c, new RectangleF(i * (seg + gap), 0, seg, Height - 1), 2);
        }
    }
}

/// <summary>Opção de rádio grande ("Detecção de voz" / "Pressionar para falar").</summary>
internal sealed class RadioRow : Control
{
    bool _checked, _hover;
    readonly string _description;
    public bool Checked { get => _checked; set { _checked = value; Invalidate(); } }

    public RadioRow(string title, string description)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Text = title; _description = description; Height = 52; Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(ModernTheme.BackOf(Parent));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0, 0, Width - 1, Height - 1);
        ModernTheme.FillRound(g, _checked ? ModernTheme.Selected : _hover ? ModernTheme.Hover : ModernTheme.Panel, r, 6);
        var dot = new RectangleF(14, Height / 2f - 10, 20, 20);
        using (var pen = new Pen(_checked ? ModernTheme.Text : ModernTheme.Interactive, 2f)) g.DrawEllipse(pen, dot);   // v6.3: legível nos visuais claros
        if (_checked) { using var b = new SolidBrush(ModernTheme.Text); g.FillEllipse(b, dot.X + 5, dot.Y + 5, 10, 10); }
        if (_description.Length == 0) { ModernTheme.DrawText(g, Text, ModernTheme.F(10f), new Rectangle(46, 0, Width - 56, Height), ModernTheme.Text); return; }   // v6.3: linha compacta
        ModernTheme.DrawText(g, Text, ModernTheme.Semibold(10.5f), new Rectangle(46, 6, Width - 56, 20), ModernTheme.Text);
        ModernTheme.DrawText(g, _description, ModernTheme.F(9f), new Rectangle(46, 26, Width - 56, 20), ModernTheme.Muted);
    }
}

/// <summary>Botão "gravar atalho": clique e aperte a tecla (ou botão lateral do mouse). Esc cancela.</summary>
internal sealed class KeyCaptureButton : Control
{
    [DllImport("user32.dll", EntryPoint = "GetAsyncKeyState")] static extern short GetAsyncKeyState(int vKey);
    readonly System.Windows.Forms.Timer _poll = new() { Interval = 30 };
    readonly HashSet<int> _heldAtStart = new();
    int _key = (int)Keys.Oemtilde;
    bool _hover;

    public bool Capturing { get; private set; }
    public int Key { get => _key; set { _key = value; Invalidate(); } }

    public KeyCaptureButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Height = 36; Cursor = Cursors.Hand;
        _poll.Tick += (_, _) => Poll();
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnEnabledChanged(EventArgs e) { if (!Enabled) Stop(); Invalidate(); base.OnEnabledChanged(e); }
    protected override bool IsInputKey(Keys keyData) => Capturing || base.IsInputKey(keyData);

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        if (!Enabled) return;
        if (Capturing) { Stop(); return; }
        _heldAtStart.Clear();
        for (int vk = 1; vk < 255; vk++) if ((GetAsyncKeyState(vk) & 0x8000) != 0) _heldAtStart.Add(vk);
        Capturing = true; _poll.Start(); Invalidate();
    }

    void Poll()
    {
        for (int vk = 3; vk < 255; vk++)
        {
            if (vk is 16 or 17 or 18) continue;              // Shift/Ctrl/Alt genéricos: usa os de lado (esquerdo/direito)
            bool down = (GetAsyncKeyState(vk) & 0x8000) != 0;
            if (!down) { _heldAtStart.Remove(vk); continue; }
            if (_heldAtStart.Contains(vk)) continue;
            if (vk == (int)Keys.Escape) { Stop(); return; }
            _key = vk; Stop(); return;
        }
    }

    void Stop() { _poll.Stop(); Capturing = false; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(ModernTheme.BackOf(Parent));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0, 0, Width - 1, Height - 1);
        ModernTheme.FillRound(g, ModernTheme.InputDark, r, 4);
        if (Capturing) { using var pen = new Pen(ModernTheme.Red, 1.5f); using var path = ModernTheme.RoundRect(new RectangleF(1, 1, Width - 3, Height - 3), 4); g.DrawPath(pen, path); }
        var text = Capturing ? "Pressione a tecla... (Esc cancela)" : AppSettings.KeyName(_key);
        ModernTheme.DrawText(g, text, ModernTheme.Semibold(10f), new Rectangle(12, 0, Width - 110, Height), Enabled ? ModernTheme.Text : ModernTheme.Muted);
        var btn = new RectangleF(Width - 96, 5, 90, Height - 11);
        ModernTheme.FillRound(g, Capturing ? ModernTheme.RedButton : _hover && Enabled ? ModernTheme.SecondaryHover : ModernTheme.Secondary, btn, 3);
        ModernTheme.DrawCenter(g, Capturing ? "Parar" : "Gravar", ModernTheme.Semibold(9f), Rectangle.Round(btn), Enabled ? Color.White : ModernTheme.Muted);
    }

    protected override void Dispose(bool disposing) { if (disposing) _poll.Dispose(); base.Dispose(disposing); }
}
