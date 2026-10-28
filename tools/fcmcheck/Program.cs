using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Vyron.Server.Services;

// Gera uma conta de serviço de teste, assina com o código do servidor e imprime tudo para o verify.mjs conferir.
using var rsa = RSA.Create(2048);
var pem = rsa.ExportPkcs8PrivateKeyPem();
var account = JsonSerializer.Serialize(new Dictionary<string, string>
{
    ["type"] = "service_account", ["project_id"] = "vyron-teste-123", ["client_email"] = "fcm@vyron-teste-123.iam.gserviceaccount.com",
    ["private_key"] = pem, ["token_uri"] = "https://evil.example.com/token"   // o servidor ignora: o endereço do Google é fixo
});
var acc = FcmProtocol.ParseAccount(account);
var now = DateTimeOffset.UtcNow;
var assertion = FcmProtocol.Assertion(acc, now);
var token = "dGVzdGU:APA91b" + new string('x', 140);
var msg = FcmProtocol.Message(token, new AppPush("dm", "Ana", "oi\nisso é um teste " + new string('a', 400), "mensagens", "dm-12", 3600,
    new Dictionary<string, string> { ["conversationId"] = "12", ["messageId"] = "99", ["from"] = "x", ["google.x"] = "y" }));

var callMsg = FcmProtocol.Message(token, new AppPush("call", "Ana está te ligando", "x", "chamadas", "call-12", 35,
    new Dictionary<string, string> { ["conversationId"] = "12", ["fromUserId"] = "7", ["fromName"] = "Ana" }, DataOnly: true));

bool Throws(string json) { try { FcmProtocol.ParseAccount(json); return false; } catch { return true; } }
var checks = new Dictionary<string, bool>
{
    ["sendUrl"] = FcmProtocol.SendUrl(acc) == "https://fcm.googleapis.com/v1/projects/vyron-teste-123/messages:send",
    ["tokenOk"] = FcmProtocol.ValidToken(token),
    ["tokenCurto"] = !FcmProtocol.ValidToken("abc"),
    ["tokenEspaco"] = !FcmProtocol.ValidToken("abc def ghi jkl mno pqr stu"),
    ["tokenBarra"] = !FcmProtocol.ValidToken("abcdefghijklmnopqrstuvwxyz/../x"),
    ["tokenNulo"] = !FcmProtocol.ValidToken(null),
    ["mortoNaoEncontrado"] = FcmProtocol.IsDeadToken(404, "{}"),
    ["mortoUnregistered"] = FcmProtocol.IsDeadToken(400, "{\"error\":{\"details\":[{\"errorCode\":\"UNREGISTERED\"}]}}"),
    ["mortoTokenInvalido"] = FcmProtocol.IsDeadToken(400, "The registration token is not a valid FCM registration token"),
    ["vivoServidorFora"] = !FcmProtocol.IsDeadToken(503, "UNAVAILABLE"),
    ["vivoCota"] = !FcmProtocol.IsDeadToken(429, "QUOTA_EXCEEDED"),
    ["contaSemTipo"] = Throws(account.Replace("service_account", "authorized_user")),
    ["contaSemChave"] = Throws(account.Replace("PRIVATE KEY", "PUBLIC THING")),
    ["contaProjetoRuim"] = Throws(account.Replace("vyron-teste-123\"", "../evil\"")),
};
Console.WriteLine(JsonSerializer.Serialize(new
{
    assertion, publicKey = rsa.ExportSubjectPublicKeyInfoPem(), iat = now.ToUnixTimeSeconds(),
    email = acc.ClientEmail, message = JsonDocument.Parse(msg).RootElement, call = JsonDocument.Parse(callMsg).RootElement, token, checks
}));
