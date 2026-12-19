using Velopack;

namespace Vyron;

/// <summary>
/// v3.4 — Atualização automática (Velopack). O app procura versões novas em {ServerConfig.Url}/updates
/// (pasta Releases do servidor) e baixa em segundo plano.
/// v5.1 — Baixou: aparece o ícone verde de atualização na barra de cima (ao lado de minimizar). Clicar reinicia e instala.
/// Se você não clicar, ela é instalada na próxima vez que o app abrir.
/// Rodando pelo Visual Studio (sem instalar pelo Setup.exe) não faz nada.
/// </summary>
internal static class AppUpdater
{
    static bool _busy;
    static UpdateManager? _mgr;
    static UpdateInfo? _ready;

    /// <summary>Versão já baixada e pronta para instalar (null = nenhuma).</summary>
    public static string? ReadyVersion => _ready?.TargetFullRelease?.Version?.ToString();
    /// <summary>Chamado (na thread da janela) quando uma atualização fica pronta.</summary>
    public static event Action? ReadyChanged;

    public static string CurrentVersion
    {
        get
        {
            if (!AppPaths.Packaged) try { var m = new UpdateManager(ServerConfig.UpdatesUrl); if (m.IsInstalled && m.CurrentVersion != null) return m.CurrentVersion.ToString(); } catch { }
            return Application.ProductVersion.Split('+')[0];
        }
    }

    public static async Task CheckAsync(Form owner, bool userAsked = false)
    {
        // v5.9.1: se a verificação automática já está rodando e a pessoa pediu, espera ela terminar e procura de novo
        if (_busy && userAsked) { while (_busy) await Task.Delay(200); if (owner.IsDisposed) return; }
        if (_busy) return;
        // v6.93: instalado pela Microsoft Store (MSIX) — quem atualiza é a Store, o Velopack fica de fora
        if (AppPaths.Packaged)
        {
            if (userAsked && ModernDialog.Confirm(owner, "Atualizações", $"Esta é a versão da Microsoft Store ({CurrentVersion}). Ela se atualiza sozinha pela Store.\n\nPara atualizar agora: Microsoft Store › Biblioteca › Obter atualizações.", "Abrir a Microsoft Store"))
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-windows-store://downloadsandupdates") { UseShellExecute = true }); } catch { }
            return;
        }
        _busy = true;
        try
        {
            var mgr = new UpdateManager(ServerConfig.UpdatesUrl);
            if (!mgr.IsInstalled)
            {
                if (userAsked) ModernDialog.ShowInfo(owner, "Atualizações", "Esta cópia não foi instalada pelo Setup.exe, então não se atualiza sozinha.");
                return;
            }
            // v5.4: sempre a última versão publicada — se saiu outra depois da que já foi baixada, troca por ela
            var info = await mgr.CheckForUpdatesAsync();
            if (info == null)
            {
                if (_ready != null) { if (userAsked) owner.BeginInvoke(new Action(() => Apply(owner))); return; }
                if (userAsked) ModernDialog.ShowInfo(owner, "Atualizações", $"Você já está na versão mais nova ({CurrentVersion}).");
                return;
            }
            if (_ready != null && info.TargetFullRelease.Version <= _ready.TargetFullRelease.Version)
            {
                if (userAsked) owner.BeginInvoke(new Action(() => Apply(owner)));
                return;
            }
            await mgr.DownloadUpdatesAsync(info);
            _mgr = mgr; _ready = info;
            if (owner.IsDisposed) return;
            owner.BeginInvoke(new Action(() =>
            {
                ReadyChanged?.Invoke();
                if (userAsked) Apply(owner);
            }));
        }
        catch (Exception ex)
        {
            if (userAsked) ModernDialog.ShowError(owner, "Atualizações", "Não foi possível verificar atualizações: " + ex.Message);
        }
        finally { _busy = false; }
    }

    /// <summary>
    /// v5.4 — Ao abrir o app (na tela de carregamento): se há versão nova, baixa e reinicia já nela,
    /// como o Discord. Sem internet ou demorando, segue normal (o aviso aparece depois na barra de cima).
    /// Retorna true se o app vai reiniciar.
    /// </summary>
    /// <summary>v7.92: só a consulta "saiu versão nova?" (até 5 s), para rodar junto com a renovação do login na abertura.
    /// null = instalado pela Store, não instalado, servidor lento ou erro. Não baixa nada.</summary>
    public static Task<(UpdateManager Mgr, Velopack.UpdateInfo? Info)?> BeginStartupCheck()
    {
        if (AppPaths.Packaged) return Task.FromResult<(UpdateManager, Velopack.UpdateInfo?)?>(null);   // v6.93: a Store atualiza
        try
        {
            var mgr = new UpdateManager(ServerConfig.UpdatesUrl);
            if (!mgr.IsInstalled) return Task.FromResult<(UpdateManager, Velopack.UpdateInfo?)?>(null);
            return Check(mgr);
        }
        catch { return Task.FromResult<(UpdateManager, Velopack.UpdateInfo?)?>(null); }

        static async Task<(UpdateManager, Velopack.UpdateInfo?)?> Check(UpdateManager mgr)
        {
            try
            {
                var check = mgr.CheckForUpdatesAsync();
                if (await Task.WhenAny(check, Task.Delay(5000)) != check) return null;   // servidor lento: não segura a abertura
                return (mgr, await check);
            }
            catch { return null; }
        }
    }

    public static async Task<bool> UpdateOnStartupAsync(Action<string> status, Task<(UpdateManager Mgr, Velopack.UpdateInfo? Info)?>? pre = null)
    {
        if (AppPaths.Packaged) return false;   // v6.93: versão da Microsoft Store (a Store atualiza)
        try
        {
            pre ??= BeginStartupCheck();
            if (!pre.IsCompleted) status("Procurando atualizações...");
            if (await pre is not { } found || found.Info is not { } info) return false;
            var mgr = found.Mgr;
            var version = info.TargetFullRelease.Version.ToString();
            status($"Baixando a versão {version}...");
            var download = mgr.DownloadUpdatesAsync(info, p => status($"Baixando a versão {version}... {p}%"));
            if (await Task.WhenAny(download, Task.Delay(TimeSpan.FromMinutes(3))) != download) return false;
            await download;
            status($"Instalando a versão {version}...");
            mgr.ApplyUpdatesAndRestart(info);
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// Clique no ícone de atualização: antes confere se saiu uma versão ainda mais nova (baixa ela),
    /// depois confirma e reinicia instalando.
    /// </summary>
    public static async void ApplyLatest(Form owner, bool inCall = false)
    {
        if (_busy) return;
        try { await CheckAsync(owner); } catch { }
        if (owner.IsDisposed) return;
        Apply(owner, inCall);
    }

    /// <summary>Confirma e reinicia instalando a versão baixada.</summary>
    public static void Apply(Form owner, bool inCall = false)
    {
        if (_mgr == null || _ready == null) return;
        var text = $"A versão {ReadyVersion} do VYRON já foi baixada. Reiniciar agora para instalar? Leva poucos segundos." +
                   (inCall ? "\n\nDepois de reiniciar, você volta sozinho para a sala de voz em que está (chamada de DM não volta)." : "") +
                   "\n\nSe preferir, ela é instalada na próxima vez que você abrir o app.";
        if (ModernDialog.Confirm(owner, "Atualização pronta", text, "Reiniciar agora"))
            _mgr.ApplyUpdatesAndRestart(_ready);
    }
}
