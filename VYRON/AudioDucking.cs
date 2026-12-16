using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Vyron;

/// <summary>
/// v7.37 — O Windows abaixa o som do resto do PC (jogo, música, vídeo) quando percebe uma chamada de voz
/// ("Comunicações" no painel de som: reduzir 80% por padrão). Aqui:
///  • <see cref="WindowsSetting"/>: lê e muda essa opção do Windows (é do usuário, HKCU — não precisa de administrador);
///  • <see cref="OptOutOwnSessions"/>: pede ao Windows para as sessões de áudio do VYRON (e do WebView2 da sala) não
///    dispararem a atenuação (IAudioSessionControl2.SetDuckingPreference) — vale o que o Windows aceitar;
///  • <see cref="OtherAppsDucker"/>: a opção do próprio VYRON "abaixar os outros sons quando alguém falar" (desligada por
///    padrão), que abaixa só enquanto alguém fala e devolve o volume de cada programa como estava.
/// </summary>
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]   // interop COM: nada pode ser renomeado
internal static class AudioDucking
{
    const string Key = @"Software\Microsoft\Multimedia\Audio";
    const string Value = "UserDuckingPreference";   // 0 = silenciar os outros, 1 = reduzir 80% (padrão), 2 = reduzir 50%, 3 = não fazer nada

    /// <summary>A opção do Windows hoje (sem o valor gravado o Windows usa "reduzir 80%").</summary>
    public static int WindowsSetting
    {
        get
        {
            try { using var k = Registry.CurrentUser.OpenSubKey(Key); return k?.GetValue(Value) is int v ? v : 1; }
            catch { return 1; }
        }
    }

    /// <summary>O Windows está configurado para abaixar os outros sons durante chamadas?</summary>
    public static bool WindowsDucks => WindowsSetting != 3;

    /// <summary>"Não fazer nada" (true) ou volta ao que estava antes (false). Devolve se conseguiu gravar.</summary>
    public static bool SetWindowsDucking(bool off)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(Key, true);
            if (k == null) return false;
            if (off)
            {
                int cur = k.GetValue(Value) is int v ? v : 1;
                if (cur != 3) { var s = AppSettings.Current.Clone(); s.WindowsDuckingBefore = cur; AppSettings.Save(s); }
                k.SetValue(Value, 3, RegistryValueKind.DWord);
            }
            else
            {
                int before = AppSettings.Current.WindowsDuckingBefore is >= 0 and <= 2 ? AppSettings.Current.WindowsDuckingBefore : 1;
                k.SetValue(Value, before, RegistryValueKind.DWord);
            }
            ErrorReporter.Crumb("audio", off ? "atenuação do Windows desligada" : "atenuação do Windows de volta");
            return true;
        }
        catch (Exception ex) { ErrorReporter.Crumb("audio", "não deu para mudar a atenuação do Windows: " + ex.Message); return false; }
    }

    /// <summary>
    /// Pede para as sessões de som do VYRON (este processo e os filhos, como o WebView2 da sala) não dispararem a atenuação
    /// do Windows. Chamado ao entrar numa sala e de novo alguns segundos depois (a sessão do WebView2 nasce quando o som começa).
    /// </summary>
    public static void OptOutOwnSessions()
    {
        try
        {
            var mine = OwnProcessTree();
            foreach (var flow in new[] { EDataFlow.eRender, EDataFlow.eCapture })
                foreach (var role in new[] { ERole.eConsole, ERole.eCommunications })
                    ForEachSession(flow, role, (ctl, pid) => { if (mine.Contains(pid)) { try { ctl.SetDuckingPreference(true); } catch { } } });
        }
        catch (Exception ex) { ErrorReporter.Crumb("audio", "atenuação: " + ex.Message); }
    }

    internal static HashSet<int> OwnProcessTree()
    {
        var me = Environment.ProcessId;
        var set = new HashSet<int> { me };
        var parents = ScreenAudioSources.ParentMap();
        bool grew = true;
        while (grew)
        {
            grew = false;
            foreach (var (pid, parent) in parents) if (!set.Contains(pid) && set.Contains(parent) && pid != parent) { set.Add(pid); grew = true; }
        }
        return set;
    }

    /// <summary>Cada sessão de áudio do aparelho padrão (de saída ou de entrada), com o processo dono.</summary>
    internal static void ForEachSession(EDataFlow flow, ERole role, Action<IAudioSessionControl2, int> each)
    {
        IMMDeviceEnumerator? en = null; IMMDevice? dev = null; IAudioSessionManager2? mgr = null; IAudioSessionEnumerator? list = null;
        try
        {
            en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            if (en.GetDefaultAudioEndpoint(flow, role, out dev) != 0 || dev == null) return;
            var iid = typeof(IAudioSessionManager2).GUID;
            if (dev.Activate(ref iid, 0x17 /* CLSCTX_ALL */, IntPtr.Zero, out var o) != 0 || o is not IAudioSessionManager2 m) return;
            mgr = m;
            if (mgr.GetSessionEnumerator(out list) != 0 || list == null) return;
            list.GetCount(out var n);
            for (int i = 0; i < n; i++)
            {
                if (list.GetSession(i, out var c) != 0 || c is not IAudioSessionControl2 ctl) continue;
                try { ctl.GetProcessId(out var pid); each(ctl, (int)pid); }
                catch { }
                finally { Marshal.ReleaseComObject(ctl); }
            }
        }
        finally
        {
            if (list != null) Marshal.ReleaseComObject(list);
            if (mgr != null) Marshal.ReleaseComObject(mgr);
            if (dev != null) Marshal.ReleaseComObject(dev);
            if (en != null) Marshal.ReleaseComObject(en);
        }
    }

    // ── interop (Core Audio) ───────────────────────────────────
    internal enum EDataFlow { eRender = 0, eCapture = 1 }
    internal enum ERole { eConsole = 0, eMultimedia = 1, eCommunications = 2 }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCom { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(EDataFlow dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionManager2
    {
        // IAudioSessionManager
        [PreserveSig] int GetAudioSessionControl(IntPtr sessionGuid, int streamFlags, out IntPtr sessionControl);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr sessionGuid, int streamFlags, out IntPtr audioVolume);
        // IAudioSessionManager2
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessionEnum);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int sessionCount);
        [PreserveSig] int GetSession(int sessionIndex, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionControl2
    {
        // IAudioSessionControl
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out IntPtr name);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
        [PreserveSig] int GetIconPath(out IntPtr path);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
        [PreserveSig] int GetGroupingParam(out Guid groupingParam);
        [PreserveSig] int SetGroupingParam(ref Guid groupingParam, ref Guid eventContext);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr client);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr client);
        // IAudioSessionControl2
        [PreserveSig] int GetSessionIdentifier(out IntPtr id);
        [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
        [PreserveSig] int GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession();
        [PreserveSig] int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6F0B6E6DE0A2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid eventContext);
        [PreserveSig] int GetMasterVolume(out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}

/// <summary>
/// v7.37 — "Abaixar os outros sons quando alguém falar" (opção do VYRON, desligada por padrão).
/// Enquanto alguém da sala fala, o volume de cada outro programa (no aparelho de som padrão) desce para (100 − intensidade)%;
/// 0,6 s depois de todos pararem, volta devagar para o volume de antes. Os sons do Windows e o próprio VYRON não mudam.
/// Se você mexer no volume de um programa enquanto ele está abaixado, o VYRON não briga: devolve o que ele tinha antes.
/// </summary>
internal sealed class OtherAppsDucker : IDisposable
{
    static readonly Guid Ctx = new("6A3B1C2D-7E5F-4A8B-9C0D-1E2F3A4B5C6D");   // marca as mudanças do VYRON
    readonly Dictionary<int, float> _saved = new();   // processo → volume de antes
    readonly System.Threading.Timer _release;
    readonly object _gate = new();
    HashSet<int>? _mine;
    DateTime _mineAt;   // v7.90: a lista dos processos do VYRON não é refeita a cada vez que alguém fala
    bool _down, _disposed;

    public OtherAppsDucker() { _release = new System.Threading.Timer(_ => Restore(), null, Timeout.Infinite, Timeout.Infinite); }

    /// <summary>Alguém falando agora? (chamado a cada mudança de quem fala; você mesmo não conta)</summary>
    public void Speaking(bool someone)
    {
        var s = AppSettings.Current;
        if (!s.DuckOthers || _disposed) { if (_down) Restore(); return; }
        if (someone) { _release.Change(Timeout.Infinite, Timeout.Infinite); if (!_down) ThreadPool.QueueUserWorkItem(_ => Lower(Math.Clamp(s.DuckOthersPct, 10, 95))); }
        else if (_down) _release.Change(600, Timeout.Infinite);
    }

    void Lower(int pct)
    {
        lock (_gate)
        {
            if (_disposed || _down) return;
            if (_mine == null || DateTime.UtcNow - _mineAt > TimeSpan.FromMinutes(2)) { _mine = AudioDucking.OwnProcessTree(); _mineAt = DateTime.UtcNow; }   // v7.90: guarda 2 min
            float factor = (100 - pct) / 100f;
            try
            {
                AudioDucking.ForEachSession(AudioDucking.EDataFlow.eRender, AudioDucking.ERole.eConsole, (ctl, pid) =>
                {
                    if (pid == 0 || _mine.Contains(pid) || ctl.IsSystemSoundsSession() == 0) return;   // 0 = S_OK = é a sessão dos sons do sistema
                    if (ctl is not AudioDucking.ISimpleAudioVolume vol || vol.GetMasterVolume(out var cur) != 0) return;
                    _saved[pid] = cur;
                    var g = Ctx; vol.SetMasterVolume(cur * factor, ref g);
                });
            }
            catch (Exception ex) { ErrorReporter.Crumb("audio", "abaixar os outros sons: " + ex.Message); }
            _down = true;
        }
    }

    void Restore()
    {
        lock (_gate)
        {
            if (!_down) return;
            _down = false;
            if (_saved.Count == 0) return;
            try
            {
                AudioDucking.ForEachSession(AudioDucking.EDataFlow.eRender, AudioDucking.ERole.eConsole, (ctl, pid) =>
                {
                    if (!_saved.TryGetValue(pid, out var before)) return;
                    if (ctl is not AudioDucking.ISimpleAudioVolume vol) return;
                    var g = Ctx; vol.SetMasterVolume(Math.Clamp(before, 0f, 1f), ref g);
                });
            }
            catch (Exception ex) { ErrorReporter.Crumb("audio", "devolver o volume dos outros sons: " + ex.Message); }
            _saved.Clear();   // v7.90: a lista dos processos do VYRON é refeita a cada 2 min (antes: toda vez)
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        Restore();
        _disposed = true;
        _release.Dispose();
    }
}

/// <summary>v7.37: microfones do Windows (nomes curtos do WinMM, até 31 letras — basta para achar o da NVIDIA).</summary>
internal static class MicDevices
{
    /// <summary>Nome do microfone virtual do NVIDIA Broadcast (ou do antigo RTX Voice), se estiver instalado.</summary>
    public static string? NvidiaBroadcast()
    {
        try
        {
            int n = waveInGetNumDevs();
            for (int i = 0; i < n; i++)
            {
                var caps = new WAVEINCAPSW();
                if (waveInGetDevCapsW((IntPtr)i, ref caps, Marshal.SizeOf<WAVEINCAPSW>()) != 0) continue;
                var name = caps.szPname ?? "";
                if (name.Contains("NVIDIA Broadcast", StringComparison.OrdinalIgnoreCase) || name.Contains("RTX Voice", StringComparison.OrdinalIgnoreCase)) return name;
            }
        }
        catch { }
        return null;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WAVEINCAPSW
    {
        public ushort wMid, wPid; public uint vDriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname;
        public uint dwFormats; public ushort wChannels, wReserved1;
    }
    [DllImport("winmm.dll")] static extern int waveInGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int waveInGetDevCapsW(IntPtr uDeviceID, ref WAVEINCAPSW pwic, int cbwic);
}
