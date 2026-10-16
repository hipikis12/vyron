using System.Runtime.InteropServices;

namespace Vyron;

/// <summary>
/// v5.8.1 — Este computador tem câmera? Consulta a lista de dispositivos do Windows (categorias de vídeo/câmera do
/// kernel streaming) sem abrir a câmera, então não acende a luz dela nem pede permissão. Resultado guardado por 15 s.
/// </summary>
internal static class CameraProbe
{
    static readonly Guid KsCategoryVideoCamera = new("E5323777-F976-4F5B-9B55-B94699C46E44");   // Windows 10+
    static readonly Guid KsCategoryVideo = new("6994AD05-93EF-11D0-A3CC-00A0C9223196");
    static readonly Guid KsCategoryCapture = new("65E8773D-8F56-11D0-A3B9-00A0C9223196");
    static bool? _cached; static DateTime _at;

    public static bool HasCamera()
    {
        if (_cached is bool b && DateTime.UtcNow - _at < TimeSpan.FromSeconds(15)) return b;
        bool found;
        try { found = Any(KsCategoryVideoCamera) || (Any(KsCategoryVideo) && Any(KsCategoryCapture)); }
        catch { found = true; }   // na dúvida não bloqueia o botão
        _cached = found; _at = DateTime.UtcNow;
        return found;
    }

    static bool Any(Guid category)
    {
        var g = category;
        var set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (set == IntPtr.Zero || set == new IntPtr(-1)) throw new InvalidOperationException("SetupDi indisponível");
        try
        {
            var data = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
            return SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, 0, ref data);
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
    }

    const int DIGCF_PRESENT = 0x2, DIGCF_DEVICEINTERFACE = 0x10;

    [StructLayout(LayoutKind.Sequential)]
    struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public int Flags; public IntPtr Reserved; }

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, int flags);
    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid, int memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);
    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);
}
