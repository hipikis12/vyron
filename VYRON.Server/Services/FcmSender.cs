using System.Net.Http.Headers;
using System.Text.Json;

namespace Vyron.Server.Services;

/// <summary>
/// v6.82 — Manda avisos para o app Android pelo Firebase Cloud Messaging (HTTP v1).
///
/// A conta de serviço do Firebase (JSON com a chave privada) fica SÓ no servidor: Data/fcm-service-account.json
/// (permissão 600) ou o caminho em Fcm__CredentialsFile. Ela nunca vai para o app, para a página nem para o Git.
/// Sem o arquivo, as notificações do app ficam desligadas e o resto do VYRON segue normal.
/// Fcm__Previews=false manda avisos sem o texto da mensagem ("Nova mensagem direta").
/// </summary>
public sealed class FcmSender(IConfiguration cfg, ILogger<FcmSender> log)
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    readonly SemaphoreSlim _lock = new(1, 1);
    FcmAccount? _account;
    DateTime _checkedAt = DateTime.MinValue;
    string? _token;
    DateTimeOffset _tokenUntil;

    public enum Result { Ok, Dead, Failed }

    string CredentialsFile => cfg["Fcm:CredentialsFile"] is { Length: > 0 } f ? f : Path.Combine(cfg["Storage:Data"] ?? "Data", "fcm-service-account.json");
    bool Previews => !string.Equals(cfg["Fcm:Previews"], "false", StringComparison.OrdinalIgnoreCase);

    /// <summary>O servidor tem a conta de serviço configurada?</summary>
    public bool Enabled => Account() != null;

    FcmAccount? Account()
    {
        if (_account != null) return _account;
        if ((DateTime.UtcNow - _checkedAt).TotalMinutes < 5) return null;   // sem arquivo: confere de novo a cada 5 min
        _checkedAt = DateTime.UtcNow;
        var path = CredentialsFile;
        if (!File.Exists(path)) return null;
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                var mode = File.GetUnixFileMode(path);
                if ((mode & (UnixFileMode.GroupRead | UnixFileMode.OtherRead | UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)) != 0)
                    log.LogWarning("FCM: {Path} pode ser lido por outros usuários da máquina. Rode: chmod 600 {Path}", path, path);
            }
            _account = FcmProtocol.ParseAccount(File.ReadAllText(path));
            log.LogInformation("FCM: notificações do app ligadas (projeto {Project})", _account.ProjectId);
            return _account;
        }
        catch (Exception ex) { log.LogWarning("FCM: arquivo da conta de serviço inválido ({Error})", ex.Message); return null; }
    }

    async Task<string?> AccessToken(FcmAccount a, bool fresh)
    {
        if (!fresh && _token != null && DateTimeOffset.UtcNow < _tokenUntil) return _token;
        await _lock.WaitAsync();
        try
        {
            if (!fresh && _token != null && DateTimeOffset.UtcNow < _tokenUntil) return _token;
            using var req = new HttpRequestMessage(HttpMethod.Post, FcmProtocol.TokenUri)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
                    ["assertion"] = FcmProtocol.Assertion(a, DateTimeOffset.UtcNow)
                })
            };
            using var resp = await Http.SendAsync(req);
            var txt = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode) { log.LogWarning("FCM: o Google recusou a conta de serviço ({Status})", (int)resp.StatusCode); return null; }
            using var d = JsonDocument.Parse(txt);
            var tok = d.RootElement.GetProperty("access_token").GetString();
            var secs = d.RootElement.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 3600;
            _token = tok;
            _tokenUntil = DateTimeOffset.UtcNow.AddSeconds(Math.Max(60, secs - 300));   // renova 5 min antes de vencer
            return _token;
        }
        catch (Exception ex) { log.LogWarning("FCM: sem token de acesso ({Error})", ex.Message); return null; }
        finally { _lock.Release(); }
    }

    /// <summary>Manda um aviso para um aparelho. Dead = o aparelho não existe mais (apagar a inscrição).</summary>
    public async Task<Result> Send(string deviceToken, AppPush p)
    {
        var a = Account();
        if (a == null || !FcmProtocol.ValidToken(deviceToken)) return Result.Failed;
        if (!Previews && p.Kind is "dm" or "mention")
            p = p with { Body = p.Kind == "dm" ? "Nova mensagem direta" : "Você foi mencionado" };
        var body = FcmProtocol.Message(deviceToken, p);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var token = await AccessToken(a, fresh: attempt > 0);
            if (token == null) return Result.Failed;
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, FcmProtocol.SendUrl(a)) { Content = new ByteArrayContent(body) };
                req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var resp = await Http.SendAsync(req);
                if (resp.IsSuccessStatusCode) return Result.Ok;
                var txt = await resp.Content.ReadAsStringAsync();
                if (resp.StatusCode == System.Net.HttpStatusCode.Unauthorized && attempt == 0) continue;   // token de acesso venceu antes da hora
                if (FcmProtocol.IsDeadToken((int)resp.StatusCode, txt)) return Result.Dead;
                log.LogInformation("FCM recusou o aviso: {Status} {Body}", (int)resp.StatusCode, txt.Length > 300 ? txt[..300] : txt);
                return Result.Failed;
            }
            catch (Exception ex) { log.LogInformation("FCM falhou: {Error}", ex.Message); return Result.Failed; }
        }
        return Result.Failed;
    }
}
