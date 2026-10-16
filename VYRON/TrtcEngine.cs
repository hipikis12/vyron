using trtc;

namespace Vyron;

/// <summary>
/// v3.8 — Uma única instância do TRTC para o app inteiro.
/// Antes cada sala criava e destruía a instância compartilhada do SDK. Ao trocar de sala rápido
/// (ou abrir uma chamada de DM com a sala de voz aberta), a sala antiga às vezes não era encerrada
/// e a pessoa continuava falando/ouvindo nela. Agora:
///  • só existe uma sala ativa por vez (abrir outra desconecta a anterior, como no Discord);
///  • a nova sala só entra depois que o TRTC confirma a saída da anterior (onExitRoom);
///  • eventos atrasados da sala antiga não chegam à sala nova.
/// </summary>
internal static class TrtcEngine
{
    static ITRTCCloud? _cloud;
    static TrtcCallback? _callback;
    static MainForm? _owner;          // sala (janela) dona do áudio/vídeo agora
    static volatile MainForm? _active; // recebe os eventos do TRTC (só depois de chamar Enter)
    static volatile bool _inRoom;      // enterRoom chamado e onExitRoom ainda não chegou
    static TaskCompletionSource<bool>? _exitWait;
    static int _staleExits;            // saídas que o SDK ainda não confirmou (desistimos de esperar) — ignorar quando chegarem
    static readonly object _gate = new();

    /// <summary>Instância do SDK (criada na primeira vez; destruída só quando o app fecha).</summary>
    public static ITRTCCloud? Cloud
    {
        get
        {
            if (_cloud != null) return _cloud;
            try
            {
                _cloud = ITRTCCloud.getTRTCShareInstance();
                _callback = new TrtcCallback();
                _cloud.addCallback(_callback);
            }
            catch { _cloud = null; }
            return _cloud;
        }
    }

    /// <summary>Janela da sala que recebe os eventos do TRTC (null = nenhuma).</summary>
    internal static MainForm? Active => _active;

    /// <summary>Existe uma sala de voz/chamada aberta (o teste de microfone fica bloqueado).</summary>
    public static bool InCall => _owner != null && !_owner.IsDisposed;

    /// <summary>Torna esta janela a dona do TRTC; se outra sala estiver aberta, ela é desconectada.</summary>
    public static void Acquire(MainForm form)
    {
        var old = _owner;
        if (old != null && !ReferenceEquals(old, form) && !old.IsDisposed)
        {
            try { old.ForceDisconnect("Você entrou em outra sala."); } catch { }
            Release(old);
        }
        _owner = form;
    }

    /// <summary>Espera a sala anterior terminar de sair (no máximo ~4 s).</summary>
    public static async Task WaitIdleAsync()
    {
        Task? wait;
        lock (_gate) wait = _inRoom ? (_exitWait ??= new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously)).Task : null;
        if (wait == null) return;
        if (await Task.WhenAny(wait, Task.Delay(4000)) == wait) return;
        // o SDK não confirmou a saída: pede de novo e segue
        try { _cloud?.exitRoom(); } catch { }
        if (await Task.WhenAny(wait, Task.Delay(1500)) == wait) return;
        // segue sem a confirmação; o onExitRoom atrasado dessa sala será ignorado (não derruba a sala nova)
        lock (_gate) { _inRoom = false; _staleExits++; _exitWait?.TrySetResult(true); _exitWait = null; }
    }

    /// <summary>Entra na sala (chame depois de WaitIdleAsync).</summary>
    public static void Enter(MainForm form, ref TRTCParams p, TRTCAppScene scene)
    {
        if (_cloud == null || !ReferenceEquals(_owner, form)) return;
        lock (_gate) { _inRoom = true; _exitWait = null; }
        _active = form;
        _cloud.enterRoom(ref p, scene);
    }

    /// <summary>A janela fechou/saiu: para câmera, tela e microfone e sai da sala.</summary>
    public static void Release(MainForm form)
    {
        if (!ReferenceEquals(_owner, form)) return;
        _owner = null;
        if (ReferenceEquals(_active, form)) _active = null;   // eventos atrasados da sala antiga vão para ninguém
        var c = _cloud; if (c == null) return;
        try { c.stopSystemAudioLoopback(); } catch { }   // v4.2: som do PC da transmissão
        try { c.setAudioCaptureVolume(AppSettings.Current.InputVolume); } catch { }   // o "mudo" com som do PC zera o volume do microfone
        try { c.stopScreenCapture(); } catch { }
        try { c.stopLocalPreview(); } catch { }
        try { c.stopAllRemoteView(); } catch { }
        try { c.muteAllRemoteAudio(false); } catch { }      // estados globais não passam para a próxima sala
        try { c.muteLocalAudio(false); } catch { }
        try { c.enableAudioVolumeEvaluation(false, new TRTCAudioVolumeEvaluateParams { interval = 0 }); } catch { }
        try { c.stopLocalAudio(); } catch { }
        if (_inRoom) { try { c.exitRoom(); } catch { } }
    }

    // ── chamados pelo TrtcCallback (thread do SDK) ──
    internal static void OnEnterRoom(int result)
    {
        if (result < 0) lock (_gate) { _inRoom = false; _exitWait?.TrySetResult(true); _exitWait = null; }
    }

    /// <summary>Retorna false quando é a confirmação atrasada de uma sala antiga (não repassar para a sala atual).</summary>
    internal static bool OnExitRoom()
    {
        lock (_gate)
        {
            if (_staleExits > 0) { _staleExits--; return false; }
            _inRoom = false; _exitWait?.TrySetResult(true); _exitWait = null;
            return true;
        }
    }

    /// <summary>Fechamento do app: sai da sala e libera o SDK.</summary>
    public static void Shutdown()
    {
        var c = _cloud; if (c == null) return;
        try { if (_owner != null) Release(_owner); } catch { }
        try { if (_callback != null) c.removeCallback(_callback); } catch { }
        try { ITRTCCloud.destroyTRTCShareInstance(); } catch { }
        _cloud = null; _callback = null;
    }
}
