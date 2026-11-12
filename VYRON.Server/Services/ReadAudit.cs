using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Vyron.Server.Data;

namespace Vyron.Server.Services;

/// <summary>
/// v7.41 — trilha de LEITURA no painel: além do que a equipe muda (já registrado desde a v6.2), agora também fica no
/// "📜 Registro" quem ABRIU dados pessoais — ficha de alguém, lista de contas e e-mails, pedidos de selo (CPF mascarado),
/// denúncias, conversa com a equipe, assinantes e relatório de erro com o usuário (as disputas trazem a conversa do ticket).
/// Num vazamento dá para saber quem viu o quê e quando. A mesma tela aberta de novo em 10 min não repete a linha.
/// </summary>
public sealed class ReadAudit(RequestDelegate next)
{
    static readonly (Regex Path, string Label)[] Sensitive =
    {
        (new Regex(@"^/api/admin/users/\d+/record$", RegexOptions.Compiled), "ficha da pessoa"),
        (new Regex(@"^/api/admin/users$", RegexOptions.Compiled), "lista de contas"),
        (new Regex(@"^/api/admin/emails$", RegexOptions.Compiled), "e-mails das contas"),
        (new Regex(@"^/api/admin/shop-trust$", RegexOptions.Compiled), "selos das lojas e disputas"),
        (new Regex(@"^/api/admin/reports(/|$)", RegexOptions.Compiled), "denúncias"),
        (new Regex(@"^/api/admin/feedback(/|$)", RegexOptions.Compiled), "conversa com a equipe"),
        (new Regex(@"^/api/admin/subscribers$", RegexOptions.Compiled), "assinantes e pagamentos"),
        (new Regex(@"^/api/diagnostics/errors/\d+$", RegexOptions.Compiled), "relatório de erro"),
    };
    static readonly ConcurrentDictionary<string, DateTime> Recent = new();

    public async Task InvokeAsync(HttpContext c)
    {
        await next(c);
        if (!HttpMethods.IsGet(c.Request.Method) || c.Response.StatusCode >= 400) return;
        var path = c.Request.Path.Value ?? "";
        if (!path.StartsWith("/api/", StringComparison.Ordinal)) return;
        string? label = null;
        foreach (var (re, l) in Sensitive) if (re.IsMatch(path)) { label = l; break; }
        if (label == null || !int.TryParse(c.User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid)) return;
        var q = c.Request.Query.Where(kv => kv.Key is "q" or "filter" or "id" or "userId").Select(kv => kv.Key + "=" + kv.Value).ToList();
        var detail = path + (q.Count > 0 ? "?" + string.Join("&", q) : "");
        var key = uid + " " + detail; var now = DateTime.UtcNow;
        if (Recent.TryGetValue(key, out var at) && now - at < TimeSpan.FromMinutes(10)) return;
        if (Recent.Count > 20_000) Recent.Clear();
        Recent[key] = now;
        try { await AdminGate.Audit(c.RequestServices.GetRequiredService<AppDbContext>(), c, uid, "Viu: " + label, detail); }
        catch { /* o registro nunca derruba a resposta (ela já foi enviada) */ }
    }
}
