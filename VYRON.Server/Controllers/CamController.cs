using System.Collections.Concurrent;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Vyron.Server.Controllers;

/// <summary>
/// v6.30 — Câmera do celular no Estúdio. O app (logado) cria um pareamento e mostra um QR Code com
/// https://…/cam/#id.chave — a chave vai depois do "#", então nunca chega no servidor nem nos registros do caminho;
/// o celular manda a chave só no cabeçalho X-Cam-Key. Aqui passam só os dois "convites" do WebRTC (oferta e resposta);
/// a imagem vai direto do celular para o PC (ou pelo TURN do VYRON quando a conexão direta não fecha).
/// Tudo fica na memória: some sozinho em 15 min sem uso (no máximo 12 h) e cada conta tem até 3 pareamentos.
/// </summary>
[ApiController, Route("api/cam/pairs")]
public sealed class CamController(IConfiguration cfg, CamPairs pairs) : ControllerBase
{
    public sealed record OfferIn(string? Sdp, string? Device);
    public sealed record AnswerIn(int Seq, string? Sdp);

    const int MaxSdp = 24_000;

    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    // ── lado do PC (logado) ─────────────────────────────────────
    [Authorize, HttpPost]
    public IActionResult Create()
    {
        var (id, key) = pairs.Create(Uid);
        return Ok(new { id, key });
    }

    [Authorize, HttpGet("{id}/offer")]
    public IActionResult Offer(string id, [FromQuery] int after = 0)
    {
        var p = pairs.Owned(id, Uid);
        if (p == null) return NotFound();
        lock (p)
        {
            p.Touch();
            if (p.OfferSeq <= after || p.OfferSdp == null) return NoContent();
            return Ok(new { seq = p.OfferSeq, sdp = p.OfferSdp, device = p.Device });
        }
    }

    [Authorize, HttpPost("{id}/answer")]
    public IActionResult Answer(string id, [FromBody] AnswerIn body)
    {
        var p = pairs.Owned(id, Uid);
        if (p == null) return NotFound();
        if (string.IsNullOrEmpty(body.Sdp) || body.Sdp.Length > MaxSdp || !body.Sdp.StartsWith("v=0")) return BadRequest();
        lock (p)
        {
            if (body.Seq != p.OfferSeq) return Conflict();   // o celular já mandou outra oferta
            p.AnswerSdp = body.Sdp; p.AnswerSeq = body.Seq; p.Touch();
        }
        return NoContent();
    }

    [Authorize, HttpDelete("{id}")]
    public IActionResult Delete(string id)
    {
        if (pairs.Owned(id, Uid) != null) pairs.Remove(id);
        return NoContent();
    }

    // ── lado do celular (sem login: vale a chave do QR Code) ───
    CamPairs.Pair? FromKey(string id) => pairs.WithKey(id, Request.Headers["X-Cam-Key"].ToString());

    [AllowAnonymous, EnableRateLimiting("cam"), HttpGet("{id}/ice")]
    public IActionResult Ice(string id)
    {
        var p = FromKey(id);
        if (p == null) return NotFound(new { error = "Este código venceu. Abra a câmera do celular de novo no Estúdio do VYRON." });
        var (servers, _) = RtcController.Servers(cfg, "cam" + p.Owner, false, 4);
        return Ok(new { iceServers = servers });
    }

    [AllowAnonymous, EnableRateLimiting("cam"), HttpPost("{id}/offer")]
    public IActionResult PostOffer(string id, [FromBody] OfferIn body)
    {
        var p = FromKey(id);
        if (p == null) return NotFound();
        if (string.IsNullOrEmpty(body.Sdp) || body.Sdp.Length > MaxSdp || !body.Sdp.StartsWith("v=0")) return BadRequest();
        lock (p)
        {
            p.OfferSeq++; p.OfferSdp = body.Sdp; p.AnswerSdp = null;
            p.Device = string.IsNullOrWhiteSpace(body.Device) ? "Celular" : new string(body.Device.Trim().Take(40).Where(ch => !char.IsControl(ch)).ToArray());
            p.Used = true; p.Touch();
            return Ok(new { seq = p.OfferSeq });
        }
    }

    [AllowAnonymous, EnableRateLimiting("cam"), HttpGet("{id}/answer")]
    public IActionResult GetAnswer(string id, [FromQuery] int seq)
    {
        var p = FromKey(id);
        if (p == null) return NotFound();
        lock (p)
        {
            p.Touch();
            if (p.OfferSeq != seq) return Conflict();
            if (p.AnswerSdp == null || p.AnswerSeq != seq) return NoContent();
            return Ok(new { sdp = p.AnswerSdp });
        }
    }
}

/// <summary>v6.30 — Pareamentos da câmera do celular (só na memória deste servidor).</summary>
public sealed class CamPairs
{
    public sealed class Pair
    {
        public required string Id;
        public required byte[] KeyHash;
        public required int Owner;
        public DateTime Created = DateTime.UtcNow, Seen = DateTime.UtcNow;
        public bool Used;
        public int OfferSeq, AnswerSeq;
        public string? OfferSdp, AnswerSdp, Device;
        public void Touch() => Seen = DateTime.UtcNow;
        public bool Expired(DateTime now) => now - Seen > TimeSpan.FromMinutes(15) || now - Created > TimeSpan.FromHours(12);
    }

    readonly ConcurrentDictionary<string, Pair> _all = new();
    const int PerUser = 3, MaxTotal = 5000;

    static string Rand(int bytes) => Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    static byte[] Hash(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));

    void Sweep()
    {
        var now = DateTime.UtcNow;
        foreach (var kv in _all) if (kv.Value.Expired(now)) _all.TryRemove(kv.Key, out _);
    }

    public (string Id, string Key) Create(int owner)
    {
        Sweep();
        var mine = _all.Values.Where(p => p.Owner == owner).OrderBy(p => p.Created).ToList();
        foreach (var old in mine.Take(Math.Max(0, mine.Count - (PerUser - 1)))) _all.TryRemove(old.Id, out _);
        if (_all.Count >= MaxTotal) throw new InvalidOperationException("Muitos pareamentos abertos.");
        var id = Rand(9); var key = Rand(24);   // 192 bits de chave
        _all[id] = new Pair { Id = id, KeyHash = Hash(key), Owner = owner };
        return (id, key);
    }

    Pair? Live(string id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 20 || !_all.TryGetValue(id, out var p)) return null;
        if (p.Expired(DateTime.UtcNow)) { _all.TryRemove(id, out _); return null; }
        return p;
    }

    public Pair? Owned(string id, int owner) { var p = Live(id); return p != null && p.Owner == owner ? p : null; }

    public Pair? WithKey(string id, string key)
    {
        var p = Live(id);
        if (p == null || string.IsNullOrEmpty(key) || key.Length > 64) return null;
        return CryptographicOperations.FixedTimeEquals(Hash(key), p.KeyHash) ? p : null;
    }

    public void Remove(string id) => _all.TryRemove(id, out _);
}
