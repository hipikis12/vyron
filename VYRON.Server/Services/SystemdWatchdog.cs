using System.Net.Sockets;
using System.Text;

namespace Vyron.Server.Services;

/// <summary>
/// v7.40 — vigia do systemd (WatchdogSec=60 no serviço). O servidor avisa "estou vivo" a cada 20 s; se travar (fila de tarefas
/// parada, Kestrel sem responder), o aviso para e o systemd reinicia o serviço sozinho em até 60 s.
/// Enquanto liga (banco, índices) avisa sem conferir nada; depois de ligado, só avisa se o próprio servidor responder a um pedido
/// local (/.well-known/security.txt, sem banco) — o banco fora do ar NÃO conta como travado (isso o DbGate já trata, sem reiniciar).
/// Sem systemd (Windows, testes, docker) não faz nada.
/// </summary>
public static class SystemdWatchdog
{
    static string? Socket => Environment.GetEnvironmentVariable("NOTIFY_SOCKET");
    static volatile string? _probeUrl;
    static int _started;
    public static DateTime? LastPing { get; private set; }
    public static bool Active => !string.IsNullOrEmpty(Socket);

    /// <summary>Começa a avisar já (antes de abrir o banco). Chamar uma vez, no começo do Program.</summary>
    public static void Start()
    {
        if (!Active || Interlocked.Exchange(ref _started, 1) == 1) return;
        var t = new Thread(Loop) { IsBackground = true, Name = "vyron-vigia" };
        t.Start();
    }

    /// <summary>O servidor terminou de ligar: daqui em diante só avisa se responder de verdade.</summary>
    public static void Started(string probeUrl) { _probeUrl = probeUrl; Notify("READY=1"); }
    public static void Stopping() => Notify("STOPPING=1");

    static void Loop()
    {
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(10) };   // redirecionar para https também é resposta
        while (true)
        {
            bool alive = true;
            if (_probeUrl is string url)
            {
                try { http.GetAsync(url).GetAwaiter().GetResult().Dispose(); alive = true; }   // qualquer resposta (até 503 da manutenção) = está respondendo
                catch { alive = false; }
            }
            if (alive) { Notify("WATCHDOG=1"); LastPing = DateTime.UtcNow; }
            else Console.WriteLine("warn: vigia: o servidor não respondeu ao teste local — sem aviso ao systemd desta vez");
            Thread.Sleep(TimeSpan.FromSeconds(20));
        }
    }

    static void Notify(string state)
    {
        var path = Socket;
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            if (path[0] == '@') path = "\0" + path[1..];   // socket "abstrato" do Linux
            using var s = new System.Net.Sockets.Socket(AddressFamily.Unix, SocketType.Dgram, ProtocolType.Unspecified);
            s.Connect(new UnixDomainSocketEndPoint(path));
            s.Send(Encoding.UTF8.GetBytes(state));
        }
        catch { /* sem systemd: nada a fazer */ }
    }
}
