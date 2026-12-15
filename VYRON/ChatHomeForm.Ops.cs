using System.Net.Http;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.SignalR.Client;

namespace Vyron;

/// <summary>
/// v6.3 — Manutenção, avisos gerais e mensagens do VYRON no app:
///  • Manutenção: ao abrir, a tela de carregamento avisa e espera; com o app aberto, uma tela cobre a janela e volta sozinha.
///    A equipe do VYRON (dono, moderação, planos, suporte) continua usando normalmente.
///  • Avisos: faixa colorida no topo (informação, atenção, urgente), com link e botão de fechar.
///  • Mensagens do VYRON: item 📣 na barra de servidores, com contador de não lidas; abre a caixa com as mensagens e promoções.
/// </summary>
public sealed partial class ChatHomeForm
{
    readonly NoticeBar _notices = new();
    readonly HashSet<string> _closedNotices = new();
    Panel? _maint, _maintCard;
    System.Windows.Forms.Timer? _maintTimer;
    bool _isStaff;
    /// <summary>v7.80: equipe do site (admin) — só ela vê o uso do processador (avisos e "Ver o que está pesando").</summary>
    internal static bool StaffView { get; private set; }
    JsonNode? _inbox;

    void InitOps()
    {
        Controls.Add(_notices);   // depois da barra de título = fica logo abaixo dela, na largura toda
        _notices.Closed += id => { _closedNotices.Add(id); _ = RefreshSiteStatus(); };
        _rail.InboxClicked += OpenVyronInbox;
        ApiClient.MaintenanceDetected += OnMaintenanceDetected;
        FormClosed += (_, _) => { ApiClient.MaintenanceDetected -= OnMaintenanceDetected; _maintTimer?.Dispose(); };
    }

    void OnMaintenanceDetected(string msg)
    {
        if (_isStaff) return;
        try { BeginInvoke(() => ShowMaintenance(msg, null)); } catch { }
    }

    void RegisterOpsHandlers(HubConnection hub)
    {
        hub.On<JsonElement>("SiteStatus", e => BeginInvoke(() => ApplySiteStatus(JsonNode.Parse(e.GetRawText()))));
        hub.On<JsonElement>("VyronInboxChanged", _ => BeginInvoke(new Action(async () => await LoadVyronInbox(true))));
    }

    /// <summary>Antes de conectar: se estiver em manutenção (e você não for da equipe), a tela de carregamento avisa e espera.</summary>
    async Task WaitWhileMaintenance()
    {
        try { _isStaff = (await _api.Account()).IsAdmin; } catch { }
        StaffView = _isStaff;
        if (_isStaff) return;
        while (!_appClosing)
        {
            JsonNode? st = null;
            try { st = await _api.SiteStatus(); } catch { }
            if (st == null || !(st["maintenance"]?.GetValue<bool>() ?? false)) return;
            var msg = (string?)st["message"] ?? "";
            var until = st["until"] is JsonNode u && DateTime.TryParse((string?)u, out var d) ? " Previsão: " + d.ToLocalTime().ToString("dd/MM HH:mm") + "." : "";
            Status("🛠️ VYRON em manutenção. " + msg + until + " O app entra sozinho quando terminar.");
            await Task.Delay(30000);
        }
    }

    async Task RefreshSiteStatus()
    {
        try { ApplySiteStatus(await _api.SiteStatus()); } catch { }
    }

    void ApplySiteStatus(JsonNode? st)
    {
        if (st == null) return;
        bool maint = st["maintenance"]?.GetValue<bool>() ?? false;
        if (maint && !_isStaff) { ShowMaintenance((string?)st["message"] ?? "", (string?)st["until"]); return; }
        if (!maint) HideMaintenance();
        var rows = new List<(string Id, string Text, string Level, string? LinkText, string? LinkUrl)>();
        if (maint) rows.Add(("_maint", "Manutenção ligada — só a equipe está usando agora (você é da equipe).", "urgent", null, null));
        if (st["announcements"] is JsonArray arr)
            foreach (var a in arr)
            {
                var id = (string?)a?["id"] ?? "";
                if (id.Length == 0 || _closedNotices.Contains(id)) continue;
                rows.Add((id, (string?)a!["text"] ?? "", (string?)a["level"] ?? "info", (string?)a["linkText"], (string?)a["linkUrl"]));
            }
        _notices.SetRows(rows.Take(3).ToList());
    }

    void ShowMaintenance(string message, string? until)
    {
        message = message.StartsWith("VYRON em manutenção:") ? message["VYRON em manutenção:".Length..].Trim() : message;
        if (_maint == null)
        {
            // cobre a janela toda abaixo da barra de título (sem Dock, para ficar por cima da barra de servidores também)
            _maint = new Panel { BackColor = ModernTheme.Bg, Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            var card = _maintCard = new Panel { Size = new Size(520, 260), BackColor = ModernTheme.Panel };
            var title = new Label { Text = "Estamos em manutenção 🛠️", Font = ModernTheme.Bold(16f), ForeColor = ModernTheme.Text, AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Bounds = new Rectangle(0, 24, 520, 40), BackColor = Color.Transparent };
            var text = new Label { Name = "maintText", Font = ModernTheme.F(10.5f), ForeColor = ModernTheme.TextNormal, AutoSize = false, TextAlign = ContentAlignment.TopCenter, Bounds = new Rectangle(30, 74, 460, 110), BackColor = Color.Transparent };
            var note = new Label { Text = "O app volta sozinho quando terminar. Suas mensagens e servidores estão seguros.", Font = ModernTheme.F(9f), ForeColor = ModernTheme.Muted, AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Bounds = new Rectangle(20, 190, 480, 22), BackColor = Color.Transparent };
            var retry = new ModernButton("Tentar agora", ButtonKind.Secondary) { Bounds = new Rectangle(200, 216, 120, 34) };
            retry.Click += async (_, _) => await CheckMaintenanceOver();
            card.Controls.AddRange(new Control[] { title, text, note, retry });
            _maint.Controls.Add(card);
            _maint.Resize += (_, _) => card.Location = new Point(Math.Max(0, (_maint.Width - card.Width) / 2), Math.Max(0, (_maint.Height - card.Height) / 2));
            Controls.Add(_maint);
            _maintTimer = new System.Windows.Forms.Timer { Interval = 30000 };
            _maintTimer.Tick += async (_, _) => await CheckMaintenanceOver();
        }
        var when = until != null && DateTime.TryParse(until, out var d) ? "\n\nPrevisão de volta: " + d.ToLocalTime().ToString("dd/MM 'às' HH:mm") : "";
        if (_maint.Controls[0].Controls["maintText"] is Label l) l.Text = (message.Length > 0 ? message : "Estamos fazendo uma manutenção para melhorar o VYRON. Volta já!") + when;
        _maint.Bounds = new Rectangle(0, TitleBar.BarHeight, ClientSize.Width, Math.Max(0, ClientSize.Height - TitleBar.BarHeight));
        _maint.Visible = true; _maint.BringToFront();
        if (_maintCard != null) _maintCard.Location = new Point(Math.Max(0, (_maint.Width - _maintCard.Width) / 2), Math.Max(0, (_maint.Height - _maintCard.Height) / 2));
        _maintTimer!.Start();
    }

    async Task CheckMaintenanceOver()
    {
        JsonNode? st = null;
        try { st = await _api.SiteStatus(); } catch { }
        if (st != null && !(st["maintenance"]?.GetValue<bool>() ?? false))
        {
            HideMaintenance();
            ApplySiteStatus(st);
            try { await LoadServers(_server?.Id); await LoadDms(); await LoadVyronInbox(false); } catch { }
        }
    }

    void HideMaintenance()
    {
        if (_maint == null || !_maint.Visible) return;
        _maint.Visible = false; _maintTimer?.Stop();
    }

    // ── mensagens do VYRON ─────────────────────────────────────
    async Task LoadVyronInbox(bool announce)
    {
        long oldTop = TopId(_inbox);
        try { _inbox = await _api.VyronInbox(); } catch { return; }
        _rail.InboxBadge = _inbox?["unread"]?.GetValue<int>() ?? 0;
        if (announce && TopId(_inbox) > oldTop && _inbox?["items"] is JsonArray a && a.Count > 0)
            try { _tray.ShowBalloonTip(6000, "📣 Nova mensagem do VYRON", (string?)a[0]?["title"] ?? "", ToolTipIcon.Info); } catch { }
    }

    static long TopId(JsonNode? inbox) => inbox?["items"] is JsonArray a && a.Count > 0 ? a[0]?["id"]?.GetValue<long>() ?? 0 : 0;

    void OpenVyronInbox()
    {
        _rail.InboxSelected = true;
        try
        {
            using var d = new VyronInboxDialog(_inbox);
            var top = TopId(_inbox);
            if (top > 0) { _rail.InboxBadge = 0; _ = _api.VyronInboxRead(top).ContinueWith(_ => { }); }
            d.ShowModal(this);
        }
        finally { _rail.InboxSelected = false; }
        _ = LoadVyronInbox(false);
    }
}

/// <summary>v6.3: faixa de avisos no topo (até 3). Cores: informação (azul), atenção (amarelo), urgente (vermelho).</summary>
internal sealed class NoticeBar : Panel
{
    public event Action<string>? Closed;

    public NoticeBar() { Dock = DockStyle.Top; Height = 0; Visible = false; }

    public void SetRows(List<(string Id, string Text, string Level, string? LinkText, string? LinkUrl)> rows)
    {
        SuspendLayout();
        if (Parent != null) Width = Parent.ClientSize.Width;
        foreach (Control c in Controls.Cast<Control>().ToList()) { Controls.Remove(c); c.Dispose(); }
        int y = 0;
        foreach (var (id, text, level, linkText, linkUrl) in rows)
        {
            var back = level switch { "urgent" => Color.FromArgb(140, 29, 36), "warn" => Color.FromArgb(122, 90, 16), _ => Color.FromArgb(43, 58, 103) };
            var row = new Panel { Bounds = new Rectangle(0, y, Width, 32), BackColor = back, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
            var icon = level switch { "urgent" => "🚨 ", "warn" => "⚠️ ", _ => "📣 " };
            var lbl = new Label { Text = icon + text, ForeColor = Color.White, Font = ModernTheme.F(9.5f), AutoSize = false, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, BackColor = Color.Transparent, Bounds = new Rectangle(12, 0, Math.Max(100, Width - 220), 32), Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
            row.Controls.Add(lbl);
            if (linkUrl != null && LinkTarget(linkUrl) is string target)
            {
                var link = new LinkLabel { Text = linkText ?? "Saiba mais", AutoSize = true, Font = ModernTheme.Bold(9.5f), LinkColor = Color.White, ActiveLinkColor = Color.White, VisitedLinkColor = Color.White, BackColor = Color.Transparent, Anchor = AnchorStyles.Right | AnchorStyles.Top };
                link.Location = new Point(Width - 60 - link.PreferredWidth - 10, 8);
                link.LinkClicked += (_, _) => SupportUi.Open(target);
                row.Controls.Add(link);
            }
            if (id != "_maint")
            {
                var close = new Label { Text = "✕", ForeColor = Color.White, Font = ModernTheme.F(10f), AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Bounds = new Rectangle(Width - 40, 0, 32, 32), Cursor = Cursors.Hand, BackColor = Color.Transparent, Anchor = AnchorStyles.Right | AnchorStyles.Top };
                var rid = id; close.Click += (_, _) => Closed?.Invoke(rid);
                row.Controls.Add(close);
            }
            Controls.Add(row);
            y += 32;
        }
        Height = y; Visible = y > 0;
        ResumeLayout();
    }

    /// <summary>Só https (ou um caminho do próprio VYRON).</summary>
    internal static string? LinkTarget(string url)
    {
        if (url.StartsWith('/') && !url.StartsWith("//")) return ClientSession.ServerUrl.TrimEnd('/') + url;
        return Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps ? u.ToString() : null;
    }
}

/// <summary>v6.3: caixa de mensagens do VYRON (novidades, promoções e avisos da equipe). Ninguém responde por aqui.</summary>
internal sealed class VyronInboxDialog : ModernModal
{
    static readonly HttpClient Http = NetFix.Client(TimeSpan.FromSeconds(15));

    public VyronInboxDialog(JsonNode? inbox) : base("📣 VYRON — novidades", "Mensagens, promoções e avisos da equipe do VYRON.", 640)
    {
        var list = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = ModernTheme.Bg, Padding = new Padding(0, 4, 0, 4) };
        Body.Controls.Add(list);
        int w = Width - 32 - SystemInformation.VerticalScrollBarWidth - 8;
        long lastRead = inbox?["lastRead"]?.GetValue<long>() ?? 0;
        var items = inbox?["items"] as JsonArray;
        if (items == null || items.Count == 0)
            list.Controls.Add(new Label { Text = "Nenhuma novidade por enquanto. 📭", ForeColor = ModernTheme.Muted, Font = ModernTheme.F(10.5f), AutoSize = false, Size = new Size(w, 60), TextAlign = ContentAlignment.MiddleCenter });
        else
            foreach (var it in items) if (it != null) list.Controls.Add(Card(it, w, (it["id"]?.GetValue<long>() ?? 0) > lastRead));
        AddFooterButton("Fechar", ButtonKind.Primary, DialogResult.OK);
        SetBodyHeight(Math.Min(560, Math.Max(160, Screen.FromPoint(Cursor.Position).WorkingArea.Height - 260)));
    }

    Control Card(JsonNode it, int w, bool isNew)
    {
        bool promo = (string?)it["kind"] == "promo";
        var card = new Panel { Width = w, BackColor = promo ? Color.FromArgb(44, 30, 44) : ModernTheme.Panel, Margin = new Padding(0, 0, 0, 10), Padding = new Padding(14) };
        int y = 12, inner = w - 28;
        var date = DateTime.TryParse((string?)it["createdAt"], out var d) ? d.ToLocalTime().ToString("dd/MM/yyyy HH:mm") : "";
        card.Controls.Add(new Label { Text = "VYRON  •  equipe" + (isNew ? "  •  NOVA" : ""), Font = ModernTheme.Bold(8.5f), ForeColor = isNew ? ModernTheme.AccentLight : ModernTheme.Muted, AutoSize = false, Bounds = new Rectangle(14, y, inner - 140, 18), BackColor = Color.Transparent });
        card.Controls.Add(new Label { Text = date, Font = ModernTheme.F(8.5f), ForeColor = ModernTheme.Muted, AutoSize = false, TextAlign = ContentAlignment.TopRight, Bounds = new Rectangle(w - 154, y, 140, 18), BackColor = Color.Transparent });
        y += 22;
        var img = (string?)it["imageUrl"];
        if (!string.IsNullOrEmpty(img))
        {
            var pic = new PictureBox { Bounds = new Rectangle(14, y, inner, 220), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Transparent };
            card.Controls.Add(pic); y += 228;
            _ = LoadImage(pic, ClientSession.MediaUrl(img));
        }
        var title = (string?)it["title"] ?? "";
        var tf = ModernTheme.Bold(12f);
        int th = TextRenderer.MeasureText(title, tf, new Size(inner, 400), TextFormatFlags.WordBreak).Height + 2;
        card.Controls.Add(new Label { Text = title, Font = tf, ForeColor = ModernTheme.Text, AutoSize = false, Bounds = new Rectangle(14, y, inner, th), BackColor = Color.Transparent });
        y += th + 4;
        var body = (string?)it["body"] ?? "";
        if (body.Length > 0)
        {
            var bf = ModernTheme.F(10f);
            int bh = TextRenderer.MeasureText(body, bf, new Size(inner, 4000), TextFormatFlags.WordBreak).Height + 4;
            card.Controls.Add(new Label { Text = body, Font = bf, ForeColor = ModernTheme.TextNormal, AutoSize = false, Bounds = new Rectangle(14, y, inner, bh), BackColor = Color.Transparent, UseMnemonic = false });
            y += bh + 6;
        }
        var url = (string?)it["buttonUrl"];
        if (!string.IsNullOrEmpty(url) && NoticeBar.LinkTarget(url) is string target)
        {
            var btn = new ModernButton((string?)it["buttonText"] ?? "Ver mais", ButtonKind.Primary) { AutoSize = true, Height = 34, MinimumSize = new Size(120, 34), Location = new Point(14, y) };
            btn.Click += (_, _) => SupportUi.Open(target);
            card.Controls.Add(btn); y += 42;
        }
        if (DateTime.TryParse((string?)it["expiresAt"], out var exp))
        {
            card.Controls.Add(new Label { Text = "Válido até " + exp.ToLocalTime().ToString("dd/MM/yyyy"), Font = ModernTheme.F(8.5f), ForeColor = ModernTheme.Muted, AutoSize = false, Bounds = new Rectangle(14, y, inner, 18), BackColor = Color.Transparent });
            y += 20;
        }
        card.Height = y + 10;
        return card;
    }

    static async Task LoadImage(PictureBox pic, string url)
    {
        try
        {
            var bytes = await Http.GetByteArrayAsync(url);
            if (bytes.Length > 10 * 1024 * 1024 || pic.IsDisposed) return;
            var img = Image.FromStream(new MemoryStream(bytes));
            if (pic.IsDisposed) { img.Dispose(); return; }
            pic.Image = img;
            pic.Disposed += (_, _) => img.Dispose();
        }
        catch { }
    }
}
