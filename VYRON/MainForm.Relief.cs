using trtc;

namespace Vyron;

/// <summary>
/// v6.39 — Sala no Tencent: escada para proteger a voz quando o PC está no limite. Vai baixando a qualidade da SUA
/// transmissão de tela (fps e resolução, pelo "custo" de cada qualidade) e, no fim, pausa só a imagem da tela.
/// A voz nunca é tocada. v6.41: quando o PC volta ao normal, sobe um degrau por vez (Recover); "Voltar à qualidade
/// anterior" desfaz tudo de uma vez.
/// </summary>
public sealed partial class MainForm
{
    readonly Stack<ScreenQuality> _reliefStack = new();   // qualidades de antes de cada degrau
    bool _reliefPaused;
    DateTime _reliefLast = DateTime.MinValue, _reliefHold = DateTime.MinValue;

    int ReliefLevel => _reliefStack.Count + (_reliefPaused ? 1 : 0);

    event Action<int, string>? _reliefChanged;
    event Action<int, string>? IVoiceRelief.ReliefChanged { add => _reliefChanged += value; remove => _reliefChanged -= value; }

    static long Cost(ScreenQuality q) => (long)q.Width * q.Height * q.Fps;

    void ApplyScreenQuality(ScreenQuality q)
    {
        _screenQuality = q;
        var enc = q.TrtcParams();
        _trtc!.setSubStreamEncoderParam(ref enc);
        ApplyScreenQos(q);
    }

    void IVoiceRelief.Relieve()
    {
        if (_trtc == null || !_inRoom || !_screenOn) return;
        var now = DateTime.UtcNow;
        if (now < _reliefHold || now - _reliefLast < TimeSpan.FromSeconds(8)) return;
        _reliefLast = now;
        var cur = _screenQuality;
        // a próxima qualidade bem mais leve (no máximo ~60% do custo de agora)
        var next = ScreenQuality.All.Where(q => Cost(q) <= Cost(cur) * 0.6).OrderByDescending(Cost).FirstOrDefault();
        string text;
        if (next != null)
        {
            try { ApplyScreenQuality(next); } catch (Exception ex) { Log("Escada: " + ex.Message); return; }
            _reliefStack.Push(cur);
            text = $"A sua tela passou para {next.Label}.";
        }
        else if (!_reliefPaused)
        {
            try { _trtc.muteLocalVideo(TRTCVideoStreamType.TRTCVideoStreamTypeSub, true); } catch { return; }
            _reliefPaused = true;
            text = "Pausei a imagem da sua tela para proteger a sua voz.";
        }
        else return;
        Log("PC no limite: " + text);
        _reliefChanged?.Invoke(ReliefLevel, "PC no limite: " + text);
    }

    /// <summary>v6.41: PC normal de novo → sobe um degrau (primeiro volta a imagem, depois a qualidade).</summary>
    void IVoiceRelief.Recover()
    {
        if (_trtc == null || ReliefLevel == 0) return;
        string text;
        try
        {
            if (_reliefPaused) { _trtc.muteLocalVideo(TRTCVideoStreamType.TRTCVideoStreamTypeSub, false); _reliefPaused = false; text = "a imagem da sua tela voltou."; }
            else
            {
                var q = _reliefStack.Pop();
                if (_screenOn) ApplyScreenQuality(q);
                text = $"a sua tela voltou para {q.Label}.";
            }
        }
        catch (Exception ex) { Log("Escada: " + ex.Message); return; }
        Log("PC normal: " + text);
        _reliefChanged?.Invoke(ReliefLevel, "PC normal: " + text);
    }

    void IVoiceRelief.SetHotNow(bool on) { }   // sala de servidor: o selo vai pelo servidor (VoiceHot)

    void IVoiceRelief.RestoreQuality()
    {
        if (ReliefLevel == 0) return;
        _reliefHold = DateTime.UtcNow.AddMinutes(3);
        try
        {
            if (_reliefPaused && _trtc != null) _trtc.muteLocalVideo(TRTCVideoStreamType.TRTCVideoStreamTypeSub, false);
            ScreenQuality? first = null;
            while (_reliefStack.Count > 0) first = _reliefStack.Pop();   // a mais antiga = a escolhida por você
            if (first != null && _trtc != null && _screenOn) ApplyScreenQuality(first);
        }
        catch { }
        _reliefStack.Clear(); _reliefPaused = false;
        _reliefChanged?.Invoke(0, "Qualidade de volta ao normal.");
    }

    /// <summary>A transmissão parou: a escada recomeça do zero na próxima.</summary>
    void ResetRelief()
    {
        bool was = ReliefLevel > 0;
        _reliefStack.Clear(); _reliefPaused = false;
        if (was) _reliefChanged?.Invoke(0, "");
    }

    public void SetUserHot(int userId, bool hot)
    {
        if (TrtcIdOf(userId) is not string id) return;
        if (_tiles.TryGetValue(id, out var t) && !t.IsLocal) t.Hot = hot;
        if (_screenTiles.TryGetValue(id, out var s) && !s.IsLocal) s.Hot = hot;
    }
}
