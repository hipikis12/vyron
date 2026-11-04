using System.Collections.Concurrent;
using System.Text.Json;
using DnsClient;

namespace Vyron.Server.Services;

/// <summary>
/// v7.16 — Regras do e-mail no cadastro (Data/email.json, painel › 📧 E-mails): conferir se o domínio recebe e-mail (MX),
/// recusar e-mails descartáveis e mandar o link de confirmação.
/// </summary>
public sealed class EmailRules
{
    public sealed record Values(bool CheckDomain = true, bool BlockDisposable = true, bool SendConfirmation = true);
    static string FilePath => Path.Combine("Data", "email.json");
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    readonly object _gate = new();
    Values _v = new();

    public EmailRules(ILogger<EmailRules> log)
    {
        try { if (File.Exists(FilePath) && JsonSerializer.Deserialize<Values>(File.ReadAllText(FilePath), Json) is { } v) _v = v; }
        catch (Exception ex) { log.LogWarning("E-mail: regras ignoradas (arquivo inválido): {Error}", ex.Message); }
    }
    public Values Current { get { lock (_gate) return _v; } }
    public Values Save(Values v)
    {
        lock (_gate)
        {
            Directory.CreateDirectory("Data");
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(v, Json));
            File.Move(tmp, FilePath, overwrite: true);
            _v = v;
        }
        return v;
    }
}

/// <summary>
/// v7.16 — Confere um e-mail além do formato: erro de digitação nos provedores comuns (gmial.com → gmail.com),
/// e-mail descartável (temporário) e domínio que não recebe e-mail (sem MX nem endereço). Domínio é guardado em cache
/// por 6 h. Se o DNS não responder, deixa passar (o cadastro não para por falha de rede) — a confirmação por e-mail resolve.
/// </summary>
public sealed class EmailChecker(EmailRules rules, ILogger<EmailChecker> log)
{
    /// <summary>Códigos guardados em User.EmailIssue.</summary>
    public const string Syntax = "formato", Typo = "digitacao", Disposable = "descartavel", NoDomain = "sem-dominio";

    public static readonly Dictionary<string, string> Labels = new()
    {
        [Syntax] = "formato inválido", [Typo] = "erro de digitação no domínio", [Disposable] = "e-mail descartável (temporário)", [NoDomain] = "domínio não recebe e-mail"
    };

    // erros comuns de digitação → domínio certo (só domínios que NÃO são de provedores de verdade)
    static readonly Dictionary<string, string> Typos = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gmial.com"] = "gmail.com", ["gmai.com"] = "gmail.com", ["gmal.com"] = "gmail.com", ["gamil.com"] = "gmail.com", ["gnail.com"] = "gmail.com",
        ["gmaill.com"] = "gmail.com", ["gmail.co"] = "gmail.com", ["gmail.con"] = "gmail.com", ["gmail.cm"] = "gmail.com", ["gmail.om"] = "gmail.com",
        ["gmail.com.br"] = "gmail.com", ["gmail.br"] = "gmail.com", ["gmeil.com"] = "gmail.com", ["gemail.com"] = "gmail.com", ["gimail.com"] = "gmail.com",
        ["gmail.comm"] = "gmail.com", ["gmail.coom"] = "gmail.com", ["gmsil.com"] = "gmail.com", ["gmail.c"] = "gmail.com", ["gmali.com"] = "gmail.com",
        ["hotmial.com"] = "hotmail.com", ["hotmai.com"] = "hotmail.com", ["hotmal.com"] = "hotmail.com", ["homail.com"] = "hotmail.com", ["hotmail.co"] = "hotmail.com",
        ["hotmail.con"] = "hotmail.com", ["hotmil.com"] = "hotmail.com", ["hotamil.com"] = "hotmail.com", ["hotmeil.com"] = "hotmail.com", ["hotmaill.com"] = "hotmail.com",
        ["hotmail.comm"] = "hotmail.com", ["htomail.com"] = "hotmail.com", ["hotmail.cm"] = "hotmail.com",
        ["outlok.com"] = "outlook.com", ["outllok.com"] = "outlook.com", ["outloo.com"] = "outlook.com", ["outlook.con"] = "outlook.com", ["outlook.co"] = "outlook.com",
        ["otlook.com"] = "outlook.com", ["outook.com"] = "outlook.com", 
        ["yaho.com"] = "yahoo.com", ["yahoo.con"] = "yahoo.com", ["yhaoo.com"] = "yahoo.com", ["yahooo.com"] = "yahoo.com", ["yaho.com.br"] = "yahoo.com.br",
        ["icloud.co"] = "icloud.com", ["icoud.com"] = "icloud.com", ["iclod.com"] = "icloud.com", ["icloud.con"] = "icloud.com",
        ["live.con"] = "live.com", ["uol.com.br.br"] = "uol.com.br", ["bol.com.br.br"] = "bol.com.br"
    };

    // provedores de e-mail descartável (temporário) mais usados
    static readonly HashSet<string> DisposableDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "mailinator.com", "10minutemail.com", "10minutemail.net", "guerrillamail.com", "guerrillamail.net", "guerrillamail.org", "guerrillamailblock.com", "sharklasers.com",
        "grr.la", "yopmail.com", "yopmail.net", "yopmail.fr", "temp-mail.org", "tempmail.com", "tempmail.net", "temp-mail.io", "tempmailo.com", "tempr.email", "trashmail.com",
        "trashmail.de", "getnada.com", "nada.email", "dispostable.com", "maildrop.cc", "mailnesia.com", "mohmal.com", "throwawaymail.com", "fakeinbox.com", "emailondeck.com",
        "mintemail.com", "mytemp.email", "spamgourmet.com", "mailcatch.com", "inboxkitten.com", "burnermail.io", "33mail.com", "moakt.com", "tmail.ws", "tmpmail.org",
        "tmpmail.net", "minuteinbox.com", "emailfake.com", "1secmail.com", "1secmail.org", "1secmail.net", "spambox.us", "mailpoof.com", "dropmail.me", "linshiyouxiang.net",
        "byom.de", "discard.email", "anonbox.net", "mailtemp.net", "tempail.com", "tempinbox.com", "fakemail.net", "luxusmail.org", "emltmp.com", "mail.tm", "mailto.plus",
        "fexpost.com", "fexbox.org", "rover.info", "harakirimail.com", "jetable.org", "wegwerfmail.de", "zeroe.ml", "spam4.me", "crazymailing.com", "dumpmail.de"
    };

    readonly ConcurrentDictionary<string, (bool? Ok, DateTime At)> _domains = new(StringComparer.OrdinalIgnoreCase);
    readonly LookupClient _dns = new(new LookupClientOptions { Timeout = TimeSpan.FromSeconds(3), Retries = 1, UseCache = true, ThrowDnsErrors = false });

    public sealed record Result(string? Problem, string Issue, string? Suggestion);

    /// <summary>Problem = mensagem para a pessoa (null = pode usar); Issue = código (vazio = ok).</summary>
    public async Task<Result> Check(string normalized, bool forSignup = true)
    {
        var at = normalized.LastIndexOf('@');
        if (at <= 0) return new("Esse e-mail não parece válido (ex.: nome@exemplo.com).", Syntax, null);
        var local = normalized[..at]; var domain = normalized[(at + 1)..];
        if (local.StartsWith('.') || local.EndsWith('.') || local.Contains("..") || domain.Contains(".."))
            return new("Esse e-mail não parece válido (ex.: nome@exemplo.com).", Syntax, null);
        var tld = domain[(domain.LastIndexOf('.') + 1)..];
        string? fix = Typos.TryGetValue(domain, out var f) ? f : tld is "con" or "cmo" or "comm" or "coom" or "vom" or "xom" ? domain[..^tld.Length] + "com" : null;
        if (fix != null) return new($"Confira o e-mail: você quis dizer {local}@{fix}?", Typo, local + "@" + fix);
        var r = rules.Current;
        if (DisposableDomains.Contains(domain) || DisposableDomains.Any(d => domain.EndsWith("." + d, StringComparison.OrdinalIgnoreCase)))
            return new(r.BlockDisposable || !forSignup ? "E-mails temporários (descartáveis) não são aceitos. Use o seu e-mail de sempre." : null, Disposable, null);
        if (r.CheckDomain || !forSignup)
        {
            var ok = await DomainReceivesMail(domain);
            if (ok == false) return new(r.CheckDomain || !forSignup ? $"O domínio \"{domain}\" não recebe e-mails. Confira se digitou certo." : null, NoDomain, null);
        }
        return new(null, "", null);
    }

    /// <summary>true = recebe e-mail (MX, ou endereço A/AAAA pela regra antiga); false = não existe/não recebe; null = DNS não respondeu.</summary>
    public async Task<bool?> DomainReceivesMail(string domain)
    {
        if (_domains.TryGetValue(domain, out var c) && DateTime.UtcNow - c.At < TimeSpan.FromHours(6)) return c.Ok;
        bool? ok;
        try
        {
            var mx = await _dns.QueryAsync(domain, QueryType.MX);
            if (mx.HasError && mx.Header.ResponseCode == DnsHeaderResponseCode.NotExistentDomain) ok = false;
            else if (mx.HasError) ok = null;
            else if (mx.Answers.MxRecords().Any(m => m.Exchange.Value.Trim('.').Length > 0)) ok = true;   // "MX 0 ." = domínio que declara não receber
            else if (mx.Answers.MxRecords().Any()) ok = false;
            else
            {
                var a = await _dns.QueryAsync(domain, QueryType.A);
                ok = a.HasError ? (a.Header.ResponseCode == DnsHeaderResponseCode.NotExistentDomain ? false : null) : a.Answers.ARecords().Any();
            }
        }
        catch (Exception ex) { log.LogDebug("E-mail: DNS de {Domain} falhou: {Erro}", domain, ex.Message); ok = null; }
        if (_domains.Count > 20000) _domains.Clear();
        if (ok != null) _domains[domain] = (ok, DateTime.UtcNow);
        return ok;
    }
}
