namespace Vyron;

/// <summary>
/// v5.3 — Sons das salas de voz: alguém entrou ou saiu da sua sala, e você conectou ou desconectou.
/// Quem está na sua sala é acompanhado pelos avisos do servidor (vale mesmo vendo outro servidor na tela);
/// trocar a sala entre só áudio e vídeo não toca nada.
/// </summary>
public sealed partial class ChatHomeForm
{
    readonly HashSet<int> _roomPeople = new();   // quem está na sua sala de voz agora (sem você)
    int _roomPeopleChannel;

    bool SoundsMuted => _deafened || _serverDeafened;

    /// <summary>Entrou numa sala do servidor: carrega quem já está lá (sem tocar nada para eles).</summary>
    async Task LoadRoomPeople(int serverId, int channelId)
    {
        _roomPeopleChannel = channelId; _roomPeople.Clear();
        try
        {
            var list = await _api.VoiceStates(serverId);
            if (_roomPeopleChannel != channelId) return;
            foreach (var m in list) if (m.ChannelId == channelId && m.UserId != ClientSession.UserId) _roomPeople.Add(m.UserId);
        }
        catch { }
    }

    /// <summary>Chamado para todo aviso de "quem está em cada sala" (antes de filtrar pelo servidor na tela).</summary>
    void RoomSoundFor(VoiceMemberItem m, bool joined)
    {
        if (_voice == null || _voiceChannel == null || _voiceChannel.Id <= 0 || m.UserId == ClientSession.UserId) return;
        if (_roomPeopleChannel != _voiceChannel.Id) return;
        bool was = _roomPeople.Contains(m.UserId);
        bool now = joined && m.ChannelId == _voiceChannel.Id;
        if (now) _roomPeople.Add(m.UserId); else _roomPeople.Remove(m.UserId);
        if (now && !was) { if (!SoundsMuted) VoiceSounds.Join("otherJoin"); }
        else if (!now && was) { if (!SoundsMuted) VoiceSounds.Leave("otherLeave"); }
    }
}
