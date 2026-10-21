using System.Diagnostics;

namespace Vyron;

/// <summary>
/// v6.57 — Regra no Firewall do Windows para o VYRON receber a transmissão de tela/voz direto (UDP) sem o Windows
/// perguntar na primeira vez ("Permitir acesso à rede?"). Criada pelo instalador/atualizador (Velopack chama o .exe com
/// --veloapp-install / --veloapp-updated): o Windows pede permissão de administrador UMA vez; se a pessoa negar, tudo
/// funciona igual (a regra só evita a pergunta do Windows). Se a regra já existe para este .exe, não pede nada.
/// Desinstalar tira a regra (--veloapp-uninstall).
/// </summary>
internal static class FirewallRule
{
    const string Name = "VYRON";

    /// <summary>Chamado antes do Velopack (que encerra o processo nesses argumentos). Não espera: o hook tem 15–30 s.</summary>
    public static void HandleInstallerArgs(string[] args)
    {
        try
        {
            if (args.Any(a => a is "--veloapp-install" or "--veloapp-updated")) Ensure();
            else if (args.Contains("--veloapp-uninstall")) Remove();
        }
        catch { /* nunca atrapalha a instalação */ }
    }

    static string? Exe => Environment.ProcessPath;

    /// <summary>Já existe a regra para este .exe? (ler as regras não precisa de administrador)</summary>
    static bool Exists(string exe)
    {
        try
        {
            var t = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
            if (t == null) return false;
            dynamic policy = Activator.CreateInstance(t)!;
            dynamic r = policy.Rules.Item(Name);   // INetFwRules.Item: a regra com esse nome (erro se não existe)
            string? app = r.ApplicationName;
            return app != null && string.Equals(app, exe, StringComparison.OrdinalIgnoreCase) && (int)r.Direction == 1 /* entrada */ && (bool)r.Enabled;
        }
        catch { }
        return false;
    }

    static void Ensure()
    {
        var exe = Exe;
        if (string.IsNullOrEmpty(exe) || Exists(exe)) return;
        // uma janela de administrador só: tira a regra antiga (outro caminho) e cria a nova
        Elevated($"/c netsh advfirewall firewall delete rule name=\"{Name}\" >nul 2>&1 & netsh advfirewall firewall add rule name=\"{Name}\" dir=in action=allow program=\"{exe}\" enable=yes profile=any >nul 2>&1");
    }

    static void Remove()
    {
        var exe = Exe;
        if (string.IsNullOrEmpty(exe) || !Exists(exe)) return;
        Elevated($"/c netsh advfirewall firewall delete rule name=\"{Name}\" >nul 2>&1");
    }

    static void Elevated(string cmdArgs)
    {
        try
        {
            Process.Start(new ProcessStartInfo("cmd.exe", cmdArgs) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
        }
        catch { /* a pessoa negou o administrador: o Windows pergunta sozinho na primeira transmissão */ }
    }
}
