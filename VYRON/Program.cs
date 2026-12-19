using Velopack;

namespace Vyron;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        // v3.4: precisa ser a primeira coisa do app — o instalador/atualizador (Velopack) chama o .exe
        // com argumentos especiais na instalação, atualização e desinstalação.
        // v6.93: pela Microsoft Store (MSIX) não tem Velopack nem regra de firewall por aqui (o pacote já traz a regra)
        if (!AppPaths.Packaged)
        {
            FirewallRule.HandleInstallerArgs(Environment.GetCommandLineArgs());   // v6.57: regra no firewall na instalação/atualização
            VelopackApp.Build().Run();
        }
        else try { System.IO.Directory.CreateDirectory(System.IO.Path.Combine(AppPaths.LocalAppData, "VYRON")); } catch { }

        // v6.44: laboratório da tela nativa num processo próprio (código nativo do LiveKit/FFmpeg fora do VYRON principal)
        if (Environment.GetCommandLineArgs().Contains("--native-share"))
        {
            Environment.ExitCode = Vyron.NativeShare.NativeShareProcess.Run();
            return;
        }

        // v6.24: player da TV num processo próprio (o VYRON abre e conversa com ele pela entrada/saída padrão)
        if (Environment.GetCommandLineArgs().Contains("--tv-player"))
        {
            ApplicationConfiguration.Initialize();
            ModernTheme.ApplyTheme(AppSettings.Current.Theme);
            TvPlayerForm.RunProcess();
            return;
        }

        // v7.38: um VYRON só — se já tem um aberto, ele vem para a frente e esta cópia fecha
        if (!SingleInstance.TryBecomePrimary(Environment.GetCommandLineArgs())) return;
        StartupTrace.Mark("main");

        // v5.6: captura de erros (antes de criar qualquer janela) — erros viram relatório em vez de fechar o app
        ErrorReporter.Install();

        ServerConfig.Choose();   // v6.13: só o domínio (o antigo saiu); já descobre o IP (DNS do Windows ou o seguro)
        ApplicationConfiguration.Initialize();
        SingleInstance.Listen();   // v7.38
        AutoStart.Apply();   // v7.42: abrir junto com o Windows (na bandeja)
        ModernTheme.ApplyTheme(AppSettings.Current.Theme);   // v3.9: tema VYRON escolhido (antes de abrir qualquer janela)
        ThemeSync.ApplyAtStartup();                          // v6.1: visual Premium da conta (cores e fonte), por cima do tema
        WebTooltipGuard.Start();   // v6.43: esconde dica do navegador interno que fique presa no canto da tela
        // v4.0: entra direto se a conta foi lembrada neste computador e abre a janela só depois de carregar tudo
        StartupTrace.Mark("preparado");
        Application.Run(new StartupContext());
        try { TrtcEngine.Shutdown(); }   // v3.8: a instância do TRTC vive enquanto o app estiver aberto
        catch (Exception ex) { ErrorReporter.Capture("erro", "fechar TRTC", ex); }
        ErrorReporter.Shutdown();   // v5.6: grava/manda os relatórios que faltam
    }
}
