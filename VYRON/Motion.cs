using System.Runtime.InteropServices;

namespace Vyron;

/// <summary>
/// v7.91: "Reduzir animações" — GIFs parados no primeiro quadro (tocam com o mouse em cima), nomes com efeito de cor
/// parada e sem os efeitos de entrada. Liga pela opção em Aparência ou sozinho quando o Windows está com
/// "Efeitos de animação" desligado (Configurações → Acessibilidade → Efeitos visuais).
/// </summary>
internal static class Motion
{
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool SystemParametersInfo(uint action, uint param, out bool value, uint winIni);
    const uint SPI_GETCLIENTAREAANIMATION = 0x1042;

    static bool _winOff;
    static long _checkedAt = long.MinValue;

    /// <summary>O Windows está com as animações desligadas (conferido no máximo a cada 30 s).</summary>
    public static bool WindowsOff
    {
        get
        {
            var now = Environment.TickCount64;
            if (now - _checkedAt > 30_000)
            {
                _checkedAt = now;
                try { _winOff = SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, out var on, 0) && !on; } catch { _winOff = false; }
            }
            return _winOff;
        }
    }

    public static bool Reduced => AppSettings.Current.ReduceMotion || WindowsOff;
}
