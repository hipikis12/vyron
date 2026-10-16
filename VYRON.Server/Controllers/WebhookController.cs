using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Models;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v5.7 — Webhooks e bots de um canal de texto.
/// • Webhook (entrada): outro sistema (GitHub, monitoramento, um script) faz POST na URL secreta e a mensagem aparece no canal.
///   O segredo da URL fica guardado só como hash (SHA-256): se vazar o banco, as URLs não vazam junto.
/// • Bot (saída, opcional): mensagens que começam com o prefixo (ex.: "!") são enviadas para o endereço https do bot,
///   assinadas com HMAC-SHA256; a resposta do bot aparece no canal.
/// Quem tem "Gerenciar canais" cria, edita e exclui.
/// </summary>
[Authorize, ApiController, Route("api")]
public sealed class WebhookController(AppDbContext db, ServerPermissionService perms, AuditLog audit, WebhookPoster poster, ILogger<WebhookController> log) : ControllerBase
{
    public const int MaxPerChannel = 10;
    const int MaxBody = 64 * 1024;
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public sealed record WebhookDto(int Id, int ChannelId, string Name, DateTime CreatedAt, DateTime? LastUsedAt, string OutgoingUrl, string CommandPrefix, string OutgoingSecret);
    public sealed record WebhookCreated(WebhookDto Hook, string? Url);
    public sealed record CreateWebhookRequest(string? Name, string? OutgoingUrl, string? CommandPrefix);
    public sealed record UpdateWebhookRequest(string? Name, string? OutgoingUrl, string? CommandPrefix, int? ChannelId, bool RegenerateToken = false, bool RegenerateSecret = false);

    static WebhookDto ToDto(Webhook w) => new(w.Id, w.ChannelId, w.Name, w.CreatedAt, w.LastUsedAt, w.OutgoingUrl, w.CommandPrefix, w.OutgoingSecret);
    static string NewSecret(int bytes) => Convert.ToHexString(RandomNumberGenerator.GetBytes(bytes)).ToLowerInvariant();
    static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
    string PublicUrl(int id, string token) => $"{Request.Scheme}://{Request.Host}/api/webhooks/{id}/{token}";

    static string? NameProblem(string? name, out string clean)
    {
        clean = new string((name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (clean.Length == 0) return "Dê um nome ao webhook (é o nome que aparece nas mensagens).";
        if (clean.Length > 40) return "O nome pode ter no máximo 40 caracteres.";
        return null;
    }

    static string? PrefixProblem(string? prefix, out string clean)
    {
        clean = (prefix ?? "").Trim();
        if (clean.Length == 0) clean = "!";
        if (clean.Length > 5 || clean.Any(char.IsWhiteSpace)) return "O prefixo dos comandos pode ter de 1 a 5 caracteres, sem espaço (ex.: ! ou ?).";
        return null;
    }

    async Task<Channel?> ManagedTextChannel(int channelId)
    {
        var c = await db.Channels.AsNoTracking().FirstOrDefaultAsync(x => x.Id == channelId);
        if (c == null || c.Type != "Text") return null;
        return await perms.CanManageChannels(c.ServerId, Uid) ? c : null;
    }

    async Task RefreshBotCache(int channelId) =>
        OutgoingBots.SetChannel(channelId, await db.Webhooks.AnyAsync(w => w.ChannelId == channelId && w.OutgoingUrl != ""));

    // ── gerenciar ──────────────────────────────────────────────
    [HttpGet("channels/{channelId:int}/webhooks")]
    public async Task<IActionResult> List(int channelId)
    {
        if (await ManagedTextChannel(channelId) == null) return Forbid();
        var rows = await db.Webhooks.AsNoTracking().Where(w => w.ChannelId == channelId).OrderBy(w => w.Id).ToListAsync();
        return Ok(rows.Select(ToDto));
    }

    [HttpPost("channels/{channelId:int}/webhooks"), EnableRateLimiting("write")]
    public async Task<IActionResult> Create(int channelId, CreateWebhookRequest r)
    {
        var c = await ManagedTextChannel(channelId); if (c == null) return Forbid();
        if (NameProblem(r.Name, out var name) is string np) return BadRequest(np);
        if (PrefixProblem(r.CommandPrefix, out var prefix) is string pp) return BadRequest(pp);
        var outUrl = (r.OutgoingUrl ?? "").Trim();
        if (OutgoingBots.UrlProblem(outUrl) is string up) return BadRequest(up);
        if (await db.Webhooks.CountAsync(w => w.ChannelId == channelId) >= MaxPerChannel) return BadRequest($"Este canal já tem {MaxPerChannel} integrações (o máximo).");
        var token = NewSecret(24);
        var w = new Webhook
        {
            ServerId = c.ServerId, ChannelId = channelId, Name = name, TokenHash = Hash(token), CreatedByUserId = Uid,
            OutgoingUrl = outUrl, CommandPrefix = prefix, OutgoingSecret = NewSecret(32)
        };
        db.Webhooks.Add(w);
        await db.SaveChangesAsync();
        await RefreshBotCache(channelId);
        await audit.Add(c.ServerId, Uid, "Criou um webhook", null, $"{name} em #{c.Name}");
        // a URL completa (com o segredo) só aparece agora; depois, só gerando outra
        return Ok(new WebhookCreated(ToDto(w), PublicUrl(w.Id, token)));
    }

    [HttpPatch("webhooks/{id:int}"), EnableRateLimiting("write")]
    public async Task<IActionResult> Update(int id, UpdateWebhookRequest r)
    {
        var w = await db.Webhooks.FirstOrDefaultAsync(x => x.Id == id); if (w == null) return NotFound();
        var c = await ManagedTextChannel(w.ChannelId); if (c == null) return Forbid();
        int oldChannel = w.ChannelId;
        if (r.Name != null) { if (NameProblem(r.Name, out var name) is string np) return BadRequest(np); w.Name = name; }
        if (r.CommandPrefix != null) { if (PrefixProblem(r.CommandPrefix, out var prefix) is string pp) return BadRequest(pp); w.CommandPrefix = prefix; }
        if (r.OutgoingUrl != null)
        {
            var outUrl = r.OutgoingUrl.Trim();
            if (OutgoingBots.UrlProblem(outUrl) is string up) return BadRequest(up);
            w.OutgoingUrl = outUrl;
        }
        if (r.ChannelId is int target && target != w.ChannelId)
        {
            var tc = await ManagedTextChannel(target);
            if (tc == null || tc.ServerId != w.ServerId) return BadRequest("Escolha um canal de texto deste servidor.");
            if (await db.Webhooks.CountAsync(x => x.ChannelId == target) >= MaxPerChannel) return BadRequest($"Aquele canal já tem {MaxPerChannel} integrações.");
            w.ChannelId = target;
        }
        string? token = null;
        if (r.RegenerateToken) { token = NewSecret(24); w.TokenHash = Hash(token); }
        if (r.RegenerateSecret) w.OutgoingSecret = NewSecret(32);
        await db.SaveChangesAsync();
        await RefreshBotCache(oldChannel);
        if (oldChannel != w.ChannelId) await RefreshBotCache(w.ChannelId);
        await audit.Add(w.ServerId, Uid, r.RegenerateToken ? "Gerou outra URL de webhook" : "Editou um webhook", null, w.Name);
        return Ok(new WebhookCreated(ToDto(w), token == null ? null : PublicUrl(w.Id, token)));
    }

    [HttpDelete("webhooks/{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        var w = await db.Webhooks.FirstOrDefaultAsync(x => x.Id == id); if (w == null) return NotFound();
        if (await ManagedTextChannel(w.ChannelId) == null) return Forbid();
        db.Webhooks.Remove(w);
        await db.SaveChangesAsync();
        await RefreshBotCache(w.ChannelId);
        await audit.Add(w.ServerId, Uid, "Excluiu um webhook", null, w.Name);
        return NoContent();
    }

    [HttpPost("webhooks/{id:int}/test"), EnableRateLimiting("write")]
    public async Task<IActionResult> Test(int id)
    {
        var w = await db.Webhooks.FirstOrDefaultAsync(x => x.Id == id); if (w == null) return NotFound();
        if (await ManagedTextChannel(w.ChannelId) == null) return Forbid();
        await poster.Post(w, "✅ Teste da integração: se você está lendo isto, o webhook funciona.", null);
        return NoContent();
    }

    // ── URL pública (outros sistemas mandam avisos aqui) ───────
    [AllowAnonymous, HttpPost("webhooks/{id:int}/{token}"), HttpPost("webhooks/{id:int}/{token}/{format}"), EnableRateLimiting("webhook"), RequestSizeLimit(MaxBody)]
    public async Task<IActionResult> Execute(int id, string token, string? format = null, [FromQuery] bool wait = false)
    {
        if (string.IsNullOrEmpty(token) || token.Length != 48) return NotFound();
        var w = await db.Webhooks.FirstOrDefaultAsync(x => x.Id == id);
        // compara o hash em tempo constante (não dá para descobrir o segredo pelo tempo de resposta)
        var given = Encoding.ASCII.GetBytes(Hash(token));
        var expected = Encoding.ASCII.GetBytes(w?.TokenHash ?? new string('0', 64));
        if (w == null || !CryptographicOperations.FixedTimeEquals(given, expected)) return NotFound();

        string body;
        var ct = Request.ContentType ?? "";
        if (Request.HasFormContentType)
        {
            var form = await Request.ReadFormAsync();
            body = form.TryGetValue("payload", out var payload) ? payload.ToString()   // Slack antigo / GitHub "form"
                 : System.Text.Json.JsonSerializer.Serialize(new { content = form["content"].ToString(), text = form["text"].ToString(), username = form["username"].ToString() });
        }
        else
        {
            using var reader = new StreamReader(Request.Body, Encoding.UTF8);
            var buf = new char[MaxBody];
            int total = 0, n;
            while (total < buf.Length && (n = await reader.ReadAsync(buf.AsMemory(total, buf.Length - total))) > 0) total += n;
            body = new string(buf, 0, total);
        }
        var github = Request.Headers["X-GitHub-Event"].ToString();
        if (string.IsNullOrEmpty(github) && string.Equals(format, "github", StringComparison.OrdinalIgnoreCase)) github = "unknown";
        var (content, username) = WebhookFormat.Parse(body, ct, github);
        if (string.IsNullOrWhiteSpace(content)) return BadRequest("Mensagem vazia: mande {\"content\":\"texto\"} ou texto puro.");
        try
        {
            var dto = await poster.Post(w, content, username);
            return wait && dto != null ? Ok(dto) : NoContent();
        }
        catch (Exception ex)
        {
            log.LogWarning("Webhook {Hook}: falha ao publicar: {Error}", id, ex.Message);
            return StatusCode(500, "Não foi possível publicar a mensagem.");
        }
    }
}
