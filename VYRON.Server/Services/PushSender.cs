using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;

namespace Vyron.Server.Services;

/// <summary>
/// v6.22 — Envia notificações push (celular e navegador fechado). As chaves VAPID nascem no primeiro uso e ficam só no
/// servidor (Data/vapid.json, legível só pelo dono do processo). Inscrição que o serviço de push diz que acabou (404/410)
/// é apagada. Os envios rodam em segundo plano: quem entrou na sala não espera.
/// </summary>
public sealed class PushSender(IServiceProvider services, IConfiguration cfg, ILogger<PushSender> log)
{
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

    /// <summary>Manda o aviso para todos os aparelhos inscritos dessas pessoas (em segundo plano).</summary>
    public void Send(IReadOnlyCollection<int> userIds, object payload, string topic = "", int ttlSeconds = 300)
    {
        if (userIds.Count == 0) return;
        var body = JsonSerializer.SerializeToUtf8Bytes(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        _ = Task.Run(async () =>
        {
            try
            {
                using var scope = services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var ids = userIds.Distinct().ToList();
                var subs = await db.PushSubs.Where(s => ids.Contains(s.UserId)).ToListAsync();
                if (subs.Count == 0) return;
                var keys = Keys();
                var dead = new List<long>(); var ok = new List<long>();
                foreach (var s in subs)
                {
                    var r = await SendOne(s.Endpoint, s.P256dh, s.Auth, body, keys, topic, ttlSeconds);
                    if (r == HttpStatusCode.NotFound || r == HttpStatusCode.Gone) dead.Add(s.Id);
                    else if (r is HttpStatusCode code && (int)code is >= 200 and < 300) ok.Add(s.Id);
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
