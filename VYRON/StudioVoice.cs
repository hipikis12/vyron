using System.Collections.Concurrent;
using System.IO;
using System.Speech.Synthesis;

namespace Vyron;

/// <summary>
/// v6.61 — Voz do Estúdio (lê o chat da live): usa as vozes instaladas no Windows (de graça, roda no PC, sem internet).
/// O texto vira um áudio WAV aqui e vai para a página do Estúdio, que toca dentro da mistura (entra na gravação e no ao
/// vivo, não só nos alto-falantes). Uma fila curta numa linha de fundo: se o chat vier rápido demais, o resto é descartado.
/// O texto é lido como texto simples (nada de comandos de voz escondidos na mensagem).
/// </summary>
internal sealed class StudioVoice : IDisposable
{
    readonly BlockingCollection<(int Id, string Text, string Voice, int Rate, string Engine, string Extra)> _queue = new(6);
    readonly Thread _thread;
    readonly Action<int, byte[]?, string?> _done;
    StudioPiper? _piper;   // v6.66
    volatile bool _disposed;

    /// <param name="done">Chamado da linha de fundo com o WAV (null = não deu) e um aviso (o motor escolhido falhou e
    /// a frase saiu na voz do Windows), ou null.</param>
    public StudioVoice(Action<int, byte[]?, string?> done)
    {
        _done = done;
        _thread = new Thread(Run) { IsBackground = true, Name = "VYRON voz do Estúdio" };
        _thread.Start();
    }

    /// <summary>Vozes instaladas (português primeiro).</summary>
    public static object[] Voices()
    {
        try
        {
            using var s = new SpeechSynthesizer();
            return s.GetInstalledVoices().Where(v => v.Enabled)
                .Select(v => v.VoiceInfo)
                .OrderByDescending(v => v.Culture.Name.Equals("pt-BR", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(v => v.Culture.TwoLetterISOLanguageName == "pt")
                .Select(v => (object)new { name = v.Name, lang = v.Culture.Name, female = v.Gender == VoiceGender.Female })
                .ToArray();
        }
        catch { return Array.Empty<object>(); }
    }

    /// <param name="engine">"windows" (padrão), "piper" (extra = caminho da voz .onnx), "azure" (extra = nome da voz) ou
    /// "eleven" (extra = "id da voz|modelo|letras por dia").</param>
    public bool Speak(int id, string text, string voice, int rate, string engine = "windows", string extra = "")
    {
        if (_disposed) return false;
        text = (text ?? "").Trim();
        if (text.Length == 0) return false;
        if (text.Length > 300) text = text[..300];
        return _queue.TryAdd((id, text, voice ?? "", Math.Clamp(rate, -10, 10), engine ?? "windows", extra ?? ""));
    }

    void Run()
    {
        SpeechSynthesizer? synth = null;
        try
        {
            synth = new SpeechSynthesizer();
            var installed = synth.GetInstalledVoices().Where(v => v.Enabled).Select(v => v.VoiceInfo.Name).ToHashSet();
            string current = "";
            foreach (var job in _queue.GetConsumingEnumerable())
            {
                if (_disposed) break;
                byte[]? wav = null; string? warn = null;
                // v6.66: Piper (no PC) ou Azure (pela internet); se falhar, a frase sai na voz do Windows
                if (job.Engine == "piper")
                {
                    try
                    {
                        var err = !StudioPiper.Installed ? "O Piper não está instalado." : StudioPiper.CheckVoice(job.Extra);
                        if (err == null) { _piper ??= new StudioPiper(); wav = _piper.Speak(job.Text, job.Extra, job.Rate); if (wav == null) err = "O Piper não respondeu."; }
                        if (err != null) warn = err + " Usando a voz do Windows.";
                    }
                    catch (Exception ex) { warn = "O Piper parou (" + ex.Message + "). Usando a voz do Windows."; }
                }
                else if (job.Engine == "azure")
                {
                    var (w, err) = StudioAzureTts.Speak(job.Text, job.Extra, job.Rate);
                    wav = w; if (err != null) warn = err + " Usando a voz do Windows.";
                }
                else if (job.Engine == "eleven")   // v6.69: extra = "voz|modelo|limite por dia"
                {
                    var p = job.Extra.Split('|');
                    var (w, err) = StudioEleven.Speak(job.Text, p[0] + "|" + (p.Length > 1 ? p[1] : ""), job.Rate, p.Length > 2 && int.TryParse(p[2], out var lim) ? lim : 20000);
                    wav = w; if (err != null) warn = err + " Usando a voz do Windows.";
                }
                if (wav != null) { if (!_disposed) _done(job.Id, wav, warn); continue; }
                try
                {
                    if (job.Voice.Length > 0 && job.Voice != current && installed.Contains(job.Voice)) { synth.SelectVoice(job.Voice); current = job.Voice; }
                    synth.Rate = job.Rate;
                    using var ms = new MemoryStream();
                    synth.SetOutputToWaveStream(ms);
                    synth.Speak(job.Text);
                    synth.SetOutputToNull();
                    wav = ms.ToArray();
                    if (wav.Length > 8 * 1024 * 1024) wav = null;   // fala longa demais
                }
                catch (Exception ex) { ErrorReporter.Crumb("estudio", "voz: " + ex.Message); }
                if (!_disposed) _done(job.Id, wav, warn);
            }
        }
        catch (Exception ex) { ErrorReporter.Crumb("estudio", "voz não abriu: " + ex.Message); }
        finally { try { synth?.Dispose(); } catch { } try { _piper?.Dispose(); } catch { } }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _queue.CompleteAdding(); } catch { }
    }
}
