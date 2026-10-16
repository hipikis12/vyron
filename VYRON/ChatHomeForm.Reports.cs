using Microsoft.AspNetCore.SignalR.Client;
using System.Text.Json;

namespace Vyron;

/// <summary>
/// v6.3 — Denúncias no app: denunciar mensagem (canal ou DM) e perfil; avisos da moderação em tempo real.
/// A fila de denúncias e o filtro de palavras do servidor ficam na versão web (Configurações do servidor).
/// </summary>
public sealed partial class ChatHomeForm
{
    void OpenReport(string scope, long? messageId, int? userId, string who)
    {
        using var d = new ReportDialog(_api, scope, messageId, userId, who);
        d.ShowModal(this);
    }

    /// <summary>v6.3 passo 3: silenciar alguém neste servidor (não escreve, não reage, não entra na voz).</summary>
    async Task TimeoutMember(MemberItem target, int minutes, string label)
    {
        if (_server == null) return;
        if (!ModernDialog.Confirm(this, "Silenciar", $"Silenciar @{target.Username} por {label}? A pessoa continua lendo os canais, mas não escreve, não reage, não envia arquivos e não entra na voz deste servidor.", "Silenciar", danger: true)) return;
        try { await _api.TimeoutMember(_server.Id, target.UserId, minutes, ""); }
        catch (Exception ex) { ModernDialog.ShowError(this, "Silenciar", ex.Message); }
    }

    void RegisterReportHandlers(HubConnection hub)
    {
        // nova denúncia na fila (só para quem modera)
        hub.On<JsonElement>("ReportsChanged", e => BeginInvoke(() =>
        {
            if (!e.TryGetProperty("reason", out var reason) || reason.ValueKind != JsonValueKind.String) return;
            bool site = !e.TryGetProperty("serverId", out var sid) || sid.ValueKind == JsonValueKind.Null;
            if (e.TryGetProperty("priority", out var pr) && pr.ValueKind == JsonValueKind.True)   // v6.3 passo 4: pedido de apoio
            {
                try { _tray.ShowBalloonTip(8000, "💛 Alguém pode precisar de apoio", "Não é para punir. " + (site ? "Veja no painel /admin › Moderação." : "Veja na versão web: Configurações do servidor › Denúncias."), ToolTipIcon.Info); } catch { }
                return;
            }
            var label = e.TryGetProperty("label", out var l) ? l.GetString() ?? "" : "";
            try { _tray.ShowBalloonTip(6000, "⚑ Nova denúncia", label + (site ? " — veja no painel /admin › Moderação." : " — veja na versão web: Configurações do servidor › Denúncias."), ToolTipIcon.Info); } catch { }
        }));
        // quem denunciou fica sabendo que foi analisada
        hub.On<JsonElement>("ReportResolved", e => BeginInvoke(() =>
        {
            var text = e.TryGetProperty("outcome", out var o) ? o.GetString() ?? "" : "";
            if (text.Length > 0) try { _tray.ShowBalloonTip(6000, "Denúncia analisada", text, ToolTipIcon.Info); } catch { }
        }));
        // v6.3 passo 4: recado de apoio (só a própria pessoa recebe)
        hub.On<JsonElement>("SupportNotice", e => BeginInvoke(() =>
        {
            try { using var d = new SupportDialog(e); d.ShowModal(this); } catch { }
        }));
        // aviso da moderação para a própria pessoa
        hub.On<JsonElement>("ModerationNotice", e => BeginInvoke(() =>
        {
            var title = e.TryGetProperty("title", out var t) ? t.GetString() ?? "Aviso da moderação" : "Aviso da moderação";
            var text = e.TryGetProperty("text", out var x) ? x.GetString() ?? "" : "";
            ModernDialog.ShowInfo(this, title, text);
        }));
    }
}

/// <summary>v6.3: escolher o motivo e (opcional) contar o que aconteceu. Quem foi denunciado não sabe quem denunciou.</summary>
internal sealed class ReportDialog : ModernModal
{
    static readonly (string Id, string Label)[] Reasons =
    {
        ("ofensa", "Ofensa ou assédio"), ("odio", "Discurso de ódio ou preconceito"), ("spam", "Spam ou golpe"), ("sexual", "Conteúdo sexual"),
        ("ameaca", "Ameaça ou violência"), ("risco", "Alguém pode estar em risco de se machucar"), ("menor", "Envolve criança ou adolescente"),
        ("dados", "Expôs dados pessoais (endereço, documento, telefone)"), ("outro", "Outro motivo")
    };
    readonly ApiClient _api;
    readonly string _scope; readonly long? _messageId; readonly int? _userId;
    readonly List<(RadioRow Row, string Id)> _rows = new();
    readonly InputBox _note = new("Conte o que aconteceu (opcional)", multiline: true);
    readonly Label _risk = new() { AutoSize = false, ForeColor = ModernTheme.Yellow, BackColor = Color.Transparent, Font = ModernTheme.F(9f), Visible = false,
        Text = "Se alguém corre perigo agora, ligue 190 (polícia) ou 192 (SAMU). Se for você que está passando por um momento difícil, o CVV atende 24 h pelo 188 ou em cvv.org.br — de graça." };
    readonly Label _error = new() { AutoSize = false, ForeColor = ModernTheme.Red, BackColor = Color.Transparent, Font = ModernTheme.F(9.5f) };
    string _reason = "ofensa";

    public ReportDialog(ApiClient api, string scope, long? messageId, int? userId, string who)
        : base("Denunciar" + (string.IsNullOrWhiteSpace(who) ? "" : " " + who),
            scope == "message" ? "Vai para a moderação do servidor (motivos graves vão para a equipe do VYRON)." : "Vai para a equipe do VYRON.", 520)
    {
        _api = api; _scope = scope; _messageId = messageId; _userId = userId;
        int y = 0, w = Width - 32;
        foreach (var (id, label) in Reasons)
        {
            var row = new RadioRow(label, "") { Bounds = new Rectangle(16, y, w, 32), Checked = id == _reason };
            row.Click += (_, _) => Select(id);
            Body.Controls.Add(row); _rows.Add((row, id));
            y += 36;
        }
        _risk.SetBounds(16, y + 2, w, 36); Body.Controls.Add(_risk); y += 40;
        _note.SetBounds(16, y, w, 72); _note.Box.MaxLength = 500; Body.Controls.Add(_note); y += 80;
        _error.SetBounds(16, y, w, 20); Body.Controls.Add(_error); y += 22;
        AddFooterButton("Cancelar", ButtonKind.Link, DialogResult.Cancel);
        var send = new ModernButton("Enviar denúncia", ButtonKind.Danger) { AutoSize = true, Height = 38, Margin = new Padding(8, 0, 0, 0), MinimumSize = new Size(150, 38) };
        send.ClickBusy(SendAsync, "Enviando...");
        Footer.Controls.Add(send);
        SetBodyHeight(y);
    }

    void Select(string id)
    {
        _reason = id;
        foreach (var (row, rid) in _rows) row.Checked = rid == id;
        _risk.Visible = id is "risco" or "ameaca";
    }

    async Task SendAsync()
    {
        _error.Text = "";
        try
        {
            var msg = await _api.Report(_scope, _messageId, _userId, _reason, _note.Text.Trim());
            ModernDialog.ShowInfo(this, "Denúncia enviada", msg);
            DialogResult = DialogResult.OK; Close();
        }
        catch (Exception ex) { _error.Text = ex.Message; }
    }
}

/// <summary>v6.3 passo 4: "Estou preocupado com essa pessoa" — recado anônimo de apoio (não é denúncia, não pune).</summary>
internal static class SupportUi
{
    public static async Task Concern(IWin32Window owner, ApiClient api, int userId, string name)
    {
        if (userId <= 0 || userId == ClientSession.UserId) return;
        if (!ModernDialog.Confirm(owner, "Estou preocupado com " + name,
            $"Vamos mandar para {name} um recado gentil com contatos de apoio (CVV 188), sem dizer quem pediu. Não é uma denúncia e ninguém é punido.", "Enviar recado")) return;
        try
        {
            var msg = await api.Concern(userId);
            ModernDialog.ShowInfo(owner, "Obrigado por se importar 💛", msg + "\n\nE você? Cuidar de alguém também cansa. O CVV atende você também: 188, de graça, 24 h.");
        }
        catch (Exception ex) { ModernDialog.ShowError(owner, "Estou preocupado", ex.Message); }
    }

    public static void Open(string target)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true }); } catch { }
    }
}

/// <summary>v6.3 passo 4: recado de apoio com os contatos (CVV 188, SAMU 192…). Só a própria pessoa vê.</summary>
internal sealed class SupportDialog : ModernModal
{
    public SupportDialog(JsonElement e)
        : base(e.TryGetProperty("title", out var t) ? t.GetString() ?? "Você não está sozinho 💛" : "Você não está sozinho 💛", null, 520)
    {
        int y = 0, w = Width - 32;
        var text = e.TryGetProperty("text", out var x) ? x.GetString() ?? "" : "";
        var font = ModernTheme.F(10f);
        var h = TextRenderer.MeasureText(text, font, new Size(w, 2000), TextFormatFlags.WordBreak).Height + 6;
        Body.Controls.Add(new Label { Text = text, Font = font, ForeColor = ModernTheme.Text, BackColor = Color.Transparent, AutoSize = false, Bounds = new Rectangle(16, y, w, h) });
        y += h + 10;
        if (e.TryGetProperty("resources", out var res) && res.ValueKind == JsonValueKind.Array)
            foreach (var r in res.EnumerateArray())
            {
                string name = r.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                string? phone = r.TryGetProperty("phone", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
                string? url = r.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
                string detail = r.TryGetProperty("detail", out var d) ? d.GetString() ?? "" : "";
                var title = new Label { Text = name + (phone != null ? "  —  " + phone : ""), Font = ModernTheme.F(10f, FontStyle.Bold), ForeColor = ModernTheme.Text, BackColor = Color.Transparent, AutoSize = false, Bounds = new Rectangle(16, y, w, 20) };
                Body.Controls.Add(title); y += 21;
                var dh = TextRenderer.MeasureText(detail, ModernTheme.F(9f), new Size(w, 500), TextFormatFlags.WordBreak).Height + 2;
                Body.Controls.Add(new Label { Text = detail, Font = ModernTheme.F(9f), ForeColor = ModernTheme.Muted, BackColor = Color.Transparent, AutoSize = false, Bounds = new Rectangle(16, y, w, dh) });
                y += dh;
                if (url != null && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    var link = new LinkLabel { Text = url.Replace("https://", ""), AutoSize = true, Font = ModernTheme.F(9f), BackColor = Color.Transparent, LinkBehavior = LinkBehavior.HoverUnderline, Location = new Point(16, y) };
                    link.LinkColor = link.ActiveLinkColor = link.VisitedLinkColor = ModernTheme.AccentLight;
                    var target = url; link.LinkClicked += (_, _) => SupportUi.Open(target);
                    Body.Controls.Add(link); y += 20;
                }
                y += 8;
            }
        AddFooterButton("Obrigado", ButtonKind.Primary, DialogResult.OK);
        var cvv = AddFooterButton("Abrir o chat do CVV", ButtonKind.Link, DialogResult.None);
        cvv.Click += (_, _) => SupportUi.Open("https://cvv.org.br");
        SetBodyHeight(y);
    }
}
