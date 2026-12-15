using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Hubs;
using Vyron.Server.Models;

namespace Vyron.Server.Services;

/// <summary>
/// v7.32 — Lojas, fase 2 (confiança):
///  • Selo "Loja verificada": o dono manda CPF ou CNPJ; a equipe do VYRON confere e aprova. CPF não fica guardado (só mascarado
///    e um HMAC com a chave do servidor, para reconhecer o mesmo documento em outra conta).
///  • Reputação que segue o dono: as avaliações de todas as lojas do mesmo dono (e do mesmo documento verificado) somam juntas —
///    apagar o servidor e abrir outro não apaga o histórico.
///  • Golpistas confirmados: a equipe marca a conta; a loja recebe um alerta quando ela abre ticket, e quem recebe DM dela é avisado.
///  • Anti-golpe: DM de alguém que imita a equipe de uma loja onde a pessoa tem ticket aberto → aviso; link de pagamento mandado
///    no ticket por quem não é da equipe → aviso no próprio ticket.
/// </summary>
public static class ShopTrust
{
    static byte[]? _key;
    static readonly object KeyGate = new();

    /// <summary>Chave do HMAC dos documentos (Data/doc.key, criada na primeira vez; nunca sai do servidor).</summary>
    static byte[] Key()
    {
        lock (KeyGate)
        {
            if (_key != null) return _key;
            var path = Path.Combine("Data", "doc.key");
            try
            {
                if (File.Exists(path)) _key = Convert.FromBase64String(File.ReadAllText(path).Trim());
            }
            catch { _key = null; }
            if (_key == null || _key.Length < 32)
            {
                _key = RandomNumberGenerator.GetBytes(32);
                try { Directory.CreateDirectory("Data"); File.WriteAllText(path, Convert.ToBase64String(_key)); } catch { }
            }
            return _key;
        }
    }

    public static string Digits(string? s) => new((s ?? "").Where(char.IsDigit).ToArray());
    public static string DocHash(string digits) => Convert.ToHexString(HMACSHA256.HashData(Key(), Encoding.ASCII.GetBytes(digits))).ToLowerInvariant();

    public static bool ValidCpf(string d)
    {
        if (d.Length != 11 || d.Distinct().Count() == 1) return false;
        int Dv(int len) { int s = 0; for (int i = 0; i < len; i++) s += (d[i] - '0') * (len + 1 - i); int r = s * 10 % 11; return r == 10 ? 0 : r; }
        return Dv(9) == d[9] - '0' && Dv(10) == d[10] - '0';
    }

    public static bool ValidCnpj(string d)
    {
        if (d.Length != 14 || d.Distinct().Count() == 1) return false;
        int[] w1 = { 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2 }, w2 = { 6, 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2 };
        int Dv(int[] w) { int s = 0; for (int i = 0; i < w.Length; i++) s += (d[i] - '0') * w[i]; int r = s % 11; return r < 2 ? 0 : 11 - r; }
        return Dv(w1) == d[12] - '0' && Dv(w2) == d[13] - '0';
    }

    public static string ShowCnpj(string d) => $"{d[..2]}.{d[2..5]}.{d[5..8]}/{d[8..12]}-{d[12..]}";
    public static string MaskCpf(string d) => $"***.***.{d[6..9]}-{d[9..]}";

    // ── consultas ──────────────────────────────────────────────
    public static async Task<bool> IsScammer(AppDbContext db, int userId) => await db.ScamFlags.AnyAsync(f => f.UserId == userId && f.Active);

    public static async Task<bool> Verified(AppDbContext db, int serverId)
    {
        var owner = await db.Servers.AsNoTracking().Where(s => s.Id == serverId).Select(s => s.OwnerUserId).FirstOrDefaultAsync();
        return await db.ShopVerifications.AnyAsync(v => v.ServerId == serverId && v.OwnerUserId == owner && v.Status == "approved");
    }

    public sealed record Reputation(double Average, int Count, int Shops, DateTime? Since);

    /// <summary>Avaliações de todas as lojas do dono deste servidor (e de outras contas com o mesmo documento verificado).</summary>
    public static async Task<Reputation> OwnerReputation(AppDbContext db, int serverId)
    {
        var owner = await db.Servers.AsNoTracking().Where(s => s.Id == serverId).Select(s => s.OwnerUserId).FirstOrDefaultAsync();
        var hashes = await db.ShopVerifications.AsNoTracking().Where(v => v.OwnerUserId == owner && v.Status == "approved" && v.DocHash != "").Select(v => v.DocHash).Distinct().ToListAsync();
        var owners = new HashSet<int> { owner };
        if (hashes.Count > 0) owners.UnionWith(await db.ShopVerifications.AsNoTracking().Where(v => hashes.Contains(v.DocHash) && v.Status == "approved").Select(v => v.OwnerUserId).Distinct().ToListAsync());
        var ownerList = owners.ToList();
        var servers = await db.Servers.AsNoTracking().Where(s => ownerList.Contains(s.OwnerUserId)).Select(s => s.Id).ToListAsync();
        var rows = await db.ShopReviews.AsNoTracking().Where(r => servers.Contains(r.ServerId)).Select(r => new { r.Stars, r.ServerId, r.CreatedAt }).ToListAsync();
        var since = await db.Users.AsNoTracking().Where(u => u.Id == owner).Select(u => (DateTime?)u.CreatedAt).FirstOrDefaultAsync();
        return rows.Count == 0 ? new(0, 0, 0, since) : new(Math.Round(rows.Average(r => r.Stars), 1), rows.Count, rows.Select(r => r.ServerId).Distinct().Count(), since);
    }

    // ── anti-golpe ─────────────────────────────────────────────
    static readonly Regex PayWords = new(@"\b(pix|pagamento|pagar|paga|transfer[eê]ncia|chave|boleto|cart[aã]o|comprovante|deposit[oa]r?|link)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex Link = new(@"https?://|www\.", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    public const string TicketPayWarning = "⚠ Atenção: um link de pagamento foi enviado neste ticket por alguém que não é da equipe da loja. Pague só o que a equipe combinar aqui e nunca por links de terceiros.";

    /// <summary>Mensagem num canal de ticket: link + pagamento vindo de quem não é da equipe → devolve o ticket (para avisar uma vez).</summary>
    public static async Task<ShopTicket?> PaymentLinkFromOutsider(AppDbContext db, ServerPermissionService perms, int channelId, int userId, string content)
    {
        if (!Link.IsMatch(content) || !PayWords.IsMatch(content)) return null;
        var t = await db.ShopTickets.FirstOrDefaultAsync(x => x.ChannelId == channelId && x.Status == "open");
        if (t == null || t.Warned) return null;
        if (await perms.Has(t.ServerId, userId, Perm.ManageMessages)) return null;   // a equipe pode mandar link de pagamento
        t.Warned = true; await db.SaveChangesAsync();
        return t;
    }

    static readonly ConcurrentDictionary<(int, int), DateTime> Warned = new();
    static readonly string[] StaffWords = { "suporte", "staff", "equipe", "admin", "moderador", "atendimento", "vendas", "oficial", "loja" };

    static string Norm(string s)
    {
        var f = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in f) if (char.IsLetterOrDigit(c) && System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString().Replace('0', 'o').Replace('1', 'l').Replace('3', 'e').Replace('4', 'a').Replace('5', 's').Replace("rn", "m");
    }

    static int Distance(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) > 3) return 99;
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length];
    }

    /// <summary>
    /// DM nova: avisa quem recebeu quando quem mandou (a) foi marcado como golpista, ou (b) parece ser da equipe de uma loja onde
    /// quem recebeu tem ticket aberto (nome parecido com o de alguém da equipe, ou com "suporte"/"loja"...), sem ser da equipe.
    /// Uma vez a cada 6 h por par de pessoas.
    /// </summary>
    public static async Task AfterDm(AppDbContext db, ServerPermissionService perms, IHubContext<ChatHub> hub, int senderId, int recipientId)
    {
        try
        {
            if (Warned.TryGetValue((senderId, recipientId), out var at) && DateTime.UtcNow - at < TimeSpan.FromHours(6)) return;
            string? warning = null;
            var sender = await (from u in db.Users.AsNoTracking() where u.Id == senderId join p in db.UserProfiles.AsNoTracking() on u.Id equals p.UserId into pp from p in pp.DefaultIfEmpty()
                                select new { u.Username, D = p == null ? null : p.DisplayName }).FirstOrDefaultAsync();
            if (sender == null) return;
            if (await IsScammer(db, senderId)) warning = "⚠ Cuidado: @" + sender.Username + " foi marcado como golpista pela equipe do VYRON. Não pague nada nem passe dados para esta conta.";
            else
            {
                var since = DateTime.UtcNow.AddDays(-14);
                var tickets = await db.ShopTickets.AsNoTracking().Where(t => t.CustomerUserId == recipientId && t.Status == "open" && t.CreatedAt > since).Select(t => t.ServerId).Distinct().ToListAsync();
                foreach (var sid in tickets)
                {
                    if (await perms.Has(sid, senderId, Perm.ManageMessages)) continue;   // é da equipe de verdade
                    var shop = await db.ShopSettings.AsNoTracking().Where(s => s.ServerId == sid).Select(s => s.Name).FirstOrDefaultAsync() ?? "";
                    var me = Norm(sender.Username) + " " + Norm(sender.D ?? "");
                    bool looks = StaffWords.Any(w => me.Contains(w)) || (Norm(shop).Length >= 4 && me.Contains(Norm(shop)));
                    if (!looks)
                    {
                        var staffIds = await db.ServerMembers.AsNoTracking().Where(m => m.ServerId == sid && (m.Role == "Owner" || m.Role == "Admin" || m.Role == "Moderator")).Select(m => m.UserId).Take(50).ToListAsync();
                        var names = await db.Users.AsNoTracking().Where(u => staffIds.Contains(u.Id)).Select(u => u.Username).ToListAsync();
                        var mine = Norm(sender.Username);
                        looks = names.Any(n => { var x = Norm(n); return x != mine && x.Length >= 4 && Distance(x, mine) <= 2; });
                    }
                    if (looks) { warning = "⚠ Atenção: @" + sender.Username + " NÃO é da equipe da loja " + (shop.Length > 0 ? "\"" + shop + "\"" : "") + ". Fale com a loja só pelo ticket e não pague por mensagem direta."; break; }
                }
            }
            if (warning == null) return;
            Warned[(senderId, recipientId)] = DateTime.UtcNow;
            await hub.Clients.User(recipientId.ToString()).SendAsync("ScamWarning", new { fromUserId = senderId, text = warning });
        }
        catch { }
    }
}
