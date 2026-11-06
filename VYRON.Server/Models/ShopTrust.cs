namespace Vyron.Server.Models;

// v7.32 — Lojas, fase 2 (confiança): selo de loja verificada, golpistas confirmados pela equipe do VYRON e disputas com a conversa
// congelada como prova.

/// <summary>Pedido de selo "Loja verificada". CNPJ fica guardado (dado público de empresa); CPF só mascarado + HMAC (para ligar
/// a reputação ao dono, sem guardar o número).</summary>
public class ShopVerification
{
    public int Id { get; set; }
    public int ServerId { get; set; }
    public int OwnerUserId { get; set; }
    /// <summary>cpf | cnpj</summary>
    public string DocType { get; set; } = "";
    /// <summary>CNPJ completo; CPF mascarado (***.***.789-01).</summary>
    public string DocShown { get; set; } = "";
    /// <summary>HMAC-SHA256 do número (só dígitos) com a chave do servidor — o mesmo documento em outra conta é reconhecido.</summary>
    public string DocHash { get; set; } = "";
    public string LegalName { get; set; } = "";
    public string Contact { get; set; } = "";
    /// <summary>pending | approved | rejected</summary>
    public string Status { get; set; } = "pending";
    public string Note { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReviewedAt { get; set; }
    public int? ReviewedByUserId { get; set; }
}

/// <summary>Conta marcada como golpista pela equipe do VYRON (depois de denúncia/disputa conferida).</summary>
public class ScamFlag
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string Reason { get; set; } = "";
    public int ByUserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public bool Active { get; set; } = true;
}

/// <summary>Disputa aberta num ticket: a conversa daquele momento fica congelada como prova para a equipe do VYRON.</summary>
public class ShopDispute
{
    public int Id { get; set; }
    public int ServerId { get; set; }
    public int TicketId { get; set; }
    public int OpenedByUserId { get; set; }
    public string Reason { get; set; } = "";
    public string Transcript { get; set; } = "";
    /// <summary>open | resolved</summary>
    public string Status { get; set; } = "open";
    public string Resolution { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ResolvedAt { get; set; }
    public int? ResolvedByUserId { get; set; }
}
