namespace Vyron.NativeShare;

/// <summary>
/// v6.47 — Faz o codificador seguir o LiveKit:
///  • imagem completa quando alguém pede (no máximo 1 a cada 0,5 s; pedido no meio do intervalo fica guardado). Importante: nos testes com o LiveKit, quem acabou
///    de entrar só começa a mostrar o vídeo a partir da 3ª imagem completa depois de entrar — por isso responder rápido
///    aos pedidos faz a tela aparecer em ~1 s, em vez de esperar o intervalo fixo;
///  • taxa = 95% do que a rede aguenta (no mínimo 0,3 Mbps, no máximo a taxa escolhida). Queda grande muda na hora;
///    o resto, no máximo uma vez por segundo (evita ficar trocando à toa).
/// Usado pelo processo da tela nativa e pelo teste automático (o mesmo código).
/// </summary>
internal sealed class EncoderFollower
{
    readonly int _maxBps;
    TimeSpan _lastKey = TimeSpan.FromSeconds(-10), _lastRate = TimeSpan.FromSeconds(-10);
    bool _deferred;   // v6.49: pedido que chegou antes dos 0,5 s — atende assim que der (antes era esquecido e quem acabou
                      // de entrar ficava até 10 s sem imagem, esperando a imagem completa de segurança)

    public EncoderFollower(int maxBps, int startBps) { _maxBps = maxBps; Bitrate = Math.Min(startBps, maxBps); }

    /// <summary>Taxa que o codificador está usando agora (bits/s).</summary>
    public int Bitrate { get; private set; }
    public long KeysForced { get; private set; }
    /// <summary>v6.54: está no ritmo lento por enxurrada de pedidos (sinal para a qualidade automática).</summary>
    public bool SlowActive(TimeSpan now) => now < _slowUntil;
    /// <summary>Imagens completas que saíram no ritmo mais lento (enxurrada de pedidos).</summary>
    public long KeysSlowed { get; private set; }
    readonly Queue<TimeSpan> _requests = new();
    TimeSpan _slowUntil = TimeSpan.Zero;

    public void OnFeedback(NativeScreenPublisher.Feedback fb, ulong? latestTarget, TimeSpan now, Action forceKey, Action<int> setBitrate)
    {
        // v6.53: "enxurrada" = 4 ou mais pedidos em 4 s (contando os PEDIDOS que chegam, não as imagens que saíram — na v6.52
        // isso fazia o ritmo ficar alternando). Na enxurrada: no máximo 1 imagem completa a cada 1,5 s, e o ritmo lento fica
        // por pelo menos 10 s depois do último pedido da enxurrada. Imagem completa é grande; mandar 2 por segundo só piora.
        if (fb.KeyframeRequested)
        {
            _deferred = true;
            _requests.Enqueue(now);
            while (_requests.Count > 0 && now - _requests.Peek() > TimeSpan.FromSeconds(4)) _requests.Dequeue();
            if (_requests.Count >= 4) _slowUntil = now + TimeSpan.FromSeconds(10);
        }
        bool slow = now < _slowUntil;
        var min = slow ? TimeSpan.FromMilliseconds(1500) : TimeSpan.FromMilliseconds(500);
        if (_deferred && now - _lastKey >= min)
        {
            if (slow) KeysSlowed++;
            _deferred = false; _lastKey = now; KeysForced++; forceKey();
        }
        if (latestTarget is not ulong target) return;
        int want = (int)Math.Clamp((long)(target * 0.85), 300_000L, _maxBps);   // v6.53: 85% (antes 95%) — sobra para os picos
        int cur = Bitrate;
        bool bigDrop = want < cur * 0.8;
        if (Math.Abs(want - cur) > cur * 0.05 && (bigDrop || now - _lastRate >= TimeSpan.FromSeconds(1)))
        {
            _lastRate = now; Bitrate = want; setBitrate(want);
        }
    }
}
