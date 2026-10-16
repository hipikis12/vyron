namespace Vyron;

/// <summary>
/// v4.1 — O que a janela principal precisa de uma chamada/sala embutida, seja ela a sala TRTC (MainForm, canais
/// de voz dos servidores) ou a chamada de DM em P2P (P2PCallForm). Assim o painel "Voz conectada", o microfone e o
/// fone do painel do usuário funcionam igual nos dois.
/// </summary>
internal interface ICallSurface
{
    event Action? DisconnectRequested;
    event Action<bool>? MicStateChanged;
    event Action<string>? RemoteJoined;
    event Action<bool, bool>? MediaStateChanged;
    event Action<IReadOnlyCollection<string>>? SpeakingChanged;
    void SetMicMuted(bool muted);
    void SetDeafened(bool deafened);
    void Disconnect();
}
