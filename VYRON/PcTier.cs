using System.Runtime.InteropServices;

namespace Vyron;

/// <summary>
/// v7.17 — "PC fraco envia qualidade leve": antes de transmitir a tela, o VYRON olha o que este PC tem (os mesmos
/// critérios da versão web — caps.js: núcleos do processador, memória, codificador de vídeo na placa e se a placa é
/// integrada) e escolhe onde a transmissão COMEÇA. A qualidade automática continua por cima (baixa os quadros/s e,
/// no fundo do poço, a resolução). Quem tem PC forte continua indo até o limite do plano.
///
///  • Forte:  placa de vídeo dedicada com codificador e 6+ núcleos → limite do plano (até 1440p/60).
///  • Médio:  placa integrada com 6+ núcleos, ou dedicada com 4 núcleos → até 1080p, 60 quadros/s.
///  • Fraco:  placa integrada com até 4 núcleos, pouca memória (menos de 8 GB) ou dedicada com 2 núcleos → 720p, 30 quadros/s,
///            taxa menor e sem a camada extra (economiza a placa).
///  • Muito fraco: sem codificador na placa e até 4 núcleos (ou menos de 6 GB) → 540p, 20 quadros/s, pelo processador.
/// </summary>
internal static class PcTier
{
    public enum Level { Forte, Medio, Fraco, MuitoFraco }

    public sealed record Result(Level Level, int MaxHeight, int Fps, int Kbps, bool LowLayer, string Why)
    {
        public string Label => Level switch { Level.Forte => "PC forte", Level.Medio => "PC médio", Level.Fraco => "PC mais simples", _ => "PC bem simples" };
    }

    static bool? _hwEnc;
    static readonly object Gate = new();

    /// <summary>O PC tem codificador H.264 na placa? (Media Foundation; guardado depois da primeira vez)</summary>
    public static bool HasHardwareEncoder()
    {
        lock (Gate)
        {
            _hwEnc ??= SafeHw();
            return _hwEnc.Value;
        }
        static bool SafeHw() { try { return Vyron.NativeShare.MfH264Encoder.HardwareNames().Count > 0; } catch { return true; } }
    }

    public static double RamGb()
    {
        try { var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() }; if (GlobalMemoryStatusEx(ref m)) return m.ullTotalPhys / 1073741824.0; } catch { }
        return 8;
    }

    /// <summary>Regra pura (testada): núcleos, memória (GB), codificador na placa, memória própria da placa (MB), fabricante.</summary>
    public static Result Classify(int cores, double ramGb, bool hwEncoder, long dedicatedMb, uint vendor)
    {
        bool integrated = dedicatedMb < 1024 && (vendor == 0x8086 || dedicatedMb < 512);   // Intel com pouca memória própria, ou qualquer placa com < 512 MB
        string gpu = hwEncoder ? (integrated ? "placa integrada" : "placa dedicada") : "sem codificador na placa";
        string why = $"{cores} núcleos, {ramGb:0} GB, {gpu}";
        if (!hwEncoder)
            return cores <= 4 || ramGb < 6 ? new(Level.MuitoFraco, 540, 20, 2000, false, why) : new(Level.Fraco, 720, 30, 3500, false, why);
        if (ramGb < 8 && cores <= 4) return new(Level.Fraco, 720, 30, 3500, false, why);
        if (integrated) return cores <= 4 ? new(Level.Fraco, 720, 30, 3500, false, why) : new(Level.Medio, 1080, 60, 0, true, why);
        if (cores <= 2) return new(Level.Fraco, 720, 30, 3500, false, why);
        if (cores <= 4) return new(Level.Medio, 1080, 60, 0, true, why);
        return new(Level.Forte, 0, 60, 0, true, why);
    }

    /// <summary>Para o monitor que vai ser transmitido. light = a pessoa ligou "Transmitir mais leve (PC fraco)".</summary>
    public static Result ForScreen(string deviceName, bool light)
    {
        var a = Vyron.NativeShare.GpuCapture.AdapterOf(deviceName);
        var r = Classify(Environment.ProcessorCount, RamGb(), HasHardwareEncoder(), a?.DedicatedMb ?? 0, a?.Vendor ?? 0);
        if (light && r.Level < Level.Fraco)
            r = r with { Level = Level.Fraco, MaxHeight = 720, Fps = 30, Kbps = 3500, LowLayer = false, Why = r.Why + " • modo leve ligado" };
        return a == null ? r : r with { Why = r.Why + " • " + a.Value.Name };
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX { public uint dwLength, dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual; }
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
}
