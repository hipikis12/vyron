using System.Diagnostics;
using Microsoft.AspNetCore.SignalR;
using Vyron.Server.Services;

namespace Vyron.Server.Hubs;

/// <summary>
/// v5.6 — Erros inesperados nos métodos do tempo real (SignalR) vão para os relatórios de erro.
/// HubException é resposta normal ("Sem acesso à sala.") e não conta. Também anota chamadas lentas (> 3 s),
/// que aparecem quando o servidor está sobrecarregado (útil nos testes de carga).
/// </summary>
public sealed class ErrorCaptureHubFilter : IHubFilter
{
    public async ValueTask<object?> InvokeMethodAsync(HubInvocationContext ctx, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var result = await next(ctx);
            if (sw.ElapsedMilliseconds > 3000)
                ErrorSink.CaptureMessage("Lento", "hub:" + ctx.HubMethodName, $"{ctx.HubMethodName} levou {sw.ElapsedMilliseconds} ms");
            return result;
        }
        catch (HubException) { throw; }
        catch (OperationCanceledException) { throw; }   // a conexão caiu no meio: não é defeito
        catch (Exception ex) when (DbGate.IsDbDown(ex)) { DbGate.Saw(ex); throw new HubException(DbGate.UserMessage); }   // v6.17: banco piscou → aviso claro
        catch (Exception ex)
        {
            int? uid = int.TryParse(ctx.Context.UserIdentifier, out var u) ? u : null;
            ErrorSink.Capture(ex, "hub:" + ctx.HubMethodName, $"argumentos: {ctx.HubMethodArguments.Count}", uid);
            throw;
        }
    }

    public async Task OnConnectedAsync(HubLifetimeContext ctx, Func<HubLifetimeContext, Task> next)
    {
        try { await next(ctx); }
        catch (Exception ex) when (ex is not HubException)
        {
            int? uid = int.TryParse(ctx.Context.UserIdentifier, out var u) ? u : null;
            ErrorSink.Capture(ex, "hub:conectar", null, uid);
            throw;
        }
    }

    public async Task OnDisconnectedAsync(HubLifetimeContext ctx, Exception? exception, Func<HubLifetimeContext, Exception?, Task> next)
    {
        try { await next(ctx, exception); }
        catch (Exception ex)
        {
            int? uid = int.TryParse(ctx.Context.UserIdentifier, out var u) ? u : null;
            ErrorSink.Capture(ex, "hub:desconectar", null, uid);
            throw;
        }
    }
}
