using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.IdentityModel.Tokens;
using Vyron.Server.Hubs;

namespace Vyron.Server.Services;

/// <summary>
/// v6.5 — Uma VPS de voz (servidor LiveKit). A 1ª vem de LiveKit__PublicUrl/InternalUrl; as outras de LiveKit__Nodes__N__*.
/// </summary>
public sealed class MediaNode
{
    public string Name { get; init; } = "";
    public string PublicUrl { get; init; } = "";
    public string InternalUrl { get; init; } = "";
    internal string ApiKey { get; init; } = "";
    internal string ApiSecret { get; init; } = "";
    /// <summary>Nome com que o agente de uso (usage-agent.sh) desta VPS aparece no painel.</summary>
    public string UsageName { get; init; } = "";
    public int ConfigMaxPeople { get; init; }
    public bool ConfigPremiumOnly { get; init; }

    // ── ajustes do painel (Data/media-nodes.json) ──
    public bool Draining { get; set; }
    public bool? PremiumOnlySet { get; set; }
    public int? MaxPeopleSet { get; set; }
    /// <summary>Só salas abertas por Premium (uma VPS "VIP").</summary>
    public bool PremiumOnly => PremiumOnlySet ?? ConfigPremiumOnly;
    /// <summary>Máximo de pessoas ao mesmo tempo (0 = sem número fixo: vale a CPU/rede da VPS).</summary>
    public int MaxPeople => MaxPeopleSet ?? ConfigMaxPeople;

    // ── saúde ──
    internal DateTime CheckedAt = DateTime.MinValue;
    internal int Failures;
    // v7.23: última resposta boa / última falha / última falha que contou (no máximo uma a cada 8 s)
    internal DateTime LastOkAt = DateTime.MinValue, LastFailAt = DateTime.MinValue, LastCountedFail = DateTime.MinValue;
    /// <summary>v7.23: não respondeu, mas a falha não contou (o motivo aparece no painel).</summary>
    public string? Doubt { get; internal set; }
    public bool Healthy { get; internal set; }
    public DateTime? DownSince { get; internal set; }
    public (int Rooms, int Participants, int Video, int Audio) LastLoad { get; internal set; }
    // v7.37: histórico das conferências (app → VPS): quando, quanto demorou (-1 = sem resposta) e por qual caminho
    internal readonly System.Collections.Concurrent.ConcurrentQueue<(DateTime At, int Ms, string Path)> Pings = new();
    public int? LastMs { get; internal set; }
    public string LastPath { get; internal set; } = "";
    internal void AddPing(int ms, string path)
    {
        Pings.Enqueue((DateTime.UtcNow, ms, path));
        while (Pings.Count > 400 && Pings.TryDequeue(out _)) { }
        LastMs = ms >= 0 ? ms : null; if (ms >= 0) LastPath = path;
    }

    public bool Valid => ApiKey.Length > 0 && ApiSecret.Length >= 32 && InternalUrl.Length > 0 &&
                         PublicUrl.StartsWith("wss://", StringComparison.OrdinalIgnoreCase);
    public bool Local => Uri.TryCreate(InternalUrl, UriKind.Absolute, out var u) && (u.IsLoopback || u.Host == "localhost");
}

/// <summary>
/// v5.0 — Servidor de mídia próprio (LiveKit) para as salas de voz.
/// Gera o passe de entrada (JWT assinado com a chave da API do LiveKit, válido só para aquela sala) e aplica a moderação
/// direto no servidor de mídia (silenciar/ensurdecer = tira a permissão; desconectar = remove).
///
/// v6.5 — Várias VPS de voz, com prioridade para o Premium:
///  • Cada sala fica inteira numa VPS (todo mundo da sala se ouve). A sala nova vai para a VPS mais folgada.
///  • Reserva do Premium (painel → Configurações, padrão 20%): os últimos 20% de cada VPS (pessoas, CPU e rede) só recebem
///    Premium. Grátis entra enquanto sobra; quando não sobra, recebe "servidores cheios, tente em instantes".
///  • VPS "só Premium": salas abertas por Premium vão primeiro para ela; Grátis só entra lá na sala de um Premium (e com folga).
///  • Ninguém é tirado de uma sala para dar lugar a outro: a prioridade vale na hora de entrar.
///  • Premium sem lugar em nenhuma VPS (sala nova): a sala abre no Tencent do VYRON, se o plano permitir.
///  • Uma VPS caiu: as salas dela passam para outra e os apps reconectam sozinhos (aviso "VoiceRefresh").
///  • Painel → Uso das VPS: "não receber salas novas" (para desligar uma VPS sem cortar ninguém), "só Premium" e limite de pessoas.
/// Configuração em /etc/vyron.env (o cluster.sh escreve): LiveKit__ApiKey, LiveKit__ApiSecret, LiveKit__PublicUrl, LiveKit__InternalUrl,
/// LiveKit__Name, LiveKit__MaxPeople, LiveKit__Nodes__0__Name/PublicUrl/InternalUrl/MaxPeople/PremiumOnly/UsageName...
/// </summary>
public sealed class LiveKitService
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    static string OptionsPath => Path.Combine("Data", "media-nodes.json");

    public const string FullFree = "Os servidores de voz do VYRON estão cheios agora. Assinantes Premium têm prioridade — tente de novo em alguns instantes.";
    public const string FullRoomFree = "Esta sala de voz está no limite agora. Assinantes Premium têm prioridade — tente de novo em alguns instantes.";
    public const string FullAll = "Todos os servidores de voz do VYRON estão no limite agora. Tente de novo em alguns instantes.";
    public const string FullRoom = "Esta sala de voz está no limite de pessoas do servidor dela. Tente de novo em alguns instantes.";
    /// <summary>v7.30: servidor com VPS de voz fixa, ela caiu e o painel mandou não usar outra.</summary>
    public const string PinnedDown = "Servidor privado indisponível no momento: o servidor de voz dele está fora do ar. Tente de novo em alguns instantes.";

    readonly IServiceProvider _sp;
    readonly SiteConfig _site;
    readonly ILogger<LiveKitService> _log;
    readonly List<MediaNode> _nodes;
    readonly ConcurrentDictionary<int, string> _rooms = new();                                  // canal → VPS onde a sala está
    readonly ConcurrentDictionary<(int Ch, int Uid), (string Node, DateTime At)> _pending = new(); // passe entregue, ainda não entrou na lista
    readonly SemaphoreSlim _placeGate = new(1, 1);
    readonly object _optGate = new();
    volatile bool _discovered;
    // v7.23: quando o app liga/desliga ou fica sobrecarregado, as VPS não são culpadas
    static readonly DateTime ProcStart = StartOfProcess();
    static DateTime StartOfProcess() { try { return System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime(); } catch { return DateTime.UtcNow; } }
    /// <summary>Calma depois de o app ligar: as salas continuam nas VPS (elas não reiniciam junto com o app).</summary>
    public static readonly TimeSpan Calm = TimeSpan.FromSeconds(90);
    /// <summary>Falhas seguidas (uma a cada 8 s ou mais) para dar uma VPS como fora do ar.</summary>
    public const int DownAfter = 3;
    readonly CancellationToken _stopping;
    DateTime? _allFailSince;
    DateTime _blamedAt = DateTime.MinValue;
    // v7.37: oscilações do lado do app (falhas que não contaram), com como o app estava na hora — aparecem no painel
    public sealed record Blip(DateTime At, string Reason, string App);
    readonly System.Collections.Concurrent.ConcurrentQueue<Blip> _blips = new();
    bool _allFailNoted;

    public LiveKitService(IConfiguration cfg, ILogger<LiveKitService> log, SiteConfig site, IServiceProvider sp)
    {
        _log = log; _site = site; _sp = sp;
        try { _stopping = (sp.GetService(typeof(IHostApplicationLifetime)) as IHostApplicationLifetime)?.ApplicationStopping ?? default; } catch { }
        _nodes = ReadNodes(cfg);
        LoadOptions();
        LoadPins();   // v7.30
        if (_nodes.Count > 1) log.LogInformation("Servidores de voz: {Nodes}", string.Join(", ", _nodes.Select(n => n.Name + (n.PremiumOnly ? " (só Premium)" : ""))));
    }

    static string CleanName(string? s) => new string((s ?? "").Trim().Where(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.').Take(40).ToArray());

    static List<MediaNode> ReadNodes(IConfiguration cfg)
    {
        var list = new List<MediaNode>();
        string key = cfg["LiveKit:ApiKey"] ?? "", secret = cfg["LiveKit:ApiSecret"] ?? "";
        void add(string? name, string? pub, string? inner, string? k, string? s, int max, bool premium, string? usage)
        {
            pub = (pub ?? "").Trim().TrimEnd('/');
            if (pub.Length == 0) return;
            var n = CleanName(name);
            if (n.Length == 0) n = list.Count == 0 ? "midia" : "midia" + (list.Count + 1);
            if (list.Any(x => x.Name.Equals(n, StringComparison.OrdinalIgnoreCase)) || list.Any(x => x.PublicUrl.Equals(pub, StringComparison.OrdinalIgnoreCase))) return;
            list.Add(new MediaNode
            {
                Name = n, PublicUrl = pub, InternalUrl = (string.IsNullOrWhiteSpace(inner) ? "http://127.0.0.1:7880" : inner.Trim()).TrimEnd('/'),
                ApiKey = string.IsNullOrWhiteSpace(k) ? key : k.Trim(), ApiSecret = string.IsNullOrWhiteSpace(s) ? secret : s.Trim(),
                ConfigMaxPeople = Math.Max(0, max), ConfigPremiumOnly = premium, UsageName = string.IsNullOrWhiteSpace(usage) ? n : usage.Trim()
            });
        }
        add(cfg["LiveKit:Name"], cfg["LiveKit:PublicUrl"], cfg["LiveKit:InternalUrl"], null, null,
            cfg.GetValue<int?>("LiveKit:MaxPeople") ?? 0, cfg.GetValue<bool?>("LiveKit:PremiumOnly") ?? false, cfg["LiveKit:UsageName"]);
        foreach (var s in cfg.GetSection("LiveKit:Nodes").GetChildren().OrderBy(x => int.TryParse(x.Key, out var i) ? i : 999))
            add(s["Name"], s["PublicUrl"], s["InternalUrl"], s["ApiKey"], s["ApiSecret"], s.GetValue<int?>("MaxPeople") ?? 0, s.GetValue<bool?>("PremiumOnly") ?? false, s["UsageName"]);
        return list;
    }

    // ── ajustes do painel ──────────────────────────────────────
    sealed record NodeOptions(bool Draining, bool? PremiumOnly, int? MaxPeople);

    // ── v7.30: VPS de voz fixa para um servidor (painel › Servidores de voz) ─────────────────
    // Só muda onde as salas de voz DESTE servidor abrem; os outros servidores seguem a escolha de sempre.
    // OnDown: "other" = se a VPS fixa cair, as salas vão para outra VPS (como hoje); "unavailable" = não vão para lugar
    // nenhum (nem Tencent): quem tenta entrar recebe "Servidor privado indisponível".
    public sealed record ServerPin(string Node, string OnDown);
    public static readonly string[] PinModes = { "other", "unavailable" };
    static string PinsPath => Path.Combine("Data", "voice-pins.json");
    readonly ConcurrentDictionary<int, ServerPin> _pins = new();
    public IReadOnlyDictionary<int, ServerPin> Pins => _pins;

    void LoadPins()
    {
        try
        {
            if (!File.Exists(PinsPath)) return;
            var map = JsonSerializer.Deserialize<Dictionary<int, ServerPin>>(File.ReadAllText(PinsPath), Json) ?? new();
            foreach (var (sid, p) in map) if (p != null && p.Node.Length > 0) _pins[sid] = p with { OnDown = PinModes.Contains(p.OnDown) ? p.OnDown : "other" };
        }
        catch (Exception ex) { _log.LogWarning("VPS fixas dos servidores ignoradas: {Error}", ex.Message); }
    }

    /// <summary>Fixa (node) ou solta (node vazio) a VPS de voz de um servidor. Devolve o erro, ou null.</summary>
    public string? SetPin(int serverId, string? node, string? onDown)
    {
        lock (_optGate)
        {
            if (string.IsNullOrWhiteSpace(node)) _pins.TryRemove(serverId, out _);
            else
            {
                var n = Find(node.Trim());
                if (n == null || !n.Valid) return "VPS de voz não encontrada.";
                _pins[serverId] = new ServerPin(n.Name, PinModes.Contains(onDown ?? "") ? onDown! : "other");
            }
            try
            {
                Directory.CreateDirectory("Data");
                var tmp = PinsPath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(_pins.ToDictionary(x => x.Key, x => x.Value), Json));
                File.Move(tmp, PinsPath, overwrite: true);
            }
            catch (Exception ex) { _log.LogWarning("Não foi possível guardar as VPS fixas: {Error}", ex.Message); }
        }
        return null;
    }

    void LoadOptions()
    {
        try
        {
            if (!File.Exists(OptionsPath)) return;
            var map = JsonSerializer.Deserialize<Dictionary<string, NodeOptions>>(File.ReadAllText(OptionsPath), Json) ?? new();
            foreach (var n in _nodes)
                if (map.TryGetValue(n.Name, out var o)) { n.Draining = o.Draining; n.PremiumOnlySet = o.PremiumOnly; n.MaxPeopleSet = o.MaxPeople is int m ? Math.Max(0, m) : null; }
        }
        catch (Exception ex) { _log.LogWarning("Ajustes dos servidores de voz ignorados: {Error}", ex.Message); }
    }

    /// <summary>Painel: não receber salas novas / só Premium / máximo de pessoas (null = o do /etc/vyron.env).</summary>
    public MediaNode? SetOptions(string name, bool draining, bool? premiumOnly, int? maxPeople)
    {
        var n = Find(name);
        if (n == null) return null;
        lock (_optGate)
        {
            n.Draining = draining; n.PremiumOnlySet = premiumOnly; n.MaxPeopleSet = maxPeople is int m ? Math.Clamp(m, 0, 100000) : null;
            try
            {
                Directory.CreateDirectory("Data");
                var map = _nodes.ToDictionary(x => x.Name, x => new NodeOptions(x.Draining, x.PremiumOnlySet, x.MaxPeopleSet));
                var tmp = OptionsPath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(map, Json));
                File.Move(tmp, OptionsPath, overwrite: true);
            }
            catch (Exception ex) { _log.LogWarning("Não foi possível guardar os ajustes dos servidores de voz: {Error}", ex.Message); }
        }
        return n;
    }

    // ── básico ─────────────────────────────────────────────────
    public IReadOnlyList<MediaNode> Nodes => _nodes;
    MediaNode? Find(string name) => _nodes.FirstOrDefault(n => n.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Pelo menos uma VPS de voz configurada e com endereço seguro (wss://) — sem isso o app usa o Tencent.</summary>
    public bool Enabled => _nodes.Any(n => n.Valid);

    /// <summary>Endereços (wss/https) de todas as VPS de voz, para o connect-src da versão web.</summary>
    public IEnumerable<string> PublicOrigins()
    {
        foreach (var n in _nodes)
            if (Uri.TryCreate(n.PublicUrl, UriKind.Absolute, out var u) && (u.Scheme == "wss" || u.Scheme == "https"))
            { yield return $"wss://{u.Authority}"; yield return $"https://{u.Authority}"; }
    }

    public static string RoomName(int channelId) => $"ch{channelId}";
    /// <summary>v5.2: sala paralela só com o som das telas transmitidas (salas no modo vídeo do Tencent). Fica na mesma VPS da sala.</summary>
    public static string ScreenRoomName(int channelId) => $"ch{channelId}-tela";

    /// <summary>"ch12" ou "ch12-tela" → 12.</summary>
    public static int? ChannelOf(string room)
    {
        if (!room.StartsWith("ch", StringComparison.Ordinal)) return null;
        var rest = room[2..];
        if (rest.EndsWith("-tela", StringComparison.Ordinal)) rest = rest[..^5];
        return int.TryParse(rest, out var id) ? id : null;
    }

    /// <summary>VPS onde a sala está agora (null = sala sem lugar ainda).</summary>
    public MediaNode? NodeOfChannel(int channelId) => _rooms.TryGetValue(channelId, out var n) ? Find(n) : null;

    /// <summary>Sala esvaziou: na próxima vez ela escolhe a VPS de novo.</summary>
    public void Release(int channelId)
    {
        _rooms.TryRemove(channelId, out _);
        foreach (var k in _pending.Keys.Where(k => k.Ch == channelId).ToList()) _pending.TryRemove(k, out _);
    }

    // ── v7.39: chamadas em grupo (sala privada "call-…" numa VPS de voz; some quando a chamada acaba) ──
    readonly ConcurrentDictionary<string, string> _callRooms = new();
    public static string CallRoomName(string callId) => "call-" + callId;
    /// <summary>VPS da chamada em grupo: a mesma enquanto estiver no ar; senão a mais folgada (Premium prefere as "só Premium").</summary>
    public async Task<MediaNode?> PlaceCall(string callId, bool premium)
    {
        if (!Enabled) return null;
        await EnsureDiscovered();
        if (_callRooms.TryGetValue(callId, out var name) && Find(name) is { Valid: true } cur && await Check(cur)) return cur;
        var ranked = _nodes.Where(n => n.Valid && !n.Draining && (premium || !n.PremiumOnly))
            .OrderByDescending(n => premium && n.PremiumOnly).ThenBy(Busy).ToList();
        foreach (var n in ranked)
            if (await Check(n)) { _callRooms[callId] = n.Name; return n; }
        return null;
    }
    public void ReleaseCall(string callId) => _callRooms.TryRemove(callId, out _);
    /// <summary>Passe para a sala da chamada em grupo (só quem a central de chamadas deixou entrar).</summary>
    public string CallToken(MediaNode node, string callId, string identity, string name, string avatarUrl, bool allowCamera, bool allowScreen)
    {
        var sources = new List<string> { "microphone" };
        if (allowCamera) sources.Add("camera");
        if (allowScreen) { sources.Add("screen_share"); sources.Add("screen_share_audio"); }
        var grant = new Dictionary<string, object>
        {
            ["room"] = CallRoomName(callId),
            ["roomJoin"] = true,
            ["canPublish"] = true,
            ["canSubscribe"] = true,
            ["canPublishData"] = false,
            ["canPublishSources"] = sources.ToArray(),
            ["canUpdateOwnMetadata"] = false,
        };
        return Sign(node, identity, name, grant, TimeSpan.FromHours(1), JsonSerializer.Serialize(new { avatarUrl }));
    }

    /// <summary>v7.44: a página que assiste escondida a chamada (voz nativa do Android): recebe vídeo, não publica, invisível.</summary>
    public string CallViewerToken(MediaNode node, string callId, string identity, string name)
    {
        var grant = new Dictionary<string, object>
        {
            ["room"] = CallRoomName(callId),
            ["roomJoin"] = true,
            ["canPublish"] = false,
            ["canSubscribe"] = true,
            ["canPublishData"] = false,
            ["canPublishSources"] = Array.Empty<string>(),
            ["canUpdateOwnMetadata"] = false,
            ["hidden"] = true,
        };
        return Sign(node, identity + NativeViewerSuffix, name, grant, TimeSpan.FromHours(1));
    }

    // ── passes de entrada ──────────────────────────────────────
    /// <summary>Passe para entrar na sala (1 h para entrar; conectado, o LiveKit renova): "silenciado/ensurdecido no servidor" já entra sem permissão.</summary>
    public string JoinToken(MediaNode node, int channelId, string identity, string name, string avatarUrl, bool serverMuted, bool serverDeafened, bool allowCamera = false, bool allowScreen = false, object? deco = null)
    {
        // v6.0: só as fontes que o plano libera (o LiveKit recusa publicar o resto)
        var sources = new List<string> { "microphone" };
        if (allowCamera) sources.Add("camera");
        if (allowScreen) { sources.Add("screen_share"); sources.Add("screen_share_audio"); }
        var grant = new Dictionary<string, object>
        {
            ["room"] = RoomName(channelId),
            ["roomJoin"] = true,
            ["canPublish"] = !serverMuted && !serverDeafened,
            ["canSubscribe"] = !serverDeafened,
            ["canPublishData"] = false,
            ["canPublishSources"] = sources.ToArray(),
            ["canUpdateOwnMetadata"] = false,
        };
        var metadata = deco == null ? JsonSerializer.Serialize(new { avatarUrl }) : JsonSerializer.Serialize(new { avatarUrl, deco });   // v7.04: moldura/entrada na sala
        return Sign(node, identity, name, grant, TimeSpan.FromHours(1), metadata);
    }

    /// <summary>v5.2: passe para a sala do som das telas: publicar só "som da tela"; quem não assiste não recebe nada.</summary>
    public string ScreenAudioToken(MediaNode node, int channelId, string identity, string name, bool serverMuted, bool serverDeafened)
    {
        var grant = new Dictionary<string, object>
        {
            ["room"] = ScreenRoomName(channelId),
            ["roomJoin"] = true,
            ["canPublish"] = !serverMuted && !serverDeafened,
            ["canSubscribe"] = !serverDeafened,
            ["canPublishData"] = false,
            ["canPublishSources"] = new[] { "screen_share_audio" },
            ["canUpdateOwnMetadata"] = false,
        };
        return Sign(node, identity, name, grant, TimeSpan.FromMinutes(10));
    }

    /// <summary>
    /// v6.96: voz nativa do app Android — o app entra com o nome de sempre ("u12_ana": microfone, som e câmera) e a página
    /// dentro dele assiste escondida como "u12_ana.app" (só recebe vídeo; não publica nada; ninguém a vê na sala).
    /// </summary>
    public const string NativeViewerSuffix = ".app";
    public static bool IsNativeViewer(string identity) => identity.EndsWith(NativeViewerSuffix, StringComparison.Ordinal);

    /// <summary>v6.96: passe da página que assiste escondida (voz nativa): entra, recebe, não publica nada, invisível.</summary>
    public string ViewerToken(MediaNode node, int channelId, string identity, string name, bool serverDeafened)
    {
        var grant = new Dictionary<string, object>
        {
            ["room"] = RoomName(channelId),
            ["roomJoin"] = true,
            ["canPublish"] = false,
            ["canSubscribe"] = !serverDeafened,
            ["canPublishData"] = false,
            ["canPublishSources"] = Array.Empty<string>(),
            ["canUpdateOwnMetadata"] = false,
            ["hidden"] = true,
        };
        return Sign(node, identity + NativeViewerSuffix, name, grant, TimeSpan.FromHours(1));
    }

    /// <summary>v6.44: sufixo do participante da tela nativa (laboratório): "u12_ana" transmite a tela como "u12_ana.tela".</summary>
    public const string NativeScreenSuffix = ".tela";
    public static bool IsNativeScreen(string identity) => identity.EndsWith(NativeScreenSuffix, StringComparison.Ordinal);

    /// <summary>
    /// v6.44: passe do participante da tela nativa (o app manda a tela já codificada pela placa de vídeo, num processo
    /// separado). Na MESMA sala da voz, mas só pode publicar "tela" e não recebe nada (nem áudio, nem vídeo, nem dados).
    /// </summary>
    public string NativeScreenToken(MediaNode node, int channelId, string identity, string name)
    {
        var grant = new Dictionary<string, object>
        {
            ["room"] = RoomName(channelId),
            ["roomJoin"] = true,
            ["canPublish"] = true,
            ["canSubscribe"] = false,
            ["canPublishData"] = false,
            ["canPublishSources"] = new[] { "screen_share" },
            ["canUpdateOwnMetadata"] = false,
        };
        return Sign(node, identity + NativeScreenSuffix, name + " (tela)", grant, TimeSpan.FromHours(1));
    }

    static string Sign(MediaNode node, string identity, string name, Dictionary<string, object> grant, TimeSpan ttl, string? metadata = null)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(node.ApiSecret));
        var header = new JwtHeader(new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var payload = new JwtPayload
        {
            { "iss", node.ApiKey },
            { "sub", identity },
            { "nbf", now - 10 },
            { "exp", now + (long)ttl.TotalSeconds },
            { "jti", Guid.NewGuid().ToString("N") },
            { "video", grant },
        };
        if (name.Length > 0) payload.Add("name", name);
        if (metadata != null) payload.Add("metadata", metadata);
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(header, payload));
    }

    // ── saúde ──────────────────────────────────────────────────
    /// <summary>
    /// A VPS está no ar? Consulta no máximo a cada 8 s (fresh: 3 s).
    /// v7.23 — antes, uma falha na conferência rápida (todo mundo reconectando depois de o app reiniciar) já derrubava a VPS,
    /// e com o app sobrecarregado as duas VPS "caíam" no mesmo segundo. Agora:
    ///  • só conta como fora do ar depois de 3 falhas seguidas, com 8 s ou mais entre elas (~30 s);
    ///  • a falha NÃO conta quando a culpa é do app: desligando, nos primeiros 90 s depois de ligar, resposta que chegou
    ///    atrasada porque o app estava travado, a VPS mandou a medição do agente de uso há menos de 30 s (ela está viva),
    ///    ou nenhuma VPS respondeu ao mesmo tempo (até 2 min — depois disso vale como queda de verdade).
    /// </summary>
    public async Task<bool> Check(MediaNode n, bool fresh = false)
    {
        if (!n.Valid) return false;
        if (DateTime.UtcNow - n.CheckedAt < TimeSpan.FromSeconds(fresh ? 3 : 8)) return n.Healthy;
        bool first = n.CheckedAt == DateTime.MinValue;
        var (ok, slow, ms, path) = await Ping(n);
        if (!ok && fresh && !slow) { await Task.Delay(400); (ok, slow, ms, path) = await Ping(n); }
        n.AddPing(ok ? ms : -1, path);
        var now = DateTime.UtcNow;
        n.CheckedAt = now;
        if (ok)
        {
            if (!n.Healthy && n.DownSince != null) _log.LogInformation("Servidor de voz {Node} voltou", n.Name);
            n.LastOkAt = now; n.Failures = 0; n.Healthy = true; n.DownSince = null; n.Doubt = null;
            _allFailSince = null; _allFailNoted = false;
            return true;
        }
        n.LastFailAt = now;
        if (Excuse(n, slow, now) is { } why)
        {
            if (n.Doubt != why) _log.LogInformation("Servidor de voz {Node} não respondeu, mas não conta: {Why}", n.Name, why);
            n.Doubt = why;
            if (first) n.Healthy = true;   // sem notícia ruim de verdade: as salas continuam onde estão
            return n.Healthy;
        }
        if (n.Healthy && !first)
        {
            if (now - n.LastCountedFail >= TimeSpan.FromSeconds(8)) { n.Failures++; n.LastCountedFail = now; }
            if (n.Failures < DownAfter) { n.Doubt = $"sem resposta ({n.Failures} de {DownAfter})"; return true; }
        }
        n.Doubt = null;
        if (n.Healthy || n.DownSince == null)
        {
            _log.LogWarning("Servidor de voz {Node} fora do ar", n.Name);
            if (n.Healthy) ErrorSink.CaptureMessage("Voz", "voz:vps-fora", $"Servidor de voz {n.Name} parou de responder (confirmado: {DownAfter} falhas seguidas em ~30 s)" + (_nodes.Count(x => x.Valid) > 1 ? " — as salas dele vão para outro" : " — salas novas vão para o Tencent"));
        }
        n.Healthy = false; n.DownSince ??= now;
        return false;
    }

    /// <summary>v7.23: a falha é culpa do app (não da VPS)? Devolve o motivo, ou null se a falha conta.</summary>
    string? Excuse(MediaNode n, bool slow, DateTime now)
    {
        if (_stopping.IsCancellationRequested) return "o app está desligando";
        if (now - ProcStart < Calm) return "o app acabou de ligar";
        if (slow)
        {
            // v7.37: uma lentidão é só anotada; vira erro com 3 em 5 minutos
            Note("o app demorou para receber a resposta da VPS " + n.Name);
            if (_blips.Count(b => now - b.At < TimeSpan.FromMinutes(5) && b.Reason.StartsWith("o app demorou", StringComparison.Ordinal)) >= 3)
                BlameApp("o app demorou para receber a resposta das VPS 3 vezes em 5 minutos (estava sobrecarregado)");
            return "o app estava lento";
        }
        if (AgentSeen(n) is { } ago && ago < TimeSpan.FromSeconds(30)) return "a VPS mandou medição há poucos segundos (está viva)";
        var valid = _nodes.Where(x => x.Valid).ToList();
        if (valid.Count >= 2 && valid.All(x => x.LastFailAt > x.LastOkAt && now - x.LastFailAt < TimeSpan.FromSeconds(30)))
        {
            _allFailSince ??= now;
            if (now - _allFailSince.Value < TimeSpan.FromMinutes(2))
            {
                // v7.37: piscada curta (menos de 1 min) é só anotada no painel; erro só se durar
                if (!_allFailNoted) { _allFailNoted = true; Note("nenhuma VPS respondeu ao app ao mesmo tempo"); }
                if (now - _allFailSince.Value >= TimeSpan.FromMinutes(1))
                    BlameApp($"nenhuma VPS de voz respondeu ao app por {(int)(now - _allFailSince.Value).TotalSeconds} s seguidos — o problema é do lado do app (rede ou sobrecarga); as salas ficaram onde estavam");
                return "nenhuma VPS respondeu ao app (problema do lado do app)";
            }
        }
        return null;
    }

    void BlameApp(string msg)
    {
        if (DateTime.UtcNow - _blamedAt < TimeSpan.FromMinutes(10)) return;
        _blamedAt = DateTime.UtcNow;
        var app = AppSnapshot();
        _log.LogInformation("Voz: {Msg} [app: {App}]", msg, app);   // v7.37: Information — o aviso já vai uma vez só para a lista de erros
        ErrorSink.CaptureMessage("Voz", "voz:app-sem-vps", "O app não alcançou as VPS de voz: " + msg, "Como o app estava: " + app);
    }

    /// <summary>v7.37: anota uma oscilação (não é erro) com como o app estava.</summary>
    void Note(string reason)
    {
        var app = AppSnapshot();
        _blips.Enqueue(new Blip(DateTime.UtcNow, reason, app));
        while (_blips.Count > 50 && _blips.TryDequeue(out _)) { }
        _log.LogInformation("Voz (oscilação, não conta): {Reason} [app: {App}]", reason, app);
    }

    // v7.37: retrato do app na hora (processador do próprio app, memória, fila de trabalho e a VPS do app pelo agente de uso)
    TimeSpan _cpuPrev; DateTime _cpuAt;
    string AppSnapshot()
    {
        try
        {
            var p = System.Diagnostics.Process.GetCurrentProcess();
            var now = DateTime.UtcNow; var cpu = p.TotalProcessorTime;
            string cpuTxt = "";
            if (_cpuAt != default && now > _cpuAt)
                cpuTxt = $"CPU do app {Math.Round((cpu - _cpuPrev).TotalMilliseconds / (now - _cpuAt).TotalMilliseconds / Environment.ProcessorCount * 100)}%, ";
            _cpuPrev = cpu; _cpuAt = now;
            ThreadPool.GetAvailableThreads(out var freeW, out _); ThreadPool.GetMaxThreads(out var maxW, out _);
            var sb = new System.Text.StringBuilder(cpuTxt);
            sb.Append($"memória {p.WorkingSet64 / 1048576} MB (GC {GC.GetTotalMemory(false) / 1048576} MB), fila {ThreadPool.PendingWorkItemCount}, threads ocupadas {maxW - freeW}");
            if (_sp.GetService(typeof(UsageMonitor)) is UsageMonitor um && um.Nodes.FirstOrDefault(x => x.Local)?.Latest is { } s && DateTime.UtcNow - s.At < TimeSpan.FromMinutes(2))
                sb.Append($"; VPS do app: CPU {s.CpuPct:0}%, memória {s.MemPct:0}%, rede ↓{s.NetInMbps:0.#} ↑{s.NetOutMbps:0.#} Mbps, carga {s.Load1:0.##}");
            return sb.ToString();
        }
        catch (Exception ex) { return "sem dados (" + ex.GetType().Name + ")"; }
    }

    /// <summary>Há quanto tempo o agente de uso desta VPS mandou medição (null = sem agente).</summary>
    TimeSpan? AgentSeen(MediaNode n)
    {
        // a VPS local é medida pelo próprio app: não prova que o LiveKit dela está de pé
        if (n.Local || n.UsageName.Length == 0 || _sp.GetService(typeof(UsageMonitor)) is not UsageMonitor um) return null;
        var node = um.Nodes.FirstOrDefault(x => !x.Local && x.Name.Equals(n.UsageName, StringComparison.OrdinalIgnoreCase));
        return node?.Latest == null ? null : DateTime.UtcNow - node.LastSeen;
    }

    /// <summary>slow = a resposta não veio E o app só percebeu bem depois do limite (estava travado, não a VPS).</summary>
    /// <summary>
    /// v7.37: pergunta pelo caminho interno (direto, sem domínio/HTTPS quando o InternalUrl é o IP:7880) e, se ele falhar,
    /// pelo endereço público — a VPS só "não respondeu" se os dois caminhos falharem. Devolve também quanto demorou.
    /// </summary>
    static async Task<(bool Ok, bool Slow, int Ms, string Path)> Ping(MediaNode n)
    {
        var (ok, slow, ms) = await PingUrl(n.InternalUrl);
        if (ok) return (true, false, ms, "interno");
        var pub = PublicHttp(n.PublicUrl);
        if (pub.Length == 0 || pub.Equals(n.InternalUrl, StringComparison.OrdinalIgnoreCase)) return (false, slow, ms, "interno");
        var (ok2, slow2, ms2) = await PingUrl(pub);
        return ok2 ? (true, false, ms2, "público") : (false, slow && slow2, ms2, "nenhum");
    }
    static async Task<(bool Ok, bool Slow, int Ms)> PingUrl(string url)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            using var r = await Http.GetAsync(url + "/", cts.Token);
            return (r.IsSuccessStatusCode, false, (int)sw.ElapsedMilliseconds);
        }
        catch { return (false, sw.Elapsed > TimeSpan.FromSeconds(4.5), (int)sw.ElapsedMilliseconds); }
    }
    /// <summary>wss://voz.x → https://voz.x (a VPS de voz responde HTTP no mesmo endereço).</summary>
    static string PublicHttp(string pub)
    {
        pub = (pub ?? "").Trim().TrimEnd('/');
        if (pub.StartsWith("wss://", StringComparison.OrdinalIgnoreCase)) return "https://" + pub[6..];
        if (pub.StartsWith("ws://", StringComparison.OrdinalIgnoreCase)) return "http://" + pub[5..];
        return pub.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? pub : "";
    }

    /// <summary>Alguma VPS de voz no ar? (fora do ar → as salas novas usam o Tencent)</summary>
    public async Task<bool> Healthy()
    {
        foreach (var n in _nodes) if (await Check(n)) return true;
        return false;
    }

    // ── carga e prioridade ─────────────────────────────────────
    int ReservePct => Math.Clamp(_site.Current.PremiumReservePct, 0, 90);

    /// <summary>Última medição do agente de uso desta VPS (null = sem agente ou sem notícias há 2 min).</summary>
    UsageMonitor.Sample? SampleOf(MediaNode n)
    {
        if (_sp.GetService(typeof(UsageMonitor)) is not UsageMonitor um) return null;
        var node = n.Local ? um.Nodes.FirstOrDefault(x => x.Local) : um.Nodes.FirstOrDefault(x => x.Name.Equals(n.UsageName, StringComparison.OrdinalIgnoreCase));
        if (node?.Latest == null || DateTime.UtcNow - node.LastSeen > TimeSpan.FromMinutes(2)) return null;
        return node.Latest;
    }

    /// <summary>CPU/memória/rede da VPS passaram do limite do painel × fator (1 = limite cheio; Grátis usa 1 − reserva).</summary>
    bool OverLimit(MediaNode n, double factor, out string? why)
    {
        why = null;
        var s = SampleOf(n);
        if (s == null) return false;
        var v = _site.Current;
        if (s.CpuPct >= v.CpuLimitPct * factor) { why = $"CPU em {s.CpuPct:0}%"; return true; }
        if (s.MemPct >= v.MemLimitPct) { why = $"memória em {s.MemPct:0}%"; return true; }
        double net = Math.Max(s.NetInMbps, s.NetOutMbps);
        if (v.BandwidthLimitMbps > 0 && net >= v.BandwidthLimitMbps * v.BandwidthLimitPct / 100.0 * factor) { why = $"rede em {net:0} Mbps"; return true; }
        return false;
    }

    /// <summary>A VPS desta sala está no limite (câmera e tela vão para o Tencent, se o painel mandar).</summary>
    public bool RoomNodeOverloaded(int channelId) => NodeOfChannel(channelId) is { } n && OverLimit(n, 1, out _);

    /// <summary>Pessoas nas salas só de áudio desta VPS agora (+ quem acabou de receber o passe e ainda está entrando).</summary>
    public int People(MediaNode n)
    {
        int count = 0;
        foreach (var (ch, users, _) in VoiceTracker.Channels())
            if (_rooms.TryGetValue(ch, out var name) && name == n.Name && VoiceModes.Get(ch, true) == VoiceModes.Audio) count += users;
        var cut = DateTime.UtcNow.AddSeconds(-30);
        foreach (var (k, r) in _pending.ToArray())
        {
            if (r.At < cut || VoiceTracker.UserStillIn(k.Uid, k.Ch)) { _pending.TryRemove(k, out _); continue; }
            if (r.Node == n.Name) count++;
        }
        return count;
    }

    /// <summary>
    /// Cabe mais gente nesta VPS?
    ///  • prioridade (Premium, ou a sala inteira mudando de VPS): até o limite cheio (pessoas e CPU/rede);
    ///    numa sala que já está nesta VPS, só o número de pessoas conta (a sala não se divide).
    ///  • Grátis: só até (100% − reserva) — o resto fica para o Premium.
    /// </summary>
    bool Admits(MediaNode n, bool priority, int add, bool existingRoom)
    {
        if (!existingRoom && (n.Draining || (n.PremiumOnly && !priority))) return false;
        int cap = n.MaxPeople, people = People(n);
        if (priority) return (cap <= 0 || people + add <= cap) && (existingRoom || !OverLimit(n, 1, out _));
        double f = 1 - ReservePct / 100.0;
        return (cap <= 0 || people + add <= Math.Floor(cap * f)) && !OverLimit(n, f, out _);
    }

    /// <summary>Quanto a VPS está ocupada (0 = vazia, 1 = no limite) — a sala nova vai para a mais folgada.</summary>
    double Busy(MediaNode n)
    {
        int people = People(n);
        double r = n.MaxPeople > 0 ? (double)people / n.MaxPeople : people / 1000.0;
        if (SampleOf(n) is { } s)
        {
            var v = _site.Current;
            r = Math.Max(r, s.CpuPct / Math.Max(1, v.CpuLimitPct));
            if (v.BandwidthLimitMbps > 0) r = Math.Max(r, Math.Max(s.NetInMbps, s.NetOutMbps) / (v.BandwidthLimitMbps * v.BandwidthLimitPct / 100.0));
        }
        return r;
    }

    /// <param name="NoneUp">nenhuma VPS de voz respondendo: a sala vai para o Tencent (como antes, com uma VPS só)</param>
    public sealed record Placement(MediaNode? Node, string? Problem, bool Moved = false, bool NoneUp = false);

    /// <summary>
    /// Em que VPS a pessoa entra nesta sala.
    ///  • sala já aberta numa VPS no ar → a mesma (Grátis só se ainda couber fora da reserva);
    ///  • a VPS da sala caiu → a sala inteira vai para outra (Moved = avisar quem está nela para reconectar);
    ///  • sala nova → a VPS mais folgada que aceite (Premium prefere as VPS "só Premium").
    /// alreadyIn: a pessoa já está na sala (reconectando, troca de modo): nunca fica de fora da própria sala.
    /// </summary>
    public async Task<Placement> Place(int channelId, int userId, bool premium, bool alreadyIn, int? serverId = null)
    {
        if (!Enabled) return new(null, FullAll);
        await EnsureDiscovered();
        await _placeGate.WaitAsync();
        try
        {
            // v7.30: servidor com VPS de voz fixa
            if (serverId is int sid && _pins.TryGetValue(sid, out var pin) && Find(pin.Node) is { Valid: true } pn)
            {
                var cur0 = NodeOfChannel(channelId);
                bool keepElsewhere = cur0 != null && cur0 != pn && await Check(cur0);   // sala já aberta em outra VPS no ar: não divide a sala
                if (!keepElsewhere)
                {
                    if (await Check(pn, fresh: alreadyIn))
                    {
                        // a VPS é deste servidor: sem "só Premium", "não recebe salas novas" nem reserva — só o máximo de pessoas
                        if (!alreadyIn && pn.MaxPeople > 0 && People(pn) + 1 > pn.MaxPeople) return new(null, FullRoom);
                        bool movedPin = cur0 != null && cur0 != pn && VoiceTracker.ChannelCount(channelId) > (alreadyIn ? 1 : 0);
                        _rooms[channelId] = pn.Name;
                        Hold(channelId, userId, pn);
                        return new(pn, null, movedPin);
                    }
                    if (pin.OnDown == "unavailable")
                    {
                        if (cur0 == pn) _rooms.TryRemove(channelId, out _);
                        return new(null, PinnedDown);   // NoneUp = false: não vai para o Tencent
                    }
                    // "other": segue a escolha normal (a VPS fixa está fora do ar, então não é escolhida)
                }
            }
            bool moved = false;
            if (NodeOfChannel(channelId) is { } cur)
            {
                if (await Check(cur, fresh: alreadyIn))
                {
                    if (alreadyIn || Admits(cur, premium, 1, existingRoom: true)) { Hold(channelId, userId, cur); return new(cur, null); }
                    return new(null, premium ? FullRoom : FullRoomFree);
                }
                _rooms.TryRemove(channelId, out _);
                moved = VoiceTracker.ChannelCount(channelId) > (alreadyIn ? 1 : 0);
                _log.LogWarning("Servidor de voz {Node} fora do ar: a sala {Ch} vai para outro", cur.Name, channelId);
            }
            bool priority = premium || alreadyIn || moved;
            int group = Math.Max(1, VoiceTracker.ChannelCount(channelId) + (alreadyIn ? 0 : 1));
            var ranked = _nodes.Where(n => n.Valid && !n.Draining && (priority || !n.PremiumOnly))
                .OrderByDescending(n => premium && n.PremiumOnly)
                .ThenBy(Busy).ToList();
            bool anyUp = false;
            foreach (var n in ranked)
            {
                if (!await Check(n)) continue;
                anyUp = true;
                if (!Admits(n, priority, group, existingRoom: false)) continue;
                _rooms[channelId] = n.Name;
                Hold(channelId, userId, n);
                if (moved || _nodes.Count > 1) _log.LogInformation("Sala {Ch} → servidor de voz {Node}{Why}", channelId, n.Name, moved ? " (o anterior caiu)" : "");
                return new(n, null, moved);
            }
            if (!anyUp) foreach (var n in _nodes.Where(x => x.Valid && !ranked.Contains(x))) if (await Check(n)) { anyUp = true; break; }
            return new(null, priority ? FullAll : FullFree, moved, NoneUp: !anyUp);
        }
        finally { _placeGate.Release(); }
    }

    void Hold(int channelId, int userId, MediaNode n)
    {
        if (userId > 0 && !VoiceTracker.UserStillIn(userId, channelId)) _pending[(channelId, userId)] = (n.Name, DateTime.UtcNow);
    }

    /// <summary>
    /// Sala no Tencent quer voltar para só áudio: cabe a sala inteira numa VPS? (já reserva o lugar)
    /// Sala com lugar fixo numa VPS no ar volta para ela.
    /// </summary>
    public async Task<bool> PlaceGroup(int channelId)
    {
        if (!Enabled) return false;
        var p = await Place(channelId, 0, premium: true, alreadyIn: true);
        return p.Node != null;
    }

    /// <summary>Depois de um reinício: descobre em que VPS cada sala com gente já está (para ninguém cair numa sala partida).</summary>
    async Task EnsureDiscovered()
    {
        if (_discovered) return;
        if (_nodes.Count(n => n.Valid) <= 1) { _discovered = true; return; }
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            var work = Discover();
            if (await Task.WhenAny(work, Task.Delay(6000, cts.Token)) == work) await work;
        }
        catch { }
        _discovered = true;
    }

    public async Task Discover()
    {
        foreach (var (node, room, people) in await ListRoomsOn())
            if (people > 0 && !room.EndsWith("-tela", StringComparison.Ordinal) && ChannelOf(room) is int ch) _rooms.TryAdd(ch, node.Name);
    }

    /// <summary>
    /// Laço de vigia (a cada 10 s, pelo MediaNodeWatch): confere as VPS. As que caíram perdem as salas — devolve as salas
    /// com gente que precisam reconectar em outra VPS.
    /// </summary>
    public async Task<List<int>> Watch()
    {
        var orphans = new List<int>();
        if (_stopping.IsCancellationRequested) return orphans;
        foreach (var n in _nodes.Where(x => x.Valid))
        {
            if (await Check(n)) continue;
            if (_nodes.Count(x => x.Valid) <= 1) continue;   // só uma VPS: não tem para onde ir (o app cai para o Tencent sozinho)
            foreach (var (ch, name) in _rooms.ToArray())
            {
                if (name != n.Name) continue;
                _rooms.TryRemove(new KeyValuePair<int, string>(ch, name));
                if (VoiceTracker.ChannelCount(ch) > 0 && VoiceModes.Get(ch, true) == VoiceModes.Audio) orphans.Add(ch);
            }
        }
        return orphans;
    }

    /// <summary>Salas com câmera/tela numa VPS que passou do limite (para irem ao Tencent, se o painel mandar).</summary>
    public List<int> VideoRoomsOnHotNodes()
    {
        var hot = _nodes.Where(n => n.Valid && OverLimit(n, 1, out _)).Select(n => n.Name).ToHashSet();
        if (hot.Count == 0) return new();
        return VoiceTracker.Channels().Where(c => c.Video && _rooms.TryGetValue(c.ChannelId, out var n) && hot.Contains(n)).Select(c => c.ChannelId).ToList();
    }

    /// <summary>Para o painel: cada VPS de voz agora.</summary>
    public object Status() => new
    {
        ReservePct,
        Blips = _blips.Reverse().Take(20).Select(b => new { b.At, b.Reason, b.App }).ToList(),   // v7.37
        Nodes = _nodes.Select(n =>
        {
            int people = People(n);
            bool over = OverLimit(n, 1, out var why), freeOver = OverLimit(n, 1 - ReservePct / 100.0, out var whyFree);
            bool freeFull = n.MaxPeople > 0 && people >= Math.Floor(n.MaxPeople * (1 - ReservePct / 100.0));
            return new
            {
                n.Name, Url = n.PublicUrl, n.Valid, n.Healthy, n.DownSince, n.Doubt, n.Draining, n.PremiumOnly, n.MaxPeople, n.ConfigMaxPeople, n.ConfigPremiumOnly,
                n.UsageName, People = people, Rooms = _rooms.Count(r => r.Value == n.Name && VoiceTracker.ChannelCount(r.Key) > 0),
                Media = new { Rooms = n.LastLoad.Rooms, Participants = n.LastLoad.Participants, Video = n.LastLoad.Video, Audio = n.LastLoad.Audio },
                Busy = Math.Round(Busy(n) * 100), HasUsage = SampleOf(n) != null,
                n.LastMs, n.LastPath, Pings = n.Pings.TakeLast(90).Select(x => x.Ms).ToList(),   // v7.37: resposta app → VPS
                State = !n.Valid ? "não configurado" : !n.Healthy ? (n.CheckedAt == DateTime.MinValue ? "conferindo..." : "fora do ar") : n.Doubt != null ? "em dúvida: " + n.Doubt : n.Draining ? "não recebe salas novas"
                      : over || (n.MaxPeople > 0 && people >= n.MaxPeople) ? "cheio" + (why != null ? " (" + why + ")" : "")
                      : freeOver || freeFull ? "só Premium agora" + (whyFree != null ? " (" + whyFree + ")" : "") : "recebendo todos"
            };
        }).ToList()
    };

    // ── API do servidor de mídia (Twirp) ───────────────────────
    async Task<bool> CallOn(MediaNode n, string method, string room, object body, bool quiet)
    {
        var admin = Sign(n, "vyron-server", "", new Dictionary<string, object> { ["roomAdmin"] = true, ["room"] = room }, TimeSpan.FromMinutes(5));
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{n.InternalUrl}/twirp/livekit.RoomService/{method}")
            {
                Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", admin);
            using var r = await Http.SendAsync(req);
            if (!r.IsSuccessStatusCode && !quiet) _log.LogWarning("LiveKit {Node} {Method}: HTTP {Status}", n.Name, method, (int)r.StatusCode);
            return r.IsSuccessStatusCode;
        }
        catch (Exception ex) { if (!quiet) _log.LogWarning("LiveKit {Node} {Method}: {Error}", n.Name, method, ex.Message); return false; }
    }

    /// <summary>Na VPS da sala; sala sem VPS conhecida → tenta em todas (a que não tiver a sala responde "não encontrado").</summary>
    async Task<bool> Call(string method, string room, object body, bool quiet = false)
    {
        if (!Enabled) return false;
        if (ChannelOf(room) is int ch && NodeOfChannel(ch) is { } n) return await CallOn(n, method, room, body, quiet);
        bool any = false;
        foreach (var x in _nodes.Where(x => x.Valid && x.Healthy)) any |= await CallOn(x, method, room, body, quiet: true);
        return any;
    }

    async Task<JsonDocument?> Query(MediaNode n, string method, object body, Dictionary<string, object> grant)
    {
        if (!n.Valid) return null;
        var admin = Sign(n, "vyron-server", "", grant, TimeSpan.FromMinutes(5));
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{n.InternalUrl}/twirp/livekit.RoomService/{method}")
            {
                Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", admin);
            using var r = await Http.SendAsync(req);
            if (!r.IsSuccessStatusCode) return null;
            return JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        }
        catch { return null; }
    }

    static int IntOf(JsonElement e, params string[] names)
    {
        foreach (var name in names)
            if (e.TryGetProperty(name, out var v))
                return v.ValueKind == JsonValueKind.Number ? v.GetInt32() : int.TryParse(v.GetString(), out var i) ? i : 0;
        return 0;
    }

    /// <summary>v6.5: salas abertas em cada VPS de voz no ar (VPS, nome da sala, pessoas).</summary>
    public async Task<List<(MediaNode Node, string Room, int People)>> ListRoomsOn()
    {
        var list = new List<(MediaNode, string, int)>();
        foreach (var n in _nodes.Where(x => x.Valid))
        {
            if (!await Check(n)) continue;
            using var doc = await Query(n, "ListRooms", new { }, new Dictionary<string, object> { ["roomList"] = true });
            if (doc == null || !doc.RootElement.TryGetProperty("rooms", out var rooms)) continue;
            foreach (var r in rooms.EnumerateArray())
                if (r.TryGetProperty("name", out var nm) && nm.GetString() is string name) list.Add((n, name, IntOf(r, "numParticipants", "num_participants")));
        }
        return list;
    }

    /// <summary>v5.3: nomes das salas abertas agora (em todas as VPS de voz).</summary>
    public async Task<List<string>> ListRooms() => (await ListRoomsOn()).Select(x => x.Room).Distinct().ToList();

    /// <summary>v5.11: carga das VPS de voz agora — salas, pessoas e trilhas de vídeo/áudio publicadas (somadas; cada VPS guarda a sua).</summary>
    public async Task<(int Rooms, int Participants, int VideoTracks, int AudioTracks)> Load()
    {
        var per = _nodes.ToDictionary(n => n.Name, _ => (Rooms: 0, People: 0, Video: 0, Audio: 0));
        foreach (var (node, room, _) in await ListRoomsOn())
        {
            var t = per[node.Name]; t.Rooms++;
            using var doc = await Query(node, "ListParticipants", new { room }, new Dictionary<string, object> { ["roomAdmin"] = true, ["room"] = room });
            if (doc != null && doc.RootElement.TryGetProperty("participants", out var ps))
                foreach (var p in ps.EnumerateArray())
                {
                    t.People++;
                    if (!p.TryGetProperty("tracks", out var ts) || ts.ValueKind != JsonValueKind.Array) continue;
                    foreach (var tr in ts.EnumerateArray())
                    {
                        bool isVideo = tr.TryGetProperty("type", out var ty) &&
                            (ty.ValueKind == JsonValueKind.Number ? ty.GetInt32() == 1 : (ty.GetString() ?? "").Contains("VIDEO", StringComparison.OrdinalIgnoreCase));
                        if (isVideo) t.Video++; else t.Audio++;
                    }
                }
            per[node.Name] = t;
        }
        foreach (var n in _nodes) if (per.TryGetValue(n.Name, out var t)) n.LastLoad = (t.Rooms, t.People, t.Video, t.Audio);
        return (per.Values.Sum(x => x.Rooms), per.Values.Sum(x => x.People), per.Values.Sum(x => x.Video), per.Values.Sum(x => x.Audio));
    }

    /// <summary>v7.81: o que cada pessoa publica agora no servidor de voz (painel "Online agora").</summary>
    public sealed record MediaPresence(int UserId, string Room, string Node, bool Mic, bool MicMuted, bool Camera, bool Screen, bool ScreenAudio, DateTimeOffset JoinedAt);

    static readonly SemaphoreSlim _snapGate = new(1, 1);
    static (DateTime At, List<MediaPresence> List) _snap = (DateTime.MinValue, new());

    /// <summary>v7.81: quem está em cada sala (de servidor, de chamada ou de tela) em todas as VPS de voz, com as trilhas
    /// publicadas (microfone, câmera, tela, som da tela). Guardado por 5 s para o painel não consultar as VPS a cada clique.</summary>
    public async Task<List<MediaPresence>> MediaSnapshot()
    {
        if (DateTime.UtcNow - _snap.At < TimeSpan.FromSeconds(5)) return _snap.List;
        await _snapGate.WaitAsync();
        try
        {
            if (DateTime.UtcNow - _snap.At < TimeSpan.FromSeconds(5)) return _snap.List;
            var list = new List<MediaPresence>();
            foreach (var (node, room, people) in await ListRoomsOn())
            {
                if (people <= 0) continue;
                using var doc = await Query(node, "ListParticipants", new { room }, new Dictionary<string, object> { ["roomAdmin"] = true, ["room"] = room });
                if (doc == null || !doc.RootElement.TryGetProperty("participants", out var ps) || ps.ValueKind != JsonValueKind.Array) continue;
                foreach (var p in ps.EnumerateArray())
                {
                    var id = p.TryGetProperty("identity", out var i) ? i.GetString() ?? "" : "";
                    if (IsNativeViewer(id)) continue;   // a página escondida da voz nativa só assiste
                    var us = id.IndexOf('_');
                    if (!id.StartsWith('u') || us < 2 || !int.TryParse(id[1..us], out var uid)) continue;
                    bool mic = false, micMuted = false, cam = false, screen = false, screenAudio = false;
                    if (p.TryGetProperty("tracks", out var ts) && ts.ValueKind == JsonValueKind.Array)
                        foreach (var tr in ts.EnumerateArray())
                        {
                            string src = "";
                            if (tr.TryGetProperty("source", out var so))
                                src = so.ValueKind == JsonValueKind.Number ? so.GetInt32() switch { 1 => "CAMERA", 2 => "MICROPHONE", 3 => "SCREEN_SHARE", 4 => "SCREEN_SHARE_AUDIO", _ => "" }
                                    : (so.GetString() ?? "").ToUpperInvariant();
                            bool video = tr.TryGetProperty("type", out var ty) && (ty.ValueKind == JsonValueKind.Number ? ty.GetInt32() == 1 : (ty.GetString() ?? "").Contains("VIDEO", StringComparison.OrdinalIgnoreCase));
                            bool muted = tr.TryGetProperty("muted", out var mu) && mu.ValueKind == JsonValueKind.True;
                            switch (src)
                            {
                                case "MICROPHONE": mic = true; micMuted = muted; break;
                                case "CAMERA": cam |= !muted; break;
                                case "SCREEN_SHARE": screen |= !muted; break;
                                case "SCREEN_SHARE_AUDIO": screenAudio |= !muted; break;
                                default: if (video) screen |= !muted; else { mic = true; micMuted = muted; } break;
                            }
                        }
                    if (IsNativeScreen(id)) screen = true;   // tela nativa ("u12_ana.tela") é a tela da pessoa
                    long joined = 0;
                    if (p.TryGetProperty("joinedAt", out var j) || p.TryGetProperty("joined_at", out j))
                        joined = j.ValueKind == JsonValueKind.Number ? j.GetInt64() : long.TryParse(j.GetString(), out var jv) ? jv : 0;
                    list.Add(new MediaPresence(uid, room, node.Name, mic, micMuted, cam, screen, screenAudio, DateTimeOffset.FromUnixTimeSeconds(joined)));
                }
            }
            _snap = (DateTime.UtcNow, list);
            return list;
        }
        catch { return _snap.List; }
        finally { _snapGate.Release(); }
    }

    /// <summary>v6.5: (identidade, entrou em) de quem está numa sala numa VPS.</summary>
    public async Task<List<(string Identity, DateTimeOffset JoinedAt)>> ListParticipants(MediaNode n, string room)
    {
        using var doc = await Query(n, "ListParticipants", new { room }, new Dictionary<string, object> { ["roomAdmin"] = true, ["room"] = room });
        var list = new List<(string, DateTimeOffset)>();
        if (doc == null || !doc.RootElement.TryGetProperty("participants", out var ps)) return list;
        foreach (var p in ps.EnumerateArray())
        {
            var id = p.TryGetProperty("identity", out var i) ? i.GetString() ?? "" : "";
            long joined = 0;
            if (p.TryGetProperty("joinedAt", out var j) || p.TryGetProperty("joined_at", out j))
                joined = j.ValueKind == JsonValueKind.Number ? j.GetInt64() : long.TryParse(j.GetString(), out var v) ? v : 0;
            if (id.Length > 0) list.Add((id, DateTimeOffset.FromUnixTimeSeconds(joined)));
        }
        return list;
    }

    /// <summary>v5.3: quem está numa sala (somando as VPS onde ela existir).</summary>
    public async Task<List<(string Identity, DateTimeOffset JoinedAt)>> ListParticipants(string room)
    {
        if (ChannelOf(room) is int ch && NodeOfChannel(ch) is { } pinned && pinned.Healthy) return await ListParticipants(pinned, room);
        var all = new List<(string, DateTimeOffset)>();
        foreach (var n in _nodes.Where(x => x.Valid && x.Healthy)) all.AddRange(await ListParticipants(n, room));
        return all;
    }

    /// <summary>v6.5: tira alguém de uma sala numa VPS específica (sala aberta na VPS errada).</summary>
    public Task<bool> RemoveFrom(MediaNode n, string room, string identity) => CallOn(n, "RemoveParticipant", room, new { room, identity }, quiet: true);

    /// <summary>v5.3: tira alguém de uma sala qualquer (pelo nome).</summary>
    public Task<bool> RemoveFrom(string room, string identity) => Call("RemoveParticipant", room, new { room, identity }, quiet: true);

    /// <summary>Silenciar/ensurdecer no servidor de mídia (vale mesmo se o app da pessoa for modificado).</summary>
    public async Task<bool> SetPermissions(int channelId, string identity, bool mute, bool deafen, bool allowCamera = false, bool allowScreen = false)
    {
        var sources = new List<string> { "MICROPHONE" };
        if (allowCamera) sources.Add("CAMERA");
        if (allowScreen) { sources.Add("SCREEN_SHARE"); sources.Add("SCREEN_SHARE_AUDIO"); }
        var ok = await Call("UpdateParticipant", RoomName(channelId), new
        {
            room = RoomName(channelId), identity,
            permission = new { canPublish = !mute && !deafen, canSubscribe = !deafen, canPublishData = false, canPublishSources = sources.ToArray() }
        });
        // v5.2: o som da tela também (a pessoa pode não estar nessa sala: o LiveKit responde "não encontrado", tudo bem)
        await Call("UpdateParticipant", ScreenRoomName(channelId), new
        {
            room = ScreenRoomName(channelId), identity,
            permission = new { canPublish = !mute && !deafen, canSubscribe = !deafen, canPublishData = false, canPublishSources = new[] { "SCREEN_SHARE_AUDIO" } }
        }, quiet: true);
        // v6.44: silenciado/ensurdecido (ou sem tela no plano) → a tela nativa sai da sala (o app pede um passe novo se puder)
        if (mute || deafen || !allowScreen) await Call("RemoveParticipant", RoomName(channelId), new { room = RoomName(channelId), identity = identity + NativeScreenSuffix }, quiet: true);
        return ok;
    }

    /// <summary>v5.2: tira a pessoa só da sala do som das telas.</summary>
    public Task<bool> RemoveFromScreenRoom(int channelId, string identity) =>
        Call("RemoveParticipant", ScreenRoomName(channelId), new { room = ScreenRoomName(channelId), identity }, quiet: true);

    /// <summary>Tira a pessoa da sala de voz.</summary>
    public async Task<bool> Remove(int channelId, string identity)
    {
        var ok = await Call("RemoveParticipant", RoomName(channelId), new { room = RoomName(channelId), identity });
        // v6.96: a página escondida da voz nativa e a tela nativa saem junto (se não existirem, o LiveKit responde "não encontrado")
        await Call("RemoveParticipant", RoomName(channelId), new { room = RoomName(channelId), identity = identity + NativeViewerSuffix }, quiet: true);
        await Call("RemoveParticipant", RoomName(channelId), new { room = RoomName(channelId), identity = identity + NativeScreenSuffix }, quiet: true);
        await Call("RemoveParticipant", ScreenRoomName(channelId), new { room = ScreenRoomName(channelId), identity }, quiet: true);
        return ok;
    }
}

/// <summary>
/// v6.5 — Vigia das VPS de voz (a cada 10 s):
///  • VPS caiu → as salas dela vão para outra VPS e quem está nelas reconecta sozinho ("VoiceRefresh");
///  • VPS de uma sala com câmera/tela passou do limite → a sala vai para o Tencent (se o painel mandar).
/// </summary>
public sealed class MediaNodeWatch(LiveKitService livekit, SiteConfig site, IServiceProvider services, ILogger<MediaNodeWatch> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var _bg = Vyron.Server.Data.DbSetup.Background();   // v7.40: conexões do banco do grupo das tarefas de fundo
        try { await Task.Delay(TimeSpan.FromSeconds(20), stop); } catch (TaskCanceledException) { return; }
        int tick = 0;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                if (livekit.Enabled)
                {
                    var orphans = await livekit.Watch();
                    if (orphans.Count > 0)
                    {
                        using var scope = services.CreateScope();
                        var hub = scope.ServiceProvider.GetRequiredService<IHubContext<ChatHub>>();
                        foreach (var ch in orphans)
                        {
                            log.LogWarning("Sala {Ch}: o servidor de voz caiu — todos reconectam em outro", ch);
                            var conns = VoiceTracker.ConnectionsIn(ch);
                            if (conns.Count > 0) await hub.Clients.Clients(conns).SendAsync("VoiceRefresh", ch, stop);
                        }
                    }
                    if (site.VideoOnOwnServer && site.Current.AutoFallback && !TencentHealth.Suspended && Features.TencentFallbackOn)   // v7.37
                        foreach (var ch in livekit.VideoRoomsOnHotNodes())
                            if (VoiceModes.Get(ch, true) == VoiceModes.Audio) await VoiceModes.Set(ch, VoiceModes.Video);
                    if (++tick % 6 == 0 && livekit.Nodes.Count > 1) await livekit.Discover();   // a cada 1 min
                }
            }
            catch (Exception ex) { log.LogWarning("Vigia dos servidores de voz: {Error}", ex.Message); }
            try { await Task.Delay(TimeSpan.FromSeconds(10), stop); } catch (TaskCanceledException) { break; }
        }
    }
}
