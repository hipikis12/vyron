namespace Vyron;

/// <summary>
/// v5.7 — Integrações de um canal de texto: webhooks (outros sistemas mandam avisos para o canal)
/// e bots (comandos como "!clima" vão para o endereço do bot e a resposta aparece no canal).
/// A URL secreta do webhook só aparece ao criar ou ao gerar outra (o servidor guarda só o hash).
/// </summary>
internal sealed class WebhooksDialog : ModernModal
{
    readonly ApiClient _api = new();
    readonly ChannelItem _channel;
    readonly Panel _list = new() { AutoScroll = true, BackColor = ModernTheme.Bg };
    readonly Label _empty = new() { AutoSize = false, ForeColor = ModernTheme.Muted, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleCenter, Visible = false,
        Text = "Nenhuma integração ainda.\nCrie um webhook para receber avisos do GitHub, de um servidor de monitoramento ou de um script." };
    List<WebhookItem> _hooks = new();

    public WebhooksDialog(ChannelItem channel) : base("Integrações", $"#{channel.Name} — webhooks e bots", 600)
    {
        _channel = channel;
        var create = new ModernButton("Novo webhook", ButtonKind.Primary) { Location = new Point(16, 0), Height = 34, Width = 140 };
        var help = new Label
        {
            Text = "Webhook: cole a URL em outro sistema (GitHub → Settings → Webhooks, Content type: application/json) ou use curl. " +
                   "Bot: preencha o endereço https do seu bot para receber os comandos do canal.",
            Font = ModernTheme.F(9f), ForeColor = ModernTheme.Muted, BackColor = Color.Transparent, Location = new Point(166, 0), Size = new Size(Width - 166 - 16, 40)
        };
        _list.Location = new Point(16, 50); _list.Size = new Size(Width - 32, 360);
        _empty.Dock = DockStyle.Fill; _list.Controls.Add(_empty);
        Body.Controls.Add(create); Body.Controls.Add(help); Body.Controls.Add(_list);
        AddFooterButton("Pronto", ButtonKind.Primary, DialogResult.OK);
        SetBodyHeight(420);
        create.Click += async (_, _) => await Create();
        Shown += async (_, _) => await Reload();
    }

    async Task Reload()
    {
        try { _hooks = await _api.Webhooks(_channel.Id); }
        catch (Exception ex) { ModernDialog.ShowError(this, "Integrações", ex.Message); _hooks = new(); }
        Render();
    }

    void Render()
    {
        _list.SuspendLayout();
        foreach (var c in _list.Controls.OfType<Control>().Where(c => c != _empty).ToList()) { _list.Controls.Remove(c); c.Dispose(); }
        _empty.Visible = _hooks.Count == 0;
        int y = 0;
        foreach (var h in _hooks)
        {
            var row = Row(h);
            row.Location = new Point(0, y);
            row.Width = _list.ClientSize.Width - 2;
            _list.Controls.Add(row);
            y += row.Height + 8;
        }
        _list.ResumeLayout();
    }

    Control Row(WebhookItem h)
    {
        var card = new Panel { Height = 92, BackColor = ModernTheme.Panel, Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right };
        var name = new Label { Text = h.Name, Font = ModernTheme.Semibold(11f), ForeColor = ModernTheme.Text, BackColor = Color.Transparent, Location = new Point(12, 10), Size = new Size(300, 22), AutoEllipsis = true };
        var used = h.LastUsedAt is DateTime d ? "último aviso " + DateTime.SpecifyKind(d, DateTimeKind.Utc).ToLocalTime().ToString("dd/MM/yyyy HH:mm") : "ainda não usado";
        var bot = string.IsNullOrWhiteSpace(h.OutgoingUrl) ? "sem bot (só recebe avisos)" : $"bot: comandos \"{h.CommandPrefix}...\" → {h.OutgoingUrl}";
        var info = new Label { Text = used + " • " + bot, Font = ModernTheme.F(9f), ForeColor = ModernTheme.Muted, BackColor = Color.Transparent, Location = new Point(12, 34), Size = new Size(540, 18), AutoEllipsis = true };
        card.Controls.Add(name); card.Controls.Add(info);
        int x = 12;
        ModernButton Btn(string text, ButtonKind kind, Func<Task> act)
        {
            var b = new ModernButton(text, kind) { Location = new Point(x, 56), Height = 28, AutoSize = true, MinimumSize = new Size(70, 28), Radius = 3 };
            card.Controls.Add(b);
            x += b.PreferredSize.Width + 8;
            b.Click += async (_, _) => { b.Enabled = false; try { await act(); } finally { if (!b.IsDisposed) b.Enabled = true; } };
            return b;
        }
        Btn("Gerar nova URL", ButtonKind.Secondary, () => NewUrl(h));
        Btn("Testar", ButtonKind.Secondary, async () =>
        {
            try { await _api.TestWebhook(h.Id); ModernDialog.ShowInfo(this, "Testar", "Mensagem de teste enviada para o canal."); await Reload(); }
            catch (Exception ex) { ModernDialog.ShowError(this, "Testar", ex.Message); }
        });
        Btn("Editar", ButtonKind.Secondary, () => Edit(h));
        Btn("Excluir", ButtonKind.Danger, async () =>
        {
            if (!ModernDialog.Confirm(this, "Excluir webhook", $"Excluir \"{h.Name}\"? Os sistemas que usam esta URL vão parar de conseguir avisar o canal.", "Excluir", danger: true)) return;
            try { await _api.DeleteWebhook(h.Id); await Reload(); }
            catch (Exception ex) { ModernDialog.ShowError(this, "Excluir webhook", ex.Message); }
        });
        return card;
    }

    async Task Create()
    {
        using var f = new EditModal("Novo webhook", null);
        if (f.ShowModal(this) != DialogResult.OK) return;
        try
        {
            var r = await _api.CreateWebhook(_channel.Id, f.HookName, f.OutgoingUrl, f.Prefix);
            await Reload();
            ShowUrl(r.Url, true);
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Novo webhook", ex.Message); }
    }

    async Task Edit(WebhookItem h)
    {
        using var f = new EditModal("Editar webhook", h);
        if (f.ShowModal(this) != DialogResult.OK) return;
        try
        {
            await _api.UpdateWebhook(h.Id, f.HookName, f.OutgoingUrl, f.Prefix, regenerateSecret: f.RegenerateSecret);
            await Reload();
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Editar webhook", ex.Message); }
    }

    async Task NewUrl(WebhookItem h)
    {
        if (!ModernDialog.Confirm(this, "Gerar nova URL", "A URL atual para de funcionar na hora (use isto se ela vazou). Continuar?", "Gerar nova URL")) return;
        try
        {
            var r = await _api.UpdateWebhook(h.Id, regenerateToken: true);
            ShowUrl(r.Url, false);
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Gerar nova URL", ex.Message); }
    }

    void ShowUrl(string? url, bool created)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        ModernDialog.ShowCopy(this, created ? "Webhook criado" : "Nova URL do webhook", "URL DO WEBHOOK (SECRETA)", url,
            "Guarde agora: por segurança ela não aparece de novo. No GitHub use Content type: application/json.");
    }

    /// <summary>Nome, endereço do bot (opcional) e prefixo dos comandos.</summary>
    sealed class EditModal : ModernModal
    {
        readonly InputBox _name = new("Ex.: GitHub, Monitor, Deploy");
        readonly InputBox _url = new("https://meubot.exemplo.com/vyron  (opcional)");
        readonly InputBox _prefix = new("!");
        readonly CheckBox _regen = new() { Text = "Gerar uma nova chave de assinatura", ForeColor = ModernTheme.TextNormal, BackColor = Color.Transparent, AutoSize = true };
        public string HookName => _name.Text.Trim();
        public string OutgoingUrl => _url.Text.Trim();
        public string Prefix => _prefix.Text.Trim().Length == 0 ? "!" : _prefix.Text.Trim();
        public bool RegenerateSecret => _regen.Checked;

        public EditModal(string title, WebhookItem? h) : base(title, null, 520)
        {
            int y = 0;
            void Field(string caption, Control box, string? note = null)
            {
                var cap = ModernTheme.Caption(caption); cap.Location = new Point(16, y); Body.Controls.Add(cap);
                box.Location = new Point(16, y + 24); box.Width = Width - 32; Body.Controls.Add(box);
                y += 70;
                if (note != null)
                {
                    Body.Controls.Add(new Label { Text = note, Font = ModernTheme.F(8.5f), ForeColor = ModernTheme.Muted, BackColor = Color.Transparent, Location = new Point(16, y - 4), Size = new Size(Width - 32, 32) });
                    y += 30;
                }
            }
            Field("NOME (APARECE NAS MENSAGENS)", _name);
            Field("ENDEREÇO DO BOT (OPCIONAL)", _url, "Só https. Quando alguém escrever no canal uma mensagem que começa com o prefixo, o VYRON envia um POST em JSON para este endereço.");
            Field("PREFIXO DOS COMANDOS", _prefix);
            if (h != null)
            {
                _name.Text = h.Name; _url.Text = h.OutgoingUrl; _prefix.Text = h.CommandPrefix;
                if (!string.IsNullOrEmpty(h.OutgoingSecret))
                {
                    var secret = new InputBox { Text = h.OutgoingSecret };
                    secret.Box.ReadOnly = true;
                    var copy = new ModernButton("Copiar", ButtonKind.Primary) { Height = 30, Width = 76, Radius = 3 };
                    copy.Click += (_, _) => { try { Clipboard.SetText(h.OutgoingSecret); copy.Text = "Copiado"; } catch { } };
                    secret.SetTrailing(copy);
                    Field("CHAVE DE ASSINATURA (X-Vyron-Signature, HMAC-SHA256)", secret);
                    _regen.Location = new Point(16, y - 6); Body.Controls.Add(_regen); y += 26;
                }
            }
            AddFooterButton("Salvar", ButtonKind.Primary, DialogResult.OK);
            AddFooterButton("Cancelar", ButtonKind.Link, DialogResult.Cancel);
            SetBodyHeight(y);
            Shown += (_, _) => _name.Box.Focus();
            FormClosing += (_, e) =>
            {
                if (DialogResult != DialogResult.OK) return;
                if (HookName.Length == 0) { e.Cancel = true; _name.Error = true; _name.Box.Focus(); return; }
                if (OutgoingUrl.Length > 0 && !OutgoingUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                { e.Cancel = true; _url.Error = true; ModernDialog.ShowError(this, "Endereço do bot", "O endereço do bot precisa começar com https://"); }
            };
        }
    }
}
