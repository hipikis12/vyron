using System.IO;
using System.Net.Http;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Vyron;

/// <summary>
/// v7.48 — chat de outras plataformas no Estúdio (junto com o do TikTok): comentários, presentes e inscrições chegam
/// no mesmo formato ({kind, name, text, gift, count, diamonds} + src) e valem para a voz, os jogos do chat e a lista no vídeo.
/// • Twitch: chat oficial e aberto (IRC por WebSocket), só leitura, sem login e sem chave.
/// • YouTube: API oficial (YouTube Data API v3) com a chave da própria pessoa (cota grátis dela), guardada
///   criptografada neste PC (DPAPI), como a da IA. A página do Estúdio nunca recebe a chave.
/// Tudo o que chega é limpo aqui (tamanho, caracteres de controle) e limitado a 40 por segundo.
/// </summary>
internal abstract class StudioChatSource : IDisposable
{
    public event Action<JsonObject>? ChatEvent;
    /// <summary>Situação: "abrindo", "procurando", "eventos", "erro", "fechado" + texto para a pessoa.</summary>
    public event Action<string, string>? StatusChanged;
    protected readonly CancellationTokenSource Cts = new();
    int _second; long _secondStart;
    public abstract string Src { get; }

    protected void Emit(JsonObject ev)
    {
        long now = Environment.TickCount64;
        if (now - _secondStart >= 1000) { _secondStart = now; _second = 0; }
        if (++_second > 40) return;
        ev["src"] = Src;
        try { ChatEvent?.Invoke(ev); } catch { }
    }
    protected void Status(string mode, string text) { try { StatusChanged?.Invoke(mode, text); } catch { } }
    public abstract void Start();
    public void Dispose() { try { Cts.Cancel(); } catch { } }

    protected static string Clean(string? s, int max)
    {
        s = Regex.Replace(s ?? "", @"[\u0000-\u001f\u007f‪-‮⁦-⁩]", " ").Trim();
        return s.Length > max ? s[..max] : s;
    }

    public static string LogPath => Path.Combine(AppPaths.LocalAppData, "VYRON", "chat-plataformas.log");
    static readonly object LogLock = new();
    protected static void Log(string line)
    {
        try
        {
            lock (LogLock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                var fi = new FileInfo(LogPath);
                if (fi.Exists && fi.Length > 256 * 1024) File.Delete(LogPath);
                File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}\r\n", Encoding.UTF8);
            }
        }
        catch { }
    }
}

/// <summary>Twitch: lê o chat aberto do canal (usuário anônimo "justinfan", como os sites de chat para live).</summary>
internal sealed class TwitchChatSource : StudioChatSource
{
    readonly string _channel;
    public TwitchChatSource(string channel) { _channel = channel; }
    public override string Src => "twitch";

    /// <summary>Nome do canal (aceita o endereço twitch.tv/nome ou @nome), ou null.</summary>
    public static string? CleanChannel(string? s)
    {
        s = (s ?? "").Trim();
        var m = Regex.Match(s, @"twitch\.tv/([A-Za-z0-9_]{3,25})", RegexOptions.IgnoreCase);
        if (m.Success) s = m.Groups[1].Value;
        s = s.TrimStart('@', '#');
        return Regex.IsMatch(s, "^[A-Za-z0-9_]{3,25}$") ? s.ToLowerInvariant() : null;
    }

    public override void Start() => _ = Task.Run(Run);

    async Task Run()
    {
        var ct = Cts.Token;
        int wait = 2;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var ws = new ClientWebSocket();
                ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
                Status("abrindo", $"Conectando no chat de twitch.tv/{_channel}…");
                using (var to = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    to.CancelAfter(15000);
                    await ws.ConnectAsync(new Uri("wss://irc-ws.chat.twitch.tv:443"), to.Token);
                }
                await Send(ws, "CAP REQ :twitch.tv/tags twitch.tv/commands", ct);
                await Send(ws, "NICK justinfan" + RandomNumberGenerator.GetInt32(10000, 99999), ct);
                await Send(ws, "JOIN #" + _channel, ct);
                Log($"twitch: conectado, entrando em #{_channel}");
                var buf = new byte[16384];
                using var ms = new MemoryStream();
                while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    var r = await ws.ReceiveAsync(buf, ct);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    ms.Write(buf, 0, r.Count);
                    if (ms.Length > 512 * 1024) { ms.SetLength(0); continue; }
                    if (!r.EndOfMessage) continue;
                    var text = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
                    ms.SetLength(0);
                    foreach (var line in text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
                        if (await Handle(ws, line, ct)) wait = 2;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { Log("twitch: caiu: " + ex.Message); }
            if (ct.IsCancellationRequested) break;
            Status("procurando", "A conexão com a Twitch caiu. Tentando de novo…");
            try { await Task.Delay(TimeSpan.FromSeconds(wait), ct); } catch { break; }
            wait = Math.Min(30, wait * 2);
        }
        Status("fechado", "Desligado.");
    }

    static Task Send(ClientWebSocket ws, string line, CancellationToken ct) =>
        ws.SendAsync(Encoding.UTF8.GetBytes(line + "\r\n"), WebSocketMessageType.Text, true, ct);

    /// <summary>Uma linha do IRC. true = chegou algo do canal (a conexão está boa).</summary>
    internal async Task<bool> Handle(ClientWebSocket ws, string line, CancellationToken ct)
    {
        if (line.StartsWith("PING", StringComparison.Ordinal)) { await Send(ws, "PONG" + line[4..], ct); return false; }
        var tags = new Dictionary<string, string>();
        int i = 0;
        if (line.StartsWith('@'))
        {
            int sp = line.IndexOf(' '); if (sp < 0) return false;
            foreach (var kv in line[1..sp].Split(';'))
            {
                int eq = kv.IndexOf('=');
                if (eq > 0) tags[kv[..eq]] = Unescape(kv[(eq + 1)..]);
            }
            i = sp + 1;
        }
        string prefix = "";
        if (i < line.Length && line[i] == ':') { int sp = line.IndexOf(' ', i); if (sp < 0) return false; prefix = line[(i + 1)..sp]; i = sp + 1; }
        int cmdEnd = line.IndexOf(' ', i);
        var cmd = cmdEnd < 0 ? line[i..] : line[i..cmdEnd];
        int tr = line.IndexOf(" :", i, StringComparison.Ordinal);
        var trailing = tr >= 0 ? line[(tr + 2)..] : "";
        string Name() => Clean(tags.GetValueOrDefault("display-name") is { Length: > 0 } dn ? dn : prefix.Split('!')[0], 40);
        switch (cmd)
        {
            case "366":
            case "ROOMSTATE":
                Status("eventos", $"Lendo o chat da Twitch (twitch.tv/{_channel}).");
                return true;
            case "NOTICE":
                if (trailing.Contains("suspended", StringComparison.OrdinalIgnoreCase) || trailing.Contains("does not exist", StringComparison.OrdinalIgnoreCase))
                    Status("erro", $"A Twitch não achou o canal twitch.tv/{_channel}.");
                Log("twitch: aviso: " + Clean(trailing, 120));
                return false;
            case "PRIVMSG":
                {
                    var text = trailing;
                    if (text.StartsWith("\u0001ACTION ", StringComparison.Ordinal)) text = text[8..].TrimEnd('\u0001');
                    text = Clean(text, 300);
                    var name = Name();
                    int bits = int.TryParse(tags.GetValueOrDefault("bits"), out var b) ? Math.Clamp(b, 0, 1000000) : 0;
                    if (bits > 0) Emit(new JsonObject { ["kind"] = "gift", ["name"] = name, ["gift"] = "Bits", ["count"] = 1, ["diamonds"] = bits });
                    if (text.Length > 0) Emit(new JsonObject { ["kind"] = "chat", ["name"] = name, ["text"] = text });
                    return true;
                }
            case "USERNOTICE":
                {
                    var id = tags.GetValueOrDefault("msg-id") ?? "";
                    var name = Name();
                    int tier = (tags.GetValueOrDefault("msg-param-sub-plan") ?? "") switch { "2000" => 2, "3000" => 5, _ => 1 };
                    if (id is "sub" or "resub")
                        Emit(new JsonObject { ["kind"] = "gift", ["name"] = name, ["gift"] = "Inscrição", ["count"] = 1, ["diamonds"] = 500 * tier });
                    else if (id == "submysterygift")
                    {
                        int n = int.TryParse(tags.GetValueOrDefault("msg-param-mass-gift-count"), out var c) ? Math.Clamp(c, 1, 1000) : 1;
                        Emit(new JsonObject { ["kind"] = "gift", ["name"] = name, ["gift"] = "Inscrições de presente", ["count"] = n, ["diamonds"] = 500 * tier });
                    }
                    else if (id == "subgift" && !tags.ContainsKey("msg-param-community-gift-id"))
                        Emit(new JsonObject { ["kind"] = "gift", ["name"] = name, ["gift"] = "Inscrição de presente", ["count"] = 1, ["diamonds"] = 500 * tier });
                    var said = Clean(trailing, 300);   // mensagem junto da inscrição
                    if (said.Length > 0 && id is "resub") Emit(new JsonObject { ["kind"] = "chat", ["name"] = name, ["text"] = said });
                    return true;
                }
        }
        return false;
    }

    static string Unescape(string v) => v.Replace(@"\s", " ").Replace(@"\:", ";").Replace(@"\r", "").Replace(@"\n", "").Replace(@"\\", @"\");
}

/// <summary>Chave da API do YouTube da própria pessoa (criptografada para o usuário do Windows).</summary>
internal static class StudioYouTubeKey
{
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("VYRON-studio-youtube-v1");
    static string KeyPath => Path.Combine(AppPaths.LocalAppData, "VYRON", "studio-youtube.dat");
    public static bool HasKey => File.Exists(KeyPath);
    public static string? SaveKey(string? key)
    {
        key = (key ?? "").Trim();
        try
        {
            if (key.Length == 0) { File.Delete(KeyPath); return null; }
            if (key.Length is < 20 or > 100 || !Regex.IsMatch(key, "^[A-Za-z0-9_-]+$")) return "Essa chave não parece certa (cole só a chave da API, começa com AIza…).";
            Directory.CreateDirectory(Path.GetDirectoryName(KeyPath)!);
            File.WriteAllBytes(KeyPath, ProtectedData.Protect(Encoding.UTF8.GetBytes(key), Entropy, DataProtectionScope.CurrentUser));
            return null;
        }
        catch (Exception ex) { return "Não deu para salvar a chave: " + ex.Message; }
    }
    public static string? Load()
    {
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(KeyPath), Entropy, DataProtectionScope.CurrentUser)); }
        catch { return null; }
    }
}

/// <summary>
/// YouTube: acha a live (pelo link, pelo id do vídeo ou pelo @ do canal), pega o chat ao vivo e lê as mensagens novas
/// no ritmo que o YouTube pede (no mínimo a cada 8 s, para a cota grátis durar a live inteira).
/// </summary>
internal sealed class YouTubeChatSource : StudioChatSource
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    const string Api = "https://www.googleapis.com/youtube/v3/";
    readonly string _input;
    public YouTubeChatSource(string input) { _input = input; }
    public override string Src => "youtube";

    /// <summary>Id do vídeo (11 caracteres) ou o @ do canal; null se não der para entender.</summary>
    public static (string? video, string? handle) Parse(string? s)
    {
        s = (s ?? "").Trim();
        var m = Regex.Match(s, @"(?:youtube\.com/(?:watch\?(?:.*&)?v=|live/|shorts/|embed/)|youtu\.be/)([A-Za-z0-9_-]{11})", RegexOptions.IgnoreCase);
        if (m.Success) return (m.Groups[1].Value, null);
        if (Regex.IsMatch(s, "^[A-Za-z0-9_-]{11}$") && !s.StartsWith('@')) return (s, null);
        m = Regex.Match(s, @"(?:youtube\.com/)?@([A-Za-z0-9._-]{3,30})", RegexOptions.IgnoreCase);
        if (m.Success) return (null, m.Groups[1].Value);
        return (null, null);
    }

    public override void Start() => _ = Task.Run(Run);

    sealed class YtError(string reason, string message) : Exception(message) { public string Reason { get; } = reason; }

    static JsonNode? First(JsonNode? n) => n is JsonArray a && a.Count > 0 ? a[0] : null;
    /// <summary>Texto de um campo (número ou texto), sem exceção.</summary>
    static string? Str(JsonNode? n) => n is JsonValue v ? (v.TryGetValue<string>(out var s) ? s : v.ToString()) : null;
    static async Task<JsonObject> Get(string path, CancellationToken ct)
    {
        using var res = await Http.GetAsync(Api + path, ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        JsonObject? j = null;
        try { j = JsonNode.Parse(body) as JsonObject; } catch { }
        if (!res.IsSuccessStatusCode)
        {
            var reason = Str(First(j?["error"]?["errors"])?["reason"]) ?? ((int)res.StatusCode).ToString();
            throw new YtError(reason, Clean(Str(j?["error"]?["message"]) ?? res.ReasonPhrase ?? "erro", 160));
        }
        return j ?? new JsonObject();
    }

    async Task Run()
    {
        var ct = Cts.Token;
        var key = StudioYouTubeKey.Load();
        if (string.IsNullOrEmpty(key)) { Status("erro", "Coloque a sua chave da API do YouTube (Google Cloud) aqui no Estúdio."); return; }
        var k = Uri.EscapeDataString(key);
        var (video, handle) = Parse(_input);
        if (video == null && handle == null) { Status("erro", "Cole o link da sua live do YouTube (ou o @ do canal)."); return; }
        try
        {
            string? chatId = null;
            int searches = 0;
            while (chatId == null && !ct.IsCancellationRequested)
            {
                if (video == null && handle != null)
                {
                    // o @ do canal → a live que está no ar (a busca custa 100 da cota: no máximo a cada 2 min)
                    Status("procurando", $"Procurando a live de @{handle}…");
                    var ch = await Get($"channels?part=id&forHandle=%40{Uri.EscapeDataString(handle)}&key={k}", ct);
                    var cid = Str(First(ch["items"])?["id"]);
                    if (cid == null) { Status("erro", $"O YouTube não achou o canal @{handle}."); return; }
                    var se = await Get($"search?part=id&channelId={Uri.EscapeDataString(cid)}&eventType=live&type=video&maxResults=1&key={k}", ct);
                    video = Str(First(se["items"])?["id"]?["videoId"]);
                    if (video == null)
                    {
                        if (++searches > 15) { Status("erro", "A live não começou. Quando estiver no ar, conecte de novo (ou cole o link da live)."); return; }
                        Status("procurando", $"@{handle} ainda não está ao vivo. Procurando de novo em 2 minutos (ou cole o link da live).");
                        await Task.Delay(TimeSpan.FromMinutes(2), ct);
                        continue;
                    }
                }
                var v = await Get($"videos?part=liveStreamingDetails,snippet&id={video}&key={k}", ct);
                chatId = Str(First(v["items"])?["liveStreamingDetails"]?["activeLiveChatId"]);
                if (chatId == null)
                {
                    Status("procurando", "Essa live ainda não está no ar (ou o chat está desligado). Tentando de novo em 1 minuto.");
                    if (handle != null) video = null;
                    await Task.Delay(TimeSpan.FromMinutes(1), ct);
                }
                else Log("youtube: chat encontrado: " + Clean(Str(First(v["items"])?["snippet"]?["title"]), 80));
            }
            if (chatId == null) return;
            Status("eventos", "Lendo o chat do YouTube.");
            string? page = null; bool first = true; int fails = 0;
            while (!ct.IsCancellationRequested)
            {
                JsonObject r;
                try
                {
                    r = await Get($"liveChat/messages?liveChatId={Uri.EscapeDataString(chatId)}&part=snippet,authorDetails&maxResults=200" + (page != null ? "&pageToken=" + Uri.EscapeDataString(page) : "") + $"&key={k}", ct);
                    fails = 0;
                }
                catch (YtError e) when (e.Reason is "liveChatEnded" or "liveChatNotFound" or "liveChatDisabled") { Status("fechado", "A live do YouTube terminou."); return; }
                catch (YtError) { throw; }
                catch (Exception ex) when (ex is not OperationCanceledException && ++fails < 6)
                {
                    Status("procurando", "Sem resposta do YouTube. Tentando de novo…");
                    await Task.Delay(TimeSpan.FromSeconds(10), ct);
                    continue;
                }
                page = Str(r["nextPageToken"]) ?? page;
                if (!first && r["items"] is JsonArray items) foreach (var it in items) { try { Item(it); } catch { } }   // a 1ª página é o que já estava no chat (não repete)
                if (first) { first = false; Status("eventos", "Lendo o chat do YouTube."); }
                int ms = int.TryParse(Str(r["pollingIntervalMillis"]), out var pm) ? pm : 8000;
                await Task.Delay(Math.Clamp(ms, 8000, 30000), ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (YtError e)
        {
            Log($"youtube: {e.Reason}: {e.Message}");
            Status("erro", e.Reason switch
            {
                "quotaExceeded" or "dailyLimitExceeded" => "A cota grátis do dia da sua chave do YouTube acabou. Ela volta amanhã (horário do Pacífico).",
                "keyInvalid" or "badRequest" or "400" => "A chave do YouTube não é válida. Confira a chave (YouTube Data API v3 ligada no Google Cloud).",
                "accessNotConfigured" or "forbidden" or "403" => "Ligue a \"YouTube Data API v3\" no projeto do Google Cloud dessa chave.",
                _ => "O YouTube recusou: " + e.Message
            });
            return;
        }
        catch (Exception ex) { Log("youtube: " + ex.Message); Status("erro", "Não deu para ler o chat do YouTube: " + Clean(ex.Message, 120)); return; }
        Status("fechado", "Desligado.");
    }

    internal void Item(JsonNode? it)
    {
        var sn = it?["snippet"]; if (sn == null) return;
        var name = Clean(Str(it!["authorDetails"]?["displayName"]), 40);
        if (name.Length == 0) return;
        var type = Str(sn["type"]) ?? "";
        long Micros(JsonNode? d) => long.TryParse(Str(d?["amountMicros"]), out var v) ? v : 0;
        switch (type)
        {
            case "textMessageEvent":
                {
                    var text = Clean(Str(sn["displayMessage"]) ?? Str(sn["textMessageDetails"]?["messageText"]), 300);
                    if (text.Length > 0) Emit(new JsonObject { ["kind"] = "chat", ["name"] = name, ["text"] = text });
                    break;
                }
            case "superChatEvent":
                {
                    var d = sn["superChatDetails"];
                    Emit(new JsonObject { ["kind"] = "gift", ["name"] = name, ["gift"] = "Super Chat", ["count"] = 1, ["diamonds"] = (int)Math.Clamp(Micros(d) / 10000, 1, 1000000) });
                    var said = Clean(Str(d?["userComment"]), 300);
                    if (said.Length > 0) Emit(new JsonObject { ["kind"] = "chat", ["name"] = name, ["text"] = said });
                    break;
                }
            case "superStickerEvent":
                Emit(new JsonObject { ["kind"] = "gift", ["name"] = name, ["gift"] = "Super Sticker", ["count"] = 1, ["diamonds"] = (int)Math.Clamp(Micros(sn["superStickerDetails"]) / 10000, 1, 1000000) });
                break;
            case "newSponsorEvent":
            case "memberMilestoneChatEvent":
                Emit(new JsonObject { ["kind"] = "gift", ["name"] = name, ["gift"] = "Membro", ["count"] = 1, ["diamonds"] = 500 });
                break;
            case "membershipGiftingEvent":
                {
                    int n = int.TryParse(Str(sn["membershipGiftingDetails"]?["giftMembershipsCount"]), out var gn) ? gn : 1;
                    Emit(new JsonObject { ["kind"] = "gift", ["name"] = name, ["gift"] = "Membros de presente", ["count"] = Math.Clamp(n, 1, 1000), ["diamonds"] = 500 });
                    break;
                }
        }
    }
}

/// <summary>
/// v7.49 — Kick: lê o chat público do canal pelo mesmo canal em tempo real que o site da Kick usa (Pusher), só leitura,
/// sem login e sem chave. O número da sala do chat vem de kick.com/api/v2/channels/{canal}; se o site barrar o pedido
/// direto, o Estúdio abre essa mesma página num navegador escondido (perfil próprio, só kick.com) e lê o número de lá.
/// Não é o caminho oficial (o oficial exige app de desenvolvedor + servidor público): se a Kick mudar, a leitura pode parar.
/// </summary>
internal sealed class KickChatSource : StudioChatSource
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    const string PusherUrl = "wss://ws-us2.pusher.com/app/32cbd69e4b950bf97679?protocol=7&client=js&version=8.4.0&flash=false";
    readonly string _slug;
    readonly Func<string, Task<string?>>? _browserFetch;
    public KickChatSource(string slug, Func<string, Task<string?>>? browserFetch) { _slug = slug; _browserFetch = browserFetch; }
    public override string Src => "kick";

    /// <summary>Nome do canal (aceita kick.com/canal ou @canal), ou null.</summary>
    public static string? CleanChannel(string? s)
    {
        s = (s ?? "").Trim();
        var m = Regex.Match(s, @"kick\.com/([A-Za-z0-9_-]{2,25})", RegexOptions.IgnoreCase);
        if (m.Success) s = m.Groups[1].Value;
        s = s.TrimStart('@');
        return Regex.IsMatch(s, "^[A-Za-z0-9_-]{2,25}$") ? s.ToLowerInvariant() : null;
    }

    public override void Start() => _ = Task.Run(Run);

    internal static long? ChatroomId(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var n = JsonNode.Parse(json)?["chatroom"]?["id"];
            if (n is JsonValue v && (v.TryGetValue<long>(out var id) || long.TryParse(v.ToString(), out id)) && id > 0) return id;
        }
        catch { }
        var m = Regex.Match(json, "\"chatroom\"\\s*:\\s*\\{[^{}]*?\"id\"\\s*:\\s*(\\d{1,15})");
        return m.Success && long.TryParse(m.Groups[1].Value, out var x) && x > 0 ? x : null;
    }

    async Task<long?> FindRoom(CancellationToken ct)
    {
        var url = $"https://kick.com/api/v2/channels/{_slug}";
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("User-Agent", "Chatterino7");
            req.Headers.TryAddWithoutValidation("Accept", "application/json");
            using var res = await Http.SendAsync(req, ct);
            if (res.StatusCode == System.Net.HttpStatusCode.NotFound) return -1;
            if (res.IsSuccessStatusCode) { var id = ChatroomId(await res.Content.ReadAsStringAsync(ct)); if (id != null) return id; }
            Log($"kick: pedido direto recusado ({(int)res.StatusCode}); tentando pelo navegador escondido");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested) { Log("kick: pedido direto falhou: " + ex.Message); }
        if (_browserFetch == null) return null;
        try { return ChatroomId(await _browserFetch(url)); } catch (Exception ex) { Log("kick: navegador escondido falhou: " + ex.Message); return null; }
    }

    async Task Run()
    {
        var ct = Cts.Token;
        Status("abrindo", $"Procurando o chat de kick.com/{_slug}…");
        long? room = null;
        for (int tries = 0; room == null && tries < 3 && !ct.IsCancellationRequested; tries++)
        {
            room = await FindRoom(ct);
            if (room == null) { try { await Task.Delay(TimeSpan.FromSeconds(5), ct); } catch { break; } }
        }
        if (ct.IsCancellationRequested) { Status("fechado", "Desligado."); return; }
        if (room == -1) { Status("erro", $"A Kick não achou o canal kick.com/{_slug}."); return; }
        if (room == null) { Status("erro", "A Kick não deixou ler o número da sala do chat agora. Tente de novo em alguns minutos (veja o Registro)."); return; }
        Log($"kick: sala {room} de {_slug}");
        int wait = 2;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var ws = new ClientWebSocket();
                ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
                using (var to = CancellationTokenSource.CreateLinkedTokenSource(ct)) { to.CancelAfter(15000); await ws.ConnectAsync(new Uri(PusherUrl), to.Token); }
                var buf = new byte[32768];
                using var ms = new MemoryStream();
                long lastPing = Environment.TickCount64;
                while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    if (Environment.TickCount64 - lastPing > 90000) { lastPing = Environment.TickCount64; await Send(ws, "{\"event\":\"pusher:ping\",\"data\":{}}", ct); }
                    using var rcv = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    rcv.CancelAfter(100000);
                    var r = await ws.ReceiveAsync(buf, rcv.Token);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    ms.Write(buf, 0, r.Count);
                    if (ms.Length > 512 * 1024) { ms.SetLength(0); continue; }
                    if (!r.EndOfMessage) continue;
                    var text = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
                    ms.SetLength(0);
                    if (await Handle(ws, text, room.Value, ct)) wait = 2;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { Log("kick: caiu: " + ex.Message); }
            if (ct.IsCancellationRequested) break;
            Status("procurando", "A conexão com a Kick caiu. Tentando de novo…");
            try { await Task.Delay(TimeSpan.FromSeconds(wait), ct); } catch { break; }
            wait = Math.Min(30, wait * 2);
        }
        Status("fechado", "Desligado.");
    }

    static Task Send(ClientWebSocket ws, string json, CancellationToken ct) =>
        ws.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, ct);

    static string? S(JsonNode? n) => n is JsonValue v ? (v.TryGetValue<string>(out var s) ? s : v.ToString()) : null;

    internal async Task<bool> Handle(ClientWebSocket ws, string text, long room, CancellationToken ct)
    {
        JsonObject? m;
        try { m = JsonNode.Parse(text) as JsonObject; } catch { return false; }
        if (m == null) return false;
        var ev = S(m["event"]) ?? "";
        switch (ev)
        {
            case "pusher:connection_established":
                await Send(ws, new JsonObject { ["event"] = "pusher:subscribe", ["data"] = new JsonObject { ["auth"] = "", ["channel"] = $"chatrooms.{room}.v2" } }.ToJsonString(), ct);
                return true;
            case "pusher:ping":
                await Send(ws, "{\"event\":\"pusher:pong\",\"data\":{}}", ct);
                return false;
            case "pusher_internal:subscription_succeeded":
                Status("eventos", $"Lendo o chat da Kick (kick.com/{_slug}).");
                return true;
            case "pusher:error":
                Log("kick: erro do Pusher: " + Clean(text, 200));
                return false;
        }
        // os dados vêm como texto JSON dentro do JSON
        JsonObject? d = null;
        try { d = m["data"] is JsonValue dv && dv.TryGetValue<string>(out var ds) ? JsonNode.Parse(ds) as JsonObject : m["data"] as JsonObject; } catch { }
        if (d == null) return false;
        if (ev.EndsWith("ChatMessageEvent", StringComparison.Ordinal))
        {
            var name = Clean(S(d["sender"]?["username"]), 40);
            var content = Regex.Replace(S(d["content"]) ?? "", @"\[emote:\d+:([^\]]{1,40})\]", "$1");
            content = Clean(content, 300);
            if (name.Length > 0 && content.Length > 0) Emit(new JsonObject { ["kind"] = "chat", ["name"] = name, ["text"] = content });
            return true;
        }
        if (ev.EndsWith("GiftedSubscriptionsEvent", StringComparison.Ordinal))
        {
            var name = Clean(S(d["gifter_username"]) ?? S(d["gifted_by"]), 40);
            int n = d["gifted_usernames"] is JsonArray a ? a.Count : d["recipients"] is JsonArray b2 ? b2.Count : 1;
            if (name.Length > 0) Emit(new JsonObject { ["kind"] = "gift", ["name"] = name, ["gift"] = "Inscrições de presente", ["count"] = Math.Clamp(n, 1, 1000), ["diamonds"] = 500 });
            return true;
        }
        if (ev.EndsWith("SubscriptionEvent", StringComparison.Ordinal))
        {
            var name = Clean(S(d["username"]), 40);
            if (name.Length > 0) Emit(new JsonObject { ["kind"] = "gift", ["name"] = name, ["gift"] = "Inscrição", ["count"] = 1, ["diamonds"] = 500 });
            return true;
        }
        if (ev.Contains("KicksGifted", StringComparison.Ordinal))
        {
            var name = Clean(S(d["sender"]?["username"]) ?? S(d["username"]), 40);
            int amount = int.TryParse(S(d["gift"]?["amount"]) ?? S(d["amount"]), out var am) ? am : 1;
            var gname = Clean(S(d["gift"]?["name"]) ?? "Kicks", 40);
            if (name.Length > 0) Emit(new JsonObject { ["kind"] = "gift", ["name"] = name, ["gift"] = gname, ["count"] = 1, ["diamonds"] = Math.Clamp(amount, 1, 1000000) });
            return true;
        }
        return false;
    }
}
