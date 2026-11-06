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
