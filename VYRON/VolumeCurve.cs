namespace Vyron;

/// <summary>
/// v7.37 — Volume de cada pessoa como o ouvido percebe. Antes a barra era linear (50% = metade da força do som), e o ouvido
/// quase não nota diferença de 100% até ~20%: na prática só o finalzinho da barra fazia efeito. Agora até 100% a barra segue
/// uma curva cúbica (a mesma ideia do controle de volume do Linux/PulseAudio): 50% ≈ -18 dB, 75% ≈ -7,5 dB, 25% ≈ -36 dB.
/// Acima de 100% (até 200%) continua amplificando em linha reta até 2× (+6 dB).
/// </summary>
internal static class VolumeCurve
{
    /// <summary>Barra (0–200%) → ganho (0 a 2).</summary>
    public static double Gain(int pct) => pct <= 0 ? 0 : pct <= 100 ? Math.Pow(pct / 100.0, 3) : 1 + (Math.Min(pct, 200) - 100) / 100.0;
    /// <summary>Barra → valor para o SDK que espera "100 = normal" (Tencent: 0–150).</summary>
    public static int Sdk(int pct) => (int)Math.Round(Gain(pct) * 100);
    /// <summary>Volume guardado na escala antiga (linear) → posição na barra nova com o mesmo som.</summary>
    public static int FromOldLinear(int pct) => pct <= 0 || pct >= 100 ? pct : Math.Clamp((int)Math.Round(100 * Math.Cbrt(pct / 100.0)), 1, 100);
}
