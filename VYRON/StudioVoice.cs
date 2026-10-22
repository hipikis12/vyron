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
    readonly BlockingCollection<(int Id, string Text, string Voice, int Rate)> _queue = new(6);
    readonly Thread _thread;
    readonly Action<int, byte[]?> _done;
    volatile bool _disposed;

    /// <param name="done">Chamado da linha de fundo com o WAV (null = não deu).</param>
    public StudioVoice(Action<int, byte[]?> done)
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

    public bool Speak(int id, string text, string voice, int rate)
    {
        if (_disposed) return false;
        text = (text ?? "").Trim();
        if (text.Length == 0) return false;
        if (text.Length > 300) text = text[..300];
        return _queue.TryAdd((id, text, voice ?? "", Math.Clamp(rate, -10, 10)));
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
                byte[]? wav = null;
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
                if (!_disposed) _done(job.Id, wav);
            }
        }
        catch (Exception ex) { ErrorReporter.Crumb("estudio", "voz não abriu: " + ex.Message); }
        finally { try { synth?.Dispose(); } catch { } }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _queue.CompleteAdding(); } catch { }
    }
}
