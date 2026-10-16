using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.SignalR;

namespace Vyron.Server.Services;

/// <summary>
/// v6.2 — Limpa o texto que chega na API antes de qualquer controlador ver: tira caracteres de controle (menos Tab e quebra
/// de linha), o "BOM" e os caracteres invisíveis de direção do texto (U+202A–202E, U+2066–2069, U+200E/200F) — usados para
/// disfarçar nomes e links ("arquivo‮gpj.exe" vira "arquivoexe.jpg" na tela). Senhas, chaves e tokens não são tocados.
/// Injeção de SQL: o banco só é acessado pelo Entity Framework com parâmetros (nenhuma consulta monta SQL com texto do usuário).
/// Injeção de script: o servidor nunca devolve HTML com texto do usuário; app e web escapam tudo antes de mostrar.
/// </summary>
public sealed class InputSanitizer : IActionFilter
{
    static readonly ConcurrentDictionary<Type, PropertyInfo[]> Props = new();

    public static bool IsBad(char c) =>
        (c < 0x20 && c != '\t' && c != '\n' && c != '\r') || c == 0x7F || (c >= 0x80 && c <= 0x9F) ||
        (c >= '‪' && c <= '‮') || (c >= '⁦' && c <= '⁩') || c == '‎' || c == '‏' || c == '﻿';

    public static string Clean(string s)
    {
        int i = 0;
        while (i < s.Length && !IsBad(s[i])) i++;
        if (i == s.Length) return s;   // caso comum: nada a limpar, sem alocar
        var sb = new StringBuilder(s.Length);
        sb.Append(s, 0, i);
        for (; i < s.Length; i++) if (!IsBad(s[i])) sb.Append(s[i]);
        return sb.ToString();
    }

    static bool Sensitive(string name) =>
        name.Contains("Password", StringComparison.OrdinalIgnoreCase) || name.Contains("Secret", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Token", StringComparison.OrdinalIgnoreCase) || name.EndsWith("Key", StringComparison.OrdinalIgnoreCase) || name.Equals("Code", StringComparison.OrdinalIgnoreCase);

    public void OnActionExecuting(ActionExecutingContext context)
    {
        foreach (var key in context.ActionArguments.Keys.ToList())
        {
            var v = context.ActionArguments[key];
            if (v is string s) { if (!Sensitive(key)) context.ActionArguments[key] = Clean(s); continue; }
            if (v == null || v.GetType().IsPrimitive || v is IFormFile || v is IFormFileCollection) continue;
            var type = v.GetType();
            if (type.Namespace == null || !type.Namespace.StartsWith("Vyron.Server", StringComparison.Ordinal)) continue;   // só os nossos DTOs
            foreach (var p in Props.GetOrAdd(type, t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                         .Where(x => x.PropertyType == typeof(string) && x.CanRead && x.CanWrite && x.GetIndexParameters().Length == 0 && !Sensitive(x.Name)).ToArray()))
            {
                if (p.GetValue(v) is string str) { var c = Clean(str); if (!ReferenceEquals(c, str)) p.SetValue(v, c); }
            }
        }
    }

    public void OnActionExecuted(ActionExecutedContext context) { }
}

/// <summary>
/// v6.2 — Limite no tempo real (SignalR): no máximo 60 chamadas a cada 10 s por conexão. O limite da API não vale aqui,
/// então sem isto um cliente modificado poderia inundar o servidor por uma conexão aberta.
/// </summary>
public sealed class HubRateLimitFilter : IHubFilter
{
    const int Limit = 60;
    static readonly TimeSpan Window = TimeSpan.FromSeconds(10);
    static readonly ConcurrentDictionary<string, (DateTime Start, int Count)> Windows = new();

    public async ValueTask<object?> InvokeMethodAsync(HubInvocationContext ctx, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        var id = ctx.Context.ConnectionId; var now = DateTime.UtcNow;
        var w = Windows.AddOrUpdate(id, _ => (now, 1), (_, old) => now - old.Start > Window ? (now, 1) : (old.Start, old.Count + 1));
        if (w.Count > Limit)
        {
            if (w.Count == Limit + 1) ErrorSink.CaptureMessage("Segurança", "hub:limite", $"Conexão {id} passou de {Limit} chamadas em 10 s ({ctx.HubMethodName})");
            throw new HubException("Você está indo rápido demais. Espere alguns segundos.");
        }
        return await next(ctx);
    }

    public Task OnDisconnectedAsync(HubLifetimeContext ctx, Exception? exception, Func<HubLifetimeContext, Exception?, Task> next)
    {
        Windows.TryRemove(ctx.Context.ConnectionId, out _);
        return next(ctx, exception);
    }
}
