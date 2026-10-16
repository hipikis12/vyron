namespace Vyron;

/// <summary>
/// v5.0 — Sala de voz de servidor, seja no Tencent (MainForm, modo vídeo) ou no servidor de mídia próprio
/// (LiveRoomForm, só áudio). A janela principal usa isto para os menus de volume/silenciar e a moderação.
/// </summary>
internal interface IServerRoom
{
    bool HasUser(int userId);
    bool IsMutedForMe(int userId);
    void SetMutedForMe(int userId, bool mute);
    int VolumeFor(int userId);
    void SetVolumeFor(int userId, int volume);
    /// <summary>v5.0.1: volume máximo da barra (Tencent 150%, servidor próprio 200%).</summary>
    int MaxVolume { get; }
    void SetServerModeration(bool mute, bool deaf, string by);
    void SetUserDeafened(int userId, bool deafened);
    void RecheckForeign();
}
