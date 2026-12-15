using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;

namespace Vyron;

/// <summary>
/// v7.38 — Um VYRON só por usuário do Windows. Se já tem um aberto, a cópia nova só avisa o que estava aberto
/// (pelo "cano" local, que só o mesmo usuário do Windows consegue abrir) e fecha na hora; o aberto vem para a frente.
/// Acontecia ao clicar no aviso do Windows depois que ele já tinha ido para a central de notificações: o Windows abria o
/// VYRON de novo em vez de usar o que estava aberto. Vale também para o atalho, o menu Iniciar e a versão da Microsoft Store.
/// </summary>
internal static class SingleInstance
{
    static readonly string Id = "VYRON-" + Hash(Environment.UserDomainName + "\\" + Environment.UserName);
    static Mutex? _mutex;
    static Control? _ui;
    static readonly Queue<string[]> Early = new();
    static Action<string[]>? _handler;

    /// <summary>true = este é o VYRON principal (segue abrindo); false = já tinha um aberto (ele foi avisado; esta cópia fecha).</summary>
    public static bool TryBecomePrimary(string[] args)
    {
        try
        {
            _mutex = new Mutex(true, @"Local\" + Id, out bool created);
            if (created) return true;
            _mutex.Dispose(); _mutex = null;
        }
        catch { return true; }   // sem como saber: abre (melhor duas janelas que nenhuma)
        // já tem um: manda os argumentos para ele (tenta por até ~5 s: ele pode estar abrindo agora)
        for (int i = 0; i < 10; i++)
        {
            try
            {
                using var pipe = new NamedPipeClientStream(".", Id, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
                pipe.Connect(500);
                using var reader = new StreamReader(pipe, Encoding.UTF8, false, 1024, leaveOpen: true);
                using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
                // o principal diz quem é: esta cópia (aberta pela pessoa agora) deixa ele vir para a frente
                if (int.TryParse(reader.ReadLine(), out var pid)) AllowSetForegroundWindow(pid);
                writer.WriteLine(string.Join("\u001f", args.Skip(1).Select(a => a.Replace('\n', ' ').Replace('\u001f', ' '))));
                reader.ReadLine();   // "ok"
                return false;
            }
            catch { Thread.Sleep(400); }
        }
        return false;   // não respondeu: não abre uma segunda cópia mesmo assim
    }

    /// <summary>Começa a ouvir as cópias novas (chamar depois de ApplicationConfiguration.Initialize, na thread da interface).</summary>
    public static void Listen()
    {
        if (_mutex == null || _ui != null) return;
        _ui = new Control(); _ui.CreateControl();   // para voltar à thread da interface
        var t = new Thread(Loop) { IsBackground = true, Name = "VYRON - um só aberto" };
        t.Start();
    }

    /// <summary>Quem trata o aviso (a janela principal, quando existir). Avisos que chegaram antes ficam guardados.</summary>
    public static void SetHandler(Action<string[]>? handler)
    {
        _handler = handler;
        if (handler == null) return;
        lock (Early) while (Early.Count > 0) handler(Early.Dequeue());
    }

    static void Loop()
    {
        while (true)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(Id, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                pipe.WaitForConnection();
                using var reader = new StreamReader(pipe, Encoding.UTF8, false, 1024, leaveOpen: true);
                using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
                writer.WriteLine(Environment.ProcessId);
                var line = reader.ReadLine() ?? "";
                writer.WriteLine("ok");
                var args = line.Length == 0 ? Array.Empty<string>() : line.Split('\u001f');
                _ui?.BeginInvoke(() => Deliver(args));
            }
            catch (Exception ex) { ErrorReporter.Crumb("app", "aviso de outra cópia: " + ex.Message); Thread.Sleep(500); }
        }
    }

    static void Deliver(string[] args)
    {
        ErrorReporter.Crumb("app", "abriram o VYRON de novo: trazendo esta janela para a frente");
        if (_handler != null) { _handler(args); return; }
        lock (Early) Early.Enqueue(args);
        // ainda sem a janela principal (entrando / carregando): traz para a frente o que estiver aberto
        foreach (Form f in Application.OpenForms)
        {
            if (f.IsDisposed || !f.Visible) continue;
            if (f.WindowState == FormWindowState.Minimized) f.WindowState = FormWindowState.Normal;
            f.Activate();
            break;
        }
    }

    /// <summary>Antes de reiniciar o próprio app: solta a vaga (a cópia nova abre normalmente).</summary>
    public static void Release()
    {
        try { _mutex?.ReleaseMutex(); } catch { }
        try { _mutex?.Dispose(); } catch { }
        _mutex = null;
    }

    static string Hash(string s) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(s.ToLowerInvariant())))[..16];

    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int processId);
}
