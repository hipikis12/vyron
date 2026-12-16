using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Models;

namespace Vyron.Server.Services;

/// <summary>
/// v6.22 — Envia notificações push (celular e navegador fechado). As chaves VAPID nascem no primeiro uso e ficam só no
/// servidor (Data/vapid.json, legível só pelo dono do processo). Inscrição que o serviço de push diz que acabou (404/410)
/// é apagada. Os envios rodam em segundo plano: quem entrou na sala não espera.
/// v6.82: também o app Android (FCM). A inscrição do app fica na mesma tabela, com o endereço "fcm:" + aparelho e presa à
/// sessão de login que ligou: sessão encerrada, vencida ou "sair de todos os aparelhos" → o aparelho para de receber.
/// </summary>
public sealed class PushSender(IServiceProvider services, IConfiguration cfg, FcmSender fcm, ILogger<PushSender> log)
{
    public const string AppPrefix = "fcm:";
    public static bool IsApp(string endpoint) => endpoint.StartsWith(AppPrefix, StringComparison.Ordinal);
    static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    readonly object _gate = new();
    (string Public, string Private)? _keys;

    string KeyFile => Path.Combine(cfg["Storage:Data"] ?? "Data", "vapid.json");

    public string PublicKey => Keys().Public;

    (string Public, string Private) Keys()
    {
        if (_keys is { } k) return k;
        lock (_gate)
        {
            if (_keys is { } k2) return k2;
            try
            {
                if (File.Exists(KeyFile))
                {
                    var d = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(KeyFile));
                    if (d != null && d.TryGetValue("publicKey", out var pub) && d.TryGetValue("privateKey", out var priv) && pub.Length > 40 && priv.Length > 20)
                        return (_keys = (pub, priv)).Value;
                }
            }
            catch (Exception ex) { log.LogWarning("vapid.json ilegível ({Error}): gerando chaves novas", ex.Message); }
            var n = WebPushCrypto.NewVapidKeys();
            Directory.CreateDirectory(Path.GetDirectoryName(KeyFile)!);
            File.WriteAllText(KeyFile, JsonSerializer.Serialize(new Dictionary<string, string> { ["publicKey"] = n.Public, ["privateKey"] = n.Private }));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(KeyFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            return (_keys = n).Value;
        }
    }

    string Subject => cfg["Push:Subject"] is { Length: > 0 } s ? s : "https://" + (cfg["Site:Domain"] is { Length: > 0 } d ? d : "vyronbr.com.br");

    /// <summary>Manda o aviso para todos os aparelhos inscritos dessas pessoas (navegador e app), em segundo plano.</summary>
    public void Send(IReadOnlyCollection<int> userIds, object payload, string topic = "", int ttlSeconds = 300)
    {
        if (userIds.Count == 0) return;
        var body = JsonSerializer.SerializeToUtf8Bytes(payload, WebJson);
        Deliver(userIds, body, AppFromWeb(body, topic, ttlSeconds), topic, ttlSeconds);
    }

    /// <summary>v7.42: aviso só para os navegadores (chamada recebida com Atender/Recusar) — o app tem o seu próprio (SendApp).</summary>
    public void SendWeb(IReadOnlyCollection<int> userIds, object payload, string topic = "", int ttlSeconds = 300)
    {
        if (userIds.Count == 0) return;
        Deliver(userIds, JsonSerializer.SerializeToUtf8Bytes(payload, WebJson), null, topic, ttlSeconds);
    }

    /// <summary>v7.87: avisos de mensagem/menção que foram para o celular de cada pessoa (para tirar quando ela ler).</summary>
    static readonly System.Collections.Concurrent.ConcurrentDictionary<(int UserId, string Tag), DateTime> ShownOnPhone = new();

    /// <summary>v7.87: a pessoa leu (em qualquer aparelho) — tira o aviso desta conversa/canal do celular. Só manda se um aviso
    /// foi mesmo para lá nas últimas 24 h (ler não gera push à toa).</summary>
    public void ClearApp(int userId, string tag)
    {
        if (!fcm.Enabled || !ShownOnPhone.TryRemove((userId, tag), out var at) || DateTime.UtcNow - at > TimeSpan.FromDays(1)) return;
        Deliver([userId], null, new AppPush("clear", "", "", "mensagens", tag, 3600, new Dictionary<string, string> { ["tag"] = tag }, DataOnly: true), "", 3600);
    }

    /// <summary>v6.82: aviso só para o app Android (mensagem direta, menção, chamada) — o navegador continua como antes.</summary>
    public void SendApp(IReadOnlyCollection<int> userIds, AppPush p)
    {
        if (userIds.Count == 0 || !fcm.Enabled) return;
        if (p.Kind is "dm" or "mention" && p.Tag.Length > 0)   // v7.87
        {
            foreach (var u in userIds) ShownOnPhone[(u, p.Tag)] = DateTime.UtcNow;
            if (ShownOnPhone.Count > 50_000) foreach (var old in ShownOnPhone.Where(x => DateTime.UtcNow - x.Value > TimeSpan.FromDays(1)).Select(x => x.Key).ToList()) ShownOnPhone.TryRemove(old, out _);
        }
        Deliver(userIds, null, p, "", p.TtlSeconds);
    }

    /// <summary>O aviso do navegador (kind/title/body/serverId/channelId) no formato do app.</summary>
    static AppPush AppFromWeb(byte[] json, string topic, int ttl)
    {
        using var d = JsonDocument.Parse(json);
        var r = d.RootElement;
        string Str(string name)
        {
            if (!r.TryGetProperty(name, out var el)) return "";
            return el.ValueKind == JsonValueKind.String ? el.GetString() ?? "" : el.ValueKind == JsonValueKind.Number ? el.GetRawText() : "";
        }
        var kind = Str("kind"); if (kind.Length == 0) kind = "vyron";
        var title = Str("title"); if (title.Length == 0) title = "VYRON";
        var data = new Dictionary<string, string>();
        foreach (var key in new[] { "serverId", "channelId" }) { var val = Str(key); if (val.Length > 0) data[key] = val; }
        return new AppPush(kind, title, Str("body"), kind == "voice" ? "salas" : "mensagens", topic.Length > 0 ? topic : kind, ttl, data);
    }

    void Deliver(IReadOnlyCollection<int> userIds, byte[]? webBody, AppPush? app, string topic, int ttlSeconds)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                using var scope = services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var ids = userIds.Distinct().ToList();
                var q = db.PushSubs.Where(s => ids.Contains(s.UserId));
                if (webBody == null) q = q.Where(s => s.Endpoint.StartsWith(AppPrefix));
                var subs = await q.ToListAsync();
                if (subs.Count == 0) return;
                var dead = new List<long>(); var ok = new List<long>();

                // app Android: só aparelhos cuja sessão de login ainda vale
                var appSubs = subs.Where(s => IsApp(s.Endpoint)).ToList();
                if (appSubs.Count > 0 && app != null && fcm.Enabled)
                {
                    var now = DateTime.UtcNow;
                    var sids = appSubs.Select(s => s.SessionId).Where(x => x.Length > 0).Distinct().ToList();
                    var live = (await db.UserSessions.AsNoTracking().Where(x => sids.Contains(x.Id) && x.RevokedAt == null && x.ExpiresAt > now)
                        .Select(x => new { x.Id, x.UserId }).ToListAsync()).Select(x => (x.Id, x.UserId)).ToHashSet();
                    foreach (var s in appSubs)
                    {
                        if (!live.Contains((s.SessionId, s.UserId))) { dead.Add(s.Id); continue; }
                        var r = await fcm.Send(s.Endpoint[AppPrefix.Length..], app);
                        if (r == FcmSender.Result.Dead) dead.Add(s.Id); else if (r == FcmSender.Result.Ok) ok.Add(s.Id);
                    }
                }

                // navegador (Web Push)
                var webSubs = webBody == null ? new List<PushSub>() : subs.Where(s => !IsApp(s.Endpoint)).ToList();
                if (webSubs.Count > 0)
                {
                    var keys = Keys();
                    foreach (var s in webSubs)
                    {
                        var r = await SendOne(s.Endpoint, s.P256dh, s.Auth, webBody!, keys, topic, ttlSeconds);
                        if (r == HttpStatusCode.NotFound || r == HttpStatusCode.Gone) dead.Add(s.Id);
                        else if (r is HttpStatusCode code && (int)code is >= 200 and < 300) ok.Add(s.Id);
                    }
                }
                if (dead.Count > 0) await db.PushSubs.Where(s => dead.Contains(s.Id)).ExecuteDeleteAsync();
                if (ok.Count > 0) await db.PushSubs.Where(s => ok.Contains(s.Id)).ExecuteUpdateAsync(u => u.SetProperty(s => s.LastOkAt, DateTime.UtcNow));
            }
            catch (Exception ex) { log.LogWarning("Push: {Error}", ex.Message); }
        });
    }

    async Task<HttpStatusCode?> SendOne(string endpoint, string p256dh, string auth, byte[] body, (string Public, string Private) keys, string topic, int ttl)
    {
        if (!WebPushCrypto.AllowedEndpoint(endpoint)) return HttpStatusCode.Gone;
        try
        {
            var u = new Uri(endpoint);
            var jwt = WebPushCrypto.VapidJwt(u.GetLeftPart(UriPartial.Authority), Subject, keys.Public, keys.Private, DateTimeOffset.UtcNow);
            using var req = new HttpRequestMessage(HttpMethod.Post, u) { Content = new ByteArrayContent(WebPushCrypto.Encrypt(body, p256dh, auth)) };
            req.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
            req.Content.Headers.ContentEncoding.Add("aes128gcm");
            req.Headers.TryAddWithoutValidation("TTL", ttl.ToString());
            req.Headers.TryAddWithoutValidation("Urgency", "high");
            if (topic.Length is > 0 and <= 32) req.Headers.TryAddWithoutValidation("Topic", topic);   // aviso novo do mesmo assunto substitui o antigo
            req.Headers.TryAddWithoutValidation("Authorization", $"vapid t={jwt}, k={keys.Public}");
            using var resp = await Http.SendAsync(req);
            if (!resp.IsSuccessStatusCode && resp.StatusCode is not (HttpStatusCode.NotFound or HttpStatusCode.Gone))
                log.LogInformation("Push recusado por {Host}: {Status}", u.Host, (int)resp.StatusCode);
            return resp.StatusCode;
        }
        catch (Exception ex) { log.LogInformation("Push falhou: {Error}", ex.Message); return null; }
    }
}
