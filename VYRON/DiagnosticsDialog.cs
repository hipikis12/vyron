using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Vyron;

/// <summary>
/// v5.6 — Painel de erros do servidor VYRON (só administradores): a lista dos erros dos últimos dias (agrupados, com
/// quantas vezes e quantas pessoas), o detalhe de cada um (pilha, o que o app estava fazendo, rastro das últimas ações)
/// e o estado do servidor agora (pessoas online, salas e em que modo estão, memória...).
/// </summary>
internal sealed class DiagnosticsDialog : ModernModal
{
    readonly ListBox _list = new() { Dock = DockStyle.Fill };
    readonly TextBox _detail = new()
    {
        Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
        BackColor = ModernTheme.InputDark, ForeColor = ModernTheme.TextNormal, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9.5f)
    };
    readonly ComboBox _days = SettingsDialog.Combo();
    readonly Label _summary = new() { Dock = DockStyle.Top, Height = 26, ForeColor = ModernTheme.Muted, Font = ModernTheme.F(9.5f), BackColor = Color.Transparent };
    readonly List<long> _ids = new();
    int _loadSeq;

    public DiagnosticsDialog() : base("Relatórios de erro do servidor", "Erros dos apps, das páginas de voz/chamada e do próprio servidor", 980)
    {
        ModernTheme.StyleList(_list);
        _list.Font = ModernTheme.F(9.5f);
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, BackColor = ModernTheme.Bg, WrapContents = false, Padding = new Padding(0, 4, 0, 4) };
        foreach (var d in new[] { "Último dia", "Últimos 3 dias", "Últimos 7 dias", "Últimos 30 dias" }) _days.Items.Add(d);
        _days.SelectedIndex = 2; _days.Width = 160; _days.Margin = new Padding(0, 4, 10, 0);
        _days.SelectedIndexChanged += async (_, _) => await LoadList();
        var refresh = new ModernButton("Atualizar", ButtonKind.Secondary) { Height = 32, Width = 100, Margin = new Padding(0, 0, 8, 0) };
        var status = new ModernButton("Estado do servidor", ButtonKind.Secondary) { Height = 32, Width = 160, Margin = new Padding(0, 0, 8, 0) };
        var copy = new ModernButton("Copiar detalhe", ButtonKind.Secondary) { Height = 32, Width = 130, Margin = new Padding(0, 0, 8, 0) };
        var clear = new ModernButton("Apagar todos", ButtonKind.Danger) { Height = 32, Width = 120, Margin = new Padding(0) };
        refresh.ClickBusy(LoadList, "Atualizando...");
        status.ClickBusy(ShowStatus, "Carregando...");
        copy.Click += (_, _) => { if (_detail.TextLength > 0) { try { Clipboard.SetText(_detail.Text); } catch { } } };
        clear.Click += async (_, _) =>
        {
            if (!ModernDialog.Confirm(this, "Apagar relatórios", "Apagar todos os relatórios de erro do servidor?", "Apagar", danger: true)) return;
            try { await clear.RunBusy(async () => { await ErrorReporter.AdminDelete("/api/diagnostics/errors"); await LoadList(); }, "Apagando..."); }
            catch (Exception ex) { ModernDialog.ShowError(this, "Relatórios de erro", ex.Message); }
        };
        top.Controls.AddRange(new Control[] { _days, refresh, status, copy, clear });

        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, BackColor = ModernTheme.Separator, SplitterWidth = 4 };
        split.Panel1.BackColor = ModernTheme.Panel; split.Panel2.BackColor = ModernTheme.InputDark;
        split.Panel1.Controls.Add(_list); split.Panel2.Controls.Add(_detail);
        Body.Controls.Add(split); Body.Controls.Add(_summary); Body.Controls.Add(top);
        Load += (_, _) => { try { split.SplitterDistance = 230; } catch { } };
        _list.SelectedIndexChanged += async (_, _) => await LoadDetail();
        AddFooterButton("Fechar", ButtonKind.Primary, DialogResult.OK);
        SetBodyHeight(600);
        Shown += async (_, _) => await LoadList();
    }

    int Days => _days.SelectedIndex switch { 0 => 1, 1 => 3, 3 => 30, _ => 7 };

    static DateTime Local(JsonNode? n) => n != null && DateTime.TryParse((string?)n, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d.ToLocalTime() : DateTime.MinValue;

    async Task LoadList()
    {
        int seq = ++_loadSeq;
        _summary.Text = "Carregando...";
        try
        {
            var arr = await ErrorReporter.AdminGet($"/api/diagnostics/errors?days={Days}") as JsonArray;
            if (seq != _loadSeq || IsDisposed) return;
            _list.BeginUpdate();
            _list.Items.Clear(); _ids.Clear();
            int total = 0;
            foreach (var e in arr ?? new JsonArray())
            {
                if (e == null) continue;
                int count = (int?)e["count"] ?? 1; total += count;
                var who = (string?)e["user"] is { Length: > 0 } u ? " • @" + u : "";
                _list.Items.Add($"{Local(e["lastAt"]):dd/MM HH:mm}   {count,4}x  {(int?)e["users"] ?? 1,2} pessoa(s)   [{e["source"]}] {e["area"]}  —  {e["kind"]}: {Flat((string?)e["message"], 140)}   (v{e["appVersion"]}{who})");
                _ids.Add((long?)e["id"] ?? 0);
            }
            _list.EndUpdate();
            _summary.Text = _ids.Count == 0 ? $"Nenhum erro nos últimos {Days} dia(s)." : $"{_ids.Count} tipos de erro, {total} ocorrência(s) nos últimos {Days} dia(s). Clique em um para ver o detalhe.";
            _detail.Text = "";
        }
        catch (Exception ex)
        {
            if (seq != _loadSeq || IsDisposed) return;
            _summary.Text = "Não foi possível carregar: " + ex.Message;
        }
    }

    async Task LoadDetail()
    {
        int i = _list.SelectedIndex;
        if (i < 0 || i >= _ids.Count) return;
        var id = _ids[i];
        try
        {
            var e = await ErrorReporter.AdminGet($"/api/diagnostics/errors/{id}");
            if (e == null || IsDisposed || _list.SelectedIndex != i) return;
            var sb = new StringBuilder();
            sb.AppendLine($"{e["source"]} • {e["area"]} • {e["kind"]}");
            sb.AppendLine($"Mensagem: {e["message"]}");
            sb.AppendLine($"Vezes: {e["count"]}   Pessoas: {e["users"]}   Primeira: {Local(e["createdAt"]):dd/MM/yyyy HH:mm:ss}   Última: {Local(e["lastAt"]):dd/MM/yyyy HH:mm:ss}");
            sb.AppendLine($"App: v{e["appVersion"]}   Windows: {e["os"]}   Usuário: {e["user"]}   Sessão: {e["session"]}");
            if ((string?)e["context"] is { Length: > 0 } ctx) { sb.AppendLine(); sb.AppendLine("O QUE ESTAVA ACONTECENDO"); sb.AppendLine(ctx); }
            if ((string?)e["stack"] is { Length: > 0 } st) { sb.AppendLine(); sb.AppendLine("DETALHE / PILHA"); sb.AppendLine(st); }
            if ((string?)e["crumbs"] is { Length: > 0 } cr) { sb.AppendLine(); sb.AppendLine("ÚLTIMAS AÇÕES (RASTRO)"); sb.AppendLine(cr); }
            _detail.Text = sb.ToString().Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
        }
        catch (Exception ex) { _detail.Text = "Não foi possível carregar o detalhe: " + ex.Message; }
    }

    async Task ShowStatus()
    {
        try
        {
            var s = await ErrorReporter.AdminGet("/api/diagnostics/status");
            if (IsDisposed) return;
            _list.ClearSelected();
            _detail.Text = "ESTADO DO SERVIDOR AGORA" + Environment.NewLine + Environment.NewLine +
                (s?.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) ?? "")
                    .Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
        }
        catch (Exception ex) { _detail.Text = "Não foi possível ler o estado do servidor: " + ex.Message; }
    }

    static string Flat(string? s, int max)
    {
        s = (s ?? "").Replace('\n', ' ').Replace('\r', ' ');
        return s.Length <= max ? s : s[..max] + "…";
    }
}
