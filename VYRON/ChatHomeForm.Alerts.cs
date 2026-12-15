using Microsoft.AspNetCore.SignalR.Client;

namespace Vyron;

/// <summary>
/// v6.22 — Aviso "alguém entrou numa sala de voz" (o dono liga em Configurações do servidor › Avisos e arquivos; cada
/// pessoa escolhe no menu do servidor: quando a sala abrir, toda entrada, só amigos ou desligado). Com o VYRON na
/// bandeja, chega como aviso do Windows; clicar entra na sala. Também: sons do painel e "arquivo baixado".
/// </summary>
public sealed partial class ChatHomeForm
{
    static readonly (string Mode, string Label)[] AlertModes =
        { ("open", "Quando a sala abrir (primeira pessoa)"), ("all", "Toda vez que alguém entrar"), ("friends", "Só quando amigos entrarem"), ("off", "Desligado") };

    void InitAlerts()
    {
        SoundBank.Attach(this);
    }

    void RegisterAlertHandlers(HubConnection hub)
    {
        hub.On<VoiceAlertEvent>("VoiceAlert", e => BeginInvoke(() => OnVoiceAlert(e)));
        hub.On<long>("SoundsChanged", v => { _ = SoundBank.Refresh(v); });
        hub.On<FileDownloadedEvent>("FileDownloaded", e => BeginInvoke(() =>
        {
            bool here = e.Scope == "d" ? InDm && e.RoomId == _dmId : !_homeMode && e.RoomId == _channelId;
            if (here) _view.FileDownloaded(e.AttachmentId, e.UserId);
        }));
        _ = SoundBank.Refresh();
        RegisterTvHandlers(hub);   // v6.23
    }

    void OnVoiceAlert(VoiceAlertEvent e)
    {
        if (DoNotDisturb || e.UserId == ClientSession.UserId) return;
        if (_voiceChannel?.Id == e.ChannelId) return;   // já está nessa sala
        var s = AppSettings.Current;
        if (s.NotificationSound) NotifySound.Play("voiceAlert");
        if (WindowFocused) { Toast($"{e.Title} — {e.ChannelName}"); return; }   // com a janela na frente: aviso discreto
        if (s.TaskbarFlash) TaskbarAttention.Flash(this);
        if (s.DesktopNotifications)
        {
            _toastAction = () => JoinFromAlert(e.ServerId, e.ChannelId); _toastAt = DateTime.UtcNow;   // v7.38
            _tray.ShowBalloonTip(8000, e.Title, e.Body + "\nClique para entrar na sala.", ToolTipIcon.None);
        }
    }

    /// <summary>Clicou no aviso: abre o servidor e entra na sala.</summary>
    async Task JoinFromAlert(int serverId, int channelId)
    {
        var srv = _serverList.FirstOrDefault(x => x.Id == serverId);
        if (srv == null) { await LoadServers(serverId); srv = _serverList.FirstOrDefault(x => x.Id == serverId); }
        if (srv == null) return;
        if (_homeMode || _server?.Id != serverId) await SelectServer(srv);
        var ch = (await _api.Channels(serverId)).FirstOrDefault(c => c.Id == channelId && c.Type.Equals("Voice", StringComparison.OrdinalIgnoreCase));
        if (ch != null) await OpenVoice(ch);
    }

    /// <summary>Submenu "Avisos de sala de voz" no menu do servidor (só aparece se o dono ligou).</summary>
    void AddAlertMenu(ContextMenuStrip m, ServerItem s)
    {
        if (!s.VoiceAlerts) return;
        var root = new ToolStripMenuItem("🔊 Avisos de sala de voz") { ForeColor = ModernTheme.TextNormal };
        foreach (var (mode, label) in AlertModes)
        {
            var it = new ToolStripMenuItem((s.AlertMode == mode ? "✓  " : "     ") + label) { ForeColor = ModernTheme.TextNormal };
            it.Click += async (_, _) =>
            {
                try
                {
                    await _api.SetMyAlertMode(s.Id, mode);
                    var i = _serverList.FindIndex(x => x.Id == s.Id);
                    if (i >= 0) _serverList[i] = _serverList[i] with { AlertMode = mode };
                    if (_server?.Id == s.Id) _server = _server with { AlertMode = mode };
                }
                catch (Exception ex) { ModernDialog.ShowError(this, "Avisos de sala de voz", ex.Message); }
            };
            root.DropDownItems.Add(it);
        }
        m.Items.Add(root);
    }
}
