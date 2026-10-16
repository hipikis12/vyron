using Microsoft.AspNetCore.SignalR.Client;

namespace Vyron;

/// <summary>
/// v3.1 — Moderação de voz.
/// • Para você: silenciar alguém ou ajustar o volume só no seu computador (qualquer pessoa pode).
/// • No servidor (Moderador ou acima, em cargos abaixo do seu): silenciar, ensurdecer e desconectar da sala.
///   O servidor guarda o estado e o app da pessoa aplica (ela não consegue reativar pelo próprio botão).
/// </summary>
public sealed partial class ChatHomeForm
{
    bool _serverMuted, _serverDeafened;

    void RegisterModerationHandlers(HubConnection hub)
    {
        hub.On<int, bool, bool, string>("VoiceModerated", (serverId, mute, deaf, by) => BeginInvoke(() =>
        {
            if (_voiceServer?.Id != serverId) return;
            _serverMuted = mute; _serverDeafened = deaf;
            Room?.SetServerModeration(mute, deaf, by);
            SyncAudioUi();
        }));
        // v6.18: a mesma conta entrou numa sala de voz em outro aparelho (web, outro PC) — aqui sai sem voltar sozinho
        hub.On<int>("VoiceElsewhere", channelId => BeginInvoke(() => { if (_voiceChannel?.Id == channelId) VoiceTakenElsewhere(); }));
        hub.On<int, string>("VoiceKicked", (channelId, by) => BeginInvoke(() =>
        {
            if (_voiceChannel?.Id != channelId) return;
            LeaveVoice();   // v6.14: moderador tirou — não volta sozinho
            ModernDialog.ShowInfo(this, "Desconectado da sala", $"Você foi desconectado da sala de voz por {by}.");
        }));
    }

    /// <summary>v6.18: a sala foi para outro aparelho da mesma conta: sai daqui (sem "voltar para a sala" depois).</summary>
    void VoiceTakenElsewhere()
    {
        if (_voice == null || _voiceChannel == null || _voiceChannel.Id <= 0) return;
        ErrorReporter.Crumb("voz", $"a mesma conta entrou numa sala em outro aparelho: saindo da sala {_voiceChannel.Id} aqui");
        LeaveVoice();
        if (Visible && WindowState != FormWindowState.Minimized)
            ModernDialog.ShowInfo(this, "Voz em outro aparelho", "Você entrou numa sala de voz com esta conta em outro lugar (na web ou em outro computador). Aqui a voz foi desligada.\n\nPara voltar a falar por aqui, é só entrar na sala de novo.");
    }

    /// <summary>Posso moderar esta pessoa? (Moderador+, e o cargo dela é menor que o meu; ou sou eu mesmo.)</summary>
    bool CanModerate(int userId)
    {
        var me = Me;
        if (_server == null || me == null || !Can(Perm.ModerateVoice)) return false;   // v3.4: permissão "Moderar voz"
        if (userId == ClientSession.UserId) return true;
        var target = _members.Members.FirstOrDefault(x => x.UserId == userId);
        return target != null && Outranks(target);
    }

    VoiceUser? FindVoiceUser(int userId) => _sidebar.Channels.VoiceUsers.Values.SelectMany(x => x).FirstOrDefault(x => x.UserId == userId);

    IEnumerable<ToolStripItem> ModerationItems(int userId, string name)
    {
        if (!CanModerate(userId)) yield break;
        var u = FindVoiceUser(userId);
        bool sm = u?.ServerMuted == true, sd = u?.ServerDeafened == true;
        yield return ModernTheme.MakeItem(sm ? "Remover silêncio no servidor" : "Silenciar no servidor", async (_, _) => await Moderate(userId, !sm, sd), danger: !sm);
        yield return ModernTheme.MakeItem(sd ? "Remover ensurdecimento no servidor" : "Ensurdecer no servidor", async (_, _) => await Moderate(userId, sm, !sd), danger: !sd);
        if (userId != ClientSession.UserId && MoveToMenu(userId) is ToolStripMenuItem move) yield return move;   // v5.2
        if (userId != ClientSession.UserId)
            yield return ModernTheme.MakeItem("Desconectar da sala", async (_, _) =>
            {
                if (!ModernDialog.Confirm(this, $"Desconectar {name}", $"Tirar {name} da sala de voz? A pessoa poderá entrar de novo.", "Desconectar", danger: true)) return;
                try { if (_hub != null) await _hub.InvokeAsync("VoiceDisconnectUser", userId); }
                catch (Exception ex) { ModernDialog.ShowError(this, "Moderação de voz", Clean(ex.Message)); }
            }, danger: true);
    }

    async Task Moderate(int userId, bool mute, bool deafen)
    {
        try { if (_hub != null) await _hub.InvokeAsync("VoiceModerate", userId, mute, deafen); }
        catch (Exception ex) { ModernDialog.ShowError(this, "Moderação de voz", Clean(ex.Message)); }
    }

    static string Clean(string hubMessage)
    {
        const string marker = "HubException: ";
        var i = hubMessage.IndexOf(marker, StringComparison.Ordinal);
        return i >= 0 ? hubMessage[(i + marker.Length)..] : hubMessage;
    }

    /// <summary>Itens extras do menu de um bloco na sala (o MainForm passa o id TRTC).</summary>
    IEnumerable<ToolStripItem> TileModerationItems(string trtcId)
    {
        var uid = MainForm.ParseUserId(trtcId);
        if (uid == null) return Array.Empty<ToolStripItem>();
        return ModerationItems(uid.Value, ResolveTrtcUser(trtcId).Name).ToList();
    }

    /// <summary>Clique direito em quem está embaixo de uma sala de voz na barra de canais.</summary>
    ContextMenuStrip VoiceUserMenu(VoiceUser u, ChannelItem channel)
    {
        var m = ModernTheme.Menu(); m.MinimumSize = new Size(230, 0);
        bool me = u.UserId == ClientSession.UserId;
        var trtc = Room;
        bool sameRoom = trtc != null && _voiceChannel?.Id == channel.Id;
        ModernTheme.Item(m, "Perfil", (_, _) => ShowProfile(u.UserId, Cursor.Position));
        if (!me) ModernTheme.Item(m, "Enviar mensagem", async (_, _) => await OpenDmWith(u.UserId, u.Name));
        m.Items.Add(new ToolStripSeparator());
        if (me)
        {
            ModernTheme.Item(m, _micMuted ? "Reativar microfone" : "Silenciar", (_, _) => ToggleMic());
            ModernTheme.Item(m, _deafened ? "Reativar áudio" : "Desativar áudio", (_, _) => ToggleDeafen());
        }
        else if (sameRoom && trtc!.HasUser(u.UserId))
        {
            bool mutedForMe = trtc.IsMutedForMe(u.UserId);
            ModernTheme.Item(m, mutedForMe ? "Reativar áudio para você" : "Silenciar para você", (_, _) => { if (ReferenceEquals(Room, trtc)) trtc?.SetMutedForMe(u.UserId, !mutedForMe); }, danger: !mutedForMe);
            m.Items.Add(new VolumeSliderItem("Volume do usuário", trtc.VolumeFor(u.UserId), trtc.MaxVolume, v => { if (ReferenceEquals(Room, trtc)) trtc.SetVolumeFor(u.UserId, v); }));   // v5.0.1: barra
        }
        else if (!me)
            m.Items.Add(new ToolStripMenuItem("Entre na sala para silenciar só para você") { Enabled = false, Padding = new Padding(2, 5, 2, 5) });

        var mod = ModerationItems(u.UserId, u.Name).ToList();
        if (mod.Count > 0) { m.Items.Add(new ToolStripSeparator()); foreach (var it in mod) m.Items.Add(it); }
        m.Items.Add(new ToolStripSeparator());
        ModernTheme.Item(m, "Copiar nome", (_, _) => { try { Clipboard.SetText(u.Name); } catch { } });
        return m;
    }
}
