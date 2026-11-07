namespace Vyron.Server.Models;

// v7.31 — Lojas nos servidores (fase 1): vitrine com cartões e botões, ticket privado, avaliações, "Minhas compras" e o kit legal
// opcional. O VYRON NÃO intermedeia o dinheiro: a loja combina e recebe do jeito dela.

/// <summary>Configuração da loja de um servidor (uma por servidor). Desligada = o servidor funciona como sempre.</summary>
public class ShopSettings
{
    public int Id { get; set; }
    public int ServerId { get; set; }
    public bool Enabled { get; set; }
    public string Name { get; set; } = "";
    public string About { get; set; } = "";
    /// <summary>Horário de atendimento (texto livre, ex.: "seg a sex, 9h–18h").</summary>
    public string Hours { get; set; } = "";
    /// <summary>Aberta agora (o dono liga/desliga). Fechada: a vitrine aparece, mas os tickets avisam que a resposta demora.</summary>
    public bool IsOpen { get; set; } = true;
    public int? ShowcaseChannelId { get; set; }
    public int? ReviewsChannelId { get; set; }
    /// <summary>Categoria onde os canais de ticket são criados.</summary>
    public int? TicketCategoryId { get; set; }
    /// <summary>Item 17 (opcional): termos de venda com direito de arrependimento (CDC art. 49) e privacidade (LGPD).</summary>
    public bool LegalEnabled { get; set; }
    public string LegalText { get; set; } = "";
    public int NextTicket { get; set; } = 1;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    // v7.33: pagamento da PRÓPRIA loja (o dinheiro vai direto para ela; o VYRON não toca)
    /// <summary>Chave Pix da loja (o comprador recebe o "copia e cola" com o valor; a equipe confirma o pagamento).</summary>
    public string PixKey { get; set; } = "";
    public string PixName { get; set; } = "";
    public string PixCity { get; set; } = "";
    /// <summary>Access Token do Mercado Pago DA LOJA (cifrado com Data/secrets.key): Pix com QR Code e confirmação automática.</summary>
    public string? MpTokenEnc { get; set; }
    // v7.34 (fase 4)
    /// <summary>Atendimento automático (perguntas frequentes; com IA quando o VYRON tem a chave) quando a loja está fechada ou demora.</summary>
    public bool AssistantEnabled { get; set; }
    /// <summary>Perguntas frequentes no formato "P: ..." / "R: ...".</summary>
    public string FaqText { get; set; } = "";
    /// <summary>Vitrine pública na web (/loja/?s=N), aberta para buscadores, com convite permanente para entrar.</summary>
    public bool PublicPage { get; set; }
    public string PublicInvite { get; set; } = "";
    /// <summary>Live de vendas em andamento: sala de voz e o cartão "AO VIVO".</summary>
    public int? LiveChannelId { get; set; }
    public long? LiveMessageId { get; set; }
    // v7.35: "Conectar com Mercado Pago" (autorização da loja — token do VYRON, revogável pela loja, renovado sozinho)
    /// <summary>"" = token colado (antigo, v7.33), "oauth" = conectado pela autorização do Mercado Pago.</summary>
    public string MpMode { get; set; } = "";
    public string? MpRefreshEnc { get; set; }
    public DateTime? MpExpiresAt { get; set; }
    public long? MpUserId { get; set; }
    // v7.35: webhook do próprio sistema da loja (as chaves do Mercado Pago ficam só com a loja)
    public string ExtUrl { get; set; } = "";
    public string? ExtSecretEnc { get; set; }
}

public class ShopProduct
{
    public int Id { get; set; }
    public int ServerId { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>Preço em centavos (só exibição: o VYRON não cobra).</summary>
    public int PriceCents { get; set; }
    public string ImageUrl { get; set; } = "";
    /// <summary>Estoque (null = sem controle). 0 = esgotado (o botão vira "Esgotado").</summary>
    public int? Stock { get; set; }
    public bool Active { get; set; } = true;
    public int Position { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    // v7.33: entrega automática quando a venda é confirmada (pagamento aprovado ou "Marcar como vendido")
    /// <summary>O que é entregue (chave, link, instruções) — cifrado. Modo "each": uma linha por venda (lista de chaves).</summary>
    public string? DeliveryEnc { get; set; }
    /// <summary>same = o mesmo texto para todos | each = uma linha por venda</summary>
    public string DeliveryMode { get; set; } = "same";
    /// <summary>Cargo dado automaticamente ao comprador (só cargos sem permissões, ex.: "Cliente").</summary>
    public int? DeliveryRoleId { get; set; }
    /// <summary>v7.34: só vende para quem conectou a Steam (a equipe vê o perfil Steam no ticket).</summary>
    public bool RequireSteam { get; set; }
}

public class ShopTicket
{
    public int Id { get; set; }
    public int ServerId { get; set; }
    public int Number { get; set; }
    public int? ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public int AmountCents { get; set; }
    public int CustomerUserId { get; set; }
    /// <summary>Canal privado do ticket (null depois de fechado — a conversa fica guardada em Transcript).</summary>
    public int? ChannelId { get; set; }
    /// <summary>open | closed</summary>
    public string Status { get; set; } = "open";
    public bool Sold { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? SoldAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public int? ClosedByUserId { get; set; }
    /// <summary>Cópia da conversa ao fechar (JSON: [{at, user, text}]).</summary>
    public string Transcript { get; set; } = "";
    /// <summary>v7.32: o aviso "pague só pelo combinado aqui" já foi dado neste ticket.</summary>
    public bool Warned { get; set; }
    /// <summary>v7.32: há disputa aberta (a conversa foi congelada para a equipe do VYRON).</summary>
    public bool Disputed { get; set; }
    // v7.33: pagamento e entrega
    public long? MpPaymentId { get; set; }
    public DateTime? PixAt { get; set; }
    public DateTime? PaidAt { get; set; }
    public DateTime? DeliveredAt { get; set; }
    /// <summary>O que foi entregue (cifrado) — o comprador vê de novo em "Minhas compras".</summary>
    public string? DeliveredEnc { get; set; }
    public DateTime? DeliverySeenAt { get; set; }
    // v7.34
    public DateTime? FirstReplyAt { get; set; }
    public int? VoiceChannelId { get; set; }
    public int AssistantReplies { get; set; }
    public DateTime? LastAssistantAt { get; set; }
}

/// <summary>v7.34: indicação — quem entrou no servidor pelo convite de indicação de um cliente.</summary>
public class ShopReferral
{
    public int Id { get; set; }
    public int ServerId { get; set; }
    public int ReferrerUserId { get; set; }
    public int ReferredUserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? RewardedAt { get; set; }
}

/// <summary>v7.33: "Avise-me" — a pessoa quer saber quando o produto voltar ao estoque ou baixar de preço.</summary>
public class ShopWatch
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public int ServerId { get; set; }
    public int UserId { get; set; }
    public int PriceCents { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class ShopReview
{
    public int Id { get; set; }
    public int ServerId { get; set; }
    public int TicketId { get; set; }
    public int CustomerUserId { get; set; }
    public int? ProductId { get; set; }
    public int Stars { get; set; }
    public string Comment { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public long? MessageId { get; set; }
}
