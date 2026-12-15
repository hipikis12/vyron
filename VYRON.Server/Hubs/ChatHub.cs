using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Services;

namespace Vyron.Server.Hubs;

[Authorize]
public sealed class ChatHub(AppDbContext db, ServerPermissionService perms, AuditLog audit, LiveKitService livekit, Entitlements ents, UsageMonitor usage, IConfiguration cfg, VoiceAlerts alerts, PushSender push, CallCenter calls) : Hub
{
    int Uid => int.Parse(Context.UserIdentifier!);
    // v3.5: conexões abertas por usuário, para derrubar na hora quando a sessão é revogada
    static readonly System.Collections.Concurrent.ConcurrentDictionary<int,System.Collections.Concurrent.ConcurrentDictionary<string,HubCallerContext>> Live=new();
    /// <summary>v5.6.1: conexões abertas agora de uma pessoa (para tirá-la dos canais quando perde o acesso).</summary>
    /// <summary>v7.40: conexões do tempo real abertas agora (painel de desempenho).</summary>
    public static int ConnectionCount=>Live.Values.Sum(m=>m.Count);
    /// <summary>v7.81: (pessoa, conexão) de todas as conexões abertas agora (painel "Online agora").</summary>
    public static List<(int Uid,string ConnectionId)> AllConnections()=>Live.SelectMany(kv=>kv.Value.Keys.Select(c=>(kv.Key,c))).ToList();
    public static IReadOnlyList<string> ConnectionIds(int uid)=>Live.TryGetValue(uid,out var m)?m.Keys.ToList():new List<string>();
    /// <summary>v6.2: encerra só as conexões de uma sessão (aparelho) — "encerrar sessão" e "sair".</summary>
    public static void AbortSession(int uid,string sid){if(!Live.TryGetValue(uid,out var m))return;foreach(var (id,c) in m.ToList()){if(c.User?.FindFirst(Sessions.Claim)?.Value!=sid)continue;m.TryRemove(id,out _);_=VoiceRooms.LeaveAsync(c.ConnectionId);try{c.Abort();}catch{}}}
    public static void AbortUser(int uid){if(Live.TryRemove(uid,out var m))foreach(var c in m.Values){_=VoiceRooms.LeaveAsync(c.ConnectionId);try{c.Abort();}catch{}}}   // v5.6: sessão revogada sai da sala na hora
    public override async Task OnConnectedAsync(){Live.GetOrAdd(Uid,_=>new())[Context.ConnectionId]=Context;VoiceSeats.Register(Context.ConnectionId,Context.GetHttpContext());   // v5.9.2: web/app e versão
        try{await VoiceSeats.OnConnected(Context.ConnectionId,Uid);}catch(Exception e){ErrorSink.Capture(e,"voz:reconectou",null,Uid);}   // v5.9.2: servidor reiniciou → app antigo volta para a sala em que estava
        await Groups.AddToGroupAsync(Context.ConnectionId,$"user:{Uid}");try{await calls.LegacyConnected(Uid,Context.ConnectionId);}catch{}   // v7.39: conectou enquanto toca → toca também
        if(PresenceTracker.Connected(Uid)&&!PresenceGrace.Cancel(Uid)){string st;try{st=(await db.UserProfiles.AsNoTracking().SingleOrDefaultAsync(x=>x.UserId==Uid))?.Status??"Online";}catch(Exception e)when(DbGate.IsDbDown(e)){DbGate.Saw(e);st="Online";}   // v6.17: banco piscou → a conexão entra mesmo assim
            await Clients.Users(await PresenceAudience.For(db,Uid)).SendAsync("PresenceChanged",Uid,st);}await base.OnConnectedAsync();}   // v6.18: só quem conhece a pessoa
    public override async Task OnDisconnectedAsync(Exception? ex){if(Live.TryGetValue(Uid,out var mine))mine.TryRemove(Context.ConnectionId,out _);calls.Disconnected(Uid,Context.ConnectionId);   // v7.39
        // v5.6: a conexão caiu (internet ruim, tempo esgotado...) → espera 20 s a pessoa voltar antes de tirá-la da sala.
        // Quem sai de propósito (desconectar, fechar o app) manda "VoiceLeave" antes e já saiu na hora.
        VoiceRooms.ScheduleLeave(Context.ConnectionId);VoiceSeats.Forget(Context.ConnectionId);PresenceAudience.ConnectionGone(Context.ConnectionId);   /* v7.40 */if(PresenceTracker.Disconnected(Uid)){if(!(Context.GetHttpContext()?.RequestServices is {} rs&&PresenceGrace.TrySchedule(Uid,rs))){var aud=await PresenceAudience.For(db,Uid);await Clients.Users(aud).SendAsync("PresenceChanged",Uid,"Offline");if(ActivityTracker.Clear(Uid))await Clients.Users(aud).SendAsync("ActivityChanged",Uid,null,null);}}   /* v7.71: "Offline" só se não voltar em 15 s (recarregar a página não pisca para os amigos) */else if(ActivityTracker.DropConnection(Uid,Context.ConnectionId))await Clients.Users(await PresenceAudience.For(db,Uid)).SendAsync("ActivityChanged",Uid,null,null);await base.OnDisconnectedAsync(ex);}
    public async Task JoinChannel(int channelId){if(!await perms.CanAccessChannel(channelId,Uid))throw new HubException("Sem acesso ao canal.");await Groups.AddToGroupAsync(Context.ConnectionId,$"channel:{channelId}");
        if(PublicServer.Id is int pub&&await HotCache.ServerOf(db,channelId)==pub)PresenceAudience.ViewingPublic(Context.ConnectionId,Uid,channelId);}   // v7.40: está olhando o servidor geral → recebe o online de quem está nele
    public Task LeaveChannel(int channelId){PresenceAudience.LeftPublicChannel(Context.ConnectionId,channelId);return Groups.RemoveFromGroupAsync(Context.ConnectionId,$"channel:{channelId}");}
    // v7.01: quem é da conversa não muda (a conversa é sempre das mesmas duas pessoas) — guardado 10 min, sem ir ao banco a cada "digitando"
    static readonly System.Collections.Concurrent.ConcurrentDictionary<(long,int),DateTime> DmMembers=new();
    async Task<bool> DmMember(long conversationId)
    {
        var now=DateTime.UtcNow;
        if(DmMembers.TryGetValue((conversationId,Uid),out var until)&&until>now)return true;
        if(!await db.DirectConversations.AsNoTracking().AnyAsync(x=>x.Id==conversationId&&(x.User1Id==Uid||x.User2Id==Uid)))return false;
        if(DmMembers.Count>20000)DmMembers.Clear();
        DmMembers[(conversationId,Uid)]=now.AddMinutes(10);
        return true;
    }
    public async Task JoinDirect(long conversationId){if(!await DmMember(conversationId))throw new HubException("Sem acesso à conversa.");await Groups.AddToGroupAsync(Context.ConnectionId,$"dm:{conversationId}");}
    public Task LeaveDirect(long conversationId)=>Groups.RemoveFromGroupAsync(Context.ConnectionId,$"dm:{conversationId}");
    public async Task TypingDirect(long conversationId,bool typing){if(!await DmMember(conversationId))throw new HubException("Sem acesso à conversa.");await Clients.OthersInGroup($"dm:{conversationId}").SendAsync("DirectTyping",conversationId,Uid,typing);}
    // ── v3.0: presença em salas de voz ──────────────────────────
    // v3.8: só quem tem acesso ao canal fica sabendo quem está nele (salas privadas não aparecem para os outros)
    async Task<IReadOnlyList<string>> ChannelAudience(int channelId)=>HotCache.OnlineOnly(await perms.ChannelAudience(channelId));
    async Task Broadcast(VoiceMember m,bool joined)=>await Clients.Users(await ChannelAudience(m.ChannelId)).SendAsync("VoiceStateChanged",m,joined);
    /// <summary>v5.6: a lógica de saída foi para VoiceRooms (também usada pela saída atrasada de quem caiu).</summary>
    Task LeaveVoiceInternal()=>VoiceRooms.LeaveAsync(Context.ConnectionId);
    public async Task VoiceJoin(int channelId)
    {
        var ch=await db.Channels.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==channelId);
        if(ch==null||!string.Equals(ch.Type,"Voice",StringComparison.OrdinalIgnoreCase))throw new HubException("Sala de voz não encontrada.");
        if(!await perms.CanAccessChannel(channelId,Uid))throw new HubException("Sem acesso à sala.");
        // v5.0: reconexão na mesma sala (troca entre só áudio e vídeo) não sai da sala — senão o modo seria zerado
        VoiceSeats.Confirmed(Context.ConnectionId);   // v5.9.2
        var cur=VoiceTracker.Get(Context.ConnectionId);
        if(cur!=null&&cur.ChannelId==channelId){await VoiceRooms.DropPendingOf(Uid,Context.ConnectionId);await Broadcast(cur,true);foreach(var (sharer,names) in ScreenWatchers.InChannel(channelId))await Clients.Caller.SendAsync("ScreenViewers",channelId,sharer,names);if(cur.ServerMuted||cur.ServerDeafened)await Clients.Caller.SendAsync("VoiceModerated",ch.ServerId,cur.ServerMuted,cur.ServerDeafened,"");return;}
        var since=VoiceTracker.JoinedSince(Uid,channelId);   // v7.37: voltou para a mesma sala (internet piscou) → mantém o lugar na lista
        await LeaveVoiceInternal();
        bool wasEmpty=!VoiceTracker.All().Any(v=>v.ChannelId==channelId&&v.UserId!=Uid);   // v6.22: a sala estava vazia (aviso "começou a conversar")
        bool rejoin=VoiceTracker.UserStillIn(Uid,channelId);   // conexão antiga esperando voltar (internet piscou): não é entrada nova
        var p=await db.UserProfiles.AsNoTracking().FirstOrDefaultAsync(x=>x.UserId==Uid);
        var username=await db.Users.AsNoTracking().Where(x=>x.Id==Uid).Select(x=>x.Username).FirstOrDefaultAsync()??"";
        var mod=VoiceTracker.GetModeration(ch.ServerId,Uid);
        var m=new VoiceMember(ch.ServerId,ch.Id,Uid,string.IsNullOrWhiteSpace(p?.DisplayName)?username:p!.DisplayName,p?.AvatarUrl??"",false,false,false,false,mod.Mute,mod.Deaf){Mobile=VoiceSeats.IsMobile(Context.ConnectionId),JoinedAt=since??DateTime.UtcNow};   // v6.41 (v7.37: ordem de entrada)
        m=VoiceTracker.Set(Context.ConnectionId,m);   // v7.87: com o início da sala (cronômetro)
        VoiceTracker.ResetMuted(Context.ConnectionId);
        // v6.18: a mesma conta fica numa sala de cada vez (como no Discord). O outro aparelho (app ↔ web, outro PC) é avisado e
        // sai sozinho — antes os dois ficavam se derrubando no servidor de voz (mesma identidade) e a sala ia para o Tencent à toa.
        foreach(var (conn,old) in VoiceTracker.ConnectionsOf(Uid))
        {
            if(conn==Context.ConnectionId||VoiceRooms.IsPending(conn))continue;
            try{await Clients.Client(conn).SendAsync("VoiceElsewhere",old.ChannelId);}catch{}
            await VoiceRooms.LeaveAsync(conn);
        }
        await Broadcast(m,true);
        if(!rejoin)alerts.OnJoin(ch.ServerId,ch.Id,Uid,m.Name,m.AvatarUrl,wasEmpty);   // v6.22: aviso de sala (não avisa quem só reconectou)
        await VoiceRooms.DropPendingOf(Uid,Context.ConnectionId);   // v5.6: voltou depois de cair — a conexão antiga sai sem "saiu da sala"
        foreach(var (sharer,names) in ScreenWatchers.InChannel(ch.Id))await Clients.Caller.SendAsync("ScreenViewers",ch.Id,sharer,names);   // v5.4
        if(mod.Mute||mod.Deaf)await Clients.Caller.SendAsync("VoiceModerated",ch.ServerId,mod.Mute,mod.Deaf,"");
    }
    public async Task VoiceUpdate(bool muted,bool deafened,bool video,bool streaming)
    {
        var m=VoiceTracker.Get(Context.ConnectionId);if(m==null)return;
        // v6.0: câmera/tela fora do plano (ou no Tencent do VYRON sem poder) → o servidor não aceita e manda o app parar
        if(video||streaming)
        {
            var e=await ents.For(Uid,m.ServerId);
            bool inVyronTencent=VoiceModes.Get(m.ChannelId,livekit.Enabled)==VoiceModes.Video&&!TencentServers.IsForced(m.ChannelId);
            string? why=video&&!e.Camera?"A câmera não está liberada no seu plano.":streaming&&!e.Screen?"Transmitir a tela não está liberado no seu plano.":
                inVyronTencent&&!e.CanUseVyronTencent?"Câmera e tela nesta sala usam o Tencent do VYRON, que é do Premium. No servidor próprio elas funcionam quando houver capacidade.":null;
            if(why!=null)
            {
                await Clients.Caller.SendAsync("VoiceMediaDenied",m.ChannelId,why,e.PlansOn);
                ErrorSink.CaptureMessage("Plano","voz:bloqueio",$"Usuário {Uid} tentou {(streaming?"transmitir a tela":"ligar a câmera")} sem o plano na sala {m.ChannelId}");
                video=video&&e.Camera&&!(inVyronTencent&&!e.CanUseVyronTencent); streaming=streaming&&e.Screen&&!(inVyronTencent&&!e.CanUseVyronTencent);
            }
        }
        m=m with{Muted=muted,Deafened=deafened,Video=video,Streaming=streaming};
        m=VoiceTracker.Set(Context.ConnectionId,m);
        await Broadcast(m,true);
        if(!streaming&&ScreenWatchers.ClearSharer(m.ChannelId,m.UserId))await SendViewers(m.ChannelId,m.UserId);   // v5.4: parou de transmitir
        VoiceModes.ScheduleBackToAudio(m.ChannelId);   // v5.0: desligou a câmera/tela → a sala pode voltar para só áudio
    }
    public Task VoiceLeave()=>LeaveVoiceInternal();

    /// <summary>v6.39: o PC de quem está na sala chegou no limite (ou voltou ao normal) → selo "⚠ PC no limite" para os outros.</summary>
    public async Task VoiceHot(bool on)
    {
        var m=VoiceTracker.Get(Context.ConnectionId);if(m==null||m.Hot==on)return;
        m=m with{Hot=on};
        m=VoiceTracker.Set(Context.ConnectionId,m);
        await Broadcast(m,true);
    }

    // ── v5.1: jogo que a pessoa está jogando ─────────────────────
    public async Task<bool> SetActivity(string? name,string? icon)
    {
        // invisível não mostra jogo (vale mesmo se o app da pessoa mandar)
        var st=await db.UserProfiles.AsNoTracking().Where(x=>x.UserId==Uid).Select(x=>x.Status).FirstOrDefaultAsync();
        if(string.Equals(st,"Offline",StringComparison.OrdinalIgnoreCase))name=null;
        if(!ActivityTracker.Allow(Uid,Context.ConnectionId,name))return false;   // o app tenta de novo daqui a pouco
        var (changed,act)=ActivityTracker.Set(Uid,name,icon);
        if(changed)await Clients.Users(await PresenceAudience.For(db,Uid)).SendAsync("ActivityChanged",Uid,act?.Name,act?.Icon);   // v6.18
        return true;
    }
    public IReadOnlyCollection<ActivityTracker.Activity> GetActivities()=>ActivityTracker.All();

    /// <summary>v5.0: alguém quer ligar câmera ou tela numa sala só de áudio → a sala passa para o modo vídeo.</summary>
    public async Task VoiceRequestVideo(int channelId)
    {
        var me=VoiceTracker.Get(Context.ConnectionId);
        if(me==null||me.ChannelId!=channelId)throw new HubException("Entre na sala de voz primeiro.");
        if(!await perms.CanAccessChannel(channelId,Uid))throw new HubException("Sem acesso à sala.");
        if(await db.Servers.AsNoTracking().AnyAsync(s=>s.AfkChannelId==channelId))throw new HubException("Na sala Ausente não dá para ligar câmera nem tela.");
        if(VoiceModes.Get(channelId,livekit.Enabled)==VoiceModes.Video)return;
        if(!VoiceModes.CanUseVyronTencent(channelId))throw new HubException("Câmera e tela rodam nos servidores do VYRON e eles estão no limite agora. Tente de novo em instantes.");   // v7.37: sem Tencent de reserva
        // v6.0: levar a sala para o Tencent do VYRON custa: só quem o plano libera (Premium, ou Grátis se o painel permitir)
        var ent=await ents.For(Uid,me.ServerId);
        if(!ent.CanUseVyronTencent)throw new HubException(ent.PlansOn?"Câmera e tela pelo Tencent do VYRON são do Premium (💎 na barra de servidores). No servidor próprio elas funcionam quando houver capacidade.":"Câmera e tela pelo Tencent estão indisponíveis agora (limite do mês).");
        await VoiceModes.Set(channelId,VoiceModes.Video);
        VoiceModes.ScheduleBackToAudio(channelId,90);   // tempo para todos reconectarem e você escolher a tela; ligou → o contador para
    }

    /// <summary>
    /// v5.6: o app não conseguiu entrar (ou caiu várias vezes) no servidor de mídia próprio — internet com portas bloqueadas,
    /// rede muito ruim... A sala passa para o Tencent enquanto a pessoa estiver nela, para todo mundo continuar se ouvindo.
    /// </summary>
    static readonly System.Collections.Concurrent.ConcurrentDictionary<int,DateTime> LastNeedsTrtc=new();
    public async Task VoiceNeedsTrtc(int channelId,string reason)
    {
        var me=VoiceTracker.Get(Context.ConnectionId);
        if(me==null||me.ChannelId!=channelId)throw new HubException("Entre na sala de voz primeiro.");
        if(!await perms.CanAccessChannel(channelId,Uid))throw new HubException("Sem acesso à sala.");
        var now=DateTime.UtcNow;
        if(LastNeedsTrtc.TryGetValue(Uid,out var last)&&(now-last).TotalSeconds<10&&VoiceModes.Get(channelId,livekit.Enabled)==VoiceModes.Video)return;
        LastNeedsTrtc[Uid]=now;
        ErrorSink.CaptureMessage("Rede","voz:livekit",$"Usuário {Uid} não conectou ao servidor de mídia na sala {channelId}; "+(VoiceModes.CanUseVyronTencent(channelId)?"sala passou para o Tencent":"sem Tencent de reserva: o app tenta de novo nas VPS"),ErrorSink.Clip(reason,500));
        await VoiceModes.PinNetwork(channelId,Uid);
    }

    /// <summary>v5.0: identidade da pessoa no servidor de mídia (mesmo formato do TRTC: u12_nome).</summary>
    async Task<string> IdentityOf(int userId)=>Vyron.Server.Controllers.TrtcController.TrtcId(userId,await db.Users.AsNoTracking().Where(x=>x.Id==userId).Select(x=>x.Username).FirstOrDefaultAsync()??"");

    // ── v3.1: moderação de voz (Moderador ou acima, só em cargos abaixo do seu) ──
    async Task<string> MyName(){var p=await db.UserProfiles.AsNoTracking().Where(x=>x.UserId==Uid).Select(x=>x.DisplayName).FirstOrDefaultAsync();return string.IsNullOrWhiteSpace(p)?await db.Users.AsNoTracking().Where(x=>x.Id==Uid).Select(x=>x.Username).FirstOrDefaultAsync()??"Moderador":p;}

    async Task<VoiceMember> CheckModeration(int targetUserId)
    {
        var target=VoiceTracker.ConnectionsOf(targetUserId).Select(x=>x.Member).FirstOrDefault();
        if(target==null)throw new HubException("Essa pessoa não está em uma sala de voz.");
        // v3.4: permissão "Moderar voz" (Moderador+ ou cargo personalizado) e só em quem está abaixo de você
        var actor=await perms.PowerOf(target.ServerId,Uid);
        if((actor.Permissions&Perm.ModerateVoice)==0)throw new HubException("Você não tem a permissão Moderar voz neste servidor.");
        if(targetUserId!=Uid&&!ServerPermissionService.Outranks(actor,await perms.PowerOf(target.ServerId,targetUserId)))throw new HubException("Você só pode moderar pessoas com cargo abaixo do seu.");
        return target;
    }

    public async Task VoiceModerate(int targetUserId,bool mute,bool deafen)
    {
        var target=await CheckModeration(targetUserId);
        VoiceTracker.SetModeration(target.ServerId,targetUserId,mute,deafen);
        VoiceMember? last=null;
        foreach(var (conn,m) in VoiceTracker.ConnectionsOf(targetUserId).Where(x=>x.Member.ServerId==target.ServerId))
        { last=VoiceTracker.Set(conn,m with{ServerMuted=mute,ServerDeafened=deafen}); }
        if(last!=null)await Broadcast(last,true);
        // v5.0: vale no servidor de mídia (antes de avisar o app, para ele já encontrar a permissão nova). v5.2: na Ausente continua mudo
        bool inAfk=await db.Servers.AsNoTracking().AnyAsync(s=>s.AfkChannelId==target.ChannelId);
        if(livekit.Enabled){var te=await ents.For(targetUserId,target.ServerId);var vok=!inAfk&&usage.VideoAllowedOnOwnServer;
            await livekit.SetPermissions(target.ChannelId,await IdentityOf(targetUserId),mute||inAfk,deafen,vok&&te.Camera,vok&&te.Screen);}   // v6.0: mantém o que o plano libera
        await Clients.User(targetUserId.ToString()).SendAsync("VoiceModerated",target.ServerId,mute,deafen,await MyName());
        await audit.Add(target.ServerId,Uid,"Moderou voz",targetUserId,(mute?"silenciado":"som liberado")+", "+(deafen?"ensurdecido":"ouvindo"));
    }

    // ── v5.4: quem está assistindo cada tela ─────────────────────
    async Task SendViewers(int channelId,int sharerId)
    {
        var conns=VoiceTracker.ConnectionsIn(channelId);
        if(conns.Count>0)await Clients.Clients(conns).SendAsync("ScreenViewers",channelId,sharerId,ScreenWatchers.Names(channelId,sharerId));
    }
    public async Task WatchScreen(int sharerUserId,bool on)
    {
        var me=VoiceTracker.Get(Context.ConnectionId);if(me==null||sharerUserId==me.UserId)return;
        if(on&&!VoiceTracker.UserStillIn(sharerUserId,me.ChannelId))return;
        if(ScreenWatchers.Set(me.ChannelId,sharerUserId,me.UserId,me.Name,on))await SendViewers(me.ChannelId,sharerUserId);
    }
    /// <summary>A sala foi reaberta (troca de modo): começa sem assistir nada.</summary>
    public async Task WatchScreenReset()
    {
        var me=VoiceTracker.Get(Context.ConnectionId);if(me==null)return;
        foreach(var sharer in ScreenWatchers.RemoveWatcher(me.ChannelId,me.UserId))await SendViewers(me.ChannelId,sharer);
    }

    /// <summary>v5.2: moderador move alguém para outra sala de voz (ex.: Ausente).</summary>
    public async Task VoiceMoveUser(int targetUserId,int channelId)
    {
        var target=await CheckModeration(targetUserId);
        var ch=await db.Channels.AsNoTracking().FirstOrDefaultAsync(c=>c.Id==channelId&&c.ServerId==target.ServerId);
        if(ch==null||!string.Equals(ch.Type,"Voice",StringComparison.OrdinalIgnoreCase))throw new HubException("Sala de voz não encontrada.");
        if(!await perms.CanAccessChannel(channelId,targetUserId))throw new HubException("Essa pessoa não tem acesso a essa sala.");
        var by=await MyName();
        foreach(var (conn,m) in VoiceTracker.ConnectionsOf(targetUserId).Where(x=>x.Member.ServerId==target.ServerId&&x.Member.ChannelId!=channelId))
            await Clients.Client(conn).SendAsync("VoiceMoveTo",target.ServerId,ch.Id,ch.Name,by);
        await audit.Add(target.ServerId,Uid,"Moveu de sala de voz",targetUserId,ch.Name);
    }

    public async Task VoiceDisconnectUser(int targetUserId)
    {
        var target=await CheckModeration(targetUserId);
        var by=await MyName();
        foreach(var (conn,m) in VoiceTracker.ConnectionsOf(targetUserId))
        {
            VoiceTracker.Remove(conn);
            await Clients.Client(conn).SendAsync("VoiceKicked",m.ChannelId,by);
        }
        await Broadcast(target,false);
        VoiceModes.UnpinUser(target.ChannelId,targetUserId);   // v5.6
        if(livekit.Enabled)await livekit.Remove(target.ChannelId,await IdentityOf(targetUserId));   // v5.0
        if(VoiceTracker.ChannelCount(target.ChannelId)==0)VoiceModes.Reset(target.ChannelId);else VoiceModes.ScheduleBackToAudio(target.ChannelId);
        await audit.Add(target.ServerId,Uid,"Desconectou da sala de voz",targetUserId);
    }

    // ── v3.1: chamada de DM tocando no outro lado ──
    static readonly System.Collections.Concurrent.ConcurrentDictionary<int,DateTime> LastRing=new();
    public async Task RingDirect(long conversationId,bool ringing)
    {
        // v3.5: no máximo um toque a cada 3 s por pessoa (evita "spam de ligação")
        if(ringing){var now=DateTime.UtcNow;if(LastRing.TryGetValue(Uid,out var last)&&(now-last).TotalSeconds<3)return;LastRing[Uid]=now;}
        if(!await DmMember(conversationId))throw new HubException("Sem acesso à conversa.");
        // v7.39: o app antigo (Windows < 7.39) ainda liga por aqui — a central de chamadas cuida do toque em todos os aparelhos,
        // do aviso do Android, do tempo e da "chamada perdida" (antes: um toque só, sem estado no servidor)
        if(ringing){try{await calls.Start(Uid,Context.ConnectionId,conversationId,false,true);}catch(HubException e)when(e.Message.StartsWith("busy:")){}}
        else await calls.LegacyStop(Uid,conversationId);
    }

    // ── v7.39: central de chamadas (web, Android e Windows ≥ 7.39) ──
    /// <summary>O aparelho entende a chamada nova; devolve o que está tocando agora e a chamada em que você está (reconectou).</summary>
    public Task<object> CallsHello(string device)=>Task.FromResult(calls.Hello(Uid,Context.ConnectionId,device));
    public async Task<object> CallStart(long conversationId,bool video,string device)
    {
        var now=DateTime.UtcNow;if(LastRing.TryGetValue(Uid,out var last)&&(now-last).TotalSeconds<3)throw new HubException("Espere um pouco antes de ligar de novo.");LastRing[Uid]=now;
        try{var r=await calls.Start(Uid,Context.ConnectionId,conversationId,video,false,device);return new{call=calls.Dto(r.Call,Uid),devices=r.Devices,push=r.Push};}
        catch(HubException e)when(e.Message.StartsWith("busy:")){var c=calls.Get(e.Message[5..]);return new{incoming=c==null?null:calls.Dto(c,Uid)};}   // a outra pessoa já está te ligando: atende
    }
    public Task CallRinging(string callId)=>calls.Ringing(Uid,Context.ConnectionId,callId);
    public async Task<object> CallAnswer(string callId,string device){var r=await calls.Answer(Uid,Context.ConnectionId,callId,device);return new{ok=r.Ok,reason=r.Reason,call=r.Call};}
    public Task CallDecline(string callId)=>calls.Decline(Uid,Context.ConnectionId,callId);
    public Task CallHangup(string callId,string reason)=>calls.Hangup(Uid,Context.ConnectionId,callId,reason);
    public Task CallResume(string callId)=>calls.Resume(Uid,Context.ConnectionId,callId);
    public Task CallNote(string callId,string what){calls.Note(Uid,callId,what);return Task.CompletedTask;}
    public Task<object> CallInvite(string callId,int[] userIds)=>calls.Invite(Uid,callId,userIds??Array.Empty<int>());
    public Task<object> CallRoom(string callId)=>calls.RoomPass(Uid,callId);
    public Task<object> CallRoomNative(string callId)=>calls.RoomPass(Uid,callId,true);   // v7.44: voz nativa do app Android

    // ── v4.1: chamadas de DM em P2P (WebRTC) — o servidor só repassa os sinais entre os dois ──
    static readonly HashSet<string> SignalKinds = new() { "hello", "hello-ack", "offer", "answer", "ice", "state", "bye" };
    public async Task CallSignal(long conversationId, string kind, string payload)
    {
        if (!SignalKinds.Contains(kind ?? "")) throw new HubException("Sinal inválido.");
        if ((payload ?? "").Length > 64 * 1024) throw new HubException("Sinal grande demais.");
        var c = await db.DirectConversations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == conversationId && (x.User1Id == Uid || x.User2Id == Uid));
        if (c == null) throw new HubException("Sem acesso à conversa.");
        var other = c.User1Id == Uid ? c.User2Id : c.User1Id;
        if (await db.UserBlocks.AnyAsync(x => (x.BlockerUserId == Uid && x.BlockedUserId == other) || (x.BlockerUserId == other && x.BlockedUserId == Uid))) return;
        payload ??= "";
        // v6.3: IP oculto conferido no servidor — tira dos sinais todo endereço que não seja do TURN
        if (await IpGuard.ShouldHide(db, ents, cfg, Uid, other))
        {
            var clean = IpGuard.Filter(kind!, payload);
            if (clean == null) return;   // candidato com IP: não repassa
            payload = clean;
        }
        // v7.39: depois de atendida, os sinais vão só para o aparelho que atendeu (antes: para todos os aparelhos da pessoa)
        var (drop, to) = await calls.Route(Uid, Context.ConnectionId, conversationId, other, kind!);
        if (drop) return;
        if (to != null) await Clients.Clients(to).SendAsync("CallSignal", conversationId, Uid, kind, payload);
        else await Clients.User(other.ToString()).SendAsync("CallSignal", conversationId, Uid, kind, payload);
    }

    // v2.9: "fulano está digitando..." nos canais de texto
    public async Task TypingChannel(int channelId,bool typing){if(!await perms.CanAccessChannel(channelId,Uid))throw new HubException("Sem acesso ao canal.");var name=await PermCache.DisplayName(db,Uid);await Clients.OthersInGroup($"channel:{channelId}").SendAsync("ChannelTyping",channelId,Uid,name,typing);}   // v6.18: nome guardado (antes: 2 consultas a cada "digitando")
    public async Task SetPresence(string status){status=new[]{"Online","Away","Busy","Offline"}.Contains(status,StringComparer.OrdinalIgnoreCase)?status:"Online";var p=await db.UserProfiles.SingleOrDefaultAsync(x=>x.UserId==Uid);if(p!=null){p.Status=status;p.UpdatedAt=DateTime.UtcNow;await db.SaveChangesAsync();}var aud=await PresenceAudience.For(db,Uid);await Clients.Users(aud).SendAsync("PresenceChanged",Uid,status);if(status.Equals("Offline",StringComparison.OrdinalIgnoreCase)&&ActivityTracker.Clear(Uid))await Clients.Users(aud).SendAsync("ActivityChanged",Uid,null,null);}
}
