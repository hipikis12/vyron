using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;

namespace Vyron.Server.Services;

/// <summary>
/// v6.3 — Ocultar o IP nas chamadas de DM, conferido no SERVIDOR (não só no app):
/// quando o IP de quem envia deve ficar oculto, o servidor tira dos sinais da chamada todo endereço que não seja do
/// servidor de retransmissão (TURN) antes de repassar ao outro lado — o IP não vaza nem se o app falhar ou for modificado.
/// Oculto quando: a pessoa ligou "Ocultar meu IP" e o plano dela permite; OU os dois não são amigos (vale para todos, de graça).
/// Só funciona com o TURN configurado (Rtc__TurnUrls / Rtc__TurnSecret) — sem ele a chamada não teria por onde passar.
/// </summary>
public static class IpGuard
{
    static readonly ConcurrentDictionary<(int From, int To), (bool Hide, DateTime At)> Cache = new();

    public static bool TurnConfigured(IConfiguration cfg) =>
        (cfg.GetSection("Rtc:TurnUrls").Get<string[]>()?.Length ?? 0) > 0 && !string.IsNullOrWhiteSpace(cfg["Rtc:TurnSecret"]);

    public static void Forget(int userId) { foreach (var k in Cache.Keys.Where(k => k.From == userId || k.To == userId).ToList()) Cache.TryRemove(k, out _); }

    public static async Task<bool> ShouldHide(AppDbContext db, Entitlements ents, IConfiguration cfg, int sender, int other)
    {
        if (!TurnConfigured(cfg)) return false;
        if (Cache.TryGetValue((sender, other), out var c) && DateTime.UtcNow - c.At < TimeSpan.FromMinutes(1)) return c.Hide;
        bool hide;
        var wants = await db.Users.AsNoTracking().Where(u => u.Id == sender).Select(u => u.HideIp).FirstOrDefaultAsync();
        if (wants && (await ents.For(sender)).HideIp) hide = true;
        else hide = !await db.Friendships.AsNoTracking().AnyAsync(f => f.Status == "Accepted" &&
            ((f.RequesterUserId == sender && f.AddresseeUserId == other) || (f.RequesterUserId == other && f.AddresseeUserId == sender)));
        Cache[(sender, other)] = (hide, DateTime.UtcNow);
        return hide;
    }

    static readonly Regex TypRx = new(@"\btyp\s+(\w+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex ConnRx = new(@"^(c=IN IP[46]\s+)\S+", RegexOptions.Multiline | RegexOptions.Compiled);
    static readonly Regex RtcpRx = new(@"^(a=rtcp:\d+\s+IN\s+IP[46]\s+)\S+", RegexOptions.Multiline | RegexOptions.Compiled);

    static bool RelayOnly(string candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate)) return true;   // "fim dos candidatos"
        var m = TypRx.Match(candidate);
        return m.Success && m.Groups[1].Value.Equals("relay", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Limpa o sinal. null = não repassar (candidato com IP).</summary>
    public static string? Filter(string kind, string payload)
    {
        if (kind is not ("ice" or "offer" or "answer")) return payload;
        JsonNode? j;
        try { j = JsonNode.Parse(payload); } catch { return null; }   // sinal estranho com IP oculto: não passa
        if (j == null) return null;
        if (kind == "ice")
        {
            var cand = j["candidate"] is JsonObject o ? (string?)o["candidate"] : (string?)j["candidate"];
            return RelayOnly(cand ?? "") ? payload : null;
        }
        var sdp = (string?)j["sdp"];
        if (sdp == null) return payload;
        var lines = sdp.Replace("\r\n", "\n").Split('\n')
            .Where(l => !l.StartsWith("a=candidate:", StringComparison.Ordinal) || RelayOnly(l));
        var clean = string.Join("\r\n", lines);
        clean = ConnRx.Replace(clean, "${1}0.0.0.0");   // endereço padrão da mídia: nunca o IP real
        clean = RtcpRx.Replace(clean, "${1}0.0.0.0");
        j["sdp"] = clean;
        return j.ToJsonString();
    }
}
