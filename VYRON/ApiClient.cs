using System.Net.Http;
using System.IO;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Vyron;

public sealed class ApiClient
{
    // v7.40: as conexões são do app inteiro (cada ApiClient só tem os próprios cabeçalhos e tempo limite)
    static readonly SessionWatch SharedHandler = new() { InnerHandler = NetFix.Handler() };
    readonly HttpClient _http = new(SharedHandler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(20) };   // v6.13: DNS seguro de reserva + IPv4/IPv6 juntos

    /// <summary>v3.5: o servidor recusou o token (expirou, senha trocada, "sair de todos" ou conta desativada).</summary>
    public static event Action? SessionExpired;

    sealed class SessionWatch : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            // v5.6: versão do app (o servidor pode exigir uma versão mínima nas salas de voz) e rastro de falhas de rede
            request.Headers.TryAddWithoutValidation("X-Vyron-Version", AppVersion);
            HttpResponseMessage r;
            var started = DateTime.UtcNow;
            try { r = await base.SendAsync(request, ct); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                ErrorReporter.Crumb("rede", $"{request.Method} {request.RequestUri?.AbsolutePath} falhou após {(DateTime.UtcNow - started).TotalSeconds:0.0}s: {ex.Message}");
                throw;
            }
            if ((int)r.StatusCode >= 500) ErrorReporter.Crumb("rede", $"{request.Method} {request.RequestUri?.AbsolutePath} → HTTP {(int)r.StatusCode}");
            if (r.StatusCode == HttpStatusCode.Unauthorized && request.Headers.Authorization != null && !request.RequestUri!.AbsolutePath.StartsWith("/api/auth/", StringComparison.OrdinalIgnoreCase))
                SessionExpired?.Invoke();
            return r;
        }
    }
    static string? _appVersion;
    internal static string AppVersion => _appVersion ??= SafeVersion();   // v5.9.2: também vai no tempo real
    static string SafeVersion() { try { return AppUpdater.CurrentVersion; } catch { return Application.ProductVersion.Split('+')[0]; } }
    string Url(string p) => ClientSession.ServerUrl.TrimEnd('/') + p;

    void Auth() => _http.DefaultRequestHeaders.Authorization = string.IsNullOrWhiteSpace(ClientSession.Token)
        ? null : new AuthenticationHeaderValue("Bearer", ClientSession.Token);

    public async Task<AuthResponse> AuthAsync(string user, string pass, bool register, bool remember = false, string? email = null, bool acceptTerms = false, string? birthDate = null)
    {
        var endpoint = register ? "/api/auth/register" : "/api/auth/login";
        // Mesma estrutura JSON do teste PowerShell: { username, password }
        // v6.98: o cadastro pede o desafio anti-robô resolvido (o servidor manda o desafio; aqui acha o número)
        var pow = register ? await SolvePowAsync() : null;
        var payload = new AuthPayload(user.Trim(), pass, remember, email, acceptTerms, birthDate, pow);
        using var r = await _http.PostAsJsonAsync(Url(endpoint), payload);
        var body = await r.Content.ReadAsStringAsync();

        if (!r.IsSuccessStatusCode)
            throw new Exception(FriendlyAuthError(r.StatusCode, body, register));

        try
        {
            var result = JsonSerializer.Deserialize<AuthResponse>(body,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (result is null || string.IsNullOrWhiteSpace(result.Token))
                throw new Exception();
            return result;
        }
        catch
        {
            throw new Exception("Resposta de autenticação inválida recebida do servidor.");
        }
    }

    // ── v7.78: login com Google (o app abre o navegador; aqui só as chamadas sem login) ──
    public async Task<bool> GoogleEnabled()
    {
        try { using var r = await _http.GetAsync(Url("/api/auth/google/enabled")); if (!r.IsSuccessStatusCode) return false; using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync()); return d.RootElement.TryGetProperty("enabled", out var e) && e.ValueKind == JsonValueKind.True; }
        catch { return false; }
    }
    async Task<T> GooglePost<T>(string path, object body)
    {
        using var r = await _http.PostAsJsonAsync(Url(path), body);
        var text = await r.Content.ReadAsStringAsync();
        if (!r.IsSuccessStatusCode) throw new Exception(string.IsNullOrWhiteSpace(text) ? "Não deu para entrar com o Google. Tente de novo." : text.Trim().Trim('"'));
        return JsonSerializer.Deserialize<T>(text, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? throw new Exception("Resposta inválida do servidor.");
    }
    public Task<AuthResponse> GoogleAppToken(string code, string verifier) => GooglePost<AuthResponse>("/api/auth/google/app-token", new { Code = code, Verifier = verifier });
    public Task<AuthResponse> GoogleAppComplete(string code, string verifier, string username, string birthDate, bool acceptTerms) =>
        GooglePost<AuthResponse>("/api/auth/google/app-complete", new { Code = code, Verifier = verifier, Username = username, BirthDate = birthDate, AcceptTerms = acceptTerms });
    public async Task<GooglePendingInfo> GoogleAppPending(string code)
    {
        using var r = await _http.GetAsync(Url("/api/auth/google/app-pending?code=" + Uri.EscapeDataString(code)));
        var text = await r.Content.ReadAsStringAsync();
        if (!r.IsSuccessStatusCode) throw new Exception(text.Trim().Trim('"'));
        return JsonSerializer.Deserialize<GooglePendingInfo>(text, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }

    static string FriendlyAuthError(HttpStatusCode status, string body, bool register)
    {
        var serverMessage = body.Trim().Trim('"');
        if (status == HttpStatusCode.Unauthorized)
            return "Usuário ou senha incorretos.";
        if (status == HttpStatusCode.TooManyRequests)
            return string.IsNullOrWhiteSpace(serverMessage) ? "Muitas tentativas. Espere um pouco e tente de novo." : serverMessage;
        if (status == HttpStatusCode.Forbidden && !string.IsNullOrWhiteSpace(serverMessage))
            return serverMessage;
        if (status == HttpStatusCode.Conflict)
            return string.IsNullOrWhiteSpace(serverMessage) ? "Este usuário já está cadastrado." : serverMessage;
        if (status == HttpStatusCode.BadRequest)
            return string.IsNullOrWhiteSpace(serverMessage)
                ? "Dados de cadastro inválidos. Usuário mínimo 3 e senha mínimo 8 caracteres."
                : serverMessage;
        return string.IsNullOrWhiteSpace(serverMessage)
            ? $"Servidor respondeu HTTP {(int)status} ({status})."
            : $"HTTP {(int)status}: {serverMessage}";
    }

    [System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
    sealed record AuthPayload(string Username, string Password, bool Remember, string? Email = null, bool AcceptTerms = false, string? BirthDate = null, string? Pow = null);   // v6.98: Pow = desafio anti-robô resolvido
    sealed record PowChallengeDto(int Bits, string Challenge);

    /// <summary>v6.98: SHA-256 de "desafio:número" começando com N bits zero (≈1 s). Servidor antigo (sem desafio): null.</summary>
    async Task<string?> SolvePowAsync()
    {
        PowChallengeDto? c;
        try
        {
            using var r = await _http.GetAsync(Url("/api/auth/challenge"));
            if (r.StatusCode == HttpStatusCode.NotFound) return null;   // servidor antes da 6.98
            r.EnsureSuccessStatusCode();
            c = JsonSerializer.Deserialize<PowChallengeDto>(await r.Content.ReadAsStringAsync(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (HttpRequestException) { return null; }
        if (c is null || c.Bits <= 0 || string.IsNullOrEmpty(c.Challenge)) return null;
        var ch = c.Challenge; int bits = Math.Min(c.Bits, 30);
        return await Task.Run(() =>
        {
            for (long n = 0; n < (1L << 34); n++)
            {
                var h = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(ch + ":" + n));
                int z = 0;
                foreach (var b in h) { if (b == 0) { z += 8; continue; } z += System.Numerics.BitOperations.LeadingZeroCount((uint)b) - 24; break; }
                if (z >= bits) return ch + ":" + n;
            }
            return null;
        });
    }   // v6.2: BirthDate (aaaa-mm-dd) no cadastro   // v5.9: aceite dos termos   // v5.8: e-mail no cadastro

    /// <summary>v4.0: renova o token salvo ("manter conectado"). 401 = sessão encerrada; outras falhas = sem conexão.</summary>
    public async Task<AuthResponse> RefreshToken()
    {
        Auth();
        using var r = await _http.PostAsync(Url("/api/auth/refresh"), null);
        if (r.StatusCode == HttpStatusCode.Unauthorized) throw new UnauthorizedAccessException("Sua sessão expirou. Entre de novo.");
        await EnsureOk(r);
        return (await r.Content.ReadFromJsonAsync<AuthResponse>())!;
    }

    /// <summary>v5.11: ainda dá para ligar câmera/tela no servidor próprio? (VPS no limite → não)</summary>
    internal async Task<(bool Ok,string Reason,bool CanTencent,bool Upgrade)> VoiceVideoOk(int cid,string? kind=null){Auth();var r=await _http.GetAsync(Url($"/api/voice/channels/{cid}/video-ok"+(kind!=null?"?kind="+kind:"")));if(!r.IsSuccessStatusCode)return (true,"",true,false);var j=System.Text.Json.Nodes.JsonNode.Parse(await r.Content.ReadAsStringAsync());return ((bool?)j?["ok"]??true,(string?)j?["reason"]??"",(bool?)j?["canTencent"]??true,(bool?)j?["upgrade"]??false);}
    // v6.0: planos (Premium pelo Mercado Pago)
    /// <summary>v6.1: passe novo do Tencent (PrivateMapKey) para a sala em que você está — null = não precisa.</summary>
    internal async Task<(string? Key,PlanInfo? Plan)> VoiceTrtcKey(int cid){Auth();var r=await _http.GetAsync(Url($"/api/voice/channels/{cid}/trtc-key"));if(r.StatusCode!=HttpStatusCode.OK)return (null,null);var j=System.Text.Json.Nodes.JsonNode.Parse(await r.Content.ReadAsStringAsync());var ent=j?["ent"];return ((string?)j?["privateMapKey"],ent==null?null:JsonSerializer.Deserialize<PlanInfo>(ent.ToJsonString(),new JsonSerializerOptions(JsonSerializerDefaults.Web)));}
    // ── v6.1: visual Premium (cores e fonte, salvo na conta) ──
    internal async Task<System.Text.Json.Nodes.JsonNode?> ThemeGet(){Auth();var r=await _http.GetAsync(Url("/api/me/theme"));if(!r.IsSuccessStatusCode)return null;return System.Text.Json.Nodes.JsonNode.Parse(await r.Content.ReadAsStringAsync());}
    /// <summary>v7.31: botão de cartão da loja. Devolve o JSON da resposta (ex.: { openChannelId, serverId } ou { name, text }).</summary>
    internal async Task<System.Text.Json.Nodes.JsonNode?> CardAction(long messageId,string action){Auth();using var c=new StringContent("{}",System.Text.Encoding.UTF8,"application/json");var r=await _http.PostAsync(Url($"/api/messages/{messageId}/card/{Uri.EscapeDataString(action)}"),c);await EnsureOk(r);var s=await r.Content.ReadAsStringAsync();return string.IsNullOrWhiteSpace(s)?null:System.Text.Json.Nodes.JsonNode.Parse(s);}
    internal async Task<System.Text.Json.Nodes.JsonNode?> ThemePut(System.Text.Json.Nodes.JsonObject theme){Auth();using var c=new StringContent(theme.ToJsonString(),System.Text.Encoding.UTF8,"application/json");var r=await _http.PutAsync(Url("/api/me/theme"),c);await EnsureOk(r);return System.Text.Json.Nodes.JsonNode.Parse(await r.Content.ReadAsStringAsync());}
    internal async Task ThemeDelete(){Auth();var r=await _http.DeleteAsync(Url("/api/me/theme"));await EnsureOk(r);}
    internal async Task<System.Text.Json.Nodes.JsonNode?> BillingMe(){Auth();var r=await _http.GetAsync(Url("/api/billing/me"));if(!r.IsSuccessStatusCode)return null;return System.Text.Json.Nodes.JsonNode.Parse(await r.Content.ReadAsStringAsync());}
    internal async Task<string> BillingCheckout(string plan){Auth();var r=await _http.PostAsJsonAsync(Url("/api/billing/checkout"),new{Plan=plan});await EnsureOk(r);var j=System.Text.Json.Nodes.JsonNode.Parse(await r.Content.ReadAsStringAsync());return (string?)j?["url"]??throw new InvalidOperationException("O Mercado Pago não devolveu o link de pagamento.");}
    internal async Task<string> BillingCheck(int id){Auth();var r=await _http.PostAsync(Url($"/api/billing/payments/{id}/check"),null);await EnsureOk(r);var j=System.Text.Json.Nodes.JsonNode.Parse(await r.Content.ReadAsStringAsync());return (string?)j?["status"]??"";}
    // v6.18: fale com o VYRON
    internal async Task<FeedbackThreadInfo?> FeedbackGet(){Auth();var r=await _http.GetAsync(Url("/api/feedback"));await EnsureOk(r);return await r.Content.ReadFromJsonAsync<FeedbackThreadInfo>();}
    internal async Task<int> FeedbackUnread(){Auth();var r=await _http.GetAsync(Url("/api/feedback/unread"));if(!r.IsSuccessStatusCode)return 0;var j=System.Text.Json.Nodes.JsonNode.Parse(await r.Content.ReadAsStringAsync());return (int?)j?["unread"]??0;}
    internal async Task<FeedbackMsg?> FeedbackSend(string kind,string text,int? serverId){Auth();var r=await _http.PostAsJsonAsync(Url("/api/feedback"),new{Kind=kind,Text=text,ServerId=serverId});await EnsureOk(r);return await r.Content.ReadFromJsonAsync<FeedbackMsg>();}
    internal async Task<ServerLimits.Info?> SiteConfig(){Auth();return await _http.GetFromJsonAsync<ServerLimits.Info>(Url("/api/config"));}   // v5.10
    public async Task<List<ServerItem>> Servers(){Auth();return await _http.GetFromJsonAsync<List<ServerItem>>(Url("/api/servers"))??[];}
    public async Task<ServerItem> CreateServer(string name){Auth();var r=await _http.PostAsJsonAsync(Url("/api/servers"),new{Name=name});await EnsureOk(r);return (await r.Content.ReadFromJsonAsync<ServerItem>())!;}
    public async Task<List<ChannelItem>> Channels(int sid){Auth();return await _http.GetFromJsonAsync<List<ChannelItem>>(Url($"/api/servers/{sid}/channels"))??[];}
    public async Task<ChannelItem> CreateChannel(int sid,string name,string type="Text",bool isPrivate=false,int? categoryId=null){Auth();var r=await _http.PostAsJsonAsync(Url($"/api/servers/{sid}/channels"),new{Name=name,Type=type,IsPrivate=isPrivate,CategoryId=categoryId});await EnsureOk(r);return (await r.Content.ReadFromJsonAsync<ChannelItem>())!;}
    public const int PageSize = 60;
    /// <summary>v6.60: quem pode ser mencionado com "@" no canal.</summary>
    public async Task<List<MentionUser>> Mentionable(int cid){Auth();return await _http.GetFromJsonAsync<List<MentionUser>>(Url($"/api/channels/{cid}/mentionable"))??[];}
    public async Task<List<RichMessage>> History(int cid,long? before=null,long? around=null){Auth();var q=$"/api/channels/{cid}/messages?take={PageSize}"+(before is long b?$"&before={b}":"")+(around is long a?$"&around={a}":"");return await _http.GetFromJsonAsync<List<RichMessage>>(Url(q))??[];}
    // v3.3: fixadas e busca
    public async Task Pin(long id,bool pinned){Auth();var r=await _http.PostAsJsonAsync(Url($"/api/messages/{id}/pin"),new{Pinned=pinned});await EnsureOk(r);}
    public async Task PinDm(long id,bool pinned){Auth();var r=await _http.PostAsJsonAsync(Url($"/api/social/dms/messages/{id}/pin"),new{Pinned=pinned});await EnsureOk(r);}
    public async Task<List<RichMessage>> Pins(int cid){Auth();return await _http.GetFromJsonAsync<List<RichMessage>>(Url($"/api/channels/{cid}/pins"))??[];}
    public async Task<List<DirectMessageItem>> DmPins(long id){Auth();return await _http.GetFromJsonAsync<List<DirectMessageItem>>(Url($"/api/social/dms/{id}/pins"))??[];}
    public async Task<SearchResult<RichMessage>> Search(int sid,string q,int skip=0){Auth();var r=await _http.GetAsync(Url($"/api/servers/{sid}/search?q={Uri.EscapeDataString(q)}&skip={skip}&take={SearchPage}"));await EnsureOk(r);return (await r.Content.ReadFromJsonAsync<SearchResult<RichMessage>>())??new(0,[]);}
    public async Task<SearchResult<DirectMessageItem>> SearchDm(long id,string q,int skip=0){Auth();var r=await _http.GetAsync(Url($"/api/social/dms/{id}/search?q={Uri.EscapeDataString(q)}&skip={skip}&take={SearchPage}"));await EnsureOk(r);return (await r.Content.ReadFromJsonAsync<SearchResult<DirectMessageItem>>())??new(0,[]);}
    public const int SearchPage = 25;
    public async Task Send(int cid,string content,string type="Text",long? replyTo=null){Auth();var r=await _http.PostAsJsonAsync(Url($"/api/channels/{cid}/messages"),new{Content=content,Type=type,ReplyToId=replyTo,ExpiresInMinutes=AppSettings.Current.ExpireChannelMinutes});await EnsureOk(r);}
    // v3.2: editar, excluir, reagir, lidas
    public async Task EditMessage(long id,string content){Auth();var r=await _http.PatchAsJsonAsync(Url($"/api/messages/{id}"),new{Content=content});await EnsureOk(r);}
    public async Task DeleteMessage(long id){Auth();var r=await _http.DeleteAsync(Url($"/api/messages/{id}"));await EnsureOk(r);}
    public async Task React(long id,string emoji){Auth();var r=await _http.PostAsJsonAsync(Url($"/api/messages/{id}/reactions"),new{Emoji=emoji});await EnsureOk(r);}
    public async Task EditDm(long id,string content){Auth();var r=await _http.PatchAsJsonAsync(Url($"/api/social/dms/messages/{id}"),new{Content=content});await EnsureOk(r);}
    public async Task DeleteDm(long id){Auth();var r=await _http.DeleteAsync(Url($"/api/social/dms/messages/{id}"));await EnsureOk(r);}
    public async Task ReactDm(long id,string emoji){Auth();var r=await _http.PostAsJsonAsync(Url($"/api/social/dms/messages/{id}/reactions"),new{Emoji=emoji});await EnsureOk(r);}
    public async Task MarkRead(int cid,long messageId){Auth();var r=await _http.PostAsJsonAsync(Url($"/api/channels/{cid}/read"),new{MessageId=messageId});await EnsureOk(r);}
    public async Task<List<UnreadItem>> Unread(){Auth();return await _http.GetFromJsonAsync<List<UnreadItem>>(Url("/api/unread"))??[];}
    /// <summary>v5.0: pergunta ao servidor em que modo a sala está. Servidor antigo (sem a rota) → sala do Tencent como antes.</summary>
    public async Task<VoiceConnectInfo> VoiceConnect(int cid, bool watch = false)   // v7.92: watch = também o passe escondido (voz nativa)
    {
        Auth();
        using var r=await _http.GetAsync(Url($"/api/voice/channels/{cid}/connect" + (watch ? "?watch=1" : "")));
        var body=await r.Content.ReadAsStringAsync();
        if(r.StatusCode==HttpStatusCode.NotFound&&string.IsNullOrWhiteSpace(body))
        {
            var s=await VoiceSession(cid);
            return new VoiceConnectInfo("trtc",s.ChannelId,s.ChannelName,s.UserId,null,null,null,s);
        }
        if(!r.IsSuccessStatusCode)
        {
            if(body.TrimStart().StartsWith("{")){try{body=JsonDocument.Parse(body).RootElement.TryGetProperty("detail",out var d)?d.GetString()??"":"";}catch{body="";}}
            var msg=string.IsNullOrWhiteSpace(body)?$"Falha ao entrar no canal de voz: HTTP {(int)r.StatusCode}":body.Trim().Trim('"');
            // v7.37: servidores de voz fora do ar agora (sem Tencent de reserva) → o app tenta de novo sozinho
            if((int)r.StatusCode is 502 or 503 or 504&&!r.Headers.Contains("X-Vyron-Maintenance"))throw new VoiceRetryException(msg);
            throw new Exception(msg);
        }
        var info=JsonSerializer.Deserialize<VoiceConnectInfo>(body,new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        if(!info.IsLiveKit&&info.Trtc==null)throw new Exception("Resposta inválida do servidor de voz.");
        return info;
    }

    /// <summary>v5.0: baixa um arquivo das bibliotecas da página de voz (LiveKit/RNNoise).</summary>
    public async Task<byte[]> VendorFile(string file){using var r=await _http.GetAsync(Url($"/vendor/{file}"));r.EnsureSuccessStatusCode();return await r.Content.ReadAsByteArrayAsync();}

    public async Task<VoiceSession> VoiceSession(int cid){Auth();using var r=await _http.GetAsync(Url($"/api/trtc/channels/{cid}/session"));var body=await r.Content.ReadAsStringAsync();if(!r.IsSuccessStatusCode)throw new Exception(string.IsNullOrWhiteSpace(body)?$"Falha ao entrar no canal de voz: HTTP {(int)r.StatusCode}":body.Trim().Trim('"'));return (await r.Content.ReadFromJsonAsync<VoiceSession>())!;}
    /// <summary>v6.22: expireMinutes = null usa o padrão das configurações; deleteAfter = "" | "first" | "all" (apagar depois de baixado).</summary>
    public async Task<UploadResult> UploadFile(int cid,string filePath,IProgress<int>? progress=null,CancellationToken ct=default,int? expireMinutes=null,string deleteAfter="")
    {
        var body=await PostFile($"/api/channels/{cid}/files",filePath,progress,ct,expireMinutes??AppSettings.Current.ExpireChannelMinutes,cid,deleteAfter);
        return JsonSerializer.Deserialize<UploadResult>(body,new JsonSerializerOptions{PropertyNameCaseInsensitive=true})??throw new Exception("Resposta de upload inválida.");
    }

    /// <summary>v3.3: arquivos nas mensagens diretas.</summary>
    public async Task UploadDmFile(long conversationId,string filePath,IProgress<int>? progress=null,CancellationToken ct=default,int? expireMinutes=null,string deleteAfter="")
        => await PostFile($"/api/social/dms/{conversationId}/files",filePath,progress,ct,expireMinutes??AppSettings.Current.ExpireDmMinutes,null,deleteAfter);

    /// <summary>v6.21: mensagem de áudio gravada (canal ou DM). once = temporário (cada pessoa ouve uma vez).</summary>
    public async Task UploadVoice(string route,string filePath,string mime,int durationMs,string waveform,bool once,int expiresInMinutes,IProgress<int>? progress=null,CancellationToken ct=default)
    {
        Auth();
        await using var fs=File.OpenRead(filePath);
        using var content=new MultipartFormDataContent();
        using var streamContent=new ProgressStreamContent(fs,81920,progress);
        streamContent.Headers.ContentType=new MediaTypeHeaderValue(string.IsNullOrWhiteSpace(mime)?"audio/webm":mime);
        content.Add(streamContent,"file",Path.GetFileName(filePath));
        content.Add(new StringContent(durationMs.ToString()),"voiceMs");
        content.Add(new StringContent(waveform??""),"waveform");
        content.Add(new StringContent(once?"true":"false"),"once");
        if(expiresInMinutes>0)content.Add(new StringContent(expiresInMinutes.ToString()),"expiresInMinutes");
        using var http=NetFix.Client(TimeSpan.FromMinutes(5),false);
        http.DefaultRequestHeaders.Authorization=_http.DefaultRequestHeaders.Authorization;
        using var r=await http.PostAsync(Url(route),content,ct);
        var body=await r.Content.ReadAsStringAsync(ct);
        if(!r.IsSuccessStatusCode)throw new Exception(string.IsNullOrWhiteSpace(body)?$"Falha no envio do áudio: HTTP {(int)r.StatusCode}":body.Trim().Trim('"'));
    }

    async Task<string> PostFile(string path,string filePath,IProgress<int>? progress,CancellationToken ct,int expiresInMinutes=0,int? channelId=null,string deleteAfter="")
    {
        // v7.54: foto até 2560 px, de pé e sem localização GPS (ImagePrep)
        var prep=ImagePrep.TryPrepare(filePath);
        try{return await PostFileAs(path,prep??filePath,prep!=null?ImagePrep.NameFor(filePath,prep):Path.GetFileName(filePath),progress,ct,expiresInMinutes,channelId,deleteAfter);}
        finally{if(prep!=null)try{File.Delete(prep);}catch{}}
    }

    async Task<string> PostFileAs(string path,string filePath,string sendName,IProgress<int>? progress,CancellationToken ct,int expiresInMinutes,int? channelId,string deleteAfter)
    {
        Auth();
        // v6.18: arquivos grandes vão em pedaços (a Cloudflare recusa pedidos acima de 100 MB; um pedaço que falha vai de novo sem recomeçar)
        var size=new FileInfo(filePath).Length;
        var directAbove=await DirectAboveAsync();   // v7.58: servidor com R2 → arquivos grandes vão direto para o armazenamento
        if(size>ChunkAbove||(directAbove>0&&size>=directAbove&&DirectOk(filePath)))return await PostFileChunked(path,filePath,size,progress,ct,expiresInMinutes,channelId,deleteAfter,directAbove>0&&size>=directAbove&&DirectOk(filePath));
        await using var fs=File.OpenRead(filePath);
        using var content=new MultipartFormDataContent();
        using var streamContent=new ProgressStreamContent(fs,81920,progress);
        streamContent.Headers.ContentType=new MediaTypeHeaderValue(GetMime(filePath));
        content.Add(streamContent,"file",sendName);
        if(expiresInMinutes>0)content.Add(new StringContent(expiresInMinutes.ToString()),"expiresInMinutes");   // v5.5: mensagem temporária
        if(deleteAfter is "first" or "all")content.Add(new StringContent(deleteAfter),"deleteAfter");   // v6.22: apagar depois de baixado
        // arquivos grandes: sem o limite de 20 s das outras chamadas
        using var http=NetFix.Client(Timeout.InfiniteTimeSpan,false);
        http.DefaultRequestHeaders.Authorization=_http.DefaultRequestHeaders.Authorization;
        using var r=await http.PostAsync(Url(path),content,ct);
        var body=await r.Content.ReadAsStringAsync(ct);
        if(!r.IsSuccessStatusCode)throw new Exception(string.IsNullOrWhiteSpace(body)?$"Falha no upload: HTTP {(int)r.StatusCode}":body.Trim().Trim('"'));
        return body;
    }

    const long ChunkAbove=32L*1024*1024;

    /// <summary>v6.18: envio em pedaços de 8 MB com retomada (servidor: /api/uploads). No fim, o envio normal recebe "staged".</summary>
    long? _directAbove;
    /// <summary>v7.58: a partir de quantos bytes o servidor aceita envio direto para o R2 (0 = não aceita). Pergunta uma vez por sessão.</summary>
    async Task<long> DirectAboveAsync()
    {
        if(_directAbove is long d)return d;
        try{using var r=await _http.GetAsync(Url("/api/config"));if(r.IsSuccessStatusCode){using var doc=JsonDocument.Parse(await r.Content.ReadAsStringAsync());_directAbove=doc.RootElement.TryGetProperty("directUploadMB",out var v)&&v.TryGetInt32(out var mb)&&mb>0?mb*1024L*1024:0;return _directAbove.Value;}}catch{}
        return 0;
    }
    static bool DirectOk(string filePath)
    {
        var mime=GetMime(filePath);var ext=Path.GetExtension(filePath).ToLowerInvariant();
        return !mime.StartsWith("image/")&&!mime.StartsWith("audio/")&&ext is not(".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".heic" or ".heif" or ".bmp" or ".svg" or ".avif" or ".mp3" or ".ogg" or ".opus" or ".m4a" or ".wav" or ".webm" or ".aac" or ".flac");
    }

    async Task<string> PostFileChunked(string path,string filePath,long size,IProgress<int>? progress,CancellationToken ct,int expiresInMinutes,int? channelId,string deleteAfter="",bool wantDirect=false)
    {
        using var http=NetFix.Client(TimeSpan.FromMinutes(3),false);
        http.DefaultRequestHeaders.Authorization=_http.DefaultRequestHeaders.Authorization;
        http.DefaultRequestHeaders.TryAddWithoutValidation("X-Vyron-Version",AppVersion);
        string id="";int chunk=8*1024*1024;bool direct=false;
        for(int attempt=0;attempt<2;attempt++)
        {
            var startJson=JsonSerializer.Serialize(new{fileName=Path.GetFileName(filePath),size,contentType=GetMime(filePath),channelId,direct=wantDirect});
            using var sr=await http.PostAsync(Url("/api/uploads"),new StringContent(startJson,System.Text.Encoding.UTF8,"application/json"),ct);
            var sbody=await sr.Content.ReadAsStringAsync(ct);
            if(!sr.IsSuccessStatusCode)throw new Exception(UploadError(sbody,sr));
            using var sdoc=JsonDocument.Parse(sbody);
            id=sdoc.RootElement.GetProperty("id").GetString()??throw new Exception("Resposta de upload inválida.");
            chunk=sdoc.RootElement.TryGetProperty("chunkSize",out var cs)&&cs.TryGetInt32(out var c)&&c>0?c:8*1024*1024;
            direct=sdoc.RootElement.TryGetProperty("direct",out var dv)&&dv.ValueKind==JsonValueKind.True;
            if(!direct)break;
            // v7.58: cada parte vai direto para o R2 por link assinado; se não der para falar com o armazenamento, recomeça pelo servidor
            bool ok;
            try{ok=await DirectUploadAsync(http,id,sdoc.RootElement,filePath,size,progress,ct);}
            catch{try{using var d=await http.DeleteAsync(Url($"/api/uploads/{id}"));}catch{}throw;}
            if(ok)break;
            try{using var d=await http.DeleteAsync(Url($"/api/uploads/{id}"));}catch{}
            wantDirect=false;direct=false;
        }
        long offset=0;int fails=0;
        var buf=new byte[direct?0:chunk];
        if(!direct)try
        {
            await using var fs=File.OpenRead(filePath);
            while(offset<size)
            {
                int n=(int)Math.Min(chunk,size-offset);
                fs.Position=offset;
                await fs.ReadExactlyAsync(buf.AsMemory(0,n),ct);
                try
                {
                    using var content=new ByteArrayContent(buf,0,n);
                    content.Headers.ContentType=new MediaTypeHeaderValue("application/octet-stream");
                    using var r=await http.PutAsync(Url($"/api/uploads/{id}?offset={offset}"),content,ct);
                    var body=await r.Content.ReadAsStringAsync(ct);
                    var received=ReceivedOf(body);
                    if(r.IsSuccessStatusCode){offset=received??offset+n;fails=0;progress?.Report((int)Math.Min(99,offset*100/size));continue;}
                    if((int)r.StatusCode==409&&received is long rv){offset=rv;continue;}   // já tinha chegado: continua de lá
                    if((int)r.StatusCode<500&&r.StatusCode!=HttpStatusCode.RequestTimeout&&(int)r.StatusCode!=429)throw new InvalidOperationException(UploadError(body,r));
                }
                catch(Exception ex)when((ex is HttpRequestException or TaskCanceledException or IOException)&&!ct.IsCancellationRequested){ErrorReporter.Crumb("upload",$"pedaço em {offset / 1048576} MB falhou: {ex.Message}");}
                if(++fails>6)throw new Exception("A conexão caiu várias vezes durante o envio. Tente de novo.");
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(30,Math.Pow(2,fails-1))),ct);
                try{using var q=await http.GetAsync(Url($"/api/uploads/{id}"),ct);if(q.IsSuccessStatusCode&&ReceivedOf(await q.Content.ReadAsStringAsync(ct)) is long got)offset=got;}catch{}
            }
        }
        catch
        {
            try{using var d=await http.DeleteAsync(Url($"/api/uploads/{id}"));}catch{}
            throw;
        }
        using var form=new MultipartFormDataContent();
        form.Add(new StringContent(id),"staged");
        if(expiresInMinutes>0)form.Add(new StringContent(expiresInMinutes.ToString()),"expiresInMinutes");
        if(deleteAfter is "first" or "all")form.Add(new StringContent(deleteAfter),"deleteAfter");   // v6.22
        using var fr=await http.PostAsync(Url(path),form,ct);
        var fbody=await fr.Content.ReadAsStringAsync(ct);
        if(!fr.IsSuccessStatusCode)throw new Exception(UploadError(fbody,fr));
        progress?.Report(100);
        return fbody;
    }

    /// <summary>v7.58: envio direto para o R2: uma parte por vez, até 4 tentativas cada (renova o link se vencer). false = sem acesso ao armazenamento (vai pelo servidor).</summary>
    async Task<bool> DirectUploadAsync(HttpClient api,string id,JsonElement start,string filePath,long size,IProgress<int>? progress,CancellationToken ct)
    {
        int ps=start.GetProperty("partSize").GetInt32(),n=start.GetProperty("parts").GetInt32();
        var urls=new Dictionary<int,string>();var have=new HashSet<int>();
        void Read(JsonElement e){if(e.TryGetProperty("urls",out var u)&&u.ValueKind==JsonValueKind.Object)foreach(var p in u.EnumerateObject())if(int.TryParse(p.Name,out var k))urls[k]=p.Value.GetString()??"";
            if(e.TryGetProperty("have",out var h)&&h.ValueKind==JsonValueKind.Array){have.Clear();foreach(var x in h.EnumerateArray())have.Add(x.GetInt32());}}
        Read(start);
        using var r2=NetFix.Client(TimeSpan.FromMinutes(10),false);   // sem o cabeçalho de login: o link já leva a assinatura
        bool anyOk=false;
        for(int round=0;round<4;round++)
        {
            for(int i=1;i<=n;i++)
            {
                if(have.Contains(i))continue;
                long off=(long)(i-1)*ps;int len=(int)Math.Min(ps,size-off);var buf=new byte[len];
                await using(var fs=File.OpenRead(filePath)){fs.Position=off;await fs.ReadExactlyAsync(buf.AsMemory(0,len),ct);}
                for(int tr=1;;tr++)
                {
                    try
                    {
                        using var c=new ByteArrayContent(buf);using var rq=new HttpRequestMessage(HttpMethod.Put,urls[i]){Content=c};
                        using var rs=await r2.SendAsync(rq,ct);
                        if(rs.IsSuccessStatusCode){have.Add(i);anyOk=true;progress?.Report((int)Math.Min(99,have.Count*(long)ps*100/size));break;}
                        if((int)rs.StatusCode==403&&tr<4){using var q=await api.GetAsync(Url($"/api/uploads/{id}"),ct);if(q.IsSuccessStatusCode){using var d=JsonDocument.Parse(await q.Content.ReadAsStringAsync(ct));Read(d.RootElement);if(have.Contains(i))break;}}
                        if(tr>=4)throw new Exception($"O armazenamento recusou uma parte do arquivo (HTTP {(int)rs.StatusCode}).");
                    }
                    catch(Exception ex)when((ex is HttpRequestException or TaskCanceledException or IOException)&&!ct.IsCancellationRequested)
                    {
                        if(!anyOk&&tr>=2)return false;
                        if(tr>=4)throw new Exception("A conexão com o armazenamento caiu várias vezes. Tente de novo.");
                    }
                    await Task.Delay(TimeSpan.FromMilliseconds(800*tr),ct);
                }
            }
            using var cr=await api.PostAsync(Url($"/api/uploads/{id}/complete"),new StringContent("",System.Text.Encoding.UTF8,"application/json"),ct);
            var cb=await cr.Content.ReadAsStringAsync(ct);
            if(cr.IsSuccessStatusCode){progress?.Report(99);return true;}
            if((int)cr.StatusCode!=409)throw new Exception(UploadError(cb,cr));
            using var st=await api.GetAsync(Url($"/api/uploads/{id}"),ct);   // faltou parte: vê o que chegou e manda o resto
            using var sd=JsonDocument.Parse(await st.Content.ReadAsStringAsync(ct));Read(sd.RootElement);
        }
        throw new Exception("Não deu para terminar o envio. Tente de novo.");
    }

    static long? ReceivedOf(string body)
    {
        try{using var d=JsonDocument.Parse(body);return d.RootElement.ValueKind==JsonValueKind.Object&&d.RootElement.TryGetProperty("received",out var v)&&v.TryGetInt64(out var n)?n:null;}
        catch{return null;}
    }

    static string UploadError(string body,HttpResponseMessage r)
    {
        try{using var d=JsonDocument.Parse(body);if(d.RootElement.ValueKind==JsonValueKind.Object&&d.RootElement.TryGetProperty("error",out var e)&&e.GetString() is {Length:>0} s)return s;}catch{}
        return string.IsNullOrWhiteSpace(body)?$"Falha no upload: HTTP {(int)r.StatusCode}":body.Trim().Trim('"');
    }

    public async Task<string> GetCodeText(long attachmentId,CancellationToken ct=default)
    {
        Auth(); using var r=await _http.GetAsync(Url($"/api/files/{attachmentId}/text"),ct);
        var body=await r.Content.ReadAsStringAsync(ct);
        if(!r.IsSuccessStatusCode)throw new Exception(string.IsNullOrWhiteSpace(body)?$"Falha ao abrir código: HTTP {(int)r.StatusCode}":body.Trim().Trim('"'));
        return body;
    }

    public async Task DownloadFile(long attachmentId,string destination,IProgress<int>? progress=null,CancellationToken ct=default)
    {
        Auth();
        // v5.6.1: sem o limite de 20 s (arquivos grandes) e sem deixar arquivo pela metade quando a internet cai
        using var http=NetFix.Client(Timeout.InfiniteTimeSpan,false);
        http.DefaultRequestHeaders.Authorization=_http.DefaultRequestHeaders.Authorization;
        using var r=await http.GetAsync(Url($"/api/files/{attachmentId}"),HttpCompletionOption.ResponseHeadersRead,ct);
        if(!r.IsSuccessStatusCode)throw new Exception(r.StatusCode==HttpStatusCode.NotFound?"O arquivo não existe mais (a mensagem pode ter sido excluída).":r.StatusCode==HttpStatusCode.Forbidden?"Você não tem mais acesso a este arquivo.":$"Falha no download: HTTP {(int)r.StatusCode}");
        var total=r.Content.Headers.ContentLength;
        try
        {
            await using var src=await r.Content.ReadAsStreamAsync(ct); await using var dst=File.Create(destination);
            var buf=new byte[81920]; long read=0; int n; while((n=await src.ReadAsync(buf,ct))>0){await dst.WriteAsync(buf.AsMemory(0,n),ct);read+=n;if(total>0)progress?.Report((int)(read*100/total.Value));}
            if(total is long t&&read<t)throw new IOException("A conexão caiu antes de terminar o download.");
        }
        catch{try{File.Delete(destination);}catch{}throw;}
    }
    static string GetMime(string p)=>Path.GetExtension(p).ToLowerInvariant() switch{".png"=>"image/png",".jpg" or ".jpeg"=>"image/jpeg",".gif"=>"image/gif",".webp"=>"image/webp",".bmp"=>"image/bmp",".mp4"=>"video/mp4",".webm"=>"video/webm",".mov"=>"video/quicktime",".mp3"=>"audio/mpeg",".wav"=>"audio/wav",".ogg"=>"audio/ogg",".pdf"=>"application/pdf",".zip"=>"application/zip",".txt"=>"text/plain",_=>"application/octet-stream"};

    sealed class ProgressStreamContent(Stream stream,int bufferSize,IProgress<int>? progress):HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream target,TransportContext? context){var buffer=new byte[bufferSize];long sent=0;int n;while((n=await stream.ReadAsync(buffer))>0){await target.WriteAsync(buffer.AsMemory(0,n));sent+=n;if(stream.Length>0)progress?.Report((int)(sent*100/stream.Length));}}
        protected override bool TryComputeLength(out long length){length=stream.Length;return true;}
        protected override void Dispose(bool disposing){if(disposing)stream.Dispose();base.Dispose(disposing);}
    }

    // ── v3.4: servidor, categorias, cargos, avatar e ícone ──
    /// <summary>v5.2: sala Ausente (null = nenhuma) e minutos silenciado até mover (0 = nunca).</summary>
    public async Task SetAfk(int sid,int? channelId,int minutes){Auth();var r=await _http.PutAsJsonAsync(Url($"/api/servers/{sid}/afk"),new{ChannelId=channelId,TimeoutMinutes=minutes});await EnsureOk(r);}
    // v6.22: aviso de sala de voz e prazo dos arquivos
    public async Task<ServerAlertsInfo> GetServerAlerts(int sid){Auth();return await _http.GetFromJsonAsync<ServerAlertsInfo>(Url($"/api/servers/{sid}/alerts"))??new ServerAlertsInfo();}
    public async Task SetServerAlerts(int sid,bool enabled,List<int> channelIds){Auth();var r=await _http.PutAsJsonAsync(Url($"/api/servers/{sid}/alerts"),new{Enabled=enabled,ChannelIds=channelIds});await EnsureOk(r);}
    public async Task SetMyAlertMode(int sid,string mode){Auth();var r=await _http.PutAsJsonAsync(Url($"/api/servers/{sid}/alerts/me"),new{Mode=mode});await EnsureOk(r);}
    public async Task<TvConfigInfo> GetTvConfig(int sid,int cid){Auth();return await _http.GetFromJsonAsync<TvConfigInfo>(Url($"/api/servers/{sid}/channels/{cid}/tv"))??new TvConfigInfo();}   // v6.23
    public async Task<TvConfigInfo> SetTvConfig(int sid,int cid,bool hideAdult,List<TvListInfo> lists){Auth();var r=await _http.PutAsJsonAsync(Url($"/api/servers/{sid}/channels/{cid}/tv"),new{HideAdult=hideAdult,Lists=lists});await EnsureOk(r);return await r.Content.ReadFromJsonAsync<TvConfigInfo>()??new TvConfigInfo();}
    public async Task SetFileRetention(int sid,int days,bool? blockExecutables=null){Auth();var r=await _http.PutAsJsonAsync(Url($"/api/servers/{sid}/files"),new{RetentionDays=days,BlockExecutables=blockExecutables});await EnsureOk(r);}   // v7.25
    public async Task UpdateServer(int sid,string name){Auth();var r=await _http.PatchAsJsonAsync(Url($"/api/servers/{sid}"),new{Name=name});await EnsureOk(r);}
    public async Task DeleteServer(int sid){Auth();var r=await _http.DeleteAsync(Url($"/api/servers/{sid}"));await EnsureOk(r);}
    public async Task LeaveServer(int sid){Auth();var r=await _http.PostAsync(Url($"/api/servers/{sid}/leave"),null);await EnsureOk(r);}
    public async Task<List<CategoryItem>> Categories(int sid){Auth();return await _http.GetFromJsonAsync<List<CategoryItem>>(Url($"/api/servers/{sid}/categories"))??[];}
    public async Task CreateCategory(int sid,string name){Auth();var r=await _http.PostAsJsonAsync(Url($"/api/servers/{sid}/categories"),new{Name=name});await EnsureOk(r);}
    public async Task RenameCategory(int sid,int id,string name){Auth();var r=await _http.PatchAsJsonAsync(Url($"/api/servers/{sid}/categories/{id}"),new{Name=name});await EnsureOk(r);}
    public async Task DeleteCategory(int sid,int id){Auth();var r=await _http.DeleteAsync(Url($"/api/servers/{sid}/categories/{id}"));await EnsureOk(r);}
    public async Task SaveLayout(int sid,IEnumerable<LayoutEntry> categories,IEnumerable<LayoutEntry> channels){Auth();var r=await _http.PutAsJsonAsync(Url($"/api/servers/{sid}/layout"),new{Categories=categories,Channels=channels});await EnsureOk(r);}
    public async Task RenameChannel(int sid,int cid,string name){Auth();var r=await _http.PatchAsJsonAsync(Url($"/api/servers/{sid}/channels/{cid}"),new{Name=name});await EnsureOk(r);}
    public async Task<List<RoleItem>> Roles(int sid){Auth();return await _http.GetFromJsonAsync<List<RoleItem>>(Url($"/api/servers/{sid}/roles"))??[];}
    public async Task<RoleItem> CreateRole(int sid,string name,string color,bool hoist,long perms){Auth();var r=await _http.PostAsJsonAsync(Url($"/api/servers/{sid}/roles"),new{Name=name,Color=color,Hoist=hoist,Permissions=perms});await EnsureOk(r);return (await r.Content.ReadFromJsonAsync<RoleItem>())!;}
    public async Task UpdateRole(int sid,int id,string name,string color,bool hoist,long perms){Auth();var r=await _http.PatchAsJsonAsync(Url($"/api/servers/{sid}/roles/{id}"),new{Name=name,Color=color,Hoist=hoist,Permissions=perms});await EnsureOk(r);}
    public async Task DeleteRole(int sid,int id){Auth();var r=await _http.DeleteAsync(Url($"/api/servers/{sid}/roles/{id}"));await EnsureOk(r);}
    public async Task OrderRoles(int sid,IEnumerable<int> topToBottom){Auth();var r=await _http.PutAsJsonAsync(Url($"/api/servers/{sid}/roles/order"),new{RoleIds=topToBottom});await EnsureOk(r);}
    public async Task SetMemberRoles(int sid,int uid,IEnumerable<int> roleIds){Auth();var r=await _http.PutAsJsonAsync(Url($"/api/servers/{sid}/members/{uid}/roles"),new{RoleIds=roleIds});await EnsureOk(r);}
    public async Task<string> UploadAvatar(byte[] png){var r=await PostImage("/api/social/me/avatar",png);return r.AvatarUrl??"";}
    public async Task RemoveAvatar(){Auth();var r=await _http.DeleteAsync(Url("/api/social/me/avatar"));await EnsureOk(r);}
    public async Task<string> UploadServerIcon(int sid,byte[] png){var r=await PostImage($"/api/servers/{sid}/icon",png);return r.IconUrl??"";}
    public async Task RemoveServerIcon(int sid){Auth();var r=await _http.DeleteAsync(Url($"/api/servers/{sid}/icon"));await EnsureOk(r);}
    async Task<MediaUploadResult> PostImage(string path,byte[] png)
    {
        Auth();
        using var content=new MultipartFormDataContent();
        bool gif=png.Length>=6&&png[0]=='G'&&png[1]=='I'&&png[2]=='F';   // v4.1: GIF animado vai como GIF
        var file=new ByteArrayContent(png);file.Headers.ContentType=new MediaTypeHeaderValue(gif?"image/gif":"image/png");
        content.Add(file,"file",gif?"imagem.gif":"imagem.png");
        using var r=await _http.PostAsync(Url(path),content);
        await EnsureOk(r);
        return (await r.Content.ReadFromJsonAsync<MediaUploadResult>())??new();
    }

    // ── v5.8: conta (e-mail) ───────────────────────────────────
    public async Task<AccountInfo> Account(){Auth();var r=await _http.GetAsync(Url("/api/auth/me"));await EnsureOk(r);return (await r.Content.ReadFromJsonAsync<AccountInfo>())!;}
    public async Task<string> ResendEmailConfirmation(){Auth();var r=await _http.PostAsync(Url("/api/auth/email/resend"),null);await EnsureOk(r);return (await r.Content.ReadFromJsonAsync<MessageResult>())?.Message??"Link enviado.";}   // v7.16
    public async Task<string> ChangeEmail(string email,string password){Auth();var r=await _http.PostAsJsonAsync(Url("/api/auth/email"),new{Email=email,Password=password});await EnsureOk(r);return (await r.Content.ReadFromJsonAsync<EmailResult>())?.Email??email;}
    // ── v5.7: tópicos ──────────────────────────────────────────
    public async Task<ThreadPage> GetThread(long rootId,long? before=null){Auth();var r=await _http.GetAsync(Url($"/api/messages/{rootId}/thread?take=100"+(before is long b?$"&before={b}":"")));await EnsureOk(r);return (await r.Content.ReadFromJsonAsync<ThreadPage>())!;}
    public async Task SendThread(long rootId,string content,long? replyTo=null){Auth();var r=await _http.PostAsJsonAsync(Url($"/api/messages/{rootId}/thread"),new{Content=content,Type="Text",ReplyToId=replyTo,ExpiresInMinutes=AppSettings.Current.ExpireChannelMinutes});await EnsureOk(r);}
    // ── v5.7: emojis do servidor ───────────────────────────────
    public async Task<List<EmojiItem>> Emojis(int sid){Auth();return await _http.GetFromJsonAsync<List<EmojiItem>>(Url($"/api/servers/{sid}/emojis"))??[];}
    public async Task<EmojiItem> UploadEmoji(int sid,string name,byte[] image)
    {
        Auth();
        using var content=new MultipartFormDataContent();
        var ext=ImageExt(image);
        var file=new ByteArrayContent(image);file.Headers.ContentType=new MediaTypeHeaderValue(ext=="jpg"?"image/jpeg":"image/"+ext);
        content.Add(new StringContent(name),"name");
        content.Add(file,"file","emoji."+ext);
        using var r=await _http.PostAsync(Url($"/api/servers/{sid}/emojis"),content);
        await EnsureOk(r);
        return (await r.Content.ReadFromJsonAsync<EmojiItem>())!;
    }
    static string ImageExt(byte[] b)=>b.Length>=4&&b[0]==0x89&&b[1]==0x50?"png":b.Length>=3&&b[0]==0xFF&&b[1]==0xD8?"jpg":b.Length>=4&&b[0]=='G'&&b[1]=='I'&&b[2]=='F'?"gif":b.Length>=12&&b[8]=='W'&&b[9]=='E'&&b[10]=='B'&&b[11]=='P'?"webp":"png";
    public async Task DeleteEmoji(int sid,int id){Auth();var r=await _http.DeleteAsync(Url($"/api/servers/{sid}/emojis/{id}"));await EnsureOk(r);}
    // ── v5.7: webhooks e bots ──────────────────────────────────
    public async Task<List<WebhookItem>> Webhooks(int cid){Auth();var r=await _http.GetAsync(Url($"/api/channels/{cid}/webhooks"));await EnsureOk(r);return (await r.Content.ReadFromJsonAsync<List<WebhookItem>>())??[];}
    public async Task<WebhookCreated> CreateWebhook(int cid,string name,string outgoingUrl,string prefix){Auth();var r=await _http.PostAsJsonAsync(Url($"/api/channels/{cid}/webhooks"),new{Name=name,OutgoingUrl=outgoingUrl,CommandPrefix=prefix});await EnsureOk(r);return (await r.Content.ReadFromJsonAsync<WebhookCreated>())!;}
    public async Task<WebhookCreated> UpdateWebhook(int id,string? name=null,string? outgoingUrl=null,string? prefix=null,bool regenerateToken=false,bool regenerateSecret=false){Auth();var r=await _http.PatchAsJsonAsync(Url($"/api/webhooks/{id}"),new{Name=name,OutgoingUrl=outgoingUrl,CommandPrefix=prefix,ChannelId=(int?)null,RegenerateToken=regenerateToken,RegenerateSecret=regenerateSecret});await EnsureOk(r);return (await r.Content.ReadFromJsonAsync<WebhookCreated>())!;}
    public async Task DeleteWebhook(int id){Auth();var r=await _http.DeleteAsync(Url($"/api/webhooks/{id}"));await EnsureOk(r);}
    public async Task TestWebhook(int id){Auth();var r=await _http.PostAsync(Url($"/api/webhooks/{id}/test"),null);await EnsureOk(r);}

    public async Task<List<VoiceMemberItem>> VoiceStates(int sid){Auth();return await _http.GetFromJsonAsync<List<VoiceMemberItem>>(Url($"/api/servers/{sid}/voice"))??[];}
    public async Task<List<MemberItem>> Members(int sid){Auth();return await _http.GetFromJsonAsync<List<MemberItem>>(Url($"/api/servers/{sid}/members"))??[];}
    public async Task<InviteItem> CreateInvite(int sid,int hours=24,int maxUses=0,int? channelId=null){Auth();var r=await _http.PostAsJsonAsync(Url($"/api/servers/{sid}/invites"),new{ExpiresInHours=hours,MaxUses=maxUses,ChannelId=channelId});await EnsureOk(r);return (await r.Content.ReadFromJsonAsync<InviteItem>())!;}
    /// <summary>v7.01: prévia de um link (null = sem prévia). O JSON vai do jeito que veio para a página do chat.</summary>
    public async Task<JsonElement?> LinkPreview(string url){Auth();var r=await _http.GetAsync(Url("/api/embeds?url="+Uri.EscapeDataString(url)));if(r.StatusCode==HttpStatusCode.NoContent||r.StatusCode==HttpStatusCode.NotFound)return null;await EnsureOk(r);return await r.Content.ReadFromJsonAsync<JsonElement>();}
    public async Task<InvitePreviewItem> InvitePreview(string code){Auth();var r=await _http.GetAsync(Url("/api/invites/"+Uri.EscapeDataString(code)));await EnsureOk(r);return (await r.Content.ReadFromJsonAsync<InvitePreviewItem>())!;}
    public async Task<JoinInviteResult> JoinInvite(string code){Auth();var r=await _http.PostAsJsonAsync(Url("/api/invites/join"),new{Code=code});await EnsureOk(r);return (await r.Content.ReadFromJsonAsync<JoinInviteResult>())!;}
    public async Task ChangeRole(int sid,int uid,string role){Auth();var r=await _http.PatchAsJsonAsync(Url($"/api/servers/{sid}/members/{uid}/role"),new{Role=role});await EnsureOk(r);}
    public async Task Kick(int sid,int uid){Auth();var r=await _http.DeleteAsync(Url($"/api/servers/{sid}/members/{uid}"));await EnsureOk(r);}
    public async Task Ban(int sid,int uid,string reason=""){Auth();var r=await _http.PostAsJsonAsync(Url($"/api/servers/{sid}/bans/{uid}"),new{Reason=reason});await EnsureOk(r);}
    public async Task DeleteChannel(int sid,int cid){Auth();var r=await _http.DeleteAsync(Url($"/api/servers/{sid}/channels/{cid}"));await EnsureOk(r);}
    public async Task SetChannelAccess(int sid,int cid,int uid,bool allowed){Auth();var r=await _http.PostAsJsonAsync(Url($"/api/servers/{sid}/channels/{cid}/access"),new{UserId=uid,Allowed=allowed});await EnsureOk(r);}
    async Task EnsureOk(HttpResponseMessage r)
    {
        if(r.IsSuccessStatusCode)return;
        var body=(await r.Content.ReadAsStringAsync()).Trim().Trim('"');
        if((int)r.StatusCode==503&&r.Headers.Contains("X-Vyron-Maintenance")){try{MaintenanceDetected?.Invoke(body);}catch{} throw new Exception(body.Length>0?body:"O VYRON está em manutenção. Volta já!");}   // v6.3
        if(body.StartsWith("{")) body="";   // detalhes técnicos (ProblemDetails) não vão para a tela
        throw new Exception(r.StatusCode switch
        {
            HttpStatusCode.TooManyRequests => body.Length>0?body:"Você está indo rápido demais. Espere alguns segundos.",
            HttpStatusCode.Unauthorized => "Sua sessão expirou. Entre de novo.",
            HttpStatusCode.Forbidden => body.Length>0?body:"Você não tem permissão para isso.",
            HttpStatusCode.RequestEntityTooLarge => "Arquivo grande demais para o servidor.",
            _ => body.Length>0?body:$"HTTP {(int)r.StatusCode} ({r.StatusCode})"
        });
    }

    // ── v3.5: segurança da conta e registro de auditoria ──
    public async Task<AuthResponse> ChangePassword(string current,string next){Auth();var r=await _http.PostAsJsonAsync(Url("/api/auth/password"),new{CurrentPassword=current,NewPassword=next});await EnsureOk(r);return (await r.Content.ReadFromJsonAsync<AuthResponse>())!;}
    // ── v6.3: denúncias ──
    internal async Task<string> Report(string scope,long? messageId,int? userId,string reason,string note){Auth();var r=await _http.PostAsJsonAsync(Url("/api/reports"),new{Scope=scope,MessageId=messageId,UserId=userId,Reason=reason,Note=note});await EnsureOk(r);var j=System.Text.Json.Nodes.JsonNode.Parse(await r.Content.ReadAsStringAsync());return (string?)j?["message"]??"Denúncia enviada. Obrigado!";}
    /// <summary>v6.3: o servidor respondeu "em manutenção" (503) — a janela mostra a tela de manutenção.</summary>
    internal static event Action<string>? MaintenanceDetected;
    internal async Task<System.Text.Json.Nodes.JsonNode?> Privacy(){Auth();var r=await _http.GetAsync(Url("/api/me/privacy"));if(!r.IsSuccessStatusCode)return null;return System.Text.Json.Nodes.JsonNode.Parse(await r.Content.ReadAsStringAsync());}   // v6.3: ocultar IP (do plano)
    internal async Task SetPrivacy(bool hideIp){Auth();var r=await _http.PutAsJsonAsync(Url("/api/me/privacy"),new{HideIp=hideIp});await EnsureOk(r);}   // v6.3
    internal async Task<System.Text.Json.Nodes.JsonNode?> SiteStatus(){var r=await _http.GetAsync(Url("/api/status"));if(!r.IsSuccessStatusCode)return null;return System.Text.Json.Nodes.JsonNode.Parse(await r.Content.ReadAsStringAsync());}   // v6.3: público
    internal async Task<System.Text.Json.Nodes.JsonNode?> VyronInbox(){Auth();var r=await _http.GetAsync(Url("/api/vyron/inbox"));await EnsureOk(r);return System.Text.Json.Nodes.JsonNode.Parse(await r.Content.ReadAsStringAsync());}   // v6.3
    internal async Task VyronInboxRead(long lastId){Auth();var r=await _http.PostAsJsonAsync(Url("/api/vyron/inbox/read"),new{LastId=lastId});await EnsureOk(r);}   // v6.3
    internal async Task<string> Concern(int userId){Auth();var r=await _http.PostAsJsonAsync(Url("/api/wellbeing/concern"),new{UserId=userId});await EnsureOk(r);var j=System.Text.Json.Nodes.JsonNode.Parse(await r.Content.ReadAsStringAsync());return (string?)j?["message"]??"Recado enviado.";}   // v6.3 passo 4: "estou preocupado"
    internal async Task TimeoutMember(int sid,int userId,int minutes,string reason){Auth();var r=await _http.PostAsJsonAsync(Url($"/api/servers/{sid}/members/{userId}/timeout"),new{Minutes=minutes,Reason=reason});await EnsureOk(r);}   // v6.3 passo 3
    // ── v6.2: sessões e LGPD ──
    internal async Task LogoutAsync(){if(string.IsNullOrEmpty(ClientSession.Token))return;Auth();using var r=await _http.PostAsync(Url("/api/auth/logout"),null);}
    internal async Task<List<System.Text.Json.Nodes.JsonNode>> Sessions(){Auth();var r=await _http.GetAsync(Url("/api/auth/sessions"));await EnsureOk(r);var a=System.Text.Json.Nodes.JsonNode.Parse(await r.Content.ReadAsStringAsync()) as System.Text.Json.Nodes.JsonArray;return a==null?new():a.Where(x=>x!=null).Select(x=>x!).ToList();}
    internal async Task EndSession(string id){Auth();var r=await _http.DeleteAsync(Url("/api/auth/sessions/"+Uri.EscapeDataString(id)));await EnsureOk(r);}
    internal async Task<byte[]> MyData(){Auth();var r=await _http.GetAsync(Url("/api/auth/my-data"));await EnsureOk(r);return await r.Content.ReadAsByteArrayAsync();}
    internal async Task DeleteAccount(string password){Auth();var r=await _http.PostAsJsonAsync(Url("/api/auth/delete"),new{Password=password,Confirm="EXCLUIR"});await EnsureOk(r);}
    public async Task LogoutAll(){Auth();var r=await _http.PostAsync(Url("/api/auth/logout-all"),null);await EnsureOk(r);}
    public async Task Deactivate(string password){Auth();var r=await _http.PostAsJsonAsync(Url("/api/auth/deactivate"),new{Password=password});await EnsureOk(r);}
    public async Task<List<AuditItem>> Audit(int sid){Auth();var r=await _http.GetAsync(Url($"/api/servers/{sid}/audit"));await EnsureOk(r);return (await r.Content.ReadFromJsonAsync<List<AuditItem>>())??[];}


    public async Task<UserProfileItem> MyProfile(){Auth();return (await _http.GetFromJsonAsync<UserProfileItem>(Url("/api/social/me")))!;}
    public async Task UpdateProfile(string displayName,string bio,string avatarUrl,string status){Auth();var r=await _http.PutAsJsonAsync(Url("/api/social/me"),new{DisplayName=displayName,Bio=bio,AvatarUrl=avatarUrl,Status=status});await EnsureOk(r);}
    public async Task<List<SocialUserItem>> SearchUsers(string q){Auth();return await _http.GetFromJsonAsync<List<SocialUserItem>>(Url("/api/social/users/search?q="+Uri.EscapeDataString(q)))??[];}
    public async Task<UserCardItem> UserCard(int uid){Auth();var r=await _http.GetAsync(Url($"/api/social/users/{uid}/profile"));await EnsureOk(r);return (await r.Content.ReadFromJsonAsync<UserCardItem>())!;}   // v3.8
    public async Task<List<SocialUserItem>> Friends(){Auth();return await _http.GetFromJsonAsync<List<SocialUserItem>>(Url("/api/social/friends"))??[];}
    public async Task<List<FriendRequestItem>> PendingFriends(){Auth();return await _http.GetFromJsonAsync<List<FriendRequestItem>>(Url("/api/social/friends/pending"))??[];}
    /// <summary>v6.78: devolve "Accepted" (a pessoa já tinha pedido → amizade feita) ou "Pending".</summary>
    public async Task<string> RequestFriend(int uid){Auth();var r=await _http.PostAsJsonAsync(Url("/api/social/friends/request"),new{UserId=uid});await EnsureOk(r);try{var j=await r.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();if(j.ValueKind==System.Text.Json.JsonValueKind.Object&&(j.TryGetProperty("status",out var st)||j.TryGetProperty("Status",out st)))return st.GetString()??"Pending";}catch{}return "Pending";}
    public async Task<List<SocialUserItem>> FriendSuggestions(){Auth();return await _http.GetFromJsonAsync<List<SocialUserItem>>(Url("/api/social/users/suggestions"))??[];}   // v6.78
    public async Task<string> FriendRequestPolicy(){Auth();var r=await _http.GetFromJsonAsync<PrivacyItem>(Url("/api/social/me/privacy"));return r?.FriendRequests??"all";}   // v6.78
    public async Task SetFriendRequestPolicy(string v){Auth();var r=await _http.PutAsJsonAsync(Url("/api/social/me/privacy"),new{FriendRequests=v});await EnsureOk(r);}   // v6.78
    public async Task FriendAction(long id,string action){Auth();var r=await _http.PostAsJsonAsync(Url($"/api/social/friends/{id}/action"),new{Action=action});await EnsureOk(r);}
    public async Task RemoveFriend(int uid){Auth();var r=await _http.DeleteAsync(Url($"/api/social/friends/{uid}"));await EnsureOk(r);}
    public async Task<List<SocialUserItem>> Blocks(){Auth();return await _http.GetFromJsonAsync<List<SocialUserItem>>(Url("/api/social/blocks"))??[];}
    public async Task UnblockUser(int uid){Auth();var r=await _http.DeleteAsync(Url($"/api/social/blocks/{uid}"));await EnsureOk(r);}
    public async Task BlockUser(int uid){Auth();var r=await _http.PostAsJsonAsync(Url("/api/social/blocks"),new{UserId=uid});await EnsureOk(r);}
    public async Task<List<DmItem>> Dms(){Auth();return await _http.GetFromJsonAsync<List<DmItem>>(Url("/api/social/dms"))??[];}
    public async Task<DirectConversationItem> OpenDm(int uid){Auth();var r=await _http.PostAsync(Url($"/api/social/dms/with/{uid}"),null);await EnsureOk(r);return (await r.Content.ReadFromJsonAsync<DirectConversationItem>())!;}
    public async Task<List<DirectMessageItem>> DmHistory(long id,long? before=null,long? around=null){Auth();var q=$"/api/social/dms/{id}/messages?take={PageSize}"+(before is long b?$"&before={b}":"")+(around is long a?$"&around={a}":"");return await _http.GetFromJsonAsync<List<DirectMessageItem>>(Url(q))??[];}
    // v7.68: figurinhas (coleção, enviar em canal/DM, salvar a de outra pessoa, tirar, criar)
    public async Task<List<StickerItem>> Stickers(){Auth();return await _http.GetFromJsonAsync<List<StickerItem>>(Url("/api/stickers"))??[];}
    public async Task SendSticker(int cid,string key,long? replyTo=null){Auth();var r=await _http.PostAsJsonAsync(Url($"/api/channels/{cid}/messages"),new{Content="",Sticker=key,ReplyToId=replyTo,ExpiresInMinutes=AppSettings.Current.ExpireChannelMinutes});await EnsureOk(r);}
    public async Task SendDmSticker(long id,string key,long? replyTo=null){Auth();var r=await _http.PostAsJsonAsync(Url($"/api/social/dms/{id}/messages"),new{Content="",Sticker=key,ReplyToId=replyTo,ExpiresInMinutes=AppSettings.Current.ExpireDmMinutes});await EnsureOk(r);}
    public async Task SaveSticker(string key){Auth();using var c=new StringContent("{}",System.Text.Encoding.UTF8,"application/json");var r=await _http.PostAsync(Url($"/api/stickers/{Uri.EscapeDataString(key)}/save"),c);await EnsureOk(r);}
    public async Task RemoveSticker(string key){Auth();var r=await _http.DeleteAsync(Url($"/api/stickers/{Uri.EscapeDataString(key)}"));await EnsureOk(r);}
    public async Task<StickerItem?> CreateSticker(byte[] image,string imageName,string imageType,byte[]? sound,string soundName,string soundType,int soundMs)
    {
        Auth();
        using var form=new MultipartFormDataContent();
        var ic=new ByteArrayContent(image);ic.Headers.ContentType=new System.Net.Http.Headers.MediaTypeHeaderValue(string.IsNullOrEmpty(imageType)?"application/octet-stream":imageType);
        form.Add(ic,"image",string.IsNullOrWhiteSpace(imageName)?"figurinha.webp":imageName);
        if(sound!=null&&sound.Length>0)
        {
            var sc=new ByteArrayContent(sound);sc.Headers.ContentType=new System.Net.Http.Headers.MediaTypeHeaderValue(string.IsNullOrEmpty(soundType)?"application/octet-stream":soundType);
            form.Add(sc,"sound",string.IsNullOrWhiteSpace(soundName)?"som.m4a":soundName);
            form.Add(new StringContent(soundMs.ToString(System.Globalization.CultureInfo.InvariantCulture)),"soundMs");
        }
        var r=await _http.PostAsync(Url("/api/stickers"),form);await EnsureOk(r);
        return await r.Content.ReadFromJsonAsync<StickerItem>();
    }
    public async Task SendDm(long id,string content,string type="Text",long? replyTo=null){Auth();var r=await _http.PostAsJsonAsync(Url($"/api/social/dms/{id}/messages"),new{Content=content,Type=type,ReplyToId=replyTo,ExpiresInMinutes=AppSettings.Current.ExpireDmMinutes});await EnsureOk(r);}
    public async Task ReadDm(long id){Auth();var r=await _http.PostAsync(Url($"/api/social/dms/{id}/read"),null);await EnsureOk(r);}
    /// <summary>v4.1: servidores STUN/TURN para a chamada P2P (JSON { iceServers, relayAvailable }).</summary>
    // v6.30: câmera do celular no Estúdio (pareamento por QR Code)
    public async Task<(string Id,string Key)> CamCreate(){Auth();var r=await _http.PostAsync(Url("/api/cam/pairs"),null);await EnsureOk(r);var j=System.Text.Json.Nodes.JsonNode.Parse(await r.Content.ReadAsStringAsync())!;return ((string)j["id"]!,(string)j["key"]!);}
    /// <summary>Oferta nova do celular (depois de <paramref name="after"/>). null = nada novo; lança <see cref="KeyNotFoundException"/> se o código venceu.</summary>
    public async Task<(int Seq,string Sdp,string Device)?> CamOffer(string id,int after,CancellationToken ct){Auth();using var r=await _http.GetAsync(Url($"/api/cam/pairs/{Uri.EscapeDataString(id)}/offer?after={after}"),ct);if(r.StatusCode==HttpStatusCode.NotFound)throw new KeyNotFoundException();if(r.StatusCode==HttpStatusCode.NoContent)return null;await EnsureOk(r);var j=System.Text.Json.Nodes.JsonNode.Parse(await r.Content.ReadAsStringAsync(ct))!;return ((int)j["seq"]!,(string)j["sdp"]!,(string?)j["device"]??"Celular");}
    public async Task CamAnswer(string id,int seq,string sdp){Auth();using var r=await _http.PostAsJsonAsync(Url($"/api/cam/pairs/{Uri.EscapeDataString(id)}/answer"),new{Seq=seq,Sdp=sdp});if(r.StatusCode==HttpStatusCode.Conflict)return;await EnsureOk(r);}
    public async Task CamDelete(string id){Auth();using var r=await _http.DeleteAsync(Url($"/api/cam/pairs/{Uri.EscapeDataString(id)}"));}
    public async Task<string> IceServers(){Auth();var r=await _http.GetAsync(Url("/api/rtc/ice"));await EnsureOk(r);return await r.Content.ReadAsStringAsync();}
    public async Task<VoiceSession> DirectVoiceSession(long id){Auth();var r=await _http.GetAsync(Url($"/api/trtc/direct/{id}/session"));await EnsureOk(r);return (await r.Content.ReadFromJsonAsync<VoiceSession>())!;}
}

/// <summary>v7.37: a sala de voz não abriu agora (servidores de voz se reconectando, cheios ou fora do ar) — vale tentar de novo sozinho.</summary>
public sealed class VoiceRetryException : Exception { public VoiceRetryException(string message) : base(message) { } }
