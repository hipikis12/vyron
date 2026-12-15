using Microsoft.AspNetCore.SignalR.Client;

namespace Vyron;

/// <summary>
/// v5.2 — Sala "Ausente" (AFK) dos servidores:
/// • criada junto com o servidor; lá dentro ninguém fala (o microfone fica preso no mudo);
/// • quem fica silenciado (microfone ou fone) por mais tempo que o configurado é movido para ela pelo servidor;
/// • moderadores podem mover qualquer pessoa (abaixo do cargo deles) para ela ou para outra sala ("Mover para").
/// </summary>
public sealed partial class ChatHomeForm
{
    bool _afkMuted;

    /// <summary>v5.5: mudou o tempo das mensagens temporárias nas Configurações → atualiza o aviso no campo de digitar.</summary>
    void RefreshComposerHint()
    {
        if (InDm && _dm != null) _composer.SetPlaceholder($"Conversar com @{_dm.Name}" + ExpiryHint(AppSettings.Current.ExpireDmMinutes), true, attach: true);
        else if (!_homeMode && _textChannel != null) _composer.SetPlaceholder($"Conversar em #{_textChannel.Name}" + ExpiryHint(AppSettings.Current.ExpireChannelMinutes), true);
    }

    /// <summary>v5.5: " • suas mensagens somem em 1 dia" no campo de digitar.</summary>
    static string ExpiryHint(int minutes) => minutes switch
    {
        60 => "  •  suas mensagens somem em 1 hora", 1440 => "  •  suas mensagens somem em 1 dia", 10080 => "  •  suas mensagens somem em 1 semana", _ => ""
    };
    bool MicOff => _micMuted || _deafened || _afkMuted;

    static bool IsAfk(ServerItem? server, ChannelItem c) => c.Id > 0 && server?.AfkChannelId == c.Id;

    void ShowAfkInfo() => ModernDialog.ShowInfo(this, "Sala Ausente", "Na sala Ausente ninguém fala. Entre em outra sala de voz para conversar.");

    long _lastMoveOtherAt;   // v7.87: quando soltei outra pessoa numa sala (arraste)

    void RegisterAfkHandlers(HubConnection hub)
    {
        hub.On<int, int, string, string>("VoiceMoveTo", (serverId, channelId, name, by) => BeginInvoke(new Action(async () =>
        {
            ErrorReporter.Crumb("voz", $"aviso VoiceMoveTo recebido: servidor {serverId}, sala {channelId}, por '{by}' (eu sou '{_myName}'/'{ClientSession.Username}')");
            if (_voice == null || _voiceServer?.Id != serverId || _voiceChannel == null || _voiceChannel.Id == channelId) return;
            // v7.87: acabei de arrastar outra pessoa e o aviso de "movido por mim" chegou para mim mesmo → não me move
            if (by == _myName && Environment.TickCount64 - _lastMoveOtherAt < 3000) return;
            var server = _voiceServer; var where = _voiceServerName;
            var target = (_server?.Id == serverId ? _sidebar.Channels.Items.FirstOrDefault(x => x.Id == channelId) : null)
                         ?? new ChannelItem(channelId, serverId, name, "Voice");
            await ConnectVoice(target, server, where, switching: false, quiet: string.IsNullOrWhiteSpace(by));   // mudança automática: sem janela de erro
            if (!string.IsNullOrWhiteSpace(by)) Toast($"{by} moveu você para {target.Name}");
            else if (IsAfk(server, target)) Toast("Você ficou um tempo silenciado e foi para a sala Ausente");
        })));
    }

    /// <summary>
    /// v6.11: soltou alguém numa sala de voz da lista. Você mesmo → entra nela (igual a clicar na sala);
    /// outra pessoa → o servidor confere a permissão "Moderar voz" e o cargo e manda a pessoa para lá.
    /// </summary>
    async Task DropVoiceUser(VoiceUser u, ChannelItem to)
    {
        if (u.UserId == ClientSession.UserId) { await OpenVoice(to); return; }
        _lastMoveOtherAt = Environment.TickCount64;   // v7.87: mover OUTRA pessoa não pode levar quem arrastou junto
        ErrorReporter.Crumb("voz", $"arraste: movendo {u.Name} (id {u.UserId}) para a sala {to.Id}");
        try
        {
            if (_hub == null) return;
            await _hub.InvokeAsync("VoiceMoveUser", u.UserId, to.Id);
            Toast($"{u.Name} foi para {to.Name}");
        }
        catch (Exception ex) { ModernDialog.ShowError(this, "Mover de sala", Clean(ex.Message)); }
    }

    /// <summary>Aviso rápido no painel "Voz conectada" (sem janela).</summary>
    void Toast(string text) => _sidebar.Voice.Note(text);

    /// <summary>Itens "Mover para" do menu de moderação (salas de voz do servidor, a Ausente marcada).</summary>
    ToolStripMenuItem? MoveToMenu(int userId)
    {
        if (_server == null) return null;
        int? current = null;
        foreach (var (cid, users) in _sidebar.Channels.VoiceUsers) if (users.Any(u => u.UserId == userId)) current = cid;
        if (current == null) return null;
        var rooms = _sidebar.Channels.Items.Where(c => c.Type.Equals("Voice", StringComparison.OrdinalIgnoreCase) && c.Id != current).ToList();
        if (rooms.Count == 0) return null;
        var menu = new ToolStripMenuItem("Mover para") { Padding = new Padding(2, 5, 2, 5) };
        foreach (var r in rooms.OrderBy(r => r.Id == _server.AfkChannelId).ThenBy(r => r.Position))   // v6.11: Ausente por último
        {
            var label = r.Id == _server.AfkChannelId ? $"{r.Name}  (Ausente)" : r.Name;
            var it = new ToolStripMenuItem(label) { Padding = new Padding(2, 5, 2, 5) };
            int channelId = r.Id;
            it.Click += async (_, _) =>
            {
                try { if (_hub != null) await _hub.InvokeAsync("VoiceMoveUser", userId, channelId); }
                catch (Exception ex) { ModernDialog.ShowError(this, "Mover de sala", Clean(ex.Message)); }
            };
            menu.DropDownItems.Add(it);
        }
        menu.DropDown.Renderer = new DarkMenuRenderer(); menu.DropDown.BackColor = ModernTheme.MenuBg; menu.DropDown.ForeColor = ModernTheme.TextNormal;
        ((ToolStripDropDownMenu)menu.DropDown).ShowImageMargin = false;
        return menu;
    }
}
