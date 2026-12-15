using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Models;

namespace Vyron.Server.Services;

/// <summary>
/// v7.04 — Itens do tema Mergulho Cósmico: o que fica com a pessoa e todo mundo vê (moldura no avatar, banner do perfil,
/// efeito no nome, mascote, selo, entrada na sala de voz e bolha do chat).
/// O catálogo fica no código (o desenho de cada item está em wwwroot/shared/items.js, igual no app para Windows).
/// Itens únicos (1 de 1) não se compram: o admin entrega (prêmio de evento/torneio) e cada um tem a sua história.
/// </summary>
public static class ItemCatalog
{
    public static readonly string[] Slots = { "frame", "banner", "name", "pet", "badge", "entry", "bubble" };
    public static readonly Dictionary<string, string> SlotNames = new()
    {
        ["frame"] = "Moldura", ["banner"] = "Banner", ["name"] = "Efeito no nome", ["pet"] = "Mascote",
        ["badge"] = "Selo", ["entry"] = "Entrada na cápsula", ["bubble"] = "Bolha de chat"
    };

    /// <param name="Price">pérolas (0 = não está à venda)</param>
    /// <param name="MaxCopies">0 = sem limite; 1 = item único (1 de 1); 2+ = edição limitada numerada (v7.07: à venda na loja)</param>
    /// <param name="Tag">v7.07: de onde vem (região do Brasil ou "Mergulho Cósmico")</param>
    public sealed record Item(string Id, string Slot, string Name, string Rarity, int Price, string Desc, bool Shop = true, int MaxCopies = 0, string Tag = "")
    {
        public bool Unique => MaxCopies == 1;
        /// <summary>v7.07: edição limitada vendida na loja (numerada, acaba quando vender todas).</summary>
        public bool Limited => MaxCopies > 1;
    }

    public static readonly Item[] All =
    {
        // molduras (em volta do avatar)
        new("frame.escotilha", "frame", "Escotilha", "comum", 120, "O aro de metal de uma escotilha de submarino."),
        new("frame.bolhas", "frame", "Bolhas Subindo", "raro", 250, "Bolhas que sobem em volta do seu avatar."),
        new("frame.saturno", "frame", "Anel de Saturno", "epico", 600, "Um anel de planeta cruzando o avatar."),
        new("frame.aguaviva", "frame", "Capacete de Água-viva", "lendario", 1200, "Um capacete de água-viva com tentáculos brilhando."),
        new("frame.tritao", "frame", "Coroa de Tritão Estelar", "unico", 0, "Só existe uma. Prêmio do Torneio da Fossa.", Shop: false, MaxCopies: 1),
        // banners (topo do perfil)
        new("banner.cardume", "banner", "Cardume Estelar", "raro", 300, "Peixes que parecem estrelas."),
        new("banner.aurora", "banner", "Aurora Abissal", "raro", 300, "Uma aurora debaixo d'água."),
        new("banner.marianas", "banner", "Fossa das Marianas", "epico", 600, "A parte mais funda do oceano, com uma água-viva brilhando."),
        // efeito no nome
        new("name.coral", "name", "Coral", "raro", 250, "Nome na cor do coral."),
        new("name.mare", "name", "Maré", "raro", 350, "Nome com as cores do mar indo e voltando."),
        new("name.bioluz", "name", "Bioluz", "epico", 500, "Nome brilhando como bicho do fundo do mar."),
        // mascotes (flutuam ao lado do avatar)
        new("pet.lanterna", "pet", "Peixe-Lanterna", "raro", 400, "Ilumina o caminho."),
        new("pet.baleia", "pet", "Baleia-Estrela", "epico", 800, "Solta estrelas pelo respiro."),
        new("pet.polvo", "pet", "Polvinho Astronauta", "lendario", 1500, "Um polvo de capacete que te acompanha."),
        // selos (ao lado do nome)
        new("badge.mergulhador", "badge", "Mergulhador", "comum", 100, "Para quem gosta de ir fundo."),
        new("badge.cosmonauta", "badge", "Cosmonauta", "epico", 600, "Para quem vive entre as estrelas."),
        new("badge.fundador", "badge", "Fundador", "lendario", 0, "Para quem chegou primeiro. Dado pela equipe do VYRON.", Shop: false),
        new("badge.campeao", "badge", "Campeão do Torneio", "lendario", 0, "Ganhou um torneio do VYRON.", Shop: false),
        // entrada na sala de voz
        new("entry.splash", "entry", "Splash", "raro", 300, "Bolhas estourando quando você entra na cápsula."),
        new("entry.foguete", "entry", "Foguete", "epico", 600, "Você chega na cápsula como um foguete."),
        // bolha de chat
        new("bubble.aquario", "bubble", "Vidro de Aquário", "raro", 300, "Suas mensagens num vidro de aquário."),
        new("bubble.nebulosa", "bubble", "Nebulosa", "epico", 500, "Suas mensagens com um fundo de nebulosa."),

        // ── v7.07: Brasil — itens regionais (Norte, Nordeste, Centro-Oeste, Sudeste e Sul) e mascotes do tema ──
        // molduras
        new("frame.vitoriaregia", "frame", "Vitória-régia", "epico", 1400, "A folha gigante dos rios da Amazônia, com a flor abrindo ao lado.", Tag: "Norte"),
        new("frame.fitinhas", "frame", "Fitinhas do Bonfim", "raro", 650, "As fitinhas coloridas da Bahia amarradas em volta do avatar. Faça três pedidos.", Tag: "Nordeste"),
        new("frame.renda", "frame", "Renda de Bilro", "raro", 700, "A renda feita à mão das rendeiras do Ceará.", Tag: "Nordeste"),
        new("frame.ipe", "frame", "Ipê-amarelo", "raro", 600, "As flores do ipê que pintam o cerrado de amarelo.", Tag: "Centro-Oeste"),
        new("frame.carnaval", "frame", "Confete de Carnaval", "lendario", 2400, "Confete e serpentina do Carnaval. Edição limitada e numerada: só na loja.", MaxCopies: 300, Tag: "Brasil"),
        new("frame.cuia", "frame", "Cuia de Chimarrão", "raro", 650, "A cuia e a bomba do chimarrão, bah!", Tag: "Sul"),
        // banners
        new("banner.encontro", "banner", "Encontro das Águas", "epico", 900, "O Rio Negro e o Solimões lado a lado sem se misturar, em Manaus.", Tag: "Norte"),
        new("banner.lencois", "banner", "Lençóis Maranhenses", "epico", 900, "Dunas brancas com lagoas azuis no meio.", Tag: "Nordeste"),
        new("banner.paodeacucar", "banner", "Pão de Açúcar", "raro", 700, "O bondinho no entardecer do Rio de Janeiro.", Tag: "Sudeste"),
        new("banner.pantanal", "banner", "Pantanal", "raro", 700, "O pôr do sol no Pantanal com tuiuiús voando.", Tag: "Centro-Oeste"),
        new("banner.noronha", "banner", "Fernando de Noronha", "lendario", 2600, "O Morro Dois Irmãos e o mar mais azul do Brasil. Edição limitada e numerada: só na loja.", MaxCopies: 200, Tag: "Nordeste"),
        new("banner.parintins", "banner", "Festival de Parintins", "lendario", 2800, "A arena do boi-bumbá, metade vermelha e metade azul. Edição limitada e numerada: só na loja.", MaxCopies: 150, Tag: "Norte"),
        new("banner.araucarias", "banner", "Mata de Araucárias", "raro", 700, "Os pinheiros-do-paraná na serra gelada do Sul.", Tag: "Sul"),
        // efeitos no nome
        new("name.canarinho", "name", "Canarinho", "raro", 500, "Verde e amarelo, como a camisa da Seleção.", Tag: "Brasil"),
        new("name.frevo", "name", "Frevo", "epico", 800, "As cores da sombrinha do frevo girando no seu nome.", Tag: "Nordeste"),
        new("name.boto", "name", "Rio Negro", "epico", 750, "Nome com o brilho rosado do boto no rio escuro.", Tag: "Norte"),
        // mascotes (Brasil e do tema)
        new("pet.boto", "pet", "Boto-cor-de-rosa", "epico", 1200, "O boto dos rios da Amazônia, que dizem virar gente nas festas.", Tag: "Norte"),
        new("pet.tartaruga", "pet", "Tartaruga-marinha", "raro", 700, "A tartaruga que volta para a praia onde nasceu.", Tag: "Nordeste"),
        new("pet.peixeboi", "pet", "Peixe-boi", "epico", 1100, "O gigante calmo dos rios e do litoral.", Tag: "Norte"),
        new("pet.capivara", "pet", "Capivara Zen", "raro", 650, "Nada tira a paz dela. Nem um jogo perdido.", Tag: "Brasil"),
        new("pet.tucano", "pet", "Tucano", "raro", 700, "Bico colorido e cara de quem sabe das coisas.", Tag: "Centro-Oeste"),
        new("pet.arara", "pet", "Arara-azul", "lendario", 2600, "A arara-azul do Pantanal. Edição limitada e numerada: só na loja.", MaxCopies: 250, Tag: "Centro-Oeste"),
        new("pet.mico", "pet", "Mico-leão-dourado", "lendario", 3200, "O mico da Mata Atlântica, juba de fogo. Edição limitada e numerada: só na loja.", MaxCopies: 100, Tag: "Sudeste"),
        new("pet.vyzinho", "pet", "Vyzinho Mergulhador", "epico", 1300, "O mascote do VYRON: meio astronauta, meio mergulhador, sempre de capacete.", Tag: "Mergulho Cósmico"),
        new("pet.cavalomarinho", "pet", "Cavalo-marinho Estelar", "epico", 1000, "Um cavalo-marinho com estrelas na crina.", Tag: "Mergulho Cósmico"),
        // selos (gírias de cada região)
        new("badge.arretado", "badge", "Arretado", "comum", 200, "Do Nordeste: quem é bom demais.", Tag: "Nordeste"),
        new("badge.egua", "badge", "Égua!", "comum", 200, "Do Norte: pra tudo, do susto à alegria.", Tag: "Norte"),
        new("badge.bah", "badge", "Bah, tchê", "comum", 200, "Do Sul: o jeito gaúcho de concordar (ou não).", Tag: "Sul"),
        new("badge.uai", "badge", "Uai, sô", "comum", 200, "Do Sudeste: mineirice pura.", Tag: "Sudeste"),
        new("badge.pequi", "badge", "Pequi", "comum", 200, "Do Centro-Oeste: ama ou odeia, não tem meio-termo.", Tag: "Centro-Oeste"),
        // entrada na sala de voz
        new("entry.fogos", "entry", "Réveillon", "epico", 900, "Fogos de fim de ano quando você chega na cápsula.", Tag: "Sudeste"),
        new("entry.bandeirinhas", "entry", "Arraiá", "raro", 600, "Bandeirinhas de São João descendo quando você chega.", Tag: "Nordeste"),
        // bolhas de chat
        new("bubble.chita", "bubble", "Chita Florida", "raro", 600, "O tecido florido das festas juninas.", Tag: "Nordeste"),
        new("bubble.azulejo", "bubble", "Azulejo de São Luís", "epico", 800, "Os azulejos portugueses do centro histórico de São Luís.", Tag: "Nordeste"),
        new("bubble.marajoara", "bubble", "Marajoara", "epico", 800, "Os traços da cerâmica da Ilha de Marajó.", Tag: "Norte"),
    };

    public static readonly Dictionary<string, Item> ById = All.ToDictionary(i => i.Id);
    /// <summary>v7.07: compras (e presentes) de edição limitada uma de cada vez — o número não repete e não passa do total.</summary>
    public static readonly SemaphoreSlim LimitedGate = new(1, 1);
    public static Item? Get(string? id) => id != null && ById.TryGetValue(id, out var i) ? i : null;
    /// <summary>v7.12: o item com as regras da loja do painel (preço, à venda, promoção). Use este para vender.</summary>
    public static Item? Sale(string? id) => Get(id) is { } i ? (ShopConfig.Instance?.Apply(i).Item ?? i) : null;
    public static bool ValidSlot(string? s) => s != null && Slots.Contains(s);

    /// <summary>O que aparece junto do nome da pessoa (chat, lista, sala). null = nada equipado.</summary>
    public sealed record Deco(string? Frame, string? Name, string? Badge, string? Bubble, string? Pet, string? Entry);

    static string? Ok(string? id, string slot) => Get(id) is { } i && i.Slot == slot ? i.Id : null;

    public static Deco? DecoOf(string? frame, string? name, string? badge, string? bubble, string? pet, string? entry)
    {
        var d = new Deco(Ok(frame, "frame"), Ok(name, "name"), Ok(badge, "badge"), Ok(bubble, "bubble"), Ok(pet, "pet"), Ok(entry, "entry"));
        return d.Frame == null && d.Name == null && d.Badge == null && d.Bubble == null && d.Pet == null && d.Entry == null ? null : d;
    }
    public static Deco? DecoOf(UserProfile? p) => p == null ? null : DecoOf(p.EquipFrame, p.EquipName, p.EquipBadge, p.EquipBubble, p.EquipPet, p.EquipEntry);

    public static string Equipped(UserProfile p, string slot) => slot switch
    {
        "frame" => p.EquipFrame, "banner" => p.EquipBanner, "name" => p.EquipName, "pet" => p.EquipPet,
        "badge" => p.EquipBadge, "entry" => p.EquipEntry, "bubble" => p.EquipBubble, _ => ""
    };
    public static void Equip(UserProfile p, string slot, string id)
    {
        switch (slot)
        {
            case "frame": p.EquipFrame = id; break; case "banner": p.EquipBanner = id; break; case "name": p.EquipName = id; break;
            case "pet": p.EquipPet = id; break; case "badge": p.EquipBadge = id; break; case "entry": p.EquipEntry = id; break;
            case "bubble": p.EquipBubble = id; break;
        }
    }
    /// <summary>Tira o item de onde estiver equipado (perdeu o item, foi presenteado).</summary>
    public static void Unequip(UserProfile p, string id)
    {
        foreach (var s in Slots) if (Equipped(p, s) == id) Equip(p, s, "");
        p.Showcase = string.Join(",", ShowcaseOf(p).Where(x => x != id));
    }
    public static List<string> ShowcaseOf(UserProfile p) =>
        (p.Showcase ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(x => ById.ContainsKey(x)).Distinct().Take(3).ToList();
}

/// <summary>v7.04 — Configuração das pérolas (Data/pearls.json, editável no painel).</summary>
public sealed class PearlConfig
{
    public sealed record Pack(string Id, int Pearls, decimal Price);
    /// <param name="ShopEnabled">vender pérolas por dinheiro (Mercado Pago). Desligado até o admin ligar.</param>
    /// <param name="BuyMinAge">idade mínima para comprar (pela data de nascimento da conta)</param>
    /// <param name="ShopEnabled">v7.10: ligado por padrão — o botão "Colocar saldo" aparece quando o Mercado Pago está configurado</param>
    /// <param name="PremiumPearls30">v7.10: Premium de 30 dias pago com pérolas (para você ou de presente); 0 = desligado</param>
    /// <param name="GiftsPerDay">v7.10: presentes (itens e Premium) que cada pessoa pode mandar por dia</param>
    public sealed record Values(bool Enabled = true, bool ShopEnabled = true, int DailyLogin = 20, int VoicePer10Min = 5, int VoiceDailyCap = 60,
        int MessageReward = 1, int MessageDailyCap = 15, int BuyMinAge = 18, Pack[]? Packs = null, int PremiumPearls30 = 2400, int GiftsPerDay = 10);

    public static readonly Pack[] DefaultPacks = { new("p500", 500, 4.90m), new("p1200", 1200, 9.90m), new("p3000", 3000, 19.90m), new("p6500", 6500, 39.90m) };
    static string FilePath => Path.Combine("Data", "pearls.json");
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    readonly object _gate = new();
    Values _v = Clean(new Values());

    public PearlConfig(ILogger<PearlConfig> log)
    {
        try { if (File.Exists(FilePath) && JsonSerializer.Deserialize<Values>(File.ReadAllText(FilePath), Json) is { } v) _v = Clean(v); }
        catch (Exception ex) { log.LogWarning("Pérolas: configuração ignorada (arquivo inválido): {Error}", ex.Message); }
    }

    public Values Current { get { lock (_gate) return _v; } }

    public static Values Clean(Values v) => v with
    {
        DailyLogin = Math.Clamp(v.DailyLogin, 0, 10000), VoicePer10Min = Math.Clamp(v.VoicePer10Min, 0, 10000), VoiceDailyCap = Math.Clamp(v.VoiceDailyCap, 0, 100000),
        MessageReward = Math.Clamp(v.MessageReward, 0, 1000), MessageDailyCap = Math.Clamp(v.MessageDailyCap, 0, 100000), BuyMinAge = Math.Clamp(v.BuyMinAge, 0, 21),
        PremiumPearls30 = Math.Clamp(v.PremiumPearls30, 0, 1_000_000), GiftsPerDay = Math.Clamp(v.GiftsPerDay, 0, 1000),
        Packs = (v.Packs is { Length: > 0 } ? v.Packs : DefaultPacks)
            .Where(p => !string.IsNullOrWhiteSpace(p.Id) && p.Pearls > 0 && p.Price >= 0.5m)
            .Select(p => p with { Id = new string(p.Id.Trim().ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || c == '-').Take(20).ToArray()), Pearls = Math.Min(p.Pearls, 1_000_000), Price = Math.Min(Math.Round(p.Price, 2), 10000m) })
            .Where(p => p.Id.Length > 0).GroupBy(p => p.Id).Select(g => g.First()).Take(6).ToArray()
    };

    public Values Save(Values v)
    {
        v = Clean(v);
        lock (_gate)
        {
            Directory.CreateDirectory("Data");
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(v, Json));
            File.Move(tmp, FilePath, overwrite: true);
            _v = v;
        }
        return v;
    }
}

/// <summary>v7.04 — Saldo de pérolas: toda mudança é atômica (nunca fica negativo por compra) e vai para o extrato.</summary>
public sealed class Pearls(AppDbContext db, PearlConfig cfg)
{
    /// <summary>Dia no horário de Brasília (os limites diários viram à meia-noite daqui).</summary>
    public static string Today => DateTime.UtcNow.AddHours(-3).ToString("yyyy-MM-dd");

    async Task EnsureProfile(int uid)
    {
        if (!await db.UserProfiles.AnyAsync(p => p.UserId == uid))
        {
            db.UserProfiles.Add(new UserProfile { UserId = uid });
            try { await db.SaveChangesAsync(); } catch (DbUpdateException) { db.ChangeTracker.Clear(); }
        }
    }

    public async Task<int> Balance(int uid) => await db.UserProfiles.AsNoTracking().Where(p => p.UserId == uid).Select(p => p.Pearls).FirstOrDefaultAsync();

    /// <summary>
    /// Soma (ou tira) pérolas. Tirando: só se tiver saldo (null = não tem). allowNegative: estorno de compra com dinheiro.
    /// </summary>
    public async Task<int?> Add(int uid, int delta, string reason, string refId = "", bool allowNegative = false)
    {
        if (delta == 0) return await Balance(uid);
        await EnsureProfile(uid);
        // v7.40: saldo e extrato juntos (antes, uma queda entre os dois deixava o saldo mudado sem a linha no extrato)
        return await DbTx.Run<int?>(db, async () =>
        {
            int n = delta < 0 && !allowNegative
                ? await db.UserProfiles.Where(p => p.UserId == uid && p.Pearls >= -delta).ExecuteUpdateAsync(s => s.SetProperty(p => p.Pearls, p => p.Pearls + delta))
                : await db.UserProfiles.Where(p => p.UserId == uid).ExecuteUpdateAsync(s => s.SetProperty(p => p.Pearls, p => p.Pearls + delta));
            if (n == 0) return null;
            var bal = await Balance(uid);
            var entry = new PearlEntry { UserId = uid, Delta = delta, Balance = bal, Reason = reason.Length > 60 ? reason[..60] : reason, Ref = refId.Length > 80 ? refId[..80] : refId };
            db.PearlEntries.Add(entry);
            try { await db.SaveChangesAsync(); }
            catch { db.Entry(entry).State = EntityState.Detached; throw; }   // tentativa de novo não grava a linha duas vezes
            return bal;
        });
    }

    async Task<PearlDay> Day(int uid)
    {
        var day = Today;
        var row = await db.PearlDays.FirstOrDefaultAsync(d => d.UserId == uid && d.Day == day);
        if (row != null) return row;
        row = new PearlDay { UserId = uid, Day = day };
        db.PearlDays.Add(row);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { db.ChangeTracker.Clear(); row = await db.PearlDays.FirstAsync(d => d.UserId == uid && d.Day == day); }   // dois pedidos ao mesmo tempo
        return row;
    }

    /// <summary>Recompensa do dia (uma vez por dia). Devolve as pérolas ganhas (0 = já pegou hoje).</summary>
    public async Task<int> ClaimDaily(int uid)
    {
        var c = cfg.Current; if (!c.Enabled || c.DailyLogin <= 0) return 0;
        var d = await Day(uid);
        int n = await db.PearlDays.Where(x => x.Id == d.Id && !x.Login).ExecuteUpdateAsync(s => s.SetProperty(x => x.Login, true));
        if (n == 0) return 0;
        await Add(uid, c.DailyLogin, "recompensa do dia", "daily:" + Today);
        return c.DailyLogin;
    }

    /// <summary>Mensagem enviada (com intervalo mínimo, ver ItemRewards) — até o limite do dia.</summary>
    public async Task<int> ForMessage(int uid)
    {
        var c = cfg.Current; if (!c.Enabled || c.MessageReward <= 0) return 0;
        var d = await Day(uid);
        int n = await db.PearlDays.Where(x => x.Id == d.Id && x.Msgs + c.MessageReward <= c.MessageDailyCap).ExecuteUpdateAsync(s => s.SetProperty(x => x.Msgs, x => x.Msgs + c.MessageReward));
        if (n == 0) return 0;
        await Add(uid, c.MessageReward, "mensagens");
        return c.MessageReward;
    }

    /// <summary>10 minutos conversando numa sala de voz — até o limite do dia.</summary>
    public async Task<int> ForVoice(int uid)
    {
        var c = cfg.Current; if (!c.Enabled || c.VoicePer10Min <= 0) return 0;
        var d = await Day(uid);
        int n = await db.PearlDays.Where(x => x.Id == d.Id && x.Voice + c.VoicePer10Min <= c.VoiceDailyCap).ExecuteUpdateAsync(s => s.SetProperty(x => x.Voice, x => x.Voice + c.VoicePer10Min));
        if (n == 0) return 0;
        await Add(uid, c.VoicePer10Min, "tempo em cápsula de voz");
        return c.VoicePer10Min;
    }

    public async Task<object> TodayOf(int uid)
    {
        var c = cfg.Current; var day = Today;
        var d = await db.PearlDays.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == uid && x.Day == day);
        return new { daily = c.DailyLogin, dailyTaken = d?.Login == true, voice = d?.Voice ?? 0, voiceCap = c.VoiceDailyCap, voicePer10 = c.VoicePer10Min,
            msgs = d?.Msgs ?? 0, msgsCap = c.MessageDailyCap };
    }
}

/// <summary>
/// v7.04 — Pérolas por atividade feitas em segundo plano: 10 minutos em sala de voz com mais alguém (não conta sozinho,
/// nem na sala Ausente, nem surdo) e mensagens com intervalo mínimo de 60 s (não vale mandar várias seguidas).
/// </summary>
public sealed class ItemRewards(IServiceProvider services, ILogger<ItemRewards> log) : BackgroundService
{
    static readonly System.Collections.Concurrent.ConcurrentDictionary<int, int> VoiceSeconds = new();
    static readonly System.Collections.Concurrent.ConcurrentDictionary<int, DateTime> LastMsg = new();
    static readonly System.Threading.Channels.Channel<int> Msgs = System.Threading.Channels.Channel.CreateBounded<int>(new System.Threading.Channels.BoundedChannelOptions(2000) { FullMode = System.Threading.Channels.BoundedChannelFullMode.DropWrite });

    /// <summary>Mensagem nova (texto) de uma pessoa: conta para as pérolas se passou 1 minuto da última que contou.</summary>
    public static void MessageSent(int uid)
    {
        if (uid <= 0) return;
        var now = DateTime.UtcNow;
        if (LastMsg.TryGetValue(uid, out var t) && now - t < TimeSpan.FromSeconds(60)) return;
        LastMsg[uid] = now;
        if (LastMsg.Count > 50000) LastMsg.Clear();
        Msgs.Writer.TryWrite(uid);
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var _bg = Vyron.Server.Data.DbSetup.Background();   // v7.40: conexões do banco do grupo das tarefas de fundo
        var msgLoop = Task.Run(async () =>
        {
            await foreach (var uid in Msgs.Reader.ReadAllAsync(stop))
            {
                try { using var s = services.CreateScope(); await s.ServiceProvider.GetRequiredService<Pearls>().ForMessage(uid); }
                catch (Exception ex) when (!stop.IsCancellationRequested) { log.LogDebug("Pérolas (mensagem): {Error}", ex.Message); }
            }
        }, stop);
        while (!stop.IsCancellationRequested)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(60), stop); } catch (OperationCanceledException) { break; }
            try { await VoiceTick(); }
            catch (Exception ex) { log.LogDebug("Pérolas (voz): {Error}", ex.Message); }
        }
        try { await msgLoop; } catch { }
    }

    async Task VoiceTick()
    {
        var all = Hubs.VoiceTracker.All().ToList();
        if (all.Count == 0) { VoiceSeconds.Clear(); return; }
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var afk = (await db.Servers.AsNoTracking().Where(s => s.AfkChannelId != null).Select(s => s.AfkChannelId!.Value).ToListAsync()).ToHashSet();
        var counts = all.GroupBy(v => v.ChannelId).ToDictionary(g => g.Key, g => g.Select(v => v.UserId).Distinct().Count());
        var active = all.Where(v => !v.Deafened && !afk.Contains(v.ChannelId) && counts[v.ChannelId] >= 2).Select(v => v.UserId).ToHashSet();
        foreach (var uid in VoiceSeconds.Keys.ToList()) if (!active.Contains(uid)) VoiceSeconds.TryRemove(uid, out _);
        var pearls = scope.ServiceProvider.GetRequiredService<Pearls>();
        foreach (var uid in active)
        {
            var s = VoiceSeconds.AddOrUpdate(uid, 60, (_, v) => v + 60);
            if (s < 600) continue;
            VoiceSeconds[uid] = 0;
            await pearls.ForVoice(uid);
        }
    }
}

/// <summary>
/// v7.12 — Controle da loja pelo painel (Data/shop.json): para cada item, preço próprio, à venda ou não, destaque e
/// "novo"; e uma promoção geral (% de desconto até uma data). Itens únicos nunca entram à venda (só a equipe entrega).
/// O número de cópias das edições limitadas não muda (é o que garante o número de série).
/// </summary>
public sealed class ShopConfig
{
    public sealed record ItemRule(int? Price = null, bool? Shop = null, bool Featured = false, bool New = false);
    public sealed record Values(int SalePercent = 0, DateTime? SaleUntil = null, string SaleTitle = "", Dictionary<string, ItemRule>? Items = null);

    /// <summary>Usado pelo catálogo (que é estático) para ver as regras do painel.</summary>
    public static ShopConfig? Instance { get; private set; }
    static string FilePath => Path.Combine("Data", "shop.json");
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    readonly object _gate = new();
    Values _v = Clean(new Values());

    public ShopConfig(ILogger<ShopConfig> log)
    {
        try { if (File.Exists(FilePath) && JsonSerializer.Deserialize<Values>(File.ReadAllText(FilePath), Json) is { } v) _v = Clean(v); }
        catch (Exception ex) { log.LogWarning("Loja: configuração ignorada (arquivo inválido): {Error}", ex.Message); }
        Instance = this;
    }

    public Values Current { get { lock (_gate) return _v; } }

    public static Values Clean(Values v)
    {
        var items = new Dictionary<string, ItemRule>();
        foreach (var (id, r) in v.Items ?? new())
        {
            if (!ItemCatalog.ById.TryGetValue(id, out var it) || r == null) continue;
            var rule = r with { Price = r.Price is int p ? Math.Clamp(p, 1, 1_000_000) : null, Shop = it.Unique ? null : r.Shop };
            if (rule.Price == null && rule.Shop == null && !rule.Featured && !rule.New) continue;
            items[id] = rule;
        }
        var title = (v.SaleTitle ?? "").Trim(); if (title.Length > 60) title = title[..60];
        return new Values(Math.Clamp(v.SalePercent, 0, 90), v.SaleUntil, title, items);
    }

    public Values Save(Values v)
    {
        v = Clean(v);
        lock (_gate)
        {
            Directory.CreateDirectory("Data");
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(v, Json));
            File.Move(tmp, FilePath, overwrite: true);
            _v = v;
        }
        return v;
    }

    /// <summary>Promoção valendo agora (0 = nenhuma).</summary>
    public int SaleNow(Values v) => v.SalePercent > 0 && (v.SaleUntil == null || v.SaleUntil > DateTime.UtcNow) ? v.SalePercent : 0;

    /// <summary>O item como está na loja agora: preço (com promoção), à venda, destaque, novo e o preço sem desconto.</summary>
    public (ItemCatalog.Item Item, int BasePrice, bool Featured, bool New) Apply(ItemCatalog.Item i)
    {
        var v = Current;
        var rule = v.Items != null && v.Items.TryGetValue(i.Id, out var r) ? r : null;
        int basePrice = rule?.Price ?? i.Price;
        bool shop = i.Unique ? false : rule?.Shop ?? i.Shop;
        if (shop && basePrice <= 0) shop = false;   // item de evento posto à venda sem preço: continua fora
        int sale = SaleNow(v);
        int price = sale > 0 && shop ? Math.Max(1, (int)Math.Round(basePrice * (100 - sale) / 100.0)) : basePrice;
        return (i with { Price = price, Shop = shop }, basePrice, rule?.Featured == true, rule?.New == true);
    }
}
