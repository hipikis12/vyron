using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v7.71 — abrir/recarregar a versão web: UMA ida ao servidor em vez de 12. Devolve, por endereço, o mesmo que cada
/// rota devolveria (a página guarda e as funções de sempre usam sem pedir de novo — ver Api.prime em shared/api.js).
/// As rotas são as mesmas ações de sempre (mesmas regras e dados); uma parte que falhar volta null e a página pede só ela.
/// Conta inválida/desativada → 401 (como /api/auth/me).
/// </summary>
[Authorize, ApiController, DisableRateLimiting]
public sealed class BootController : ControllerBase
{
    [HttpGet("api/boot")]
    public async Task<IActionResult> Boot()
    {
        Response.Headers.CacheControl = "no-store";
        var me = Value(await Make<AuthController>().Me());
        if (me == null) return Unauthorized();
        var o = new Dictionary<string, object?> { ["/api/auth/me"] = me };
        // um de cada vez: todas usam o mesmo acesso ao banco desta requisição
        await Part(o, "/api/social/me", async () => Value(await Make<SocialController>().Me()));
        await Part(o, "/api/config", async () => Value(await Make<ConfigController>().Get()));
        await Part(o, "/api/billing/me", async () => Value(await Make<BillingController>().Me()));
        await Part(o, "/api/me/theme", async () => Value(await Make<ThemeController>().Get()));
        await Part(o, "/api/status", () => Task.FromResult(Value(Make<SiteStatusController>().Status())));
        await Part(o, "/api/servers", async () => await Make<ChatController>().Servers());
        await Part(o, "/api/unread", async () => Value(await Make<ChatController>().Unread()));
        await Part(o, "/api/social/dms", async () => Value(await Make<SocialController>().Dms()));
        await Part(o, "/api/vyron/inbox", async () => Value(await Make<SiteStatusController>().Inbox()));
        await Part(o, "/api/feedback/unread", async () => Value(await Make<FeedbackController>().Unread()));
        await Part(o, "/api/social/friends/pending", async () => Value(await Make<SocialController>().Pending()));
        return Ok(o);
    }

    T Make<T>() where T : ControllerBase
    {
        var c = ActivatorUtilities.CreateInstance<T>(HttpContext.RequestServices);
        c.ControllerContext = ControllerContext;
        return c;
    }

    static object? Value(IActionResult r) => r is ObjectResult { Value: var v } o && (o.StatusCode is null || (o.StatusCode >= 200 && o.StatusCode < 300)) ? v : null;

    async Task Part(Dictionary<string, object?> o, string path, Func<Task<object?>> get)
    {
        try { if (await get() is { } v) o[path] = v; }
        catch (Exception e) { ErrorSink.Capture(e, "boot", path); }   // a página pede esta parte sozinha
    }
}
