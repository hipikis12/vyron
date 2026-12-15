using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Vyron.Server.Data;
using Vyron.Server.Models;

namespace Vyron.Server.Services;

/// <summary>
/// v7.43 — Jogos do VYRON: jogos de navegador hospedados em OUTRA VPS (com banco próprio) que abrem dentro do app numa
/// janela isolada (iframe com sandbox). O jogo nunca recebe a sessão, o e-mail nem o id real da conta:
///  • ao abrir, o VYRON entrega um PASSE de 5 min assinado (ES256) com o id da pessoa só para aquele jogo (pid), nome,
///    foto e a partida; o servidor do jogo confere a assinatura com a chave pública (/.well-known/vyron-games-jwks.json);
///  • pérolas só de servidor para servidor, com a chave do jogo (só o hash fica no banco), limites diários do painel e
///    a autorização da pessoa ("pode gastar até X por dia sem perguntar"); acima disso o VYRON pergunta na tela dele.
/// </summary>
public static class GameRegistry
{
    static volatile GameApp[] _enabled = Array.Empty<GameApp>();
    static volatile string _frameOrigins = "";
    public static IReadOnlyList<GameApp> Enabled => _enabled;
    /// <summary>Origens dos jogos ligados (" https://a https://b") para o frame-src da página do app.</summary>
    public static string FrameOrigins => _frameOrigins;

    public static async Task Refresh(AppDbContext db)
    {
        var list = await db.Games.AsNoTracking().Where(g => g.Enabled).OrderBy(g => g.Position).ThenBy(g => g.Name).ToArrayAsync();
        _enabled = list;
        _frameOrigins = string.Concat(list.Select(g => OriginOf(g.Url)).Where(o => o != null).Distinct().Select(o => " " + o));
    }

    /// <summary>https://host[:porta] da URL do jogo (só https; null se inválida).</summary>
    public static string? OriginOf(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(u.Host)) return null;
        if (u.UserInfo.Length > 0) return null;
        return u.GetLeftPart(UriPartial.Authority).ToLowerInvariant();
    }

    // ── chave de assinatura dos passes (ECDSA P-256; Data/games-signing.key, só o servidor lê) ──
    static ECDsa? _ec;
    static string _kid = "";
    static readonly object KeyLock = new();
    static ECDsa Key
    {
        get
        {
            if (_ec != null) return _ec;
            lock (KeyLock)
            {
                if (_ec != null) return _ec;
                var path = Path.Combine("Data", "games-signing.key");
                var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                if (File.Exists(path)) ec.ImportFromPem(File.ReadAllText(path));
                else
                {
                    File.WriteAllText(path, ec.ExportECPrivateKeyPem());
                    if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }
                var p = ec.ExportParameters(false);
                _kid = Convert.ToHexString(SHA256.HashData(p.Q.X!.Concat(p.Q.Y!).ToArray()))[..16].ToLowerInvariant();
                _ec = ec;
                return ec;
            }
        }
    }

    public static object Jwks()
    {
        var p = Key.ExportParameters(false);
        return new { keys = new[] { new { kty = "EC", crv = "P-256", x = Base64UrlEncoder.Encode(p.Q.X), y = Base64UrlEncoder.Encode(p.Q.Y), kid = _kid, use = "sig", alg = "ES256" } } };
    }

    public const string Issuer = "vyron";

    /// <summary>Passe do jogo (5 min). aud = slug do jogo; sub = pid (id da pessoa só neste jogo).</summary>
    public static string Ticket(GameApp g, string pid, string name, string avatar, string instance, int? channelId, string origin)
    {
        var key = new ECDsaSecurityKey(Key) { KeyId = _kid };
        var claims = new List<Claim> { new("sub", pid), new("name", name), new("avatar", avatar ?? ""), new("instance", instance), new("jti", Guid.NewGuid().ToString("N")) };
        if (channelId != null) claims.Add(new Claim("room", "1"));
        var token = new JwtSecurityToken(Issuer, g.Slug, claims, DateTime.UtcNow.AddSeconds(-5), DateTime.UtcNow.AddMinutes(5), new SigningCredentials(key, SecurityAlgorithms.EcdsaSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    /// <summary>Partida de uma sala de voz: o mesmo código para todos daquela sala naquele jogo (sem revelar o id da sala).</summary>
    public static string RoomInstance(GameApp g, int channelId)
    {
        using var h = new HMACSHA256(Encoding.UTF8.GetBytes(_kid + ":instance"));
        return "sala-" + Convert.ToHexString(h.ComputeHash(Encoding.UTF8.GetBytes(g.Id + ":" + channelId)))[..16].ToLowerInvariant();
    }

    // ── chave do servidor do jogo: "vyg_<slug>_<segredo>" (só o hash fica guardado) ──
    public static (string Key, string Hash, string Hint) NewServerKey(string slug)
    {
        var secret = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        var key = "vyg_" + slug + "_" + secret;
        return (key, Hash(key), key[..Math.Min(key.Length, slug.Length + 10)]);
    }
    public static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();

    /// <summary>Confere a chave do pedido do servidor do jogo. null = recusado.</summary>
    public static async Task<GameApp?> Authenticate(AppDbContext db, HttpRequest req)
    {
        var auth = req.Headers.Authorization.ToString();
        if (!auth.StartsWith("Bearer vyg_", StringComparison.Ordinal)) return null;
        var key = auth["Bearer ".Length..].Trim();
        var parts = key.Split('_', 3);
        if (parts.Length != 3 || parts[1].Length is 0 or > 40) return null;
        var g = await db.Games.FirstOrDefaultAsync(x => x.Slug == parts[1]);
        if (g == null || !g.Enabled || g.KeyHash.Length == 0) return null;
        var a = Encoding.ASCII.GetBytes(Hash(key)); var b = Encoding.ASCII.GetBytes(g.KeyHash);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b) ? g : null;
    }

    /// <summary>Id da pessoa naquele jogo (cria na primeira vez).</summary>
    public static async Task<string> PidOf(AppDbContext db, int gameId, int userId)
    {
        var row = await db.GamePlayers.FirstOrDefaultAsync(x => x.GameId == gameId && x.UserId == userId);
        if (row != null)
        {
            if (DateTime.UtcNow - row.LastAt > TimeSpan.FromHours(1)) { row.LastAt = DateTime.UtcNow; await db.SaveChangesAsync(); }
            return row.Pid;
        }
        row = new GamePlayer { GameId = gameId, UserId = userId, Pid = "p" + Convert.ToHexString(RandomNumberGenerator.GetBytes(10)).ToLowerInvariant() };
        db.GamePlayers.Add(row);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException)   // outro pedido criou ao mesmo tempo
        {
            db.Entry(row).State = EntityState.Detached;
            return await db.GamePlayers.Where(x => x.GameId == gameId && x.UserId == userId).Select(x => x.Pid).FirstAsync();
        }
        return row.Pid;
    }

    public static async Task<int?> UserOf(AppDbContext db, int gameId, string pid) =>
        await db.GamePlayers.AsNoTracking().Where(x => x.GameId == gameId && x.Pid == pid).Select(x => (int?)x.UserId).FirstOrDefaultAsync();

    /// <summary>Quanto o jogo já gastou/deu hoje para a pessoa.</summary>
    public static async Task<(int Spent, int Earned)> Today(AppDbContext db, int gameId, int userId)
    {
        var day = Pearls.Today;
        var rows = await db.GameTxs.AsNoTracking().Where(t => t.GameId == gameId && t.UserId == userId && t.Day == day)
            .GroupBy(t => t.Kind).Select(g => new { g.Key, Sum = g.Sum(t => t.Amount) }).ToListAsync();
        return (rows.FirstOrDefault(r => r.Key == "spend")?.Sum ?? 0, rows.FirstOrDefault(r => r.Key == "earn")?.Sum ?? 0);
    }

    // ── uma coisa de cada vez por pessoa+jogo (duas cobranças juntas não passam do limite do dia) ──
    public static async Task<IDisposable> Lock(int gameId, int userId) => await DbTx.Lock("game:" + gameId + ":" + userId);

    public static string Clean(string? s, int max)
    {
        var t = new string((s ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        return t.Length > max ? t[..max] : t;
    }
}
