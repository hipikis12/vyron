using System.IO;
using System.Text.Json.Nodes;

namespace Vyron;

/// <summary>v6.2 — Sessões (aparelhos conectados) e os direitos da LGPD: baixar os meus dados e excluir a conta.</summary>
public sealed partial class ChatHomeForm
{
    async Task ExportMyData()
    {
        using var save = new SaveFileDialog { Title = "Salvar os meus dados", Filter = "Arquivo JSON (*.json)|*.json", FileName = $"vyron-meus-dados-{ClientSession.Username}.json" };
        if (save.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var bytes = await _api.MyData();
            await File.WriteAllBytesAsync(save.FileName, bytes);
            ModernDialog.ShowInfo(this, "Seus dados", "Pronto! O arquivo foi salvo em:\n" + save.FileName + "\n\nEle tem dados pessoais: guarde em lugar seguro.");
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Seus dados", ex.Message); }
    }

    async Task DeleteAccount()
    {
        if (!ModernDialog.Confirm(this, "Excluir a conta",
                "Isto NÃO pode ser desfeito.\n\nApagamos e-mail, data de nascimento, perfil, foto, visual, amizades e sessões, e tiramos você de todos os servidores. " +
                "As mensagens que você mandou continuam para os outros como \"usuário excluído\".\n\nSe for dono de algum servidor, exclua-o antes.", "Continuar", danger: true)) return;
        var pass = PasswordPrompt.Show(this, "Excluir a conta", "Digite a sua senha para excluir a conta para sempre.");
        if (pass == null) return;
        try { await _api.DeleteAccount(pass); SignOut("A sua conta foi excluída."); }
        catch (Exception ex) { ModernDialog.ShowError(this, "Excluir a conta", ex.Message); }
    }
}

/// <summary>v6.2: onde a conta está conectada (app ou navegador, rede aproximada, última atividade) — encerra uma por uma.</summary>
internal sealed class SessionsDialog : ModernModal
{
    readonly ApiClient _api;
    readonly FlowLayoutPanel _list = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = ModernTheme.Bg };
    /// <summary>A pessoa encerrou a sessão deste app (precisa sair).</summary>
    public bool EndedCurrent { get; private set; }

    public SessionsDialog(ApiClient api) : base("Sessões ativas", "Onde a sua conta está conectada agora. Não reconhece alguma? Encerre e troque a senha.", 600)
    {
        _api = api;
        Body.Controls.Add(_list);
        DarkWindow.DarkScroll(_list);
        AddFooterButton("Fechar", ButtonKind.Secondary, DialogResult.Cancel);
        SetBodyHeight(380);
        Shown += async (_, _) => await LoadAsync();
    }

    static string When(DateTime? d) => d == null ? "—" : d.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm");

    async Task LoadAsync()
    {
        _list.Controls.Clear();
        _list.Controls.Add(new Label { Text = "Carregando...", ForeColor = ModernTheme.Muted, AutoSize = true, BackColor = Color.Transparent });
        List<JsonNode> rows;
        try { rows = await _api.Sessions(); }
        catch (Exception ex) { _list.Controls.Clear(); _list.Controls.Add(new Label { Text = ex.Message, ForeColor = ModernTheme.Red, AutoSize = true, BackColor = Color.Transparent }); return; }
        if (IsDisposed) return;
        _list.Controls.Clear();
        if (rows.Count == 0) { _list.Controls.Add(new Label { Text = "Nenhuma sessão registrada ainda (aparecem a partir da versão 6.2).", ForeColor = ModernTheme.Muted, AutoSize = true, MaximumSize = new Size(540, 0), BackColor = Color.Transparent }); return; }
        foreach (var s in rows)
        {
            string id = (string?)s["id"] ?? "", client = (string?)s["client"] ?? "", device = (string?)s["device"] ?? client;
            bool current = (bool?)s["current"] == true;
            var row = new Panel { Size = new Size(548, 58), BackColor = current ? ModernTheme.Blend(ModernTheme.Panel, ModernTheme.Accent, .12f) : ModernTheme.Panel, Margin = new Padding(0, 0, 0, 6) };
            row.Controls.Add(new Label { Text = (client == "web" ? "🌐  " : "🖥️  ") + device + (current ? "  •  esta sessão" : ""), Font = ModernTheme.Semibold(10f), ForeColor = ModernTheme.Text, Location = new Point(12, 8), Size = new Size(400, 20), BackColor = Color.Transparent, AutoEllipsis = true });
            row.Controls.Add(new Label
            {
                Text = $"{(client == "web" ? "Versão web" : client)} • rede {(string?)s["ipPrefix"] ?? "?"} • ativa {When((DateTime?)s["lastSeenAt"])}",
                Font = ModernTheme.F(8.75f), ForeColor = ModernTheme.Muted, Location = new Point(12, 30), Size = new Size(410, 18), BackColor = Color.Transparent, AutoEllipsis = true
            });
            var end = new ModernButton(current ? "Sair" : "Encerrar", current ? ButtonKind.Secondary : ButtonKind.Danger) { Location = new Point(436, 12), Size = new Size(100, 34) };
            end.ClickBusy(async () =>
            {
                try
                {
                    await _api.EndSession(id);
                    if (current) { EndedCurrent = true; DialogResult = DialogResult.OK; Close(); return; }
                    await LoadAsync();
                }
                catch (Exception ex) { ModernDialog.ShowError(this, "Sessões", ex.Message); }
            }, "...");
            row.Controls.Add(end);
            _list.Controls.Add(row);
        }
    }
}
