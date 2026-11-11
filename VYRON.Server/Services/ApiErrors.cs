using Microsoft.AspNetCore.Mvc;

namespace Vyron.Server.Services;

/// <summary>
/// v7.40 — respostas de erro da API sempre curtas e iguais: uma frase para a pessoa e um código.
/// Nada de nome de tipo do .NET, caminho de arquivo, linha do JSON ou texto de exceção — isso vai só para os
/// relatórios de erro do painel (ErrorSink). Formato: { title, detail, status, code } (a web lê "title", o app do Windows "detail").
/// </summary>
public static class ApiErrors
{
    public static ObjectResult Result(int status, string message, string code) =>
        new(new { title = message, detail = message, status, code }) { StatusCode = status };

    /// <summary>Falha de um serviço (voz, Tencent…): grava o detalhe nos relatórios e devolve só a frase genérica.</summary>
    public static ObjectResult Unavailable(ControllerBase c, Exception ex, string area, string message = "A voz não está disponível agora. Tente de novo em instantes.")
    {
        int? uid = int.TryParse(c.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var u) ? u : null;
        ErrorSink.Capture(ex, area, null, uid);
        return Result(503, message, "V503");
    }

    /// <summary>
    /// Pedido com dados inválidos. As mensagens escritas por nós (atributos dos DTOs, em português) continuam; as do leitor de
    /// JSON ("The JSON value could not be converted to System.Int32. Path: $.x | LineNumber…") viram "formato inválido".
    /// </summary>
    public static IActionResult Invalid(ActionContext ctx)
    {
        var errors = new Dictionary<string, string[]>();
        foreach (var (key, entry) in ctx.ModelState)
        {
            if (entry.Errors.Count == 0) continue;
            var field = Clean(key);
            errors[field.Length == 0 ? "pedido" : field] = entry.Errors.Select(e => Safe(e, field)).Distinct().ToArray();
        }
        var first = errors.Values.SelectMany(x => x).FirstOrDefault() ?? "Dados inválidos no pedido.";
        return new BadRequestObjectResult(new { title = first, detail = first, status = 400, code = "E400", errors });
    }

    static string Clean(string key)
    {
        var k = key.TrimStart('$').TrimStart('.');
        if (k.StartsWith("r.", StringComparison.Ordinal)) k = k[2..];
        return new string(k.Where(ch => char.IsLetterOrDigit(ch) || ch is '.' or '_' or '[' or ']').ToArray());
    }

    static string Safe(Microsoft.AspNetCore.Mvc.ModelBinding.ModelError e, string field)
    {
        var m = e.ErrorMessage ?? "";
        bool framework = e.Exception != null || m.Length == 0 || m.Contains("System.", StringComparison.Ordinal) || m.Contains("Path:", StringComparison.Ordinal)
            || m.Contains("LineNumber", StringComparison.Ordinal) || m.StartsWith("The ", StringComparison.Ordinal) || m.Contains(" field is required", StringComparison.Ordinal)
            || m.Contains("JSON", StringComparison.Ordinal) || m.Contains('/') || m.Contains('\\');
        if (!framework) return m.Length > 200 ? m[..200] : m;
        if (m.Contains(" field is required", StringComparison.Ordinal)) return field.Length == 0 ? "Falta informação no pedido." : "Falta preencher \"" + field + "\".";
        return field.Length == 0 ? "Formato inválido no pedido." : "Valor inválido em \"" + field + "\".";
    }
}
