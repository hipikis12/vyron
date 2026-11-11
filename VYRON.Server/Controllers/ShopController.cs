using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Hubs;
using Vyron.Server.Models;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v7.31 — Lojas nos servidores (fase 1).
///  • O dono liga a loja em Configurações do servidor › Loja: nome, sobre, horário, aberta/fechada, termos (opcional).
///    Ao ligar, o VYRON cria (se faltar) a categoria "Tickets", o canal #vitrine e o canal #avaliações.
///  • Produtos: nome, descrição, preço (só exibição), imagem e estoque. "Publicar" põe o cartão do produto num canal, com o botão
///    "Comprar". O cartão se atualiza sozinho quando o produto muda (preço, estoque, esgotado).
///  • Comprar → abre um ticket: canal privado só com a pessoa e a equipe (moderadores / quem gerencia canais). O cartão do ticket
///    tem "Marcar como vendido" e "Fechar ticket". Fechar guarda a conversa (transcrição) e apaga o canal.
///  • Depois de vendido, o cliente avalia (1 a 5 estrelas + comentário) em "Minhas compras"; a avaliação vai para #avaliações.
///    Só quem comprou avalia (uma vez por ticket) — sem avaliação falsa.
///  • O VYRON não cobra nem recebe nada: o pagamento é combinado direto com a loja.
/// </summary>
[Authorize, ApiController, Route("api/shop")]
public sealed class ShopController(AppDbContext db, IHubContext<ChatHub> hub, ServerPermissionService perms, ServerEvents events, AuditLog audit,
    Membership membership, SiteConfig site, IConfiguration cfg, ILogger<ShopController> log, SecretBox box, IHttpClientFactory http, IServiceProvider sp) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");
    public static string Money(int cents) => (cents / 100m).ToString("C", Br);

    // ── leitura ────────────────────────────────────────────────
    async Task<bool> Member(int serverId) => await db.ServerMembers.AnyAsync(m => m.ServerId == serverId && m.UserId == Uid);
    async Task<bool> Manager(int serverId) => await perms.Has(serverId, Uid, Perm.ManageServer);
    /// <summary>Equipe que atende os tickets: quem pode gerenciar mensagens (moderadores para cima).</summary>
    async Task<bool> Staff(int serverId) => await perms.Has(serverId, Uid, Perm.ManageMessages);

    /// <summary>v7.35: chaves de liga/desliga do painel (lojas, os 3 jeitos de receber, IA).</summary>
    Features.Values Feat => (HttpContext?.RequestServices ?? sp).GetRequiredService<Features>().Current;
    const string ShopsOff = "As lojas estão desligadas no VYRON agora.";
    /// <summary>v7.35: o VYRON tem a aplicação do Mercado Pago para o "Conectar com Mercado Pago" (MercadoPago__ShopClientId/Secret).</summary>
    bool OAuthReady => Feat.ShopMpOAuth && (cfg["MercadoPago:ShopClientId"] ?? "").Trim().Length > 3 && (cfg["MercadoPago:ShopClientSecret"] ?? "").Trim().Length > 8;

    [HttpGet("{serverId:int}")]
    public async Task<IActionResult> Get(int serverId)
    {
        if (!await Member(serverId)) return Forbid();
        if (!Feat.Shops) return Ok(new { enabled = false, off = true, manager = await Manager(serverId), staff = false, products = Array.Empty<object>(), reviews = new { count = 0, average = 0 } });   // v7.35
        var s = await db.ShopSettings.AsNoTracking().FirstOrDefaultAsync(x => x.ServerId == serverId);
        bool manager = await Manager(serverId);
        var products = await db.ShopProducts.AsNoTracking().Where(p => p.ServerId == serverId && (manager || p.Active)).OrderBy(p => p.Position).ThenBy(p => p.Id).ToListAsync();
        var rv = await db.ShopReviews.AsNoTracking().Where(r => r.ServerId == serverId).GroupBy(r => 1).Select(g => new { N = g.Count(), Avg = g.Average(r => r.Stars) }).FirstOrDefaultAsync();
        return Ok(new
        {
            enabled = s?.Enabled == true, manager, staff = await Staff(serverId),
            settings = s == null ? null : new { s.Name, s.About, s.Hours, s.IsOpen, s.ShowcaseChannelId, s.ReviewsChannelId, s.TicketCategoryId, s.LegalEnabled, LegalText = manager ? s.LegalText : null },
            products = products.Select(p => new
            {
                p.Id, p.Name, p.Description, p.PriceCents, Price = Money(p.PriceCents), p.ImageUrl, p.Stock, p.Active, p.Position,
                // v7.33: entrega automática (o conteúdo não volta para a tela; só se existe e quantas linhas restam)
                hasDelivery = manager ? p.DeliveryEnc != null : (bool?)null, deliveryMode = manager ? p.DeliveryMode : null, deliveryRoleId = manager ? p.DeliveryRoleId : null,
                deliveryLeft = manager ? ShopPay.Remaining(box, p) : 0, p.RequireSteam
            }),
            // v7.34: atendimento automático, vitrine pública e live
            assistant = s == null ? null : new { enabled = s.AssistantEnabled, faq = manager ? s.FaqText : null, ai = Feat.ShopAssistantAi && AiClient.Configured(cfg) },
            publicPage = s?.PublicPage == true, publicUrl = s?.PublicPage == true ? "/loja/?s=" + serverId : null,
            live = s?.LiveChannelId is int lc ? new { channelId = lc } : null,
            payment = s == null ? null : new
            {
                pix = s.PixKey.Length > 0, mp = s.MpTokenEnc != null, pixKey = manager ? s.PixKey : null, pixName = manager ? s.PixName : null, pixCity = manager ? s.PixCity : null,
                // v7.35: os 3 jeitos de receber (o que o VYRON deixou ligado) e como esta loja está
                modes = new { pix = Feat.ShopPixManual, oauth = OAuthReady, ext = Feat.ShopExtWebhook },
                mpMode = s.MpTokenEnc == null ? "" : s.MpMode == "oauth" ? "oauth" : "legacy", mpExpires = manager ? s.MpExpiresAt : null,
                extUrl = manager ? s.ExtUrl : null, extSecret = manager && s.ExtSecretEnc != null,
                extPaidUrl = manager ? PublicBase() + "/api/shop/ext/" + serverId + "/paid" : null
            },
            reviews = new { count = rv?.N ?? 0, average = rv == null ? 0 : Math.Round(rv.Avg, 1) },
            // v7.32: confiança — selo, reputação do dono (todas as lojas dele) e o pedido de verificação (só para o dono)
            verified = await ShopTrust.Verified(db, serverId), suspended = await SuspendedShop(serverId), isOwner = await IsOwner(serverId),
            owner = await OwnerRep(serverId),
            verification = await IsOwner(serverId) ? await db.ShopVerifications.AsNoTracking().Where(v => v.ServerId == serverId).OrderByDescending(v => v.Id)
                .Select(v => new { v.DocType, v.DocShown, v.LegalName, v.Status, v.Note, v.CreatedAt }).FirstOrDefaultAsync() : null,
            legalDefault = manager ? LegalTemplate(s?.Name is { Length: > 0 } n ? n : (await ServerName(serverId))) : null
        });
    }

    async Task<bool> IsOwner(int serverId) => await db.Servers.AnyAsync(s => s.Id == serverId && s.OwnerUserId == Uid);
    async Task<object> OwnerRep(int serverId) { var r = await ShopTrust.OwnerReputation(db, serverId); return new { average = r.Average, count = r.Count, shops = r.Shops, since = r.Since }; }

    // ── v7.32: selo de loja verificada ─────────────────────────
    public sealed record VerifyBody(string? DocType, string? Doc, string? LegalName, string? Contact);

    /// <summary>O dono pede o selo: CPF ou CNPJ (com dígitos conferidos), nome/razão social e um contato. A equipe do VYRON aprova.</summary>
    [HttpPost("{serverId:int}/verification"), EnableRateLimiting("report")]
    public async Task<IActionResult> RequestVerification(int serverId, VerifyBody b)
    {
        if (!await IsOwner(serverId)) return StatusCode(403, "Só o dono do servidor pede o selo.");
        var s = await db.ShopSettings.AsNoTracking().FirstOrDefaultAsync(x => x.ServerId == serverId);
        if (s == null || !s.Enabled) return BadRequest("Ligue a loja antes de pedir o selo.");
        if (await db.ShopVerifications.AnyAsync(v => v.ServerId == serverId && (v.Status == "pending" || (v.Status == "approved" && v.OwnerUserId == Uid)))) return Conflict("Já existe um pedido em análise ou a loja já é verificada.");
        var type = (b.DocType ?? "").ToLowerInvariant() == "cnpj" ? "cnpj" : "cpf";
        var d = ShopTrust.Digits(b.Doc);
        if (type == "cpf" ? !ShopTrust.ValidCpf(d) : !ShopTrust.ValidCnpj(d)) return BadRequest(type == "cpf" ? "CPF inválido." : "CNPJ inválido.");
        var name = Clip(b.LegalName, 150); if (name.Length < 3) return BadRequest(type == "cpf" ? "Informe o nome completo." : "Informe a razão social.");
        var contact = Clip(b.Contact, 150); if (contact.Length < 5) return BadRequest("Informe um contato (e-mail ou telefone) para a equipe do VYRON.");
        db.ShopVerifications.Add(new ShopVerification
        {
            ServerId = serverId, OwnerUserId = Uid, DocType = type, DocShown = type == "cnpj" ? ShopTrust.ShowCnpj(d) : ShopTrust.MaskCpf(d),
            DocHash = ShopTrust.DocHash(d), LegalName = name, Contact = contact
        });
        await db.SaveChangesAsync();
        await audit.Add(serverId, Uid, "Pediu o selo de loja verificada", null, type.ToUpperInvariant());
        return Ok(new { status = "pending" });
    }

    async Task<string> ServerName(int serverId) => await db.Servers.AsNoTracking().Where(x => x.Id == serverId).Select(x => x.Name).FirstOrDefaultAsync() ?? "";

    /// <summary>Termos da loja (só quando o dono ligou o kit legal).</summary>
    [HttpGet("{serverId:int}/terms")]
    public async Task<IActionResult> Terms(int serverId)
    {
        if (!await Member(serverId)) return Forbid();
        var s = await db.ShopSettings.AsNoTracking().FirstOrDefaultAsync(x => x.ServerId == serverId);
        if (s == null || !s.Enabled || !s.LegalEnabled) return NotFound("Esta loja não publicou termos de venda.");
        return Ok(new { name = s.Name, text = s.LegalText.Length > 0 ? s.LegalText : LegalTemplate(s.Name) });
    }

    [HttpGet("{serverId:int}/reviews")]
    public async Task<IActionResult> Reviews(int serverId)
    {
        if (!await Member(serverId)) return Forbid();
        var rows = await db.ShopReviews.AsNoTracking().Where(r => r.ServerId == serverId).OrderByDescending(r => r.Id).Take(50).ToListAsync();
        var names = await Names(rows.Select(r => r.CustomerUserId));
        var prods = await db.ShopProducts.AsNoTracking().Where(p => p.ServerId == serverId).ToDictionaryAsync(p => p.Id, p => p.Name);
        return Ok(rows.Select(r => new { r.Id, r.Stars, r.Comment, r.CreatedAt, customer = names.GetValueOrDefault(r.CustomerUserId, "alguém"), product = r.ProductId is int pid ? prods.GetValueOrDefault(pid, "") : "" }));
    }

    async Task<Dictionary<int, string>> Names(IEnumerable<int> ids)
    {
        var list = ids.Distinct().ToList();
        return await (from u in db.Users.AsNoTracking() where list.Contains(u.Id) join p in db.UserProfiles.AsNoTracking() on u.Id equals p.UserId into pp from p in pp.DefaultIfEmpty()
                      select new { u.Id, u.Username, D = p == null ? null : p.DisplayName }).ToDictionaryAsync(x => x.Id, x => string.IsNullOrWhiteSpace(x.D) ? x.Username : x.D!);
    }

    // ── configuração (dono / Gerenciar servidor) ───────────────
    public sealed record SettingsBody(bool Enabled, string? Name, string? About, string? Hours, bool IsOpen, bool LegalEnabled, string? LegalText,
        string? PixKey = null, string? PixName = null, string? PixCity = null, string? MpToken = null,   // v7.33: null = não muda; "" = tira (v7.35: só tirar)
        bool? AssistantEnabled = null, string? FaqText = null, bool? PublicPage = null,   // v7.34
        string? ExtUrl = null);   // v7.35: webhook do próprio sistema da loja ("" = desliga)

    [HttpPut("{serverId:int}")]
    public async Task<IActionResult> Put(int serverId, SettingsBody b)
    {
        if (!await Manager(serverId)) return Forbid();
        if (!Feat.Shops) return BadRequest(ShopsOff);   // v7.35
        var server = await db.Servers.FirstOrDefaultAsync(x => x.Id == serverId); if (server == null) return NotFound();
        var s = await db.ShopSettings.FirstOrDefaultAsync(x => x.ServerId == serverId);
        if (s == null) { s = new ShopSettings { ServerId = serverId }; db.ShopSettings.Add(s); }
        bool turningOn = b.Enabled && !s.Enabled;
        s.Enabled = b.Enabled;
        s.Name = Clip(b.Name, 80) is { Length: > 0 } n ? n : server.Name;
        s.About = Clip(b.About, 1000); s.Hours = Clip(b.Hours, 120); s.IsOpen = b.IsOpen;
        s.LegalEnabled = b.LegalEnabled;
        s.LegalText = Clip(b.LegalText, 20000);
        if (await this.Filter().NameProblem(s.Name, serverId) is string np) return BadRequest(np);
        // v7.33: pagamento da própria loja
        if (b.PixKey != null)
        {
            var key = b.PixKey.Trim();
            if (ShopPay.KeyProblem(key) is string kp) return BadRequest(kp);
            s.PixKey = key; s.PixName = Clip(b.PixName, 25); s.PixCity = Clip(b.PixCity, 15);
            if (key.Length > 0 && s.PixName.Length < 2) return BadRequest("Informe o nome de quem recebe o Pix (como aparece no banco).");
        }
        // v7.34: atendimento automático e vitrine pública
        if (b.AssistantEnabled is bool ae) s.AssistantEnabled = ae;
        if (b.FaqText != null) { var fq = await this.Filter().Check(Clip(b.FaqText, 8000), serverId); if (fq.Blocked) return BadRequest(fq.BlockMessage); s.FaqText = fq.Text; }
        if (b.PublicPage is bool pp)
        {
            s.PublicPage = pp;
            if (pp && (s.PublicInvite.Length == 0 || !await db.ServerInvites.AnyAsync(i => i.Code == s.PublicInvite && !i.Revoked)))
            {
                string code;
                do code = "loja-" + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(3)).ToLowerInvariant();
                while (await db.ServerInvites.AnyAsync(x => x.Code == code));
                db.ServerInvites.Add(new ServerInvite { ServerId = serverId, Code = code, CreatedByUserId = Uid, ExpiresAt = null, MaxUses = 0 });
                s.PublicInvite = code;
            }
        }
        if (b.MpToken != null)
        {
            // v7.35: não aceita mais colar o Access Token (chave mestra da conta da loja). Só tirar o antigo; conectar é pelo botão.
            if (b.MpToken.Trim().Length > 0) return BadRequest("Agora o Mercado Pago é conectado pelo botão \"Conectar com Mercado Pago\" (ou pelo sistema da própria loja) — o VYRON não aceita mais o Access Token colado.");
            s.MpTokenEnc = null; s.MpRefreshEnc = null; s.MpExpiresAt = null; s.MpUserId = null; s.MpMode = "";
        }
        if (b.ExtUrl != null)   // v7.35
        {
            var u = b.ExtUrl.Trim();
            if (u.Length > 0 && OutgoingBots.UrlProblem(u) is string up) return BadRequest(up.Replace("do bot", "do sistema da loja").Replace("O bot", "O sistema da loja"));
            s.ExtUrl = u;
            if (u.Length > 0 && s.ExtSecretEnc == null) s.ExtSecretEnc = box.Protect(ShopExt.NewSecret());
        }
        await db.SaveChangesAsync();
        if (s.Enabled) await EnsureChannels(s);
        await audit.Add(serverId, Uid, turningOn ? "Ligou a loja" : s.Enabled ? "Mudou a loja" : "Desligou a loja", null, s.Name);
        if (s.Enabled) await RefreshAllCards(serverId);   // nome da loja / aberta-fechada aparecem nos cartões
        return await Get(serverId);
    }

    static string Clip(string? s, int max) { s = (s ?? "").Trim(); return s.Length > max ? s[..max] : s; }

    /// <summary>Cria o que faltar: categoria "Tickets" (privada na prática: os canais de ticket são privados), #vitrine e #avaliações.</summary>
    async Task EnsureChannels(ShopSettings s)
    {
        bool changed = false;
        int sid = s.ServerId;
        if (s.TicketCategoryId == null || !await db.ChannelCategories.AnyAsync(c => c.Id == s.TicketCategoryId && c.ServerId == sid))
        {
            var pos = (await db.ChannelCategories.Where(c => c.ServerId == sid).MaxAsync(c => (int?)c.Position) ?? -1) + 1;
            var cat = new ChannelCategory { ServerId = sid, Name = "Tickets", Position = pos };
            db.ChannelCategories.Add(cat); await db.SaveChangesAsync();
            s.TicketCategoryId = cat.Id; changed = true;
        }
        int? textCat = await db.Channels.Where(c => c.ServerId == sid && c.Type == "Text").OrderBy(c => c.Position).Select(c => c.CategoryId).FirstOrDefaultAsync();
        async Task<int> MakeText(string name)
        {
            var pos = (await db.Channels.Where(x => x.ServerId == sid && x.CategoryId == textCat).MaxAsync(x => (int?)x.Position) ?? -1) + 1;
            var c = new Channel { ServerId = sid, Name = name, Type = "Text", CategoryId = textCat, Position = pos };
            db.Channels.Add(c); await db.SaveChangesAsync(); return c.Id;
        }
        if (s.ShowcaseChannelId == null || !await db.Channels.AnyAsync(c => c.Id == s.ShowcaseChannelId && c.ServerId == sid)) { s.ShowcaseChannelId = await MakeText("vitrine"); changed = true; }
        if (s.ReviewsChannelId == null || !await db.Channels.AnyAsync(c => c.Id == s.ReviewsChannelId && c.ServerId == sid)) { s.ReviewsChannelId = await MakeText("avaliações"); changed = true; }
        if (changed) { await db.SaveChangesAsync(); PermCache.Bump(); await events.ChannelsChanged(sid); }
    }

    // ── produtos ───────────────────────────────────────────────
    public sealed record ProductBody(string? Name, string? Description, int PriceCents, int? Stock, bool Active = true, int Position = 0,
        string? Delivery = null, string? DeliveryMode = null, int? DeliveryRoleId = null, bool ClearDeliveryRole = false,   // v7.33: entrega automática (null = não muda)
        bool? RequireSteam = null);   // v7.34

    [HttpPost("{serverId:int}/products"), EnableRateLimiting("write")]
    public async Task<IActionResult> CreateProduct(int serverId, ProductBody b)
    {
        if (!await Manager(serverId)) return Forbid();
        if (await db.ShopProducts.CountAsync(p => p.ServerId == serverId) >= 200) return BadRequest("Limite de 200 produtos por loja.");
        var p = new ShopProduct { ServerId = serverId };
        if (await Apply(p, b, serverId) is string err) return BadRequest(err);
        db.ShopProducts.Add(p); await db.SaveChangesAsync();
        await audit.Add(serverId, Uid, "Criou produto", null, p.Name);
        return Ok(new { p.Id });
    }

    [HttpPut("{serverId:int}/products/{id:int}"), EnableRateLimiting("write")]
    public async Task<IActionResult> UpdateProduct(int serverId, int id, ProductBody b)
    {
        if (!await Manager(serverId)) return Forbid();
        var p = await db.ShopProducts.FirstOrDefaultAsync(x => x.Id == id && x.ServerId == serverId); if (p == null) return NotFound();
        int? oldStock = p.Stock; int oldPrice = p.PriceCents;
        if (await Apply(p, b, serverId) is string err) return BadRequest(err);
        await db.SaveChangesAsync();
        await RefreshProductCards(p);
        // v7.33: "avise-me" — voltou ao estoque ou baixou de preço
        bool back = oldStock == 0 && p.Stock != 0, cheaper = p.PriceCents < oldPrice;
        if (p.Active && (back || cheaper))
        {
            var watch = await db.ShopWatches.Where(w => w.ProductId == p.Id).ToListAsync();
            var notify = watch.Where(w => back || p.PriceCents < w.PriceCents).ToList();
            if (notify.Count > 0)
            {
                var shopName = await db.ShopSettings.AsNoTracking().Where(x => x.ServerId == serverId).Select(x => x.Name).FirstOrDefaultAsync() ?? "";
                await hub.Clients.Users(notify.Select(w => w.UserId.ToString()).ToList()).SendAsync("ShopRestock", new { serverId, productId = p.Id, name = p.Name, price = Money(p.PriceCents), shop = shopName, reason = back ? "voltou ao estoque" : "baixou de preço" });
                db.ShopWatches.RemoveRange(notify); await db.SaveChangesAsync();
            }
        }
        return Ok(new { p.Id });
    }

    async Task<string?> Apply(ShopProduct p, ProductBody b, int serverId)
    {
        var name = Clip(b.Name, 100); if (name.Length == 0) return "Dê um nome ao produto.";
        if (b.PriceCents < 0 || b.PriceCents > 100_000_000) return "Preço inválido.";
        if (b.Stock is int st && (st < 0 || st > 1_000_000)) return "Estoque inválido.";
        var desc = Clip(b.Description, 2000);
        var f = this.Filter();
        if (await f.NameProblem(name, serverId) is string np) return np;
        var fr = await f.Check(desc, serverId); if (fr.Blocked) return fr.BlockMessage;
        p.Name = name; p.Description = fr.Text; p.PriceCents = b.PriceCents; p.Stock = b.Stock; p.Active = b.Active; p.Position = Math.Clamp(b.Position, 0, 10000);
        // v7.33: entrega automática
        if (b.DeliveryMode is "same" or "each") p.DeliveryMode = b.DeliveryMode;
        if (b.RequireSteam is bool rs) p.RequireSteam = rs;   // v7.34
        if (b.Delivery != null) { var dtext = b.Delivery.Replace("\r", "").Trim(); if (dtext.Length > 50000) return "Entrega longa demais (até 50 mil caracteres)."; p.DeliveryEnc = dtext.Length == 0 ? null : box.Protect(dtext); }
        if (b.ClearDeliveryRole) p.DeliveryRoleId = null;
        else if (b.DeliveryRoleId is int rid)
        {
            var role = await db.ServerRoles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == rid && r.ServerId == serverId);
            if (role == null) return "Cargo não encontrado.";
            if (role.Permissions != 0) return "Escolha um cargo sem permissões (ex.: \"Cliente\") — a entrega automática não dá poderes no servidor.";
            p.DeliveryRoleId = rid;
        }
        return null;
    }

    [HttpDelete("{serverId:int}/products/{id:int}")]
    public async Task<IActionResult> DeleteProduct(int serverId, int id)
    {
        if (!await Manager(serverId)) return Forbid();
        var p = await db.ShopProducts.FirstOrDefaultAsync(x => x.Id == id && x.ServerId == serverId); if (p == null) return NotFound();
        p.Active = false;   // os cartões já publicados viram "indisponível" antes de sumir o produto
        await RefreshProductCards(p);
        db.ShopProducts.Remove(p); await db.SaveChangesAsync();
        DeleteImage(p.ImageUrl);
        await audit.Add(serverId, Uid, "Excluiu produto", null, p.Name);
        return NoContent();
    }

    // imagem do produto (mesmas regras dos ícones: confere pelos primeiros bytes)
    string ImgRoot() { var d = Path.Combine(Path.GetFullPath(cfg["Storage:Root"] ?? "Uploads"), "products"); Directory.CreateDirectory(d); return d; }
    void DeleteImage(string? url)
    {
        if (string.IsNullOrEmpty(url) || !url.StartsWith("/media/products/")) return;
        var file = url["/media/products/".Length..];
        if (System.Text.RegularExpressions.Regex.IsMatch(file, "^[a-f0-9]{32}\\.(png|jpg|gif|webp)$")) try { System.IO.File.Delete(Path.Combine(ImgRoot(), file)); } catch { }
    }

    [HttpPost("{serverId:int}/products/{id:int}/image"), RequestSizeLimit(50L * 1024 * 1024 + 65536), EnableRateLimiting("upload")]
    public async Task<IActionResult> ProductImage(int serverId, int id, IFormFile file)
    {
        if (!await Manager(serverId)) return Forbid();
        var p = await db.ShopProducts.FirstOrDefaultAsync(x => x.Id == id && x.ServerId == serverId); if (p == null) return NotFound();
        if (file == null || file.Length <= 0) return BadRequest("Escolha uma imagem.");
        if (file.Length > site.MaxImageBytes) return BadRequest($"Imagem maior que {site.Current.MaxImageMB} MB.");
        using var ms = new MemoryStream(); await file.CopyToAsync(ms); var bytes = ms.ToArray();
        var ext = MediaController.ImageExtension(bytes.Take(16).ToArray()); if (ext == null) return BadRequest("Formato não suportado. Use PNG, JPG, GIF ou WEBP.");
        var name = $"{Guid.NewGuid():N}.{ext}";
        await System.IO.File.WriteAllBytesAsync(Path.Combine(ImgRoot(), name), bytes);
        DeleteImage(p.ImageUrl); p.ImageUrl = "/media/products/" + name; await db.SaveChangesAsync();
        await RefreshProductCards(p);
        return Ok(new { p.ImageUrl });
    }

    public sealed record PublishBody(int ChannelId);

    /// <summary>Põe o cartão do produto (com o botão Comprar) num canal de texto do servidor.</summary>
    [HttpPost("{serverId:int}/products/{id:int}/publish"), EnableRateLimiting("write")]
    public async Task<IActionResult> Publish(int serverId, int id, PublishBody b)
    {
        if (!await Manager(serverId)) return Forbid();
        var s = await db.ShopSettings.AsNoTracking().FirstOrDefaultAsync(x => x.ServerId == serverId);
        if (s == null || !s.Enabled) return BadRequest("Ligue a loja antes de publicar.");
        var p = await db.ShopProducts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.ServerId == serverId); if (p == null) return NotFound();
        var ch = await db.Channels.AsNoTracking().FirstOrDefaultAsync(c => c.Id == b.ChannelId && c.ServerId == serverId && c.Type == "Text");
        if (ch == null) return BadRequest("Escolha um canal de texto deste servidor.");
        var (content, card) = ProductCard(p, s, await TrustLine(serverId));
        await Post(ch.Id, s.Name, content, card);
        return Ok();
    }

    // ── cartões ────────────────────────────────────────────────
    static object Btn(string a, string label, string style = "secondary", bool staff = false, bool disabled = false) => new { a, label, style, staff, disabled };

    /// <summary>v7.32: "✔ Loja verificada • 4,8★ (12 avaliações)" — o selo e a reputação do dono (todas as lojas dele).</summary>
    async Task<string> TrustLine(int serverId)
    {
        if (await SuspendedShop(serverId)) return "⛔ loja suspensa pela equipe do VYRON";
        var rep = await ShopTrust.OwnerReputation(db, serverId);
        var parts = new List<string>();
        if (await ShopTrust.Verified(db, serverId)) parts.Add("✔ Loja verificada");
        if (rep.Count > 0) parts.Add(rep.Average.ToString("0.0", Br) + "★ (" + rep.Count + (rep.Count == 1 ? " avaliação" : " avaliações") + (rep.Shops > 1 ? " em " + rep.Shops + " lojas do dono" : "") + ")");
        return string.Join(" • ", parts);
    }

    /// <summary>v7.32: dono marcado como golpista → a loja fica suspensa (não abre tickets).</summary>
    async Task<bool> SuspendedShop(int serverId)
    {
        var owner = await db.Servers.AsNoTracking().Where(s => s.Id == serverId).Select(s => s.OwnerUserId).FirstOrDefaultAsync();
        return await ShopTrust.IsScammer(db, owner);
    }

    static (string Content, string Card) ProductCard(ShopProduct p, ShopSettings s, string trust = "")
    {
        bool suspended = trust.StartsWith("⛔");
        bool soldOut = p.Stock == 0, off = !p.Active || !s.Enabled || suspended;
        var label = suspended ? "Loja suspensa" : off ? "Indisponível" : soldOut ? "Esgotado" : "Comprar";
        var footer = (trust.Length > 0 ? trust + " • " : "") + s.Name + (s.IsOpen ? "" : " • loja fechada agora: a resposta pode demorar") + (s.Hours.Length > 0 ? " • " + s.Hours : "") + " • pagamento combinado direto com a loja";
        var card = JsonSerializer.Serialize(new
        {
            kind = "product", @ref = "product:" + p.Id, title = p.Name, text = p.Description, image = p.ImageUrl, price = Money(p.PriceCents),
            stock = p.Stock is int st && st > 0 ? (st == 1 ? "Último disponível" : st + " disponíveis") : null, footer,
            buttons = new[] { Btn("buy", label, "success", disabled: off || soldOut) }
                .Concat(soldOut && !off ? new[] { Btn("watch", "🔔 Avise-me") } : Array.Empty<object>())   // v7.33
                .Concat(s.LegalEnabled ? new[] { Btn("terms", "Termos da loja") } : Array.Empty<object>())
                .Concat(off ? Array.Empty<object>() : new[] { Btn("ref", "📣 Indicar") })   // v7.34: convite de indicação (pérolas na 1ª compra de quem entrar)
        }, Json);
        var content = "🛒 **" + p.Name + "** — " + Money(p.PriceCents) + (p.Description.Length > 0 ? "\n" + p.Description : "") + "\n_(atualize o VYRON para comprar pelo botão)_";
        return (content, card);
    }

    static (string Content, string Card) TicketCard(ShopTicket t, ShopSettings s, string customerUsername)
    {
        var lines = new List<string> { "Olá, @" + customerUsername + "! A equipe da loja responde por aqui." };
        if (!s.IsOpen) lines.Add("A loja está fechada agora" + (s.Hours.Length > 0 ? " (atendimento: " + s.Hours + ")" : "") + " — a resposta pode demorar.");
        lines.Add("O VYRON não cobra nem recebe pagamentos: combine com a loja só por aqui e desconfie de quem pedir pagamento fora do ticket.");
        var buttons = new List<object>();
        if (t.Status == "open")
        {
            if (!t.Sold) buttons.Add(Btn("sold", "Marcar como vendido", "success", staff: true));
            if (!t.Sold && t.AmountCents > 0 && (s.PixKey.Length > 0 || s.MpTokenEnc != null || s.ExtUrl.Length > 0)) buttons.Insert(0, Btn("pix", "Pagar com Pix", "primary"));   // v7.33
            buttons.Add(Btn("call", t.VoiceChannelId != null ? "📞 Entrar na chamada" : "📞 Chamada e tela"));   // v7.34: atendimento por voz/tela
            buttons.Add(Btn("close", "Fechar ticket", "danger"));
            if (!t.Disputed) buttons.Add(Btn("dispute", "Abrir disputa"));   // v7.32: chama a equipe do VYRON (a conversa fica congelada como prova)
        }
        if (s.LegalEnabled) buttons.Add(Btn("terms", "Termos da loja"));
        var card = JsonSerializer.Serialize(new
        {
            kind = "ticket", @ref = "ticket:" + t.Id, title = "🎫 Ticket nº " + t.Number.ToString("0000") + (t.ProductName.Length > 0 ? " — " + t.ProductName : ""),
            text = string.Join("\n", lines),
            fields = new[] { new[] { "Produto", t.ProductName.Length > 0 ? t.ProductName : "—" }, new[] { "Valor", t.AmountCents > 0 ? Money(t.AmountCents) : "a combinar" }, new[] { "Situação", t.Status == "closed" ? "fechado" : t.Disputed ? "em disputa (equipe do VYRON avisada)" : t.DeliveredAt != null ? "vendido e entregue ✓" : t.PaidAt != null ? "pago ✓" : t.Sold ? "vendido ✓" : "em atendimento" } },
            footer = s.Name, buttons
        }, Json);
        var content = "🎫 Ticket nº " + t.Number.ToString("0000") + " — @" + customerUsername + (t.ProductName.Length > 0 ? " quer: " + t.ProductName : " abriu um ticket");
        return (content, card);
    }

    static (string Content, string Card) ReviewCard(ShopReview r, string customer, string product)
    {
        var stars = new string('★', r.Stars) + new string('☆', 5 - r.Stars);
        var card = JsonSerializer.Serialize(new { kind = "review", @ref = "review:" + r.Id, title = stars, text = r.Comment, footer = "Compra verificada • " + customer + (product.Length > 0 ? " • " + product : ""), stars = r.Stars, buttons = Array.Empty<object>() }, Json);
        return (stars + " " + customer + (product.Length > 0 ? " (" + product + ")" : "") + (r.Comment.Length > 0 ? ": " + r.Comment : ""), card);
    }

    ChatController Chat() => ActivatorUtilities.CreateInstance<ChatController>(HttpContext?.RequestServices ?? sp);   // v7.33: também fora de um pedido (Pix aprovado)

    /// <summary>Mensagem da loja (aparece com o nome da loja, como um bot) num canal.</summary>
    async Task<Message> Post(int channelId, string shopName, string content, string card)
    {
        var m = new Message { ChannelId = channelId, UserId = 0, WebhookId = 0, BotName = Clip(shopName, 80) is { Length: > 0 } n ? n : "Loja", Type = "Text", Content = content, CardJson = card };
        db.Messages.Add(m); await db.SaveChangesAsync();
        var chat = Chat();
        await hub.Clients.Group($"channel:{channelId}").SendAsync("MessageCreated", await chat.Dto(m));
        await chat.NotifyActivity(channelId, m);
        return m;
    }

    async Task UpdateCardMessage(Message m, string content, string card)
    {
        m.Content = content; m.CardJson = card; await db.SaveChangesAsync();
        await hub.Clients.Group($"channel:{m.ChannelId}").SendAsync("MessageUpdated", await Chat().Dto(m));
    }

    async Task RefreshProductCards(ShopProduct p)
    {
        var s = await db.ShopSettings.AsNoTracking().FirstOrDefaultAsync(x => x.ServerId == p.ServerId); if (s == null) return;
        var key = "\"ref\":\"product:" + p.Id + "\"";
        var serverChannels = db.Channels.Where(c => c.ServerId == p.ServerId).Select(c => c.Id);
        var msgs = await db.Messages.Where(m => m.CardJson != null && m.CardJson.Contains(key) && serverChannels.Contains(m.ChannelId)).OrderByDescending(m => m.Id).Take(50).ToListAsync();
        var (content, card) = ProductCard(p, s, await TrustLine(p.ServerId));
        foreach (var m in msgs) await UpdateCardMessage(m, content, card);
    }

    /// <summary>v7.32: também chamado pelo painel (selo aprovado, loja suspensa).</summary>
    internal async Task RefreshAllCards(int serverId)
    {
        foreach (var p in await db.ShopProducts.AsNoTracking().Where(x => x.ServerId == serverId).ToListAsync()) await RefreshProductCards(p);
    }

    // ── botões dos cartões ─────────────────────────────────────
    /// <summary>Clique num botão de cartão. Devolve { openChannelId, serverId } quando o app deve abrir um canal (o ticket).</summary>
    [HttpPost("/api/messages/{id:long}/card/{act}"), EnableRateLimiting("write")]   // ("{action}" é reservado no ASP.NET)
    public async Task<IActionResult> CardAction(long id, string act, [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] CardBody? body = null)
    {
        var action = act;
        var m = await db.Messages.FirstOrDefaultAsync(x => x.Id == id); if (m == null || m.CardJson == null) return NotFound();
        if (!await perms.CanAccessChannel(m.ChannelId, Uid)) return Forbid();
        string kind = "", reff = "";
        try { using var doc = JsonDocument.Parse(m.CardJson); kind = doc.RootElement.GetProperty("kind").GetString() ?? ""; reff = doc.RootElement.GetProperty("ref").GetString() ?? ""; } catch { return BadRequest(); }
        var refId = int.TryParse(reff.Split(':').LastOrDefault(), out var rid) ? rid : 0;
        var serverId = await db.Channels.AsNoTracking().Where(c => c.Id == m.ChannelId).Select(c => c.ServerId).FirstOrDefaultAsync();
        if (!Feat.Shops) return BadRequest(ShopsOff);   // v7.35
        if (action == "terms") return await Terms(serverId);
        return (kind, action) switch
        {
            ("product", "buy") => await Buy(serverId, refId),
            ("ticket", "sold") => await TicketSold(refId, m),
            ("ticket", "close") => await TicketClose(refId),
            ("ticket", "dispute") => await TicketDispute(refId, m, body?.Reason),
            ("ticket", "pix") => await TicketPix(refId),                 // v7.33
            ("delivery", "reveal") => await Reveal(refId),               // v7.33
            ("product", "watch") => await Watch(serverId, refId),       // v7.33
            ("ticket", "call") or ("ticketcall", "call") => await TicketCall(refId),   // v7.34
            ("product", "ref") => await Referral(serverId),               // v7.34
            ("live", "join") => await LiveJoin(serverId),                 // v7.34
            ("live", var la) when la.StartsWith("buy") && int.TryParse(la[3..], out var lp) => await Buy(serverId, lp),   // v7.34: "buy12"
            _ => BadRequest("Ação desconhecida.")
        };
    }

    public sealed record CardBody(string? Reason);

    /// <summary>v7.32: disputa — congela a conversa do ticket agora e avisa a equipe do VYRON (painel › Servidores › Confiança das lojas).</summary>
    async Task<IActionResult> TicketDispute(int ticketId, Message card, string? reason)
    {
        var t = await db.ShopTickets.FirstOrDefaultAsync(x => x.Id == ticketId); if (t == null) return NotFound();
        if (t.CustomerUserId != Uid && !await Staff(t.ServerId)) return Forbid();
        if (t.Status != "open" || t.ChannelId is not int cid) return BadRequest("Este ticket já foi fechado.");
        if (await db.ShopDisputes.AnyAsync(d => d.TicketId == ticketId && d.Status == "open")) return Conflict("Já existe uma disputa aberta neste ticket.");
        db.ShopDisputes.Add(new ShopDispute { ServerId = t.ServerId, TicketId = t.Id, OpenedByUserId = Uid, Reason = Clip(reason, 1000), Transcript = await TranscriptOf(cid) });
        t.Disputed = true;
        await db.SaveChangesAsync();
        var s = await db.ShopSettings.AsNoTracking().FirstAsync(x => x.ServerId == t.ServerId);
        var who = await db.Users.AsNoTracking().Where(u => u.Id == t.CustomerUserId).Select(u => u.Username).FirstOrDefaultAsync() ?? "cliente";
        var (content, cj) = TicketCard(t, s, who);
        await UpdateCardMessage(card, content, cj);
        await audit.Add(t.ServerId, Uid, "Abriu disputa", t.CustomerUserId, "ticket nº " + t.Number.ToString("0000"));
        log.LogWarning("Disputa aberta no ticket {Ticket} do servidor {Server}", t.Id, t.ServerId);
        return Ok(new { disputed = true });
    }

    /// <summary>A conversa de um canal (até 2000 mensagens), sem anexos (só o nome do arquivo).</summary>
    async Task<string> TranscriptOf(int cid)
    {
        var msgs = await db.Messages.AsNoTracking().Where(x => x.ChannelId == cid).OrderBy(x => x.Id).Take(2000).ToListAsync();
        var names = await Names(msgs.Where(x => x.WebhookId == null).Select(x => x.UserId));
        var mids = msgs.Select(x => x.Id).ToList();
        var atts = (await db.Attachments.AsNoTracking().Where(a => a.Scope == "c" && mids.Contains(a.MessageId)).Select(a => new { a.MessageId, a.OriginalName }).ToListAsync())
            .GroupBy(a => a.MessageId).ToDictionary(g => g.Key, g => g.First().OriginalName);
        return JsonSerializer.Serialize(msgs.Select(x => new
        {
            at = x.CreatedAt, user = x.WebhookId != null ? (x.BotName ?? "Loja") : names.GetValueOrDefault(x.UserId, "alguém"),
            text = x.CardJson != null ? CardText(x.CardJson) : x.Content, file = atts.GetValueOrDefault(x.Id)
        }), Json);
    }

    async Task<IActionResult> Buy(int serverId, int productId)
    {
        var s = await db.ShopSettings.FirstOrDefaultAsync(x => x.ServerId == serverId);
        if (s == null || !s.Enabled) return BadRequest("A loja deste servidor está desligada.");
        var p = await db.ShopProducts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == productId && x.ServerId == serverId);
        if (p == null || !p.Active) return BadRequest("Produto indisponível.");
        if (p.Stock == 0) return BadRequest("Produto esgotado.");
        if (await Discipline.WriteBlock(db, Uid, serverId) is string wb) return StatusCode(403, wb);
        if (await SuspendedShop(serverId)) return StatusCode(403, "Esta loja está suspensa pela equipe do VYRON.");   // v7.32
        if (p.RequireSteam && !await db.SteamLinks.AnyAsync(l => l.UserId == Uid)) return BadRequest("Este produto pede a conta Steam conectada. Conecte em Configurações › 🎮 Steam e tente de novo.");   // v7.34
        // já tem um ticket aberto deste produto: volta para ele
        var open = await db.ShopTickets.AsNoTracking().Where(t => t.ServerId == serverId && t.CustomerUserId == Uid && t.Status == "open" && t.ChannelId != null).OrderByDescending(t => t.Id).ToListAsync();
        var same = open.FirstOrDefault(t => t.ProductId == productId);
        if (same != null && await db.Channels.AnyAsync(c => c.Id == same.ChannelId)) return Ok(new { openChannelId = same.ChannelId, serverId, existing = true });
        if (open.Count >= 3) return BadRequest("Você já tem 3 tickets abertos nesta loja. Termine um antes de abrir outro.");
        await EnsureChannels(s);
        var me = await db.Users.AsNoTracking().Where(u => u.Id == Uid).Select(u => u.Username).FirstAsync();
        // v7.40: número do ticket somado direto no banco (duas compras juntas não pegam o mesmo número) e canal + acesso + ticket
        // gravados juntos (antes, uma falha no meio deixava um canal de ticket sem ticket)
        int number = 0; Channel ch = null!; ShopTicket t = null!; ChannelAccess? acc = null;
        await DbTx.Run(db, async () =>
        {
            foreach (var old in new object?[] { t, acc, ch }) if (old != null) db.Entry(old).State = EntityState.Detached;   // tentativa de novo
            await db.ShopSettings.Where(x => x.Id == s.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.NextTicket, x => x.NextTicket + 1));
            number = await db.ShopSettings.AsNoTracking().Where(x => x.Id == s.Id).Select(x => x.NextTicket).FirstAsync() - 1;
            var pos = (await db.Channels.Where(x => x.ServerId == serverId && x.CategoryId == s.TicketCategoryId).MaxAsync(x => (int?)x.Position) ?? -1) + 1;
            ch = new Channel { ServerId = serverId, Name = "ticket-" + number.ToString("0000") + "-" + me, Type = "Text", IsPrivate = true, CategoryId = s.TicketCategoryId, Position = pos };
            db.Channels.Add(ch); await db.SaveChangesAsync();
            acc = new ChannelAccess { ChannelId = ch.Id, UserId = Uid }; db.ChannelAccesses.Add(acc);
            t = new ShopTicket { ServerId = serverId, Number = number, ProductId = p.Id, ProductName = p.Name, AmountCents = p.PriceCents, CustomerUserId = Uid, ChannelId = ch.Id };
            db.ShopTickets.Add(t);
            await db.SaveChangesAsync();
        });
        s.NextTicket = number + 1; db.Entry(s).Property(x => x.NextTicket).IsModified = false;
        PermCache.Bump();
        await events.ChannelsChanged(serverId);
        var (content, card) = TicketCard(t, s, me);
        await Post(ch.Id, s.Name, content, card);
        await audit.Add(serverId, Uid, "Abriu ticket", Uid, "nº " + number.ToString("0000") + " • " + p.Name);
        // v7.34: produto que pede Steam → a equipe vê o perfil Steam do comprador no ticket (o próprio comprador conectou e autorizou o cartão)
        if (p.RequireSteam && await db.SteamLinks.AsNoTracking().FirstOrDefaultAsync(l => l.UserId == Uid) is SteamLink sl)
            await Post(ch.Id, s.Name, "🎮 Steam do comprador: " + sl.PersonaName + " (nível " + sl.Level + ")",
                JsonSerializer.Serialize(new { kind = "info", @ref = "ticket:" + t.Id, title = "🎮 Steam do comprador", text = sl.PersonaName + (sl.IsPublic ? "" : " (perfil privado na Steam)"),
                    fields = new[] { new[] { "Nível", sl.Level.ToString() }, new[] { "Jogos", sl.GameCount.ToString() }, new[] { "Horas jogadas", (sl.TotalMinutes / 60).ToString() } },
                    footer = "Conta Steam conectada pelo próprio comprador no VYRON", buttons = Array.Empty<object>() }, Json));
        // v7.32: cliente marcado como golpista → alerta só para a equipe da loja (quem pode ver o ticket além do cliente)
        if (await ShopTrust.IsScammer(db, Uid))
        {
            var audience = (await perms.ChannelAudience(ch.Id)).Where(x => x != Uid).Select(x => x.ToString()).ToList();
            if (audience.Count > 0) await hub.Clients.Users(audience).SendAsync("ShopScamAlert", new { serverId, channelId = ch.Id, ticket = number, username = me, text = "⚠ @" + me + " (ticket nº " + number.ToString("0000") + ") foi marcado como golpista pela equipe do VYRON. Cuidado antes de entregar qualquer coisa." });
        }
        return Ok(new { openChannelId = ch.Id, serverId, ticket = t.Number });
    }

    async Task<IActionResult> TicketSold(int ticketId, Message card)
    {
        var t = await db.ShopTickets.FirstOrDefaultAsync(x => x.Id == ticketId); if (t == null) return NotFound();
        if (!await Staff(t.ServerId)) return StatusCode(403, "Só a equipe da loja marca a venda.");
        if (t.Status != "open" || t.Sold) return Ok(new { });
        await MarkSold(t, Uid, paid: false);
        return Ok(new { sold = true });
    }

    /// <summary>v7.33: Pix do Mercado Pago aprovado (chamado pela vigia, sem pedido de ninguém).</summary>
    internal async Task ConfirmPaid(int ticketId)
    {
        var t = await db.ShopTickets.FirstOrDefaultAsync(x => x.Id == ticketId);
        if (t == null || t.PaidAt != null || t.Status != "open") return;
        t.PaidAt = DateTime.UtcNow;
        if (t.Sold) { await db.SaveChangesAsync(); await RefreshTicketCard(t); return; }
        await MarkSold(t, 0, paid: true);
    }

    /// <summary>Vendido: estoque baixa, cartões atualizam e a entrega automática acontece (cargo + conteúdo).</summary>
    async Task MarkSold(ShopTicket t, int actorId, bool paid)
    {
        t.Sold = true; t.SoldAt = DateTime.UtcNow;
        var p = t.ProductId is int pid ? await db.ShopProducts.FirstOrDefaultAsync(x => x.Id == pid) : null;
        // v7.40: venda e estoque juntos; o estoque baixa direto no banco (duas vendas ao mesmo tempo não deixam o número errado)
        await DbTx.Run(db, async () =>
        {
            await db.SaveChangesAsync();
            if (p != null && await db.ShopProducts.Where(x => x.Id == p.Id && x.Stock != null && x.Stock > 0).ExecuteUpdateAsync(s => s.SetProperty(x => x.Stock, x => x.Stock - 1)) > 0)
                p.Stock = await db.ShopProducts.AsNoTracking().Where(x => x.Id == p.Id).Select(x => x.Stock).FirstOrDefaultAsync();
        });
        if (p != null) db.Entry(p).State = EntityState.Unchanged;   // o número novo já está no banco
        if (p != null) await RefreshProductCards(p);
        await audit.Add(t.ServerId, actorId, paid ? "Pix aprovado (venda automática)" : "Marcou venda", t.CustomerUserId, "ticket nº " + t.Number.ToString("0000"));
        await Deliver(t, p);
        await RewardReferral(t);   // v7.34
        await RefreshTicketCard(t);
    }

    async Task RefreshTicketCard(ShopTicket t)
    {
        if (t.ChannelId is not int cid) return;
        var key = "\"ref\":\"ticket:" + t.Id + "\"";
        var card = await db.Messages.Where(m => m.ChannelId == cid && m.CardJson != null && m.CardJson.Contains(key)).OrderBy(m => m.Id).FirstOrDefaultAsync();
        if (card == null) return;
        var s = await db.ShopSettings.AsNoTracking().FirstAsync(x => x.ServerId == t.ServerId);
        var who = await db.Users.AsNoTracking().Where(u => u.Id == t.CustomerUserId).Select(u => u.Username).FirstOrDefaultAsync() ?? "cliente";
        var (content, cj) = TicketCard(t, s, who);
        await UpdateCardMessage(card, content, cj);
    }

    // ── v7.33: entrega automática ──────────────────────────────
    async Task Deliver(ShopTicket t, ShopProduct? p)
    {
        if (t.DeliveredAt != null || p == null) return;
        var s = await db.ShopSettings.AsNoTracking().FirstAsync(x => x.ServerId == t.ServerId);
        string? text = null; bool ranOut = false;
        var all = box.Unprotect(p.DeliveryEnc);
        if (!string.IsNullOrWhiteSpace(all))
        {
            if (p.DeliveryMode == "each")
            {
                var lines = all.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
                if (lines.Count > 0) { text = lines[0]; lines.RemoveAt(0); p.DeliveryEnc = lines.Count > 0 ? box.Protect(string.Join("\n", lines)) : null; ranOut = lines.Count == 0; }
            }
            else text = all;
        }
        string? roleName = null;
        if (p.DeliveryRoleId is int rid && await db.ServerRoles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == rid && r.ServerId == t.ServerId && r.Permissions == 0) is { } role
            && await db.ServerMembers.AnyAsync(m => m.ServerId == t.ServerId && m.UserId == t.CustomerUserId))
        {
            if (!await db.MemberRoles.AnyAsync(m => m.ServerId == t.ServerId && m.UserId == t.CustomerUserId && m.RoleId == rid))
                db.MemberRoles.Add(new MemberRole { ServerId = t.ServerId, UserId = t.CustomerUserId, RoleId = rid });
            roleName = role.Name;
        }
        if (text == null && roleName == null) { await db.SaveChangesAsync(); return; }
        var who = await db.Users.AsNoTracking().Where(u => u.Id == t.CustomerUserId).Select(u => u.Username).FirstOrDefaultAsync() ?? "cliente";
        if (text != null)   // marca d'água: de quem é a entrega (contra revenda)
            text += "\n\n— Entregue a @" + who + " em " + DateTime.UtcNow.AddHours(-3).ToString("dd/MM/yyyy HH:mm") + " • ticket nº " + t.Number.ToString("0000") + " • " + s.Name + ". Uso pessoal; não repasse.";
        t.DeliveredAt = DateTime.UtcNow; t.DeliveredEnc = text == null ? null : box.Protect(text);
        await db.SaveChangesAsync();
        if (roleName != null) { PermCache.Bump(); await events.RolesChanged(t.ServerId); }
        if (t.ChannelId is int cid)
        {
            var card = JsonSerializer.Serialize(new
            {
                kind = "delivery", @ref = "delivery:" + t.Id, title = "📦 Entrega pronta",
                text = (text != null ? "O conteúdo aparece só para @" + who + " no botão abaixo e fica guardado em Minhas compras." : "") + (roleName != null ? (text != null ? "\n" : "") + "Cargo liberado: " + roleName : ""),
                footer = s.Name, buttons = text != null ? new[] { Btn("reveal", "Ver entrega", "primary") } : Array.Empty<object>()
            }, Json);
            await Post(cid, s.Name, "📦 Entrega pronta para @" + who + " (abra no VYRON atualizado)", card);
        }
        await hub.Clients.User(t.CustomerUserId.ToString()).SendAsync("ShopDelivered", new { serverId = t.ServerId, channelId = t.ChannelId, ticket = t.Number, product = t.ProductName, role = roleName });
        if (ranOut && t.ChannelId is int c2)
        {
            var audience = (await perms.ChannelAudience(c2)).Where(x => x != t.CustomerUserId).Select(x => x.ToString()).ToList();
            if (audience.Count > 0) await hub.Clients.Users(audience).SendAsync("ShopScamAlert", new { serverId = t.ServerId, text = "As linhas de entrega do produto \"" + p.Name + "\" acabaram. Adicione mais na Loja para as próximas vendas." });
        }
    }

    /// <summary>"Ver entrega": só o comprador.</summary>
    async Task<IActionResult> Reveal(int ticketId)
    {
        var t = await db.ShopTickets.FirstOrDefaultAsync(x => x.Id == ticketId); if (t == null) return NotFound();
        if (t.CustomerUserId != Uid) return StatusCode(403, "Só quem comprou vê a entrega.");
        var text = box.Unprotect(t.DeliveredEnc); if (text == null) return NotFound("Nada para mostrar.");
        t.DeliverySeenAt ??= DateTime.UtcNow; await db.SaveChangesAsync();
        return Ok(new { text, product = t.ProductName });
    }

    [HttpGet("tickets/{id:int}/delivery")]
    public async Task<IActionResult> Delivery(int id) => await Reveal(id);

    // ── v7.33: Pix da própria loja ─────────────────────────────
    async Task<IActionResult> TicketPix(int ticketId)
    {
        var t = await db.ShopTickets.FirstOrDefaultAsync(x => x.Id == ticketId); if (t == null) return NotFound();
        if (t.CustomerUserId != Uid && !await Staff(t.ServerId)) return Forbid();
        if (t.Status != "open" || t.ChannelId is not int cid) return BadRequest("Este ticket já foi fechado.");
        if (t.Sold) return BadRequest("Esta venda já foi confirmada.");
        if (t.AmountCents <= 0) return BadRequest("Este produto não tem valor definido: combine com a loja.");
        if (t.PixAt is DateTime last && DateTime.UtcNow - last < TimeSpan.FromMinutes(10)) return Conflict("O Pix já foi gerado há pouco — use o da mensagem acima.");
        var s = await db.ShopSettings.AsNoTracking().FirstAsync(x => x.ServerId == t.ServerId);
        string code, qr = "", how;
        var f = Feat;
        // v7.35: 1º o sistema da própria loja, 2º o Mercado Pago conectado, 3º a chave Pix (cada um só se o painel deixar)
        var token = f.ShopMpOAuth ? box.Unprotect(s.MpTokenEnc) : null;
        if (f.ShopExtWebhook && s.ExtUrl.Length > 0 && box.Unprotect(s.ExtSecretEnc) is string extSecret)
        {
            var ext = await ShopExt.Charge(s.ExtUrl, extSecret, t, s.Name, PublicBase() + "/api/shop/ext/" + t.ServerId + "/paid");
            if (ext == null) return StatusCode(502, "O sistema da loja não respondeu com o Pix agora. Tente de novo ou combine com a equipe.");
            code = ext.Value.Code; qr = ext.Value.QrBase64; how = "Assim que o pagamento entrar, o sistema da loja avisa o VYRON: a venda é confirmada sozinha e a entrega acontece aqui.";
        }
        else if (token != null)
        {
            var host = Uri.TryCreate(cfg["App:PublicUrl"], UriKind.Absolute, out var pu) ? pu.Host : "vyronbr.com.br";
            var mp = await ShopPay.MpCreate(http, token, t.AmountCents, Clip(s.Name + " — " + t.ProductName, 120), "vyron-loja-" + t.ServerId + "-ticket-" + t.Id, "comprador.ticket" + t.Id + "@" + host);
            if (mp == null) return StatusCode(502, "O Mercado Pago da loja não gerou o Pix agora. Tente de novo ou combine com a equipe.");
            t.MpPaymentId = mp.Id; code = mp.Code; qr = mp.QrBase64; how = "Assim que o pagamento entrar, a venda é confirmada sozinha e a entrega acontece aqui.";
        }
        else if (f.ShopPixManual && s.PixKey.Length > 0)
        {
            code = ShopPay.BrCode(s.PixKey, s.PixName, s.PixCity, t.AmountCents, "VYRON" + t.ServerId + "T" + t.Number);
            how = "Depois de pagar, mande o comprovante aqui: a equipe confirma e a entrega acontece.";
        }
        else return BadRequest("Esta loja ainda não configurou o Pix.");
        t.PixAt = DateTime.UtcNow; await db.SaveChangesAsync();
        var card = JsonSerializer.Serialize(new
        {
            kind = "pix", @ref = "pix:" + t.Id, title = "Pagar com Pix", price = Money(t.AmountCents),
            text = "Pague para a loja " + s.Name + " (o dinheiro vai direto para ela; o VYRON não recebe nada). " + how,
            pix = new { code, qr = qr.Length > 0 ? "data:image/png;base64," + qr : "" },
            footer = "Confira o nome de quem recebe no app do seu banco antes de pagar.",
            buttons = new[] { Btn("copypix", "Copiar código Pix", "success") }
        }, Json);
        await Post(cid, s.Name, "Pix para pagar " + Money(t.AmountCents) + ": " + code, card);
        return Ok(new { pix = true });
    }

    // ── v7.35: "Conectar com Mercado Pago" (OAuth) ────────────
    string PublicBase() => (cfg["App:PublicUrl"] is { Length: > 8 } u && u.StartsWith("https://") ? u : HttpContext != null ? $"{Request.Scheme}://{Request.Host}" : "https://vyronbr.com.br").TrimEnd('/');
    string MpRedirect() => PublicBase() + "/api/shop/mp/callback";

    /// <summary>Endereço de autorização do Mercado Pago para o dono desta loja (o "state" vai cifrado: servidor, pessoa, validade).</summary>
    [HttpPost("{serverId:int}/mp/connect"), EnableRateLimiting("write")]
    public async Task<IActionResult> MpConnect(int serverId)
    {
        if (!Feat.Shops) return BadRequest(ShopsOff);
        if (!OAuthReady) return BadRequest("O \"Conectar com Mercado Pago\" está desligado no VYRON agora.");
        if (!await IsOwner(serverId)) return StatusCode(403, "Só o dono do servidor conecta o Mercado Pago da loja.");
        var state = box.Protect($"{serverId}:{Uid}:{DateTimeOffset.UtcNow.AddMinutes(15).ToUnixTimeSeconds()}:{Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8))}")!;
        var st = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(state)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var url = "https://auth.mercadopago.com/authorization?client_id=" + Uri.EscapeDataString(cfg["MercadoPago:ShopClientId"]!.Trim()) +
                  "&response_type=code&platform_id=mp&state=" + Uri.EscapeDataString(st) + "&redirect_uri=" + Uri.EscapeDataString(MpRedirect());
        return Ok(new { url });
    }

    /// <summary>Volta do Mercado Pago (no navegador; sem o cookie do VYRON — vale o "state" cifrado).</summary>
    [AllowAnonymous, HttpGet("mp/callback"), EnableRateLimiting("webhook")]
    public async Task<IActionResult> MpCallback([FromQuery] string? code, [FromQuery] string? state, [FromQuery] string? error)
    {
        ContentResult Page(bool ok, string text) => new()
        {
            ContentType = "text/html; charset=utf-8", StatusCode = ok ? 200 : 400,
            Content = "<!doctype html><html lang=\"pt-BR\"><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>Mercado Pago — VYRON</title>" +
                      "<body style=\"font-family:system-ui,sans-serif;background:#0a0b0e;color:#e6e9ef;display:flex;min-height:90vh;align-items:center;justify-content:center;text-align:center;padding:16px\">" +
                      "<div><h1>" + (ok ? "✔ Mercado Pago conectado" : "Não deu certo") + "</h1><p>" + System.Net.WebUtility.HtmlEncode(text) + "</p><p><a style=\"color:#7c9cff\" href=\"/app/\">Voltar ao VYRON</a></p></div></body></html>"
        };
        if (!OAuthReady) return Page(false, "O \"Conectar com Mercado Pago\" está desligado no VYRON agora.");
        if (!string.IsNullOrEmpty(error) || string.IsNullOrEmpty(code) || string.IsNullOrEmpty(state)) return Page(false, "A autorização foi cancelada no Mercado Pago.");
        string? plain;
        try { var b64 = state.Replace('-', '+').Replace('_', '/'); b64 += new string('=', (4 - b64.Length % 4) % 4); plain = box.Unprotect(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(b64))); } catch { plain = null; }
        var parts = (plain ?? "").Split(':');
        if (parts.Length != 4 || !int.TryParse(parts[0], out var sid) || !int.TryParse(parts[1], out var uid) || !long.TryParse(parts[2], out var exp) || DateTimeOffset.UtcNow.ToUnixTimeSeconds() > exp)
            return Page(false, "O pedido de conexão venceu. Volte à loja no VYRON e aperte \"Conectar com Mercado Pago\" de novo.");
        if (!await db.Servers.AnyAsync(s => s.Id == sid && s.OwnerUserId == uid)) return Page(false, "Só o dono do servidor conecta o Mercado Pago da loja.");
        var tok = await ShopPay.MpOAuth(http, new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["client_id"] = cfg["MercadoPago:ShopClientId"]!.Trim(), ["client_secret"] = cfg["MercadoPago:ShopClientSecret"]!.Trim(),
            ["code"] = code, ["redirect_uri"] = MpRedirect()
        });
        if (tok == null) return Page(false, "O Mercado Pago não confirmou a autorização. Tente de novo.");
        var s = await db.ShopSettings.FirstOrDefaultAsync(x => x.ServerId == sid);
        if (s == null) { s = new ShopSettings { ServerId = sid }; db.ShopSettings.Add(s); }
        s.MpTokenEnc = box.Protect(tok.Access); s.MpRefreshEnc = box.Protect(tok.Refresh); s.MpExpiresAt = tok.ExpiresAt; s.MpUserId = tok.UserId; s.MpMode = "oauth";
        await db.SaveChangesAsync();
        await audit.Add(sid, uid, "Conectou o Mercado Pago da loja", null, "autorização do Mercado Pago");
        log.LogInformation("Loja do servidor {Server}: Mercado Pago conectado (OAuth)", sid);
        return Page(true, "A loja agora recebe Pix com QR Code e confirmação automática. O dinheiro vai direto para a conta da loja. Dá para desconectar a qualquer momento na loja ou no Mercado Pago.");
    }

    [HttpPost("{serverId:int}/mp/disconnect")]
    public async Task<IActionResult> MpDisconnect(int serverId)
    {
        if (!await IsOwner(serverId)) return StatusCode(403, "Só o dono do servidor desconecta o Mercado Pago da loja.");
        var s = await db.ShopSettings.FirstOrDefaultAsync(x => x.ServerId == serverId); if (s == null) return NotFound();
        s.MpTokenEnc = null; s.MpRefreshEnc = null; s.MpExpiresAt = null; s.MpUserId = null; s.MpMode = "";
        await db.SaveChangesAsync();
        await audit.Add(serverId, Uid, "Desconectou o Mercado Pago da loja");
        return await Get(serverId);
    }

    // ── v7.35: webhook do próprio sistema da loja ─────────────
    /// <summary>Gera (ou troca) o segredo de assinatura. Ele aparece UMA vez — depois fica só cifrado no VYRON.</summary>
    [HttpPost("{serverId:int}/ext/secret"), EnableRateLimiting("write")]
    public async Task<IActionResult> ExtSecret(int serverId)
    {
        if (!Feat.Shops || !Feat.ShopExtWebhook) return BadRequest("O webhook do sistema da loja está desligado no VYRON agora.");
        if (!await IsOwner(serverId)) return StatusCode(403, "Só o dono do servidor vê o segredo do sistema da loja.");
        var s = await db.ShopSettings.FirstOrDefaultAsync(x => x.ServerId == serverId); if (s == null) return NotFound();
        var secret = ShopExt.NewSecret();
        s.ExtSecretEnc = box.Protect(secret); await db.SaveChangesAsync();
        await audit.Add(serverId, Uid, "Gerou um segredo novo para o sistema da loja");
        return Ok(new { secret, paidUrl = PublicBase() + "/api/shop/ext/" + serverId + "/paid" });
    }

    /// <summary>O sistema da loja avisa: "o Pix do ticket foi pago". Só vale com assinatura, hora certa, nonce novo e o valor do ticket.</summary>
    [AllowAnonymous, HttpPost("ext/{serverId:int}/paid"), EnableRateLimiting("webhook"), RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> ExtPaid(int serverId)
    {
        if (!Feat.Shops || !Feat.ShopExtWebhook) return StatusCode(503, new { ok = false, error = "desligado" });
        string body;
        using (var rd = new StreamReader(Request.Body, System.Text.Encoding.UTF8)) body = await rd.ReadToEndAsync();
        var s = await db.ShopSettings.AsNoTracking().FirstOrDefaultAsync(x => x.ServerId == serverId);
        if (s == null || s.ExtUrl.Length == 0 || box.Unprotect(s.ExtSecretEnc) is not string secret) return NotFound(new { ok = false, error = "loja sem sistema configurado" });
        var ts = Request.Headers["X-Vyron-Timestamp"].ToString(); var sig = Request.Headers["X-Vyron-Signature"].ToString();
        if (!ShopExt.TimeOk(ts)) return Unauthorized(new { ok = false, error = "hora fora do limite (5 min)" });
        if (!ShopExt.SameSig(sig, ShopExt.Sign(secret, ts, body))) return Unauthorized(new { ok = false, error = "assinatura inválida" });
        string? reference, nonce; int amount;
        try
        {
            using var doc = JsonDocument.Parse(body); var r = doc.RootElement;
            reference = r.GetProperty("reference").GetString(); nonce = r.GetProperty("nonce").GetString();
            amount = r.GetProperty("amountCents").GetInt32();
        }
        catch { return BadRequest(new { ok = false, error = "corpo inválido (reference, amountCents, nonce)" }); }
        if (ShopExt.TicketOf(reference, serverId) is not int tid) return BadRequest(new { ok = false, error = "reference de outra loja" });
        var t = await db.ShopTickets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == tid && x.ServerId == serverId);
        if (t == null) return NotFound(new { ok = false, error = "ticket não encontrado" });
        if (t.PaidAt != null) return Ok(new { ok = true, alreadyPaid = true });   // aviso repetido: tudo bem (idempotente)
        if (t.Status != "open" || t.PixAt == null) return Conflict(new { ok = false, error = "ticket fechado ou sem Pix pedido" });
        if (amount != t.AmountCents) return Conflict(new { ok = false, error = "valor diferente do ticket" });
        if (!ShopExt.FreshNonce(serverId, nonce ?? "")) return Conflict(new { ok = false, error = "nonce repetido" });
        await ConfirmPaid(t.Id);
        log.LogInformation("Loja {Server}: o sistema da loja confirmou o Pix do ticket {Ticket}", serverId, t.Number);
        return Ok(new { ok = true });
    }

    // ── v7.34: chamada e tela no ticket ───────────────────────
    /// <summary>Cria (uma vez) a sala de voz privada do ticket — só o cliente e a equipe — e manda o app abrir.</summary>
    async Task<IActionResult> TicketCall(int ticketId)
    {
        var t = await db.ShopTickets.FirstOrDefaultAsync(x => x.Id == ticketId); if (t == null) return NotFound();
        if (t.CustomerUserId != Uid && !await Staff(t.ServerId)) return Forbid();
        if (t.Status != "open" || t.ChannelId is not int cid) return BadRequest("Este ticket já foi fechado.");
        if (t.VoiceChannelId is int vc && await db.Channels.AnyAsync(c => c.Id == vc)) return Ok(new { openChannelId = vc, serverId = t.ServerId, existing = true });
        var text = await db.Channels.AsNoTracking().FirstAsync(c => c.Id == cid);
        var pos = (await db.Channels.Where(x => x.ServerId == t.ServerId && x.CategoryId == text.CategoryId).MaxAsync(x => (int?)x.Position) ?? -1) + 1;
        var voice = new Channel { ServerId = t.ServerId, Name = "atendimento-" + t.Number.ToString("0000"), Type = "Voice", IsPrivate = true, CategoryId = text.CategoryId, Position = pos };
        db.Channels.Add(voice); await db.SaveChangesAsync();
        db.ChannelAccesses.Add(new ChannelAccess { ChannelId = voice.Id, UserId = t.CustomerUserId });
        t.VoiceChannelId = voice.Id;
        await db.SaveChangesAsync();
        PermCache.Bump(); await events.ChannelsChanged(t.ServerId);
        await RefreshTicketCard(t);
        var s = await db.ShopSettings.AsNoTracking().FirstAsync(x => x.ServerId == t.ServerId);
        await Post(cid, s.Name, "📞 Sala de atendimento aberta: 🔊 atendimento-" + t.Number.ToString("0000") + " (só você e a equipe). Dá para compartilhar a tela para mostrar o produto funcionando.",
            JsonSerializer.Serialize(new { kind = "ticketcall", @ref = "ticket:" + t.Id, title = "📞 Chamada do ticket", text = "Sala de voz privada: só o cliente e a equipe da loja. Dá para compartilhar a tela para mostrar o produto funcionando.", footer = s.Name, buttons = new[] { Btn("call", "Entrar na chamada", "primary") } }, Json));
        return Ok(new { openChannelId = voice.Id, serverId = t.ServerId });
    }

    async Task DropTicketVoice(ShopTicket t)
    {
        if (t.VoiceChannelId is not int vc) return;
        var v = await db.Channels.FirstOrDefaultAsync(c => c.Id == vc);
        t.VoiceChannelId = null;
        if (v != null)
        {
            await membership.KickFromVoice(t.ServerId, new[] { vc }, null, "a loja (o ticket foi fechado)");
            db.ChannelAccesses.RemoveRange(db.ChannelAccesses.Where(a => a.ChannelId == vc));
            db.Channels.Remove(v);
        }
        await db.SaveChangesAsync();
        if (v != null) { PermCache.Bump(); await events.ChannelsChanged(t.ServerId); }
    }

    // ── v7.34: live de vendas ──────────────────────────────────
    public sealed record LiveBody(int ChannelId, List<int>? ProductIds);

    /// <summary>Começa a live: cartão "🔴 AO VIVO" na vitrine com "Entrar na live" e até 3 botões "Comprar".</summary>
    [HttpPost("{serverId:int}/live"), EnableRateLimiting("write")]
    public async Task<IActionResult> StartLive(int serverId, LiveBody b)
    {
        if (!await Manager(serverId)) return Forbid();
        var s = await db.ShopSettings.FirstOrDefaultAsync(x => x.ServerId == serverId);
        if (s == null || !s.Enabled) return BadRequest("Ligue a loja antes.");
        var vc = await db.Channels.AsNoTracking().FirstOrDefaultAsync(c => c.Id == b.ChannelId && c.ServerId == serverId && c.Type == "Voice" && !c.IsPrivate);
        if (vc == null) return BadRequest("Escolha uma sala de voz aberta do servidor.");
        var ids = (b.ProductIds ?? new()).Distinct().Take(3).ToList();
        var prods = await db.ShopProducts.AsNoTracking().Where(p => p.ServerId == serverId && ids.Contains(p.Id) && p.Active).ToListAsync();
        await EndLiveCard(s);
        var target = s.ShowcaseChannelId ?? await db.Channels.Where(c => c.ServerId == serverId && c.Type == "Text").OrderBy(c => c.Position).Select(c => (int?)c.Id).FirstOrDefaultAsync();
        if (target is not int tc) return BadRequest("Este servidor não tem canal de texto.");
        var buttons = new List<object> { Btn("join", "🔴 Entrar na live", "danger") };
        foreach (var p in prods) buttons.Add(Btn("buy" + p.Id, "Comprar " + (p.Name.Length > 22 ? p.Name[..22] + "…" : p.Name) + " — " + Money(p.PriceCents), "success", disabled: p.Stock == 0));
        var card = JsonSerializer.Serialize(new { kind = "live", @ref = "live:" + serverId, title = "🔴 AO VIVO agora — " + s.Name, text = "A loja está apresentando os produtos ao vivo na sala 🔊 " + vc.Name + ". Entre para ver e tirar dúvidas; compre pelos botões.", footer = s.Name + " • pagamento combinado direto com a loja", buttons }, Json);
        var msg = await Post(tc, s.Name, "🔴 AO VIVO agora na sala " + vc.Name + " — " + string.Join(", ", prods.Select(p => p.Name)), card);
        s.LiveChannelId = vc.Id; s.LiveMessageId = msg.Id; await db.SaveChangesAsync();
        await audit.Add(serverId, Uid, "Começou live de vendas", null, vc.Name);
        return Ok(new { liveChannelId = vc.Id });
    }

    [HttpDelete("{serverId:int}/live")]
    public async Task<IActionResult> StopLive(int serverId)
    {
        if (!await Manager(serverId)) return Forbid();
        var s = await db.ShopSettings.FirstOrDefaultAsync(x => x.ServerId == serverId); if (s == null) return NotFound();
        await EndLiveCard(s);
        s.LiveChannelId = null; s.LiveMessageId = null; await db.SaveChangesAsync();
        return NoContent();
    }

    async Task EndLiveCard(ShopSettings s)
    {
        if (s.LiveMessageId is not long mid) return;
        var m = await db.Messages.FirstOrDefaultAsync(x => x.Id == mid); if (m == null) return;
        var card = JsonSerializer.Serialize(new { kind = "live", @ref = "live:" + s.ServerId, title = "Live encerrada — " + s.Name, text = "A live acabou. Os produtos continuam na vitrine.", footer = s.Name, buttons = Array.Empty<object>() }, Json);
        await UpdateCardMessage(m, "Live encerrada — " + s.Name, card);
    }

    async Task<IActionResult> LiveJoin(int serverId)
    {
        var lc = await db.ShopSettings.AsNoTracking().Where(x => x.ServerId == serverId).Select(x => x.LiveChannelId).FirstOrDefaultAsync();
        if (lc is not int ch || !await db.Channels.AnyAsync(c => c.Id == ch)) return BadRequest("A live já acabou.");
        return Ok(new { openChannelId = ch, serverId });
    }

    // ── v7.34: painel da loja ──────────────────────────────────
    [HttpGet("{serverId:int}/stats")]
    public async Task<IActionResult> Stats(int serverId, [FromQuery] int days = 30)
    {
        if (!await Staff(serverId) && !await Manager(serverId)) return Forbid();
        days = Math.Clamp(days, 1, 365);
        var since = DateTime.UtcNow.AddDays(-days);
        var rows = await db.ShopTickets.AsNoTracking().Where(t => t.ServerId == serverId && t.CreatedAt > since)
            .Select(t => new { t.CreatedAt, t.Sold, t.AmountCents, t.FirstReplyAt, t.ProductName, t.PaidAt, t.Status }).ToListAsync();
        var rv = await db.ShopReviews.AsNoTracking().Where(r => r.ServerId == serverId && r.CreatedAt > since).Select(r => r.Stars).ToListAsync();
        var replies = rows.Where(r => r.FirstReplyAt != null).Select(r => (r.FirstReplyAt!.Value - r.CreatedAt).TotalMinutes).Where(m => m >= 0).ToList();
        var hours = new int[24]; foreach (var r in rows) hours[r.CreatedAt.AddHours(-3).Hour]++;
        int sold = rows.Count(r => r.Sold);
        return Ok(new
        {
            days, tickets = rows.Count, open = rows.Count(r => r.Status == "open"), sold, conversion = rows.Count == 0 ? 0 : Math.Round(100.0 * sold / rows.Count, 1),
            revenue = Money(rows.Where(r => r.Sold).Sum(r => r.AmountCents)), paidPix = rows.Count(r => r.PaidAt != null),
            firstReplyMinutes = replies.Count == 0 ? (double?)null : Math.Round(replies.OrderBy(x => x).ElementAt(replies.Count / 2), 1),   // mediana
            rating = rv.Count == 0 ? (double?)null : Math.Round(rv.Average(), 1), reviews = rv.Count,
            byHour = hours,
            top = rows.GroupBy(r => r.ProductName).Select(g => new { product = g.Key, tickets = g.Count(), sold = g.Count(x => x.Sold) }).OrderByDescending(x => x.sold).ThenByDescending(x => x.tickets).Take(5)
        });
    }

    // ── v7.34: indicação ───────────────────────────────────────
    public const int ReferralPearls = 20, ReferralMonthlyCap = 10;

    /// <summary>Convite de indicação da pessoa para esta loja (permanente). Quem entrar por ele e comprar dá pérolas para quem indicou.</summary>
    [HttpPost("{serverId:int}/referral"), EnableRateLimiting("invite")]
    public async Task<IActionResult> Referral(int serverId)
    {
        if (!await Member(serverId)) return Forbid();
        var s = await db.ShopSettings.AsNoTracking().FirstOrDefaultAsync(x => x.ServerId == serverId);
        if (s == null || !s.Enabled) return BadRequest("Este servidor não tem loja.");
        var code = await db.ServerInvites.AsNoTracking().Where(i => i.ServerId == serverId && i.CreatedByUserId == Uid && i.Code.StartsWith("ind-") && !i.Revoked).Select(i => i.Code).FirstOrDefaultAsync();
        if (code == null)
        {
            do code = "ind-" + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();
            while (await db.ServerInvites.AnyAsync(x => x.Code == code));
            db.ServerInvites.Add(new ServerInvite { ServerId = serverId, Code = code, CreatedByUserId = Uid, ExpiresAt = null, MaxUses = 0 });
            await db.SaveChangesAsync();
        }
        int joined = await db.ShopReferrals.CountAsync(r => r.ServerId == serverId && r.ReferrerUserId == Uid);
        int rewarded = await db.ShopReferrals.CountAsync(r => r.ServerId == serverId && r.ReferrerUserId == Uid && r.RewardedAt != null);
        return Ok(new { code, joined, rewarded, pearls = ReferralPearls });
    }

    /// <summary>Primeira compra de quem foi indicado nesta loja → pérolas para quem indicou (até 10 por mês).</summary>
    async Task RewardReferral(ShopTicket t)
    {
        var r = await db.ShopReferrals.FirstOrDefaultAsync(x => x.ServerId == t.ServerId && x.ReferredUserId == t.CustomerUserId && x.RewardedAt == null);
        if (r == null || r.ReferrerUserId == t.CustomerUserId) return;
        var month = DateTime.UtcNow.AddDays(-30);
        if (await db.ShopReferrals.CountAsync(x => x.ReferrerUserId == r.ReferrerUserId && x.RewardedAt > month) >= ReferralMonthlyCap) return;
        r.RewardedAt = DateTime.UtcNow; await db.SaveChangesAsync();
        try { await (HttpContext?.RequestServices ?? sp).GetRequiredService<Pearls>().Add(r.ReferrerUserId, ReferralPearls, "Indicação: compra na loja " + (await ServerName(t.ServerId)), "ind:" + t.Id); } catch { }
        await hub.Clients.User(r.ReferrerUserId.ToString()).SendAsync("ShopReferralReward", new { pearls = ReferralPearls, server = await ServerName(t.ServerId) });
    }

    // ── v7.33: avise-me ────────────────────────────────────────
    async Task<IActionResult> Watch(int serverId, int productId)
    {
        var p = await db.ShopProducts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == productId && x.ServerId == serverId); if (p == null) return NotFound();
        var w = await db.ShopWatches.FirstOrDefaultAsync(x => x.ProductId == productId && x.UserId == Uid);
        if (w != null) { db.ShopWatches.Remove(w); await db.SaveChangesAsync(); return Ok(new { watching = false }); }
        if (await db.ShopWatches.CountAsync(x => x.UserId == Uid) >= 100) return BadRequest("Você já acompanha 100 produtos.");
        db.ShopWatches.Add(new ShopWatch { ProductId = productId, ServerId = serverId, UserId = Uid, PriceCents = p.PriceCents });
        try { await db.SaveChangesAsync(); } catch (DbUpdateException) { }
        return Ok(new { watching = true });
    }

    async Task<IActionResult> TicketClose(int ticketId)
    {
        var t = await db.ShopTickets.FirstOrDefaultAsync(x => x.Id == ticketId); if (t == null) return NotFound();
        if (t.CustomerUserId != Uid && !await Staff(t.ServerId)) return Forbid();
        if (t.Status == "closed") return Ok(new { });
        // transcrição: a conversa inteira do ticket (até 2000 mensagens), sem anexos (só o nome do arquivo)
        if (t.ChannelId is int cid)
        {
            var msgs = await db.Messages.AsNoTracking().Where(x => x.ChannelId == cid).OrderBy(x => x.Id).Take(2000).ToListAsync();
            var names = await Names(msgs.Where(x => x.WebhookId == null).Select(x => x.UserId));
            var mids = msgs.Select(x => x.Id).ToList();
            var atts = (await db.Attachments.AsNoTracking().Where(a => a.Scope == "c" && mids.Contains(a.MessageId)).Select(a => new { a.MessageId, a.OriginalName }).ToListAsync())
                .GroupBy(a => a.MessageId).ToDictionary(g => g.Key, g => g.First().OriginalName);
            t.Transcript = JsonSerializer.Serialize(msgs.Select(x => new
            {
                at = x.CreatedAt, user = x.WebhookId != null ? (x.BotName ?? "Loja") : names.GetValueOrDefault(x.UserId, "alguém"),
                text = x.CardJson != null ? CardText(x.CardJson) : x.Content, file = atts.GetValueOrDefault(x.Id)
            }), Json);
            var ch = await db.Channels.FirstOrDefaultAsync(c => c.Id == cid);
            t.ChannelId = null;
            if (ch != null)
            {
                await membership.KickFromVoice(t.ServerId, new[] { cid }, null, "a loja (o ticket foi fechado)");
                db.ChannelAccesses.RemoveRange(db.ChannelAccesses.Where(a => a.ChannelId == cid));
                db.ChannelReadStates.RemoveRange(db.ChannelReadStates.Where(a => a.ChannelId == cid));
                db.Channels.Remove(ch);
            }
            t.Status = "closed"; t.ClosedAt = DateTime.UtcNow; t.ClosedByUserId = Uid;
            await db.SaveChangesAsync();
            if (ch != null) { await membership.DeleteChannelContent(new[] { cid }); PermCache.Bump(); await events.ChannelsChanged(t.ServerId); }
            await DropTicketVoice(t);   // v7.34
        }
        else { t.Status = "closed"; t.ClosedAt = DateTime.UtcNow; t.ClosedByUserId = Uid; await db.SaveChangesAsync(); }
        await audit.Add(t.ServerId, Uid, "Fechou ticket", t.CustomerUserId, "nº " + t.Number.ToString("0000") + (t.Sold ? " (vendido)" : ""));
        var serverName = await ServerName(t.ServerId);
        await hub.Clients.User(t.CustomerUserId.ToString()).SendAsync("ShopTicketClosed", new { ticketId = t.Id, serverId = t.ServerId, serverName, number = t.Number, sold = t.Sold, product = t.ProductName });
        return Ok(new { closed = true });
    }

    static string CardText(string cardJson)
    {
        try
        {
            using var d = JsonDocument.Parse(cardJson); var r = d.RootElement;
            string S(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            return (S("title") + "\n" + S("text")).Trim();
        }
        catch { return ""; }
    }

    // ── tickets da equipe e "Minhas compras" ───────────────────
    [HttpGet("{serverId:int}/tickets")]
    public async Task<IActionResult> Tickets(int serverId, [FromQuery] string status = "open")
    {
        if (!await Staff(serverId)) return Forbid();
        var q = db.ShopTickets.AsNoTracking().Where(t => t.ServerId == serverId);
        q = status == "closed" ? q.Where(t => t.Status == "closed") : q.Where(t => t.Status == "open");
        var rows = await q.OrderByDescending(t => t.Id).Take(100).ToListAsync();
        var names = await Names(rows.Select(t => t.CustomerUserId));
        return Ok(rows.Select(t => new { t.Id, t.Number, t.ProductName, Amount = Money(t.AmountCents), t.Status, t.Sold, t.CreatedAt, t.ClosedAt, t.ChannelId, customer = names.GetValueOrDefault(t.CustomerUserId, "?") }));
    }

    [HttpGet("me/purchases")]
    public async Task<IActionResult> MyPurchases()
    {
        var rows = await db.ShopTickets.AsNoTracking().Where(t => t.CustomerUserId == Uid).OrderByDescending(t => t.Id).Take(200).ToListAsync();
        var sids = rows.Select(t => t.ServerId).Distinct().ToList();
        var servers = await db.Servers.AsNoTracking().Where(s => sids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => new { s.Name, s.IconUrl });
        var shops = await db.ShopSettings.AsNoTracking().Where(s => sids.Contains(s.ServerId)).ToDictionaryAsync(s => s.ServerId, s => s.Name);
        var tids = rows.Select(t => t.Id).ToList();
        var reviews = await db.ShopReviews.AsNoTracking().Where(r => tids.Contains(r.TicketId)).ToDictionaryAsync(r => r.TicketId, r => new { r.Stars, r.Comment });
        return Ok(rows.Select(t => new
        {
            t.Id, t.ServerId, t.Number, t.ProductName, Amount = t.AmountCents > 0 ? Money(t.AmountCents) : "", t.Status, t.Sold, t.CreatedAt, t.SoldAt, t.ClosedAt, t.ChannelId,
            server = servers.TryGetValue(t.ServerId, out var sv) ? sv.Name : "(servidor excluído)", serverIcon = sv?.IconUrl ?? "",
            shop = shops.GetValueOrDefault(t.ServerId, ""), review = reviews.GetValueOrDefault(t.Id), canReview = t.Sold && !reviews.ContainsKey(t.Id) && servers.ContainsKey(t.ServerId),
            hasTranscript = t.Transcript.Length > 0,
            delivered = t.DeliveredEnc != null, paid = t.PaidAt != null   // v7.33: "Ver entrega" em Minhas compras
        }));
    }

    [HttpGet("tickets/{id:int}/transcript")]
    public async Task<IActionResult> Transcript(int id)
    {
        var t = await db.ShopTickets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id); if (t == null) return NotFound();
        if (t.CustomerUserId != Uid && !await Staff(t.ServerId)) return Forbid();
        return Content(t.Transcript.Length > 0 ? t.Transcript : "[]", "application/json");
    }

    public sealed record ReviewBody(int Stars, string? Comment);

    [HttpPost("tickets/{id:int}/review"), EnableRateLimiting("write")]
    public async Task<IActionResult> Review(int id, ReviewBody b)
    {
        var t = await db.ShopTickets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id); if (t == null) return NotFound();
        if (t.CustomerUserId != Uid) return Forbid();
        if (!t.Sold) return BadRequest("Só dá para avaliar uma compra marcada como vendida pela loja.");
        if (b.Stars is < 1 or > 5) return BadRequest("Escolha de 1 a 5 estrelas.");
        if (await db.ShopReviews.AnyAsync(r => r.TicketId == id)) return Conflict("Você já avaliou esta compra.");
        var comment = Clip(b.Comment, 1000);
        var fr = await this.Filter().Check(comment, t.ServerId); if (fr.Blocked) return BadRequest(fr.BlockMessage);
        var r = new ShopReview { ServerId = t.ServerId, TicketId = id, CustomerUserId = Uid, ProductId = t.ProductId, Stars = b.Stars, Comment = fr.Text };
        db.ShopReviews.Add(r);
        try { await db.SaveChangesAsync(); } catch (DbUpdateException) { return Conflict("Você já avaliou esta compra."); }
        var s = await db.ShopSettings.AsNoTracking().FirstOrDefaultAsync(x => x.ServerId == t.ServerId);
        if (s?.ReviewsChannelId is int rc && await db.Channels.AnyAsync(c => c.Id == rc))
        {
            var who = (await Names(new[] { Uid })).GetValueOrDefault(Uid, "cliente");
            var (content, card) = ReviewCard(r, who, t.ProductName);
            var msg = await Post(rc, s.Name, content, card);
            r.MessageId = msg.Id; await db.SaveChangesAsync();
        }
        await RefreshAllCards(t.ServerId);   // v7.32: a nota da loja aparece nos cartões
        return Ok(new { r.Id });
    }

    // ── v7.31 item 17: kit legal (opcional) ─────────────────────
    /// <summary>Modelo de termos de venda (o dono edita). Não é aconselhamento jurídico.</summary>
    public static string LegalTemplate(string shop) =>
$@"TERMOS DE VENDA — {shop}

1. Quem vende
Esta loja é de responsabilidade do dono do servidor ""{shop}"" no VYRON. O VYRON é só a plataforma de conversa: não vende, não cobra, não recebe pagamentos e não entrega os produtos desta loja.

2. Como funciona a compra
O pedido é feito pelo botão ""Comprar"", que abre um ticket privado com a equipe da loja. Preço, forma de pagamento e prazo de entrega são combinados no ticket. Não pague fora do ticket nem para quem não for da equipe da loja.

3. Direito de arrependimento (Código de Defesa do Consumidor, art. 49)
Em compras feitas pela internet, você pode desistir em até 7 (sete) dias corridos a contar da compra ou do recebimento do produto/serviço, com devolução integral dos valores pagos. Para desistir, peça no próprio ticket ou fale com a equipe da loja.

4. Produtos digitais
Chaves, contas, arquivos e serviços digitais são entregues pelo ticket. Guarde o que receber: a conversa do ticket fica salva em ""Minhas compras"".

5. Trocas, defeitos e suporte
Problemas com o produto devem ser informados no ticket. A loja responde no horário de atendimento informado na vitrine.

6. Privacidade (Lei Geral de Proteção de Dados — LGPD)
A loja usa os dados que você informar no ticket (nome, contato e dados de entrega, quando houver) só para concluir a compra e cumprir obrigações legais. Você pode pedir acesso, correção ou exclusão desses dados à equipe da loja a qualquer momento.

7. Proibições
É proibido vender produtos ilegais, pirateados, contas roubadas ou qualquer item que viole os Termos de Uso do VYRON. Denúncias podem levar ao fechamento da loja.

Última atualização: {DateTime.UtcNow.AddHours(-3):dd/MM/yyyy}";
}
