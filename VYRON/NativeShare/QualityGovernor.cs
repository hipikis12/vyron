namespace Vyron.NativeShare;

/// <summary>
/// v6.54 — Qualidade automática: se o PC não aguenta (placa ou processador fraco, ou ocupado com um jogo), baixa os
/// quadros por segundo até a transmissão ficar lisa; quando sobra folga por um tempo, tenta subir de novo.
/// Prioridade: NÃO travar, mesmo que fique com menos quadros. A resolução não muda (quem assiste não precisa recomeçar).
///
/// Um segundo é "ruim" quando: o codificador pulou mais de 5% dos quadros, a captura entregou menos de 85% do ritmo,
/// saíram menos de 80% dos quadros, ou há enxurrada de pedidos de imagem completa (quem assiste está perdendo quadros).
/// Desce 1 degrau com 3 segundos ruins nos últimos 5. Sobe 1 degrau depois de 30 s seguidos sem nenhum segundo ruim e
/// da espera de subida (começa em 60 s e dobra a cada descida, até 10 min — evita ficar subindo e descendo).
/// Usado pelo processo da tela nativa e pelo teste automático (o mesmo código).
/// </summary>
internal sealed class QualityGovernor
{
    readonly int[] _ladder;          // quadros por segundo, do melhor para o mais leve
    readonly int _top;               // degrau mais alto permitido (o que a pessoa escolheu)
    readonly Queue<bool> _recent = new();
    TimeSpan _lastChange = TimeSpan.FromSeconds(-1000), _lastDown = TimeSpan.FromSeconds(-1000), _goodSince;
    TimeSpan _upWait = TimeSpan.FromSeconds(60);

    public QualityGovernor(int[] ladder, int maxFps)
    {
        _ladder = ladder;
        _top = Array.FindIndex(ladder, f => f <= maxFps);
        if (_top < 0) _top = ladder.Length - 1;
        Index = _top;
    }

    public int Index { get; private set; }
    public int Fps => _ladder[Index];
    /// <summary>O ritmo mais alto permitido (o escolhido).</summary>
    public int TopFps => _ladder[_top];
    /// <summary>Taxa para um ritmo: menos quadros, menos bits (mas não proporcional — cada quadro fica um pouco melhor).</summary>
    public int KbpsFor(int maxKbps, int fps) => (int)(maxKbps * Math.Max(0.5, Math.Sqrt((double)fps / TopFps)));
    public int Downs { get; private set; }
    int _bottomBad;
    /// <summary>v7.17: já está no ritmo mais leve e continua ruim (8 segundos ruins a mais que bons) — hora de diminuir a resolução.</summary>
    public bool WantsSmaller => _bottomBad >= 8;
    public int Ups { get; private set; }
    /// <summary>Motivo da última troca (para o registro).</summary>
    public string LastReason { get; private set; } = "";

    /// <summary>Degraus para a placa de vídeo e para o processador.</summary>
    public static int[] GpuLadder => new[] { 60, 45, 30, 20, 15 };
    public static int[] CpuLadder => new[] { 30, 20, 15, 10 };

    /// <summary>Uma vez por segundo. Devolve o novo ritmo (quadros/s) quando muda; senão null.</summary>
    public int? Tick(TimeSpan now, double outFps, double inFps, long droppedThisSecond, bool storm)
    {
        // logo depois de uma troca o codificador ainda está se ajeitando: não julga
        if (now - _lastChange < TimeSpan.FromSeconds(4)) { _goodSince = now; return null; }

        int fps = Fps;
        string? why = droppedThisSecond > fps * 0.05 ? $"o codificador pulou {droppedThisSecond} quadros"
            : inFps < fps * 0.85 ? $"a captura só entregou {inFps:0} quadros/s"
            : outFps < fps * 0.80 ? $"só saíram {outFps:0} quadros/s"
            : storm ? "quem assiste está perdendo quadros (muitos pedidos de imagem completa)"
            : null;
        bool bad = why != null;
        bool pcBad = bad && !storm;   // v7.17: a resolução só cai pelo PC (internet de quem assiste não conta)
        if (Index == _ladder.Length - 1) _bottomBad = pcBad ? _bottomBad + 1 : Math.Max(0, _bottomBad - 1); else _bottomBad = 0;
        _recent.Enqueue(bad); while (_recent.Count > 5) _recent.Dequeue();
        if (bad) _goodSince = now;

        if (bad && _recent.Count(b => b) >= 3 && Index < _ladder.Length - 1)
        {
            Index++; Downs++; LastReason = why!;
            _lastChange = _lastDown = now; _recent.Clear(); _goodSince = now;
            if (Downs > 1) _upWait = TimeSpan.FromSeconds(Math.Min(600, _upWait.TotalSeconds * 2));
            return Fps;
        }
        if (!bad && Index > _top && now - _goodSince >= TimeSpan.FromSeconds(30) && now - _lastDown >= _upWait)
        {
            Index--; Ups++; LastReason = "sobrou folga por 30 s";
            _lastChange = now; _recent.Clear(); _goodSince = now;
            return Fps;
        }
        return null;
    }
}
