using trtc;

namespace Vyron;

/// <summary>
/// v6.39 — Sala no Tencent: escada para proteger a voz quando o PC está no limite. Vai baixando a qualidade da SUA
/// transmissão de tela (fps e resolução, pelo "custo" de cada qualidade) e, no fim, pausa só a imagem da tela.
/// A voz nunca é tocada. "Voltar à qualidade anterior" desfaz.
/// </summary>
public sealed partial class MainForm
{
    int _reliefLevel;
    ScreenQuality? _reliefFrom;
    bool _reliefPaused;
    DateTime _reliefLast = DateTime.MinValue, _reliefHold = DateTime.MinValue;

    event Action<int, string>? _reliefChanged;
    event Action<int, string>? IVoiceRelief.ReliefChanged { add => _reliefChanged += value; remove => _reliefChanged -= value; }

    static long Cost(ScreenQuality q) => (long)q.Width * q.Height * q.Fps;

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
            _reliefFrom ??= cur;
            try
            {
                _screenQuality = next;
                var enc = next.TrtcParams();
                _trtc.setSubStreamEncoderParam(ref enc);
                ApplyScreenQos(next);
            }
            catch (Exception ex) { Log("Escada: " + ex.Message); return; }
            text = $"A sua tela passou para {next.Label}.";
        }
        else if (!_reliefPaused)
        {
            _reliefFrom ??= cur;
            try { _trtc.muteLocalVideo(TRTCVideoStreamType.TRTCVideoStreamTypeSub, true); } catch { return; }
            _reliefPaused = true;
            text = "Pausei a imagem da sua tela para proteger a sua voz.";
        }
        else return;
        _reliefLevel++;
        Log("PC no limite: " + text);
        _reliefChanged?.Invoke(_reliefLevel, "PC no limite: " + text);
    }

    void IVoiceRelief.RestoreQuality() => RestoreRelief(hold: true);

    void RestoreRelief(bool hold)
    {
        if (_reliefLevel == 0) return;
        if (hold) _reliefHold = DateTime.UtcNow.AddMinutes(3);
        try
        {
            if (_reliefPaused && _trtc != null) _trtc.muteLocalVideo(TRTCVideoStreamType.TRTCVideoStreamTypeSub, false);
            if (_reliefFrom != null && _trtc != null && _screenOn)
            {
                _screenQuality = _reliefFrom;
                var enc = _reliefFrom.TrtcParams();
                _trtc.setSubStreamEncoderParam(ref enc);
                ApplyScreenQos(_reliefFrom);
            }
        }
        catch { }
        _reliefLevel = 0; _reliefFrom = null; _reliefPaused = false;
        _reliefChanged?.Invoke(0, hold ? "Qualidade de volta ao normal." : "");
    }

    /// <summary>A transmissão parou: a escada recomeça do zero na próxima.</summary>
    void ResetRelief()
    {
        bool was = _reliefLevel > 0;
        _reliefLevel = 0; _reliefFrom = null; _reliefPaused = false;
        if (was) _reliefChanged?.Invoke(0, "");
    }

    public void SetUserHot(int userId, bool hot)
    {
        if (TrtcIdOf(userId) is not string id) return;
        if (_tiles.TryGetValue(id, out var t) && !t.IsLocal) t.Hot = hot;
        if (_screenTiles.TryGetValue(id, out var s) && !s.IsLocal) s.Hot = hot;
    }
}
