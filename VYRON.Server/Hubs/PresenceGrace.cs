using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using Vyron.Server.Data;
using Vyron.Server.Services;

namespace Vyron.Server.Hubs;

/// <summary>
/// v7.71 — "offline" com espera. Recarregar a página (ou o app trocar de rede) fecha a conexão do tempo real e abre outra
/// em 1–3 s. Antes, cada recarga mandava "Offline" e logo depois "Online" para todos os amigos/servidores (e o app do
/// Windows recarregava a lista de amigos a cada aviso). Agora o "Offline" só sai se a pessoa não voltar em
/// <see cref="Delay"/>; voltando antes, ninguém fica sabendo (nem do "Online", que seria repetido).
/// </summary>
public static class PresenceGrace
{
    public static TimeSpan Delay = TimeSpan.FromSeconds(15);
    static readonly ConcurrentDictionary<int, CancellationTokenSource> Pending = new();

    /// <summary>A pessoa voltou: true se havia um "Offline" esperando (então os outros nunca a viram sair).</summary>
    public static bool Cancel(int uid)
    {
        if (!Pending.TryRemove(uid, out var cts)) return false;
        try { cts.Cancel(); } catch { }
        cts.Dispose();
        return true;
    }

    /// <summary>Última conexão fechou: avisa "Offline" (e limpa a atividade) depois da espera, se ela não voltar.
    /// false = não deu para agendar (quem chama avisa na hora, como antes).</summary>
    public static bool TrySchedule(int uid, IServiceProvider requestServices)
    {
        IServiceScopeFactory scopes; IHubContext<ChatHub> hub;
        try { scopes = requestServices.GetRequiredService<IServiceScopeFactory>(); hub = requestServices.GetRequiredService<IHubContext<ChatHub>>(); }
        catch { return false; }
        var cts = new CancellationTokenSource();
        if (Pending.TryRemove(uid, out var old)) { try { old.Cancel(); } catch { } old.Dispose(); }
        Pending[uid] = cts;
        _ = Task.Run(async () =>
        {
            try { await Task.Delay(Delay, cts.Token); }
            catch (OperationCanceledException) { return; }
            if (!Pending.TryRemove(new KeyValuePair<int, CancellationTokenSource>(uid, cts))) return;
            cts.Dispose();
            if (PresenceTracker.IsOnline(uid)) return;
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var aud = await PresenceAudience.For(db, uid);
                await hub.Clients.Users(aud).SendAsync("PresenceChanged", uid, "Offline");
                if (ActivityTracker.Clear(uid)) await hub.Clients.Users(aud).SendAsync("ActivityChanged", uid, null, null);
            }
            catch (Exception e) { ErrorSink.Capture(e, "presença:offline", null, uid); }
        });
        return true;
    }
}
