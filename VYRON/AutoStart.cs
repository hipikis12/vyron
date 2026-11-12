using Microsoft.Win32;

namespace Vyron;

/// <summary>
/// v7.42 — o VYRON abre junto com o Windows, direto na bandeja (sem janela), para tocar nas chamadas e avisar de
/// mensagens mesmo que você não abra o app.
///  • Instalador (Setup.exe/Velopack): valor "VYRON" em HKCU\…\Run com "--tray" (ligado por padrão; desliga nas Configurações).
///  • Microsoft Store (MSIX): tarefa de inicialização do pacote (AppxManifest, uap5:StartupTask) — o Windows controla
///    em Configurações › Apps › Inicialização; aqui só abrimos essa tela.
/// </summary>
internal static class AutoStart
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "VYRON";

    /// <summary>Abriu sozinho no login do Windows (então fica na bandeja).</summary>
    public static bool StartedAtLogon
    {
        get
        {
            var args = Environment.GetCommandLineArgs();
            if (args.Contains("--tray")) return true;
            // MSIX: a tarefa de inicialização não passa argumentos — abriu sem nada e o Windows ligou há pouco
            return AppPaths.Packaged && args.Length <= 1 && Environment.TickCount64 < 4 * 60 * 1000;
        }
    }

    static string? Command
    {
        get
        {
            var exe = Environment.ProcessPath;
            return string.IsNullOrEmpty(exe) ? null : $"\"{exe}\" --tray";
        }
    }

    /// <summary>Está ligado? (MSIX: quem decide é o Windows — consideramos ligado.)</summary>
    public static bool Enabled
    {
        get
        {
            if (AppPaths.Packaged) return true;
            try { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue(Name) is string v && v.Length > 0; }
            catch { return false; }
        }
    }

    public static void Set(bool on)
    {
        if (AppPaths.Packaged) return;
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey, true);
            if (on && Command is string cmd) k.SetValue(Name, cmd);
            else if (!on) k.DeleteValue(Name, false);
        }
        catch (Exception ex) { ErrorReporter.Crumb("inicialização", "não gravou a abertura com o Windows: " + ex.Message); }
    }

    /// <summary>Ao abrir: aplica a escolha da pessoa (e corrige o caminho depois de uma atualização).</summary>
    public static void Apply()
    {
        if (AppPaths.Packaged) return;
        bool want = AppSettings.Current.StartWithWindows;
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            var cur = k?.GetValue(Name) as string;
            if (want && cur != Command) Set(true);
            else if (!want && cur != null) Set(false);
        }
        catch { }
    }

    /// <summary>MSIX: a tela de apps de inicialização do Windows.</summary>
    public static void OpenWindowsStartupSettings()
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true }); } catch { }
    }
}
