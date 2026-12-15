using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Vyron.Server.Services;

// Gera um "navegador" de teste, cifra um aviso com o código do servidor e imprime tudo para o verify.mjs conferir.
using var ua = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
var p = ua.ExportParameters(true);
var pub = new byte[65]; pub[0] = 4; p.Q.X!.CopyTo(pub, 1); p.Q.Y!.CopyTo(pub, 33);
var auth = RandomNumberGenerator.GetBytes(16);
var payload = Encoding.UTF8.GetBytes("{\"kind\":\"voice\",\"title\":\"🔊 Ana começou a conversar\",\"body\":\"Jogos • Gamers ação ✓\"}");
var body = WebPushCrypto.Encrypt(payload, WebPushCrypto.B64Url(pub), WebPushCrypto.B64Url(auth));
var (vp, vk) = WebPushCrypto.NewVapidKeys();
var jwt = WebPushCrypto.VapidJwt("https://fcm.googleapis.com", "https://vyronbr.com.br", vp, vk, DateTimeOffset.UtcNow);
var allowed = new[]
{
    WebPushCrypto.AllowedEndpoint("https://fcm.googleapis.com/fcm/send/abc"),
    WebPushCrypto.AllowedEndpoint("https://web.push.apple.com/QGx"),
    WebPushCrypto.AllowedEndpoint("https://updates.push.services.mozilla.com/wpush/v2/x"),
    WebPushCrypto.AllowedEndpoint("https://wns2-bl2p.notify.windows.com/w/?token=x"),
    !WebPushCrypto.AllowedEndpoint("https://evil.example.com/fcm.googleapis.com"),
    !WebPushCrypto.AllowedEndpoint("http://fcm.googleapis.com/x"),
    !WebPushCrypto.AllowedEndpoint("https://fcm.googleapis.com:8443/x"),
    !WebPushCrypto.AllowedEndpoint("https://localhost/x"),
};
Console.WriteLine(JsonSerializer.Serialize(new
{
    uaPrivate = WebPushCrypto.B64Url(p.D!), uaPublic = WebPushCrypto.B64Url(pub), auth = WebPushCrypto.B64Url(auth),
    body = Convert.ToBase64String(body), payload = Encoding.UTF8.GetString(payload), vapidPublic = vp, jwt, allowed
}));
