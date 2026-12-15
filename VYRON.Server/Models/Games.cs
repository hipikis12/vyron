namespace Vyron.Server.Models;

// v7.43 — jogos do VYRON (jogos de navegador hospedados em outra VPS, abertos dentro do app numa janela isolada)

/// <summary>Jogo cadastrado no painel. A chave do servidor do jogo fica só como hash (SHA-256).</summary>
public class GameApp
{
    public int Id { get; set; }
    public string Slug { get; set; } = "";          // endereço curto (a-z, 0-9, -)
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string IconUrl { get; set; } = "";
    public string Url { get; set; } = "";           // https://jogos.exemplo.com/caminho (a origem entra na CSP)
    public bool Enabled { get; set; }
    public string KeyHash { get; set; } = "";       // hash da chave do servidor do jogo
    public string KeyHint { get; set; } = "";       // 6 primeiros caracteres (para reconhecer qual chave é)
    public bool CanRoom { get; set; } = true;       // ver quem está na sala de voz
    public bool CanEarn { get; set; }               // dar pérolas
    public bool CanSpend { get; set; }              // cobrar pérolas
    public int EarnPerUserDay { get; set; } = 50;   // máximo de pérolas que o jogo pode dar por pessoa por dia
    public int SpendMaxPerTx { get; set; } = 100;   // maior cobrança de uma vez
    public int DefaultAllowance { get; set; } = 200; // sugestão de "pode gastar sem perguntar até X por dia"
    public int Position { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Id da pessoa PARA AQUELE JOGO (o jogo nunca vê o id real da conta).</summary>
public class GamePlayer
{
    public long Id { get; set; }
    public int GameId { get; set; }
    public int UserId { get; set; }
    public string Pid { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime LastAt { get; set; } = DateTime.UtcNow;
}

/// <summary>"Este jogo pode gastar até X pérolas por dia sem me perguntar" (0 = sempre perguntar).</summary>
public class GameAllowance
{
    public long Id { get; set; }
    public int GameId { get; set; }
    public int UserId { get; set; }
    public int PerDay { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Cada pérola que um jogo deu ou cobrou. Ref = código do jogo (o mesmo Ref duas vezes não cobra/paga duas vezes).</summary>
public class GameTx
{
    public long Id { get; set; }
    public int GameId { get; set; }
    public int UserId { get; set; }
    public string Kind { get; set; } = "spend";     // spend | earn
    public int Amount { get; set; }
    public string Ref { get; set; } = "";
    public string Reason { get; set; } = "";
    public string Day { get; set; } = "";           // dia de Brasília (limites diários)
    public DateTime At { get; set; } = DateTime.UtcNow;
}

/// <summary>Cobrança acima da autorização: espera a pessoa confirmar na tela do VYRON (vale 10 min).</summary>
public class GameSpendRequest
{
    public long Id { get; set; }
    public string Code { get; set; } = "";          // aleatório (o jogo e a página usam este)
    public int GameId { get; set; }
    public int UserId { get; set; }
    public int Amount { get; set; }
    public string Ref { get; set; } = "";
    public string Reason { get; set; } = "";
    public string Status { get; set; } = "pending"; // pending | approved | declined | expired | failed
    public long? TxId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? DecidedAt { get; set; }
}
