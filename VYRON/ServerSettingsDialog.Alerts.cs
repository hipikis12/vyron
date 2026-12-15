namespace Vyron;

/// <summary>
/// v6.22 — Configurações do servidor › Avisos e arquivos: aviso "alguém entrou numa sala de voz" (todas as salas ou só
/// algumas) e prazo dos arquivos (o servidor apaga arquivos mais velhos que isso).
/// </summary>
internal sealed partial class ServerSettingsDialog
{
    readonly ToggleSwitch _alertsOn = new();
    readonly CheckedListBox _alertRooms = new() { CheckOnClick = true, BorderStyle = BorderStyle.None, IntegralHeight = false };
    readonly ComboBox _retention = SettingsDialog.Combo();
    readonly ToggleSwitch _blockExec = new();   // v7.25
    static readonly int[] RetentionDays = { 0, 1, 3, 7, 15, 30, 60, 90, 180, 365 };
    ServerAlertsInfo _alerts = new();

    static string RetentionLabel(int d) => d == 0 ? "Nunca apagar" : d == 1 ? "Apagar arquivos com mais de 1 dia" : $"Apagar arquivos com mais de {d} dias";

    Panel BuildAlerts()
    {
        var p = Page("Avisos e arquivos");
        bool can = Can(Perm.ManageServer);
        var cap = ModernTheme.Caption("Aviso de sala de voz"); cap.Location = new Point(28, 64); p.Controls.Add(cap);
        _alertsOn.Location = new Point(28, 92); _alertsOn.Enabled = can; p.Controls.Add(_alertsOn);
        p.Controls.Add(new Label { Text = "Avisar os membros quando alguém entrar numa sala de voz", Font = ModernTheme.F(10.5f), ForeColor = ModernTheme.TextNormal, Bounds = new Rectangle(78, 93, 520, 22), BackColor = Color.Transparent });
        p.Controls.Add(new Label { Text = "Cada pessoa escolhe no menu do servidor como quer: quando a sala abrir (padrão), toda entrada, só amigos ou desligado. Chega no app (bandeja), na web e no celular (notificações ligadas).", Font = ModernTheme.F(9f), ForeColor = ModernTheme.Muted, Bounds = new Rectangle(28, 122, 580, 36), BackColor = Color.Transparent });
        p.Controls.Add(new Label { Text = "Salas com aviso (nenhuma marcada = todas):", Font = ModernTheme.F(9.5f), ForeColor = ModernTheme.TextNormal, Bounds = new Rectangle(28, 164, 400, 20), BackColor = Color.Transparent });
        _alertRooms.SetBounds(28, 188, 300, 120); _alertRooms.Enabled = can;
        _alertRooms.BackColor = ModernTheme.Panel; _alertRooms.ForeColor = ModernTheme.TextNormal; _alertRooms.Font = ModernTheme.F(10f);
        p.Controls.Add(_alertRooms);

        var capF = ModernTheme.Caption("Prazo dos arquivos"); capF.Location = new Point(28, 324); p.Controls.Add(capF);
        _retention.SetBounds(28, 350, 320, 30); _retention.Enabled = can;
        foreach (var d in RetentionDays) _retention.Items.Add(RetentionLabel(d));
        _retention.SelectedIndex = Math.Max(0, Array.IndexOf(RetentionDays, _server.FileRetentionDays));
        p.Controls.Add(_retention);
        p.Controls.Add(new Label { Text = "Fotos, vídeos, áudios e arquivos mais velhos que isso são apagados de todos os canais (o texto das mensagens fica). Quem envia também pode escolher um prazo menor ou \"apagar depois que baixarem\".", Font = ModernTheme.F(9f), ForeColor = ModernTheme.Muted, Bounds = new Rectangle(28, 386, 580, 36), BackColor = Color.Transparent });

        // v7.25: arquivos executáveis — sempre com aviso no chat; o dono pode bloquear o envio nos canais
        _blockExec.Location = new Point(28, 432); _blockExec.Enabled = can; p.Controls.Add(_blockExec);
        p.Controls.Add(new Label { Text = "Bloquear arquivos executáveis nos canais", Font = ModernTheme.F(10.5f), ForeColor = ModernTheme.TextNormal, Bounds = new Rectangle(78, 433, 520, 22), BackColor = Color.Transparent });
        p.Controls.Add(new Label { Text = ".exe, .msi, .bat, .ps1, .apk e parecidos. Desligado, eles podem ser enviados, mas aparecem com o aviso \"só abra se confiar em quem mandou\". Não vale para mensagens diretas.", Font = ModernTheme.F(9f), ForeColor = ModernTheme.Muted, Bounds = new Rectangle(28, 460, 580, 36), BackColor = Color.Transparent });

        var save = new ModernButton("Salvar alterações", ButtonKind.Success) { Location = new Point(28, 504), Height = 36, Width = 170, Enabled = can };
        save.ClickBusy(SaveAlerts, "Salvando...");
        p.Controls.Add(save);
        if (!can) p.Controls.Add(new Label { Text = "Você precisa da permissão Gerenciar servidor para mudar estas opções.", Font = ModernTheme.F(9.5f), ForeColor = ModernTheme.Muted, Bounds = new Rectangle(28, 550, 560, 22), BackColor = Color.Transparent });
        return p;
    }

    async Task LoadAlerts()
    {
        try { _alerts = await _api.GetServerAlerts(_server.Id); } catch { _alerts = new ServerAlertsInfo(_server.VoiceAlerts, null, _server.AlertMode, _server.FileRetentionDays); }
        _alertsOn.Checked = _alerts.Enabled;
        var only = (_alerts.ChannelIds ?? new()).ToHashSet();
        _alertRooms.Items.Clear();
        foreach (var c in _voiceRooms) _alertRooms.Items.Add("🔊 " + c.Name, only.Contains(c.Id));
        _retention.SelectedIndex = Math.Max(0, Array.IndexOf(RetentionDays, _alerts.RetentionDays));
        _blockExec.Checked = _alerts.BlockExecutables;
    }

    async Task SaveAlerts()
    {
        try
        {
            var ids = new List<int>();
            for (int i = 0; i < _alertRooms.Items.Count && i < _voiceRooms.Count; i++) if (_alertRooms.GetItemChecked(i)) ids.Add(_voiceRooms[i].Id);
            await _api.SetServerAlerts(_server.Id, _alertsOn.Checked, ids);
            int days = RetentionDays[Math.Max(0, _retention.SelectedIndex)];
            bool exec = _blockExec.Checked;
            if (days != _alerts.RetentionDays || exec != _alerts.BlockExecutables) await _api.SetFileRetention(_server.Id, days, exec);
            _alerts = _alerts with { Enabled = _alertsOn.Checked, ChannelIds = ids, RetentionDays = days, BlockExecutables = exec };
            _server = _server with { VoiceAlerts = _alertsOn.Checked, FileRetentionDays = days };
            Changed = true;
            ModernDialog.ShowInfo(this, "Servidor", "Alterações salvas.");
        }
        catch (Exception ex) { Err("Salvar avisos e arquivos", ex); }
    }
}
