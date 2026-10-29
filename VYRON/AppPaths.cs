using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Vyron;

/// <summary>
/// v6.93 — Onde o VYRON guarda os arquivos dele, e se está rodando como pacote MSIX (instalado pela Microsoft Store).
/// • Instalado pelo Setup.exe (Velopack): %LocalAppData%\VYRON, como sempre.
/// • Pacote MSIX: o Windows desvia em segredo o que o app grava no AppData para a pasta do pacote
///   (%LocalAppData%\Packages\&lt;família&gt;\LocalCache\Local). Os outros programas (Explorador, ffmpeg, Piper…) não veem
///   esse desvio, então o VYRON já grava direto lá — "Abrir a pasta dos registros" e os programas que ele chama acham
///   os arquivos. Desinstalar pela Store apaga essa pasta.
/// </summary>
internal static class AppPaths
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern int GetCurrentPackageFamilyName(ref int length, StringBuilder? name);

    /// <summary>A família do pacote MSIX (ex.: "12345Fulano.VYRON_8wekyb3d8bbwe"), ou null fora do pacote.</summary>
    public static readonly string? PackageFamily = Detect();

    /// <summary>Rodando pelo pacote MSIX (Microsoft Store)? Aí quem atualiza é a Store, não o Velopack.</summary>
    public static bool Packaged => PackageFamily != null;

    /// <summary>A pasta "Local" do AppData que o VYRON usa (a de verdade, que todos os programas enxergam).</summary>
    public static readonly string LocalAppData = Packaged
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", PackageFamily!, "LocalCache", "Local")
        : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    static string? Detect()
    {
        try
        {
            int len = 0;
            if (GetCurrentPackageFamilyName(ref len, null) != 122 /* ERROR_INSUFFICIENT_BUFFER */ || len <= 0) return null;   // 15700 = sem pacote
            var sb = new StringBuilder(len);
            if (GetCurrentPackageFamilyName(ref len, sb) != 0) return null;
            var s = sb.ToString();
            return s.Length > 0 && s.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 ? s : null;
        }
        catch { return null; }   // Windows sem a função (muito antigo): não é pacote
    }
}
