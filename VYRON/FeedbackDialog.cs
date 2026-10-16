namespace Vyron;

/// <summary>
/// v6.18 — "💬 fale-com-o-vyron": perguntas, reclamações e opiniões para a equipe do VYRON. Conversa particular
/// (pessoa ↔ equipe): os outros membros não veem. A resposta da equipe chega aqui (e o canal ganha uma bolinha vermelha).
/// </summary>
internal sealed class FeedbackDialog : ModernModal
{
    static readonly (string Id, string Label)[] Kinds = { ("pergunta", "❓ Pergunta"), ("reclamacao", "⚠️ Reclamação"), ("opiniao", "💡 Opinião") };

    readonly ApiClient _api;
    readonly int? _serverId;
    readonly FlowLayoutPanel _list = new() { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = ModernTheme.Bg };
    readonly InputBox _text = new("Escreva aqui para a equipe do VYRON... (Ctrl+Enter envia)", false, true);
    readonly Label _count = new() { Text = "0 / 2000", ForeColor = ModernTheme.Muted, BackColor = Color.Transparent, Font = ModernTheme.F(9f), AutoSize = false };
    readonly ModernButton[] _kindButtons;
    readonly ModernButton _send;
    string _kind = "opiniao";
    bool _busy;

    public FeedbackDialog(ApiClient api, int? serverId) : base("💬 " + ServerLimits.FeedbackName, "Perguntas, reclamações e opiniões para a equipe do VYRON — só a equipe vê", 660)
    {
        _api = api; _serverId = serverId;
        int w = Width - 32;
        _list.SetBounds(16, 0, w, 300);
        Body.Controls.Add(_list);
        int y = 310;
        _kindButtons = Kinds.Select((k, i) =>
        {
            var b = new ModernButton(k.Label, k.Id == _kind ? ButtonKind.Primary : ButtonKind.Secondary) { Location = new Point(16 + i * 140, y), Size = new Size(132, 32) };
            b.Click += (_, _) => SetKind(k.Id);
            Body.Controls.Add(b);
            return b;
        }).ToArray();
        y += 40;
        _text.SetBounds(16, y, w, 92);
        _text.Box.MaxLength = 2000;
        _text.Box.TextChanged += (_, _) => _count.Text = $"{_text.Text.Length} / 2000";
        _text.Box.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter && e.Control) { e.SuppressKeyPress = true; await Send(); } };
        Body.Controls.Add(_text);
        y += 96;
        _count.SetBounds(16, y, 200, 18);
        Body.Controls.Add(_count);
        SetBodyHeight(y + 22);
        // o rodapé vai da direita para a esquerda: o primeiro botão fica na ponta
        _send = AddFooterButton("Enviar para a equipe", ButtonKind.Primary, DialogResult.None);
        _send.Click += async (_, _) => await Send();
        AddFooterButton("Fechar", ButtonKind.Link, DialogResult.Cancel);
        Shown += async (_, _) => { _text.Box.Focus(); await Reload(); };
    }

    void SetKind(string id)
    {
        _kind = id;
        for (int i = 0; i < Kinds.Length; i++) _kindButtons[i].Kind = Kinds[i].Id == id ? ButtonKind.Primary : ButtonKind.Secondary;
    }

    /// <summary>Busca a conversa (e marca as respostas da equipe como vistas).</summary>
    public async Task Reload()
    {
        try
        {
            var d = await _api.FeedbackGet();
            if (IsDisposed || d == null) return;
            if (d.Name is { Length: > 0 } || d.Intro != null) ServerLimits.ApplyFeedback(new ServerLimits.FeedbackInfo(d.Enabled, d.Name, d.Intro));
            Render(d.Messages ?? new List<FeedbackMsg>());
        }
        catch (Exception ex) { if (!IsDisposed) Render(new List<FeedbackMsg>(), "Não foi possível carregar a conversa: " + ex.Message); }
    }

    void Render(List<FeedbackMsg> msgs, string? error = null)
    {
        _list.SuspendLayout();
        var old = _list.Controls.Cast<Control>().ToList();
        _list.Controls.Clear();
        foreach (var c in old) c.Dispose();
        int inner = _list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 8;
        var intro = string.IsNullOrWhiteSpace(ServerLimits.FeedbackIntro)
            ? "Mande perguntas, reclamações e opiniões para melhorar o VYRON. Só a equipe do VYRON lê o que você escreve aqui — os outros membros do servidor não veem. A resposta chega aqui mesmo."
            : ServerLimits.FeedbackIntro;
        _list.Controls.Add(Bubble("VYRON", intro, ModernTheme.Panel, false, inner));
        if (error != null) _list.Controls.Add(Note(error, ModernTheme.Red, inner));
        else if (msgs.Count == 0) _list.Controls.Add(Note("Nenhuma mensagem ainda. Escolha o tipo, escreva abaixo e envie.", ModernTheme.Muted, inner));
        Control? last = null;
        foreach (var m in msgs)
        {
            var when = m.CreatedAt.ToLocalTime().ToString("dd/MM HH:mm");
            last = m.FromStaff
                ? Bubble($"{m.StaffName ?? "Equipe VYRON"} • {when}", m.Text, Mix(Color.FromArgb(229, 34, 46), ModernTheme.Bg, 0.22), false, inner)
                : Bubble($"Você • {m.KindLabel} • {when}", m.Text, Mix(Color.FromArgb(88, 101, 242), ModernTheme.Bg, 0.22), true, inner);
            _list.Controls.Add(last);
        }
        _list.ResumeLayout();
        if (last != null) _list.ScrollControlIntoView(last);
    }

    /// <summary>Cor por cima do fundo (sem transparência: painel do WinForms não aceita cor transparente).</summary>
    static Color Mix(Color over, Color under, double a) =>
        Color.FromArgb((int)(over.R * a + under.R * (1 - a)), (int)(over.G * a + under.G * (1 - a)), (int)(over.B * a + under.B * (1 - a)));

    static Control Note(string text, Color color, int inner) =>
        new Label { Text = text, ForeColor = color, BackColor = Color.Transparent, Font = ModernTheme.F(9.5f), AutoSize = true, MaximumSize = new Size(inner, 0), Margin = new Padding(4, 8, 0, 8), UseMnemonic = false };

    /// <summary>Um balão: cabeçalho (quem, tipo, quando) e o texto. Os seus ficam à direita.</summary>
    static Control Bubble(string meta, string text, Color back, bool right, int inner)
    {
        int maxW = Math.Max(200, (int)(inner * 0.82));
        var head = new Label { Text = meta, AutoSize = true, Font = ModernTheme.Semibold(9f), ForeColor = ModernTheme.Muted, BackColor = Color.Transparent, UseMnemonic = false, Location = new Point(10, 6) };
        var body = new Label { Text = text, AutoSize = true, MaximumSize = new Size(maxW - 20, 0), Font = ModernTheme.F(10.5f), ForeColor = ModernTheme.TextNormal, BackColor = Color.Transparent, UseMnemonic = false, Location = new Point(10, 26) };
        var p = new Panel { BackColor = back, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, 0, 10, 8) };
        p.Controls.Add(head); p.Controls.Add(body);
        int bw = Math.Min(maxW, Math.Max(head.PreferredWidth, body.GetPreferredSize(new Size(maxW - 20, 0)).Width) + 20);
        p.Margin = new Padding(right ? Math.Max(0, inner - bw) : 0, 4, 0, 4);
        return p;
    }

    async Task Send()
    {
        if (_busy) return;
        var text = _text.Text.Trim();
        if (text.Length < 3) { _text.Error = true; return; }
        _busy = true; _send.Enabled = false;
        try
        {
            await _api.FeedbackSend(_kind, text, _serverId);
            if (IsDisposed) return;
            _text.Text = "";
            await Reload();
            if (!IsDisposed) ModernDialog.ShowInfo(this, "Enviado", "Obrigado! A equipe do VYRON vai ler e responder aqui mesmo.");
        }
        catch (Exception ex) { if (!IsDisposed) ModernDialog.ShowError(this, "Fale com o VYRON", ex.Message); }
        finally { _busy = false; if (!_send.IsDisposed) _send.Enabled = true; }
    }
}
