using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Hubs;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v5.0 — Entrar numa sala de voz de servidor: devolve como conectar agora.
///  • mode "livekit": sala só de áudio no servidor de mídia próprio (url wss + passe de entrada);
///  • mode "trtc": sala em modo vídeo (alguém com câmera/tela) ou servidor de mídia não configurado → Tencent.
/// Também entrega as bibliotecas da página de voz (LiveKit e RNNoise), baixadas pelo server-setup.sh.
/// </summary>
[ApiController]
public sealed class VoiceController(AppDbContext db, IConfiguration cfg, TrtcUserSigService sig, ServerPermissionService perms, LiveKitService livekit, SiteConfig site, UsageMonitor usage,
    Entitlements ents, PlanConfig plans, SecretBox box, IHubContext<ChatHub> hub) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [Authorize, HttpGet("api/voice/channels/{channelId:int}/connect")]
    public async Task<IActionResult> Connect(int channelId, [FromQuery(Name = "native")] string? nativeArg = null, [FromQuery(Name = "watch")] string? watchArg = null)   // v6.96: native = voz nativa do app Android
    {
        // v7.52: o app manda "native=1" e o servidor só aceitava true/false ("Valor inválido em native" — a voz nativa nunca
        // tinha funcionado nas salas). Aceita os dois; e só vale com a voz nativa ligada no painel.
        bool native = nativeArg is "1" or "true" or "True" && Features.AndroidNativeVoiceOn;
        // v7.68: telas nativas do app sem a voz nativa: o app só ASSISTE (câmeras e telas) com um passe escondido que não publica nada
        bool watch = !native && watchArg is "1" or "true" or "True";
        // v5.6: versão mínima do app nas salas de voz (Clients:MinVersion; vazio = qualquer uma).
        // Evita salas "partidas" quando alguém com um app muito antigo entra (cada um num servidor de voz).
        if (TooOld(out var min)) return StatusCode(426, $"Seu VYRON está desatualizado. Atualize para a versão {min} ou mais nova (ícone de atualização no canto da janela ou reinicie o app).");
        var channel = await db.Channels.AsNoTracking().SingleOrDefaultAsync(c => c.Id == channelId);
        if (channel is null) return NotFound("Canal não encontrado.");
        if (!string.Equals(channel.Type, "Voice", StringComparison.OrdinalIgnoreCase)) return BadRequest("Este não é um canal de voz.");
        if (!await perms.CanAccessChannel(channelId, Uid)) return Forbid();
        if (await Discipline.WriteBlock(db, Uid, channel.ServerId) is string wb) return StatusCode(403, wb);   // v6.3: silenciado/suspenso não entra na voz
        var user = await db.Users.FindAsync(Uid); if (user is null) return Unauthorized();
        var identity = TrtcController.TrtcId(user.Id, user.Username);
        // v6.0: servidor com Tencent próprio → sala sempre no Tencent (com o app TRTC do dono)
        if (plans.Current.ServerTencentEnabled && await db.Servers.AsNoTracking().AnyAsync(s => s.Id == channel.ServerId && s.TencentEnabled && s.TencentAppId != null))
            TencentServers.Mark(channelId, channel.ServerId);
        else TencentServers.Unmark(channelId);
        var ent = await ents.For(Uid, channel.ServerId);   // v6.0: o que o plano da pessoa libera
        // v5.0: sala já em andamento no servidor próprio continua lá; sala nova só vai se o LiveKit estiver no ar
        bool live = livekit.Enabled && VendorReady() && (VoiceTracker.ChannelCount(channelId) > 0 || await livekit.Healthy());
        var mode = VoiceModes.Get(channelId, live);
        bool isAfk = await db.Servers.AsNoTracking().AnyAsync(s => s.Id == channel.ServerId && s.AfkChannelId == channelId);

        if (mode == VoiceModes.Audio)
        {
            // v6.5: em qual VPS de voz (a da sala, ou a mais folgada para sala nova). Premium tem prioridade; Grátis entra no que sobra.
            bool already = VoiceTracker.UserStillIn(Uid, channelId);
            var place = await livekit.Place(channelId, Uid, ent.Premium, already, channel.ServerId);
            if (place.Node == null && place.Problem == LiveKitService.PinnedDown) return StatusCode(503, place.Problem);   // v7.30: VPS fixa do servidor fora do ar
            if (place.Node == null && place.NoneUp && !VoiceModes.CanUseVyronTencent(channelId))
                return StatusCode(503, "Os servidores de voz estão se reconectando — tentando de novo sozinho.");   // v7.37: sem Tencent de reserva, o app/página tenta de novo
            if (place.Node == null && place.NoneUp && TencentHealth.Suspended)
                return StatusCode(503, "Os servidores de voz estão se reconectando — tente de novo em instantes.");   // v7.23: o Tencent está suspenso
            if (place.Node == null && place.NoneUp)
            {
                // nenhuma VPS de voz no ar: a sala vai para o Tencent (como sempre foi) e volta sozinha quando alguma responder
                await VoiceModes.Set(channelId, VoiceModes.Video);
                VoiceModes.ScheduleBackToAudio(channelId, 60);
                mode = VoiceModes.Video;
            }
            else if (place.Node == null)
            {
                // Premium sem lugar numa sala nova: abre no Tencent do VYRON (se o plano deixar). Senão: cheio, tenta daqui a pouco.
                if (ent.Premium && ent.CanUseVyronTencent && !TencentHealth.Suspended && VoiceTracker.ChannelCount(channelId) == 0 && VoiceModes.CanUseVyronTencent(channelId))
                {
                    await VoiceModes.PinCapacity(channelId);
                    mode = VoiceModes.Video;
                }
                else return StatusCode(503, place.Problem ?? LiveKitService.FullAll);
            }
            else
            {
                if (place.Moved)   // a VPS da sala caiu: quem já está nela reconecta na nova
                {
                    var others = VoiceTracker.ConnectionsIn(channelId).Where(c => VoiceTracker.Get(c)?.UserId != Uid).ToList();
                    if (others.Count > 0) await hub.Clients.Clients(others).SendAsync("VoiceRefresh", channelId);
                }
                var p = await db.UserProfiles.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == Uid);
                var name = string.IsNullOrWhiteSpace(p?.DisplayName) ? user.Username : p!.DisplayName;
                var mod = VoiceTracker.GetModeration(channel.ServerId, Uid);
                // v5.10: câmera e tela no servidor próprio (v5.11: não se a VPS estiver no limite; v6.0: só o que o plano libera)
                bool vidOk = VideoAllowedHere(channelId);
                bool camOk = vidOk && !isAfk && ent.Camera, screenOk = vidOk && !isAfk && ent.Screen;
                bool video = camOk || screenOk;
                return Ok(new
                {
                    mode, channelId, channelName = channel.Name, identity,
                    url = place.Node.PublicUrl, node = place.Node.Name,
                    token = livekit.JoinToken(place.Node, channelId, identity, name, p?.AvatarUrl ?? "", mod.Mute || isAfk, mod.Deaf, camOk, screenOk, DecoMeta(p)),   // v5.2: na Ausente ninguém fala
                    // v6.96: voz nativa (app Android, ?native=1): o app usa o "token" acima; a página assiste escondida com este
                    viewer = native || watch ? new { identity = identity + LiveKitService.NativeViewerSuffix, token = livekit.ViewerToken(place.Node, channelId, identity, name, mod.Deaf) } : null,
                    vendor = VendorVersion(),
                    video, ent = ent.ToClient()
                });
            }
        }
        try
        {
            uint roomId = checked((uint)(100000 + channel.Id));   // mesma sala TRTC de sempre
            // v6.0: do dono, se o servidor tem Tencent próprio. v6.1: + PrivateMapKey (o Tencent só deixa enviar o que o plano libera)
            var creds = await TrtcCreds.For(db, box, plans, sig, cfg, channel.ServerId, identity, roomId, ent.TrtcPrivileges(TencentServers.IsForced(channelId), isAfk));
            if (creds.Strict && !TrtcCreds.ClientKnowsKey(Request)) return StatusCode(426, TrtcCreds.OldAppMessage);
            return Ok(new
            {
                mode = VoiceModes.Video, channelId, channelName = channel.Name, identity,
                trtc = new { sdkAppId = creds.AppId, roomId, userId = identity, userSig = creds.Sig, channelId, channelName = channel.Name, privateMapKey = creds.Key },
                ent = ent.ToClient(), ownTencent = creds.Own
            });
        }
        catch (Exception ex) { return ApiErrors.Unavailable(this, ex, "voz:tencent"); }   // v7.40: detalhe só nos relatórios
    }

    /// <summary>
    /// v5.2 — Som da tela transmitida nas salas em modo vídeo: vai por uma sala paralela no servidor próprio,
    /// separado da voz. Só quem clica em "Assistir" recebe. 404 = indisponível (o app usa o jeito antigo, misturado na voz).
    /// </summary>
    [Authorize, HttpGet("api/voice/channels/{channelId:int}/screen-audio")]
    public async Task<IActionResult> ScreenAudio(int channelId)
    {
        // v6.7: o som das telas vai SEMPRE separado da voz quando existe servidor de voz próprio — também com "tudo no Tencent"
        // e em servidores com Tencent próprio. 404 = não existe (o app antigo mistura na voz); 503 = fora do ar agora (o app tenta de novo).
        if (!livekit.Enabled || !VendorReady()) return NotFound();
        if (!await livekit.Healthy()) return StatusCode(503, "Servidor de som das telas fora do ar agora.");
        var member = VoiceTracker.ConnectionsOf(Uid).Select(x => x.Member).FirstOrDefault(m => m.ChannelId == channelId);
        if (member == null) return Forbid();   // só quem está na sala
        if (!await perms.CanAccessChannel(channelId, Uid)) return Forbid();
        var user = await db.Users.FindAsync(Uid); if (user is null) return Unauthorized();
        var identity = TrtcController.TrtcId(user.Id, user.Username);
        var mod = VoiceTracker.GetModeration(member.ServerId, Uid);
        // v6.5: na mesma VPS da sala (sala no Tencent sem VPS ainda: escolhe uma, com a prioridade de quem já está na sala)
        var place = await livekit.Place(channelId, Uid, premium: true, alreadyIn: true, serverId: member.ServerId);
        if (place.Node == null) return StatusCode(503, "Servidor de som das telas sem lugar agora.");
        return Ok(new { url = place.Node.PublicUrl, identity, token = livekit.ScreenAudioToken(place.Node, channelId, identity, member.Name, mod.Mute, mod.Deaf), vendor = VendorVersion() });
    }

    /// <summary>
    /// v6.44 — Tela nativa (v6.55: a transmissão normal da sala; antes só o laboratório): passe para o app mandar a tela já
    /// codificada pela placa de vídeo para a sala (participante "…·tela", só publica a tela, não recebe nada). Só para quem
    /// está na sala, na sala do servidor próprio (modo áudio/LiveKit), com tela liberada no plano e vídeo permitido nesta VPS.
    /// Desligável: Voice__NativeScreen=false (o app volta a transmitir pelo navegador interno). Voice__NativeScreenLab=false
    /// (nome antigo) também desliga.
    /// </summary>
    [Authorize, HttpGet("api/voice/channels/{channelId:int}/native-screen")]
    public async Task<IActionResult> NativeScreen(int channelId)
    {
        if (!(cfg.GetValue<bool?>("Voice:NativeScreen") ?? true) || !(cfg.GetValue<bool?>("Voice:NativeScreenLab") ?? true))
            return StatusCode(403, "A tela nativa está desligada neste servidor.");
        if (!livekit.Enabled) return StatusCode(409, "Este servidor não tem sala de voz própria (LiveKit).");
        var member = VoiceTracker.ConnectionsOf(Uid).Select(x => x.Member).FirstOrDefault(m => m.ChannelId == channelId);
        if (member == null) return StatusCode(403, "Entre na sala de voz antes de transmitir.");
        if (!await perms.CanAccessChannel(channelId, Uid)) return Forbid();
        if (VoiceModes.Get(channelId, true) != VoiceModes.Audio) return StatusCode(409, "Esta sala está no Tencent (modo vídeo) agora — a tela nativa é só nas salas do servidor próprio.");
        var node = livekit.NodeOfChannel(channelId);
        if (node == null) return StatusCode(409, "A sala ainda não está no servidor próprio. Tente de novo em alguns segundos.");
        var mod = VoiceTracker.GetModeration(member.ServerId, Uid);
        if (mod.Mute || mod.Deaf) return StatusCode(403, "Você está silenciado nesta sala.");
        bool isAfk = await db.Servers.AsNoTracking().AnyAsync(s => s.Id == member.ServerId && s.AfkChannelId == channelId);
        if (isAfk) return StatusCode(403, "Na sala Ausente não dá para transmitir.");
        var ent = await ents.For(Uid, member.ServerId);
        if (!ent.Screen) return StatusCode(403, "Transmitir a tela não está liberado no seu plano.");
        if (!VideoAllowedHere(channelId)) return StatusCode(409, "Vídeo no servidor próprio está desligado ou a VPS está no limite agora.");
        var user = await db.Users.FindAsync(Uid); if (user is null) return Unauthorized();
        var identity = TrtcController.TrtcId(user.Id, user.Username);
        return Ok(new { url = node.PublicUrl, identity = identity + LiveKitService.NativeScreenSuffix, token = livekit.NativeScreenToken(node, channelId, identity, member.Name) });
    }

    /// <summary>
    /// v5.11: antes de ligar câmera/tela numa sala do servidor próprio, o app pergunta se ainda dá.
    /// Com a VPS perto do limite, a resposta é não e o app leva a sala para o Tencent.
    /// </summary>
    [Authorize, HttpGet("api/voice/channels/{channelId:int}/video-ok")]
    public async Task<IActionResult> VideoOk(int channelId, [FromQuery] string? kind = null)
    {
        // v6.0: o plano também conta — sem câmera/tela no plano: não; servidor cheio: só quem pode usar o Tencent do VYRON (Premium)
        var e = await ents.For(Uid, await ents.ServerOfChannel(channelId));
        bool planOk = kind == "camera" ? e.Camera : kind == "screen" ? e.Screen : (e.Camera || e.Screen);
        if (!planOk) return Ok(new { ok = false, canTencent = false, upgrade = e.PlansOn, reason = kind == "camera" ? "Câmera não está liberada no seu plano" : "Transmitir a tela não está liberado no seu plano" });
        bool ok = VideoAllowedHere(channelId);
        string reason = ok ? "" : usage.Overloaded || livekit.RoomNodeOverloaded(channelId) ? "O servidor de vídeo do VYRON está cheio agora" : site.VideoOnOwnServer ? "" : "Vídeo no servidor próprio desligado";
        return Ok(new { ok, canTencent = e.CanUseVyronTencent, upgrade = !ok && !e.CanUseVyronTencent && e.PlansOn, reason, ent = e.ToClient() });
    }

    /// <summary>
    /// v6.1: passe novo do Tencent (PrivateMapKey) para quem já está na sala — por exemplo, virou Premium no meio da chamada.
    /// 204 = controle avançado desligado (não precisa).
    /// </summary>
    [Authorize, HttpGet("api/voice/channels/{channelId:int}/trtc-key")]
    public async Task<IActionResult> TrtcKey(int channelId)
    {
        var channel = await db.Channels.AsNoTracking().SingleOrDefaultAsync(c => c.Id == channelId);
        if (channel is null) return NotFound();
        if (!await perms.CanAccessChannel(channelId, Uid)) return Forbid();
        var user = await db.Users.FindAsync(Uid); if (user is null) return Unauthorized();
        var identity = TrtcController.TrtcId(user.Id, user.Username);
        var ent = await ents.For(Uid, channel.ServerId);
        bool isAfk = await db.Servers.AsNoTracking().AnyAsync(s => s.Id == channel.ServerId && s.AfkChannelId == channelId);
        try
        {
            var creds = await TrtcCreds.For(db, box, plans, sig, cfg, channel.ServerId, identity, checked((uint)(100000 + channel.Id)), ent.TrtcPrivileges(TencentServers.IsForced(channelId), isAfk));
            return creds.Key == null ? NoContent() : Ok(new { privateMapKey = creds.Key, ent = ent.ToClient() });
        }
        catch (Exception ex) { return ApiErrors.Unavailable(this, ex, "voz:tencent"); }   // v7.40: detalhe só nos relatórios
    }

    /// <summary>Câmera/tela no servidor próprio: painel liberou, esta VPS e a VPS de voz da sala fora do limite (v6.5).</summary>
    bool VideoAllowedHere(int channelId) =>
        usage.VideoAllowedOnOwnServer && !(site.Current.AutoFallback && livekit.RoomNodeOverloaded(channelId));

    bool TooOld(out string min)
    {
        min = cfg["Clients:MinVersion"] ?? "";
        if (min.Length == 0 || !Version.TryParse(min, out var need)) return false;
        var sent = Request.Headers["X-Vyron-Version"].ToString();
        return !Version.TryParse(sent.Split('+', '-')[0], out var have) || have < need;
    }

    // ── bibliotecas da página de voz ───────────────────────────
    static readonly Regex VendorFile = new("^[a-z0-9_.-]{1,64}$");
    static readonly HashSet<string> Needed = new() { "livekit-client.umd.js", "rnnoise-worklet.js", "rnnoise.wasm", "rnnoise_simd.wasm", "trtc.js" };   // v6.16: SDK web do Tencent (salas no modo vídeo pela web)
    static readonly Regex BlurFile = new("^selfie_segmentation[a-z0-9_.-]{0,60}$");   // v6.28: recorte do fundo da câmera (Estúdio)
    string VendorDir() => Path.GetFullPath(cfg["Voice:VendorRoot"] ?? "Vendor");
    bool VendorReady() => System.IO.File.Exists(Path.Combine(VendorDir(), "livekit-client.umd.js"));
    string VendorVersion() { var f = Path.Combine(VendorDir(), "VERSION"); return System.IO.File.Exists(f) ? System.IO.File.ReadAllText(f).Trim() : "0"; }

    [AllowAnonymous, HttpGet("vendor/{file}")]
    public IActionResult Vendor(string file)
    {
        if (!VendorFile.IsMatch(file) || !(Needed.Contains(file) || file == "VERSION" || file is "mp-version" or "mp-files" || BlurFile.IsMatch(file))) return NotFound();
        var path = Path.Combine(VendorDir(), file);
        if (!System.IO.File.Exists(path)) return NotFound();
        var type = Path.GetExtension(file) switch { ".js" => "text/javascript", ".wasm" => "application/wasm", ".tflite" or ".binarypb" or ".data" => "application/octet-stream", _ => "text/plain" };
        Response.Headers.CacheControl = "no-cache";
        return PhysicalFile(path, type);
    }
    /// <summary>
    /// v7.37: supressão de ruído forte (DeepFilterNet 3, MIT/Apache-2.0) — instalada pelo tools/deepfilternet/build.sh em
    /// Vendor/deepfilter/. Só estes 4 arquivos; sem eles a opção não aparece (vale o RNNoise).
    /// </summary>
    [AllowAnonymous, HttpGet("vendor/deepfilter/{file}")]
    public IActionResult VendorDeepFilter(string file)
    {
        if (file is not ("df.js" or "df_bg.wasm" or "model.tar.gz" or "VERSION")) return NotFound();
        var path = Path.Combine(VendorDir(), "deepfilter", file);
        if (!System.IO.File.Exists(path)) return NotFound();
        var type = file switch { "df.js" => "text/javascript", "df_bg.wasm" => "application/wasm", "model.tar.gz" => "application/octet-stream", _ => "text/plain" };
        Response.Headers.CacheControl = "no-cache";
        return PhysicalFile(path, type);
    }

    /// <summary>v7.04: moldura e efeito de entrada na sala (vão no passe do LiveKit — a página da sala desenha para todos).</summary>
    static object? DecoMeta(Vyron.Server.Models.UserProfile? p)
    {
        var d = Vyron.Server.Services.ItemCatalog.DecoOf(p);
        return d == null || (d.Frame == null && d.Entry == null) ? null : new { frame = d.Frame, entry = d.Entry };
    }
}
