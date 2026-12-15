using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Dtos;
using Vyron.Server.Hubs;
using Vyron.Server.Models;
using Vyron.Server.Services;
using Microsoft.AspNetCore.RateLimiting;

namespace Vyron.Server.Controllers;

[Authorize, ApiController, Route("api/social")]
public sealed class SocialController(AppDbContext db, IHubContext<ChatHub> hub, Vyron.Server.Services.MessageExtras extras, IConfiguration cfg, Vyron.Server.Services.PushSender push) : ControllerBase
{
    int Uid => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    static string CleanStatus(string? s) => new[]{"Online","Away","Busy","Offline"}.Contains(s,StringComparer.OrdinalIgnoreCase) ? char.ToUpperInvariant(s![0])+s[1..].ToLowerInvariant() : "Online";
    async Task<bool> Blocked(int a,int b)=>await db.UserBlocks.AnyAsync(x=>(x.BlockerUserId==a&&x.BlockedUserId==b)||(x.BlockerUserId==b&&x.BlockedUserId==a));
    async Task<DirectConversation?> Conversation(long id)=>await db.DirectConversations.SingleOrDefaultAsync(x=>x.Id==id&&(x.User1Id==Uid||x.User2Id==Uid));

    [HttpGet("me")] public async Task<IActionResult> Me(){var u=await db.Users.FindAsync(Uid);if(u==null)return Unauthorized();var p=await db.UserProfiles.SingleOrDefaultAsync(x=>x.UserId==Uid);return Ok(new{u.Id,u.Username,DisplayName=p?.DisplayName??u.Username,Bio=p?.Bio??"",AvatarUrl=p?.AvatarUrl??"",Status=p?.Status??"Online"});}
    [HttpPut("me")] public async Task<IActionResult> UpdateMe(UpdateProfileRequest r){var u=await db.Users.FindAsync(Uid);if(u==null)return Unauthorized();var p=await db.UserProfiles.SingleOrDefaultAsync(x=>x.UserId==Uid);if(p==null){p=new UserProfile{UserId=Uid};db.UserProfiles.Add(p);}if(await this.Filter().NameProblem(r.DisplayName) is string np1)return BadRequest(np1);if(await this.Filter().NameProblem(r.Bio) is string np2)return BadRequest(np2.Replace("Esse nome","A bio"));   /* v6.3 */var dn=CleanText(r.DisplayName,false);p.DisplayName=dn.Length==0?u.Username:dn[..Math.Min(40,dn.Length)];p.Bio=CleanText(r.Bio,true);if(p.Bio.Length>300)p.Bio=p.Bio[..300];p.AvatarUrl=SafeAvatar(r.AvatarUrl,p.AvatarUrl);p.Status=CleanStatus(r.Status);p.UpdatedAt=DateTime.UtcNow;await db.SaveChangesAsync();await hub.Clients.Group($"user:{Uid}").SendAsync("ProfileUpdated",new{p.UserId,p.DisplayName,p.Bio,p.AvatarUrl,p.Status});return Ok();}
    // v6.78: a busca de pessoas e as sugestões estão no FriendFinderController

    // ── v3.8: cartão de perfil (clicar no nome) com a relação entre vocês ──
    // Relationship: Self | Friend | Outgoing (você enviou) | Incoming (recebeu, RequestId aceita) | Blocked | None
    [HttpGet("users/{userId:int}/profile")] public async Task<IActionResult> UserCard(int userId)
    {
        var u=await db.Users.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==userId&&!x.Disabled);
        if(u==null)return NotFound("Usuário não encontrado.");
        var myServers=db.ServerMembers.Where(x=>x.UserId==Uid).Select(x=>x.ServerId);
        var mutual=await db.ServerMembers.AsNoTracking().Where(x=>x.UserId==userId&&myServers.Contains(x.ServerId))
            .Join(db.Servers.AsNoTracking(),m=>m.ServerId,s=>s.Id,(m,s)=>new{s.Id,s.Name,s.IconUrl}).Take(20).ToListAsync();
        var f=await db.Friendships.AsNoTracking().FirstOrDefaultAsync(x=>(x.RequesterUserId==Uid&&x.AddresseeUserId==userId)||(x.RequesterUserId==userId&&x.AddresseeUserId==Uid));
        bool talked=await db.DirectConversations.AnyAsync(x=>(x.User1Id==Uid&&x.User2Id==userId)||(x.User1Id==userId&&x.User2Id==Uid));
        // privacidade: só aparece para quem tem algo em comum com a pessoa (servidor, conversa ou solicitação)
        if(userId!=Uid&&mutual.Count==0&&f==null&&!talked)return NotFound("Usuário não encontrado.");
        bool iBlocked=await db.UserBlocks.AnyAsync(x=>x.BlockerUserId==Uid&&x.BlockedUserId==userId);
        string rel=userId==Uid?"Self":iBlocked?"Blocked":f==null||f.Status=="Rejected"?"None":f.Status=="Accepted"?"Friend":f.RequesterUserId==Uid?"Outgoing":"Incoming";
        var p=await db.UserProfiles.AsNoTracking().SingleOrDefaultAsync(x=>x.UserId==userId);
        return Ok(new{u.Id,u.Username,DisplayName=string.IsNullOrWhiteSpace(p?.DisplayName)?u.Username:p!.DisplayName,Bio=p?.Bio??"",AvatarUrl=p?.AvatarUrl??"",
            Status=Hubs.PresenceTracker.Visible(userId,p?.Status??"Online"),MemberSince=u.CreatedAt,Relationship=rel,RequestId=rel=="Incoming"?f!.Id:(long?)null,
            MutualServers=mutual.Select(x=>new{x.Id,x.Name,x.IconUrl}),
            // v7.04: itens que todo mundo vê no perfil (banner, moldura, nome, mascote, selo, vitrine)
            Items=p==null?null:new{Deco=Vyron.Server.Services.ItemCatalog.DecoOf(p),Banner=Vyron.Server.Services.ItemCatalog.Get(p.EquipBanner)?.Slot=="banner"?p.EquipBanner:"",Showcase=Vyron.Server.Services.ItemCatalog.ShowcaseOf(p),
                Badges=await db.UserItems.AsNoTracking().Where(i=>i.UserId==userId&&i.ItemId.StartsWith("badge.")).Select(i=>i.ItemId).ToListAsync(),
                Uniques=await db.UserItems.AsNoTracking().Where(i=>i.UserId==userId&&i.Serial>0).Select(i=>new{i.ItemId,i.Serial}).ToListAsync()},
            // v7.15: cartão Steam (só o que a pessoa escolheu mostrar; null se não conectou ou se o admin desligou)
            Steam=HttpContext.RequestServices.GetRequiredService<SteamService>() is var st&&st.Active?st.Card(await db.SteamLinks.AsNoTracking().FirstOrDefaultAsync(x=>x.UserId==userId)):null,
            // v7.16: pódios das temporadas do ranking da Steam (os 3 mais recentes)
            SteamAwards=HttpContext.RequestServices.GetRequiredService<SteamService>().Active?(await db.SteamAwards.AsNoTracking().Where(a=>a.UserId==userId).OrderByDescending(a=>a.Season).ThenBy(a=>a.Place).Take(3)
                .Join(db.Servers.AsNoTracking(),a=>a.ServerId,s=>s.Id,(a,s)=>new{a.Season,a.Place,Server=s.Name}).ToListAsync()).Select(a=>new{a.Place,a.Server,Month=Vyron.Server.Services.SteamPlay.MonthName(a.Season)}).ToList():null});
    }

    [HttpGet("friends")] public async Task<IActionResult> Friends(){var rel=await db.Friendships.Where(x=>(x.RequesterUserId==Uid||x.AddresseeUserId==Uid)&&x.Status=="Accepted").ToListAsync();var ids=rel.Select(x=>x.RequesterUserId==Uid?x.AddresseeUserId:x.RequesterUserId).Distinct().ToList();var users=await db.Users.Where(x=>ids.Contains(x.Id)).ToListAsync();var ps=await db.UserProfiles.Where(x=>ids.Contains(x.UserId)).ToDictionaryAsync(x=>x.UserId);return Ok(users.Select(x=>new{x.Id,x.Username,DisplayName=ps.TryGetValue(x.Id,out var p)&&!string.IsNullOrWhiteSpace(p.DisplayName)?p.DisplayName:x.Username,Status=Hubs.PresenceTracker.Visible(x.Id,ps.TryGetValue(x.Id,out p)?p.Status:"Online"),AvatarUrl=ps.TryGetValue(x.Id,out p)?p.AvatarUrl:""}));}
    // v3.1: solicitações recebidas e enviadas (Incoming=false → você enviou)
    [HttpGet("friends/pending")] public async Task<IActionResult> Pending(){var rows=await db.Friendships.Where(x=>(x.AddresseeUserId==Uid||x.RequesterUserId==Uid)&&x.Status=="Pending").ToListAsync();var ids=rows.Select(x=>x.RequesterUserId==Uid?x.AddresseeUserId:x.RequesterUserId).Distinct().ToList();var users=await db.Users.Where(u=>ids.Contains(u.Id)).ToDictionaryAsync(u=>u.Id,u=>u.Username);var ps=await db.UserProfiles.Where(x=>ids.Contains(x.UserId)).ToDictionaryAsync(x=>x.UserId);return Ok(rows.Select(x=>{var other=x.RequesterUserId==Uid?x.AddresseeUserId:x.RequesterUserId;var name=users.TryGetValue(other,out var n)?n:"";return new{x.Id,UserId=other,Username=name,DisplayName=ps.TryGetValue(other,out var p)&&!string.IsNullOrWhiteSpace(p.DisplayName)?p.DisplayName:name,x.CreatedAt,Incoming=x.AddresseeUserId==Uid};}));}
    [HttpGet("blocks")] public async Task<IActionResult> Blocks(){var ids=await db.UserBlocks.Where(x=>x.BlockerUserId==Uid).Select(x=>x.BlockedUserId).ToListAsync();var users=await db.Users.Where(u=>ids.Contains(u.Id)).ToListAsync();var ps=await db.UserProfiles.Where(x=>ids.Contains(x.UserId)).ToDictionaryAsync(x=>x.UserId);return Ok(users.Select(x=>new{x.Id,x.Username,DisplayName=ps.TryGetValue(x.Id,out var p)&&!string.IsNullOrWhiteSpace(p.DisplayName)?p.DisplayName:x.Username,Status="Offline",AvatarUrl=""}));}
    // v6.78: se a pessoa já tinha mandado pedido para você, vira amizade na hora; respeita "quem pode me mandar pedido"
    [HttpPost("friends/request"),EnableRateLimiting("invite")] public async Task<IActionResult> RequestFriend(FriendRequestDto r)
    {
        if(r.UserId==Uid||!await db.Users.AnyAsync(x=>x.Id==r.UserId&&!x.Disabled))return BadRequest("Usuário inválido.");
        if(await Blocked(Uid,r.UserId))return Conflict("A amizade não pode ser criada enquanto houver bloqueio.");
        var old=await db.Friendships.FirstOrDefaultAsync(x=>(x.RequesterUserId==Uid&&x.AddresseeUserId==r.UserId)||(x.RequesterUserId==r.UserId&&x.AddresseeUserId==Uid));
        if(old!=null&&old.Status=="Accepted")return Conflict("Vocês já são amigos.");
        if(old!=null&&old.Status=="Pending"&&old.RequesterUserId==Uid)return Conflict("Você já enviou um pedido para essa pessoa. Espere ela aceitar.");
        if(old!=null&&old.Status=="Pending")
        {
            old.Status="Accepted";old.UpdatedAt=DateTime.UtcNow;await db.SaveChangesAsync();
            await hub.Clients.Group($"user:{r.UserId}").SendAsync("FriendshipChanged",new{old.Id,old.Status});
            await hub.Clients.Group($"user:{Uid}").SendAsync("FriendshipChanged",new{old.Id,old.Status});
            return Ok(new{Status="Accepted"});
        }
        var policy=await db.UserProfiles.AsNoTracking().Where(x=>x.UserId==r.UserId).Select(x=>x.FriendRequests).FirstOrDefaultAsync()??"";
        if(FriendGraph.RequestPolicy(policy)!="all"&&FriendGraph.RequestBlockedReason(policy,await FriendGraph.HaveCommon(db,Uid,r.UserId)) is string why)return StatusCode(403,why);
        if(old!=null)db.Friendships.Remove(old);/* v3.8: recusada antes → pode pedir de novo */
        var f=new Friendship{RequesterUserId=Uid,AddresseeUserId=r.UserId};db.Friendships.Add(f);await db.SaveChangesAsync();
        await hub.Clients.Group($"user:{r.UserId}").SendAsync("FriendRequestReceived",new{f.Id,UserId=Uid});
        return Ok(new{Status="Pending"});
    }
    [HttpPost("friends/{id:long}/action")] public async Task<IActionResult> FriendAction(long id,FriendActionRequest r){var f=await db.Friendships.SingleOrDefaultAsync(x=>x.Id==id&&x.AddresseeUserId==Uid&&x.Status=="Pending");if(f==null)return NotFound();if(r.Action.Equals("accept",StringComparison.OrdinalIgnoreCase))f.Status="Accepted";else if(r.Action.Equals("reject",StringComparison.OrdinalIgnoreCase))f.Status="Rejected";else return BadRequest("Ação inválida.");f.UpdatedAt=DateTime.UtcNow;await db.SaveChangesAsync();await hub.Clients.Group($"user:{f.RequesterUserId}").SendAsync("FriendshipChanged",new{f.Id,f.Status});return Ok();}
    [HttpDelete("friends/{userId:int}")] public async Task<IActionResult> RemoveFriend(int userId){var f=await db.Friendships.SingleOrDefaultAsync(x=>(x.RequesterUserId==Uid&&x.AddresseeUserId==userId)||(x.RequesterUserId==userId&&x.AddresseeUserId==Uid));if(f!=null){db.Friendships.Remove(f);await db.SaveChangesAsync();await hub.Clients.Group($"user:{userId}").SendAsync("FriendshipChanged",new{f.Id,Status="Removed"});}return NoContent();}

    [HttpPost("blocks")] public async Task<IActionResult> Block(BlockRequestDto r){if(r.UserId==Uid||!await db.Users.AnyAsync(x=>x.Id==r.UserId))return BadRequest();if(!await db.UserBlocks.AnyAsync(x=>x.BlockerUserId==Uid&&x.BlockedUserId==r.UserId)){db.UserBlocks.Add(new UserBlock{BlockerUserId=Uid,BlockedUserId=r.UserId});var f=await db.Friendships.SingleOrDefaultAsync(x=>(x.RequesterUserId==Uid&&x.AddresseeUserId==r.UserId)||(x.RequesterUserId==r.UserId&&x.AddresseeUserId==Uid));if(f!=null)db.Friendships.Remove(f);await db.SaveChangesAsync();}return Ok();}
    [HttpDelete("blocks/{userId:int}")] public async Task<IActionResult> Unblock(int userId){var b=await db.UserBlocks.SingleOrDefaultAsync(x=>x.BlockerUserId==Uid&&x.BlockedUserId==userId);if(b!=null){db.UserBlocks.Remove(b);await db.SaveChangesAsync();}return NoContent();}

    // v5.6.1: poucas consultas no total (antes eram 3 por conversa — a lista ficava lenta com muitas DMs e era recarregada a cada mensagem)
    [HttpGet("dms")] public async Task<IActionResult> Dms()
    {
        var cs=await db.DirectConversations.AsNoTracking().Where(x=>x.User1Id==Uid||x.User2Id==Uid).ToListAsync();
        var convIds=cs.Select(c=>c.Id).ToList();
        var otherIds=cs.Select(x=>x.User1Id==Uid?x.User2Id:x.User1Id).Distinct().ToList();
        var users=await db.Users.AsNoTracking().Where(x=>otherIds.Contains(x.Id)).ToDictionaryAsync(x=>x.Id);
        var profs=await db.UserProfiles.AsNoTracking().Where(x=>otherIds.Contains(x.UserId)).ToDictionaryAsync(x=>x.UserId);
        var reads=await db.DirectReadStates.AsNoTracking().Where(x=>x.UserId==Uid).ToDictionaryAsync(x=>x.ConversationId);
        var now=DateTime.UtcNow;
        var lastIds=await db.DirectMessages.AsNoTracking().Where(x=>convIds.Contains(x.ConversationId)&&(x.ExpiresAt==null||x.ExpiresAt>now)).GroupBy(x=>x.ConversationId).Select(g=>g.Max(x=>x.Id)).ToListAsync();
        var lasts=await db.DirectMessages.AsNoTracking().Where(x=>lastIds.Contains(x.Id)).ToDictionaryAsync(x=>x.ConversationId);
        var result=new List<(DateTime At,object Row)>();
        foreach(var c in cs)
        {
            var oid=c.User1Id==Uid?c.User2Id:c.User1Id;
            if(!users.TryGetValue(oid,out var u))continue;
            lasts.TryGetValue(c.Id,out var last);
            var read=reads.TryGetValue(c.Id,out var rs)?rs.LastReadMessageId:0;
            // só conta as não lidas quando a última mensagem é nova (o caso comum é já estar tudo lido)
            var unread=last!=null&&last.Id>read?await db.DirectMessages.CountAsync(x=>x.ConversationId==c.Id&&x.Id>read&&x.SenderUserId!=Uid&&(x.ExpiresAt==null||x.ExpiresAt>now)):0;
            profs.TryGetValue(oid,out var prof);
            var preview=last==null?"":last.Type switch{"Image"=>"[imagem]","Video"=>"[vídeo]","File"=>"[arquivo] "+last.Content,"Pin"=>"fixou uma mensagem",_=>last.Content};
            result.Add((last?.CreatedAt??c.CreatedAt,new{c.Id,OtherUserId=oid,u.Username,LastMessage=preview,LastAt=last?.CreatedAt,Unread=unread,DisplayName=string.IsNullOrWhiteSpace(prof?.DisplayName)?u.Username:prof!.DisplayName,AvatarUrl=prof?.AvatarUrl??"",Status=Hubs.PresenceTracker.Visible(oid,prof?.Status??"Online")}));
        }
        return Ok(result.OrderByDescending(x=>x.At).Select(x=>x.Row));
    }
    [HttpPost("dms/with/{userId:int}")] public async Task<IActionResult> OpenDm(int userId){if(userId==Uid||!await db.Users.AnyAsync(x=>x.Id==userId&&!x.Disabled))return BadRequest("Usuário inválido.");if(await Blocked(Uid,userId))return Conflict("DM bloqueada.");int a=Math.Min(Uid,userId),b=Math.Max(Uid,userId);var c=await db.DirectConversations.SingleOrDefaultAsync(x=>x.User1Id==a&&x.User2Id==b);if(c==null){c=new DirectConversation{User1Id=a,User2Id=b};db.DirectConversations.Add(c);await db.SaveChangesAsync();}return Ok(c);}
    // v3.3: ?before={id} (rolagem infinita) e ?around={id} (pular para busca/fixada)
    [HttpGet("dms/{id:long}/messages")] public async Task<IActionResult> DmHistory(long id,[FromQuery] long? before=null,[FromQuery] long? around=null,[FromQuery] int take=60)
    {
        if(await Conversation(id)==null)return Forbid();
        take=Math.Clamp(take,1,100);
        var now=DateTime.UtcNow;
        var q=db.DirectMessages.Where(x=>x.ConversationId==id&&(x.ExpiresAt==null||x.ExpiresAt>now));   // v5.5
        List<DirectMessage> rows;
        if(around is long mid)
        {
            int half=Math.Max(10,take/2);
            var older=await q.Where(x=>x.Id<=mid).OrderByDescending(x=>x.Id).Take(half).ToListAsync();
            var newer=await q.Where(x=>x.Id>mid).OrderBy(x=>x.Id).Take(half).ToListAsync();
            older.Reverse(); rows=older.Concat(newer).ToList();
        }
        else
        {
            if(before is long b)q=q.Where(x=>x.Id<b);
            rows=await q.OrderByDescending(x=>x.Id).Take(take).ToListAsync();
            rows.Reverse();
        }
        return Ok(await extras.DirectDtos(rows));
    }
    [HttpPost("dms/{id:long}/messages"),EnableRateLimiting("write")] public async Task<IActionResult> SendDm(long id,DirectMessageRequest r){Vyron.Server.Models.Sticker? stk=null;if(!string.IsNullOrEmpty(r.Sticker)){stk=await StickersController.Mine(db,Uid,r.Sticker);if(stk==null)return BadRequest("Essa figurinha não está nas suas figurinhas.");r=r with{Content=StickersController.Text,Type="Text"};}   /* v7.64 */if((r.Content??"").Length>SecurityPolicy.MaxMessageLength)return BadRequest($"A mensagem pode ter no máximo {SecurityPolicy.MaxMessageLength} caracteres.");var c=await Conversation(id);if(c==null)return Forbid();int other=c.User1Id==Uid?c.User2Id:c.User1Id;if(await Blocked(Uid,other))return Conflict("DM bloqueada.");if(string.IsNullOrWhiteSpace(r.Content))return BadRequest();if(await Discipline.WriteBlock(db,Uid,null) is string wb)return StatusCode(403,wb);var fr=await this.Filter().Check(r.Content.Trim(),null);await this.Disc().FromFilter(fr,Uid,null);if(fr.Blocked)return BadRequest(fr.BlockMessage);   /* v6.3: DMs passam pela lista global; conta suspensa não escreve */long? reply=r.ReplyToId is long rid&&await db.DirectMessages.AnyAsync(x=>x.Id==rid&&x.ConversationId==id)?rid:null;var m=new DirectMessage{ConversationId=id,SenderUserId=Uid,Type=stk!=null?"Sticker":Vyron.Server.Services.MessageExtras.TextType(r.Type),Content=fr.Text,ReplyToId=reply,ExpiresAt=Vyron.Server.Services.MessageExtras.ExpiryFrom(r.ExpiresInMinutes),StickerId=stk?.Id};db.DirectMessages.Add(m);await db.SaveChangesAsync();await this.Mod().AutoReport(fr,"dm",m.Id,Uid);await this.Care().After(fr,"dm",m.Id,Uid,null);var dto=(await extras.DirectDtos([m]))[0];await hub.Clients.Group($"dm:{id}").SendAsync("DirectMessageCreated",dto);await Notify(other,id,m);HttpContext.RequestServices.GetRequiredService<Vyron.Server.Services.LinkPreviews>().Warm(m.Content);Vyron.Server.Services.ItemRewards.MessageSent(Uid);
        await Vyron.Server.Services.ShopTrust.AfterDm(db,HttpContext.RequestServices.GetRequiredService<Vyron.Server.Services.ServerPermissionService>(),hub,Uid,other);   // v7.32: anti-golpe (golpista marcado / imitando a equipe de uma loja)
        return Ok(dto);}   // v7.01: prévia dos links

    // ── v3.2: editar, excluir e reagir em mensagens diretas ──
    [HttpPatch("dms/messages/{mid:long}"),EnableRateLimiting("write")] public async Task<IActionResult> EditDm(long mid,EditMessageRequest r)
    {
        var m=await db.DirectMessages.FirstOrDefaultAsync(x=>x.Id==mid);if(m==null)return NotFound();
        if(m.SenderUserId!=Uid)return StatusCode(403,"Você só pode editar as suas mensagens.");
        if(string.IsNullOrWhiteSpace(r.Content))return BadRequest("A mensagem não pode ficar vazia.");
        if(r.Content.Length>SecurityPolicy.MaxMessageLength)return BadRequest($"A mensagem pode ter no máximo {SecurityPolicy.MaxMessageLength} caracteres.");
        if(m.Type is "File" or "Image" or "Video" or "Voice" or "Pin" or "Sticker")return BadRequest("Esta mensagem não pode ser editada.");
        if(await Discipline.WriteBlock(db,Uid,null) is string wb)return StatusCode(403,wb);
        var fr=await this.Filter().Check(r.Content.Trim(),null);await this.Disc().FromFilter(fr,Uid,null);if(fr.Blocked)return BadRequest(fr.BlockMessage);   // v6.3
        m.Content=fr.Text;m.EditedAt=DateTime.UtcNow;await db.SaveChangesAsync();
        await this.Mod().AutoReport(fr,"dm",m.Id,Uid);
        var dto=(await extras.DirectDtos([m]))[0];
        await hub.Clients.Group($"dm:{m.ConversationId}").SendAsync("DirectMessageUpdated",dto);
        return Ok(dto);
    }
    [HttpDelete("dms/messages/{mid:long}")] public async Task<IActionResult> DeleteDm(long mid)
    {
        var m=await db.DirectMessages.FirstOrDefaultAsync(x=>x.Id==mid);if(m==null)return NotFound();
        if(m.SenderUserId!=Uid)return StatusCode(403,"Você só pode excluir as suas mensagens.");
        var files=new List<string>();
        foreach(var a in await db.Attachments.Where(a=>a.Scope=="d"&&a.MessageId==mid).ToListAsync()){files.Add(a.StoredName);db.Attachments.Remove(a);}
        bool wasPinned=m.PinnedAt!=null;
        db.MessageReactions.RemoveRange(db.MessageReactions.Where(x=>x.Scope=="d"&&x.MessageId==mid));
        db.VoiceListens.RemoveRange(db.VoiceListens.Where(x=>x.Scope=="d"&&x.MessageId==mid));   // v6.21
        var attIds=await db.Attachments.Where(x=>x.Scope=="d"&&x.MessageId==mid).Select(x=>x.Id).ToListAsync();db.FileDownloads.RemoveRange(db.FileDownloads.Where(x=>attIds.Contains(x.AttachmentId)));   // v6.22
        db.DirectMessages.Remove(m);await db.SaveChangesAsync();
        foreach(var f in files)extras.DeleteStored(f);   // v5.6.1: o arquivo só sai do disco depois que o banco confirmou
        await hub.Clients.Group($"dm:{m.ConversationId}").SendAsync("DirectMessageDeleted",m.ConversationId,mid);
        if(wasPinned)await hub.Clients.Group($"dm:{m.ConversationId}").SendAsync("DirectPinsChanged",m.ConversationId);
        return NoContent();
    }
    [HttpPost("dms/messages/{mid:long}/reactions"),EnableRateLimiting("write")] public async Task<IActionResult> ReactDm(long mid,ReactionRequest r)
    {
        if(!Vyron.Server.Services.MessageExtras.ValidEmoji(r.Emoji))return BadRequest("Emoji inválido.");
        if(await Discipline.WriteBlock(db,Uid,null) is string wbr)return StatusCode(403,wbr);   // v6.3
        var m=await db.DirectMessages.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==mid);if(m==null)return NotFound();
        if(await Conversation(m.ConversationId)==null)return Forbid();
        try
        {
            var list=await extras.Toggle("d",mid,Uid,r.Emoji.Trim());
            await hub.Clients.Group($"dm:{m.ConversationId}").SendAsync("DirectReactionsChanged",m.ConversationId,mid,list);
            return Ok(list);
        }
        catch(InvalidOperationException ex){return BadRequest(ex.Message);}
    }
    [HttpPost("dms/{id:long}/read")] public async Task<IActionResult> Read(long id){if(await Conversation(id)==null)return Forbid();var max=await db.DirectMessages.Where(x=>x.ConversationId==id).MaxAsync(x=>(long?)x.Id)??0;var rs=await db.DirectReadStates.SingleOrDefaultAsync(x=>x.ConversationId==id&&x.UserId==Uid);if(rs==null){rs=new DirectReadState{ConversationId=id,UserId=Uid};db.DirectReadStates.Add(rs);}rs.LastReadMessageId=max;rs.UpdatedAt=DateTime.UtcNow;await db.SaveChangesAsync();try{await hub.Clients.User(Uid.ToString()).SendAsync("ReadSync","dm",id,max);}catch{}push.ClearApp(Uid,$"dm-{id}");/* v7.87: some nos outros aparelhos */return Ok();}

    // ── v3.3: notificação, anexos, fixadas e busca nas DMs ─────
    async Task Notify(int other,long conversationId,DirectMessage m)
    {
        var name=(await extras.Names([Uid])).GetValueOrDefault(Uid,"Alguém");
        var preview=m.Type switch{"Image"=>"enviou uma imagem","Video"=>"enviou um vídeo","File"=>"enviou um arquivo: "+m.Content,"Pin"=>"fixou uma mensagem",_=>m.Content.Replace("\r","").Replace('\n',' ')};
        if(preview.Length>140)preview=preview[..140]+"…";
        await hub.Clients.Group($"user:{other}").SendAsync("DirectNotification",new{ConversationId=conversationId,MessageId=m.Id,SenderUserId=Uid,SenderName=name,Preview=preview});
        // v6.82: app Android (com o app aberto na frente, o próprio app não mostra o aviso do sistema)
        push.SendApp([other],new Vyron.Server.Services.AppPush("dm",name,preview,"mensagens",$"dm-{conversationId}",3600,
            new Dictionary<string,string>{["conversationId"]=conversationId.ToString(),["messageId"]=m.Id.ToString()}));
    }

    [HttpPost("dms/{id:long}/files"),EnableRateLimiting("upload")] [RequestSizeLimit(2100L*1024*1024)] [RequestFormLimits(MultipartBodyLengthLimit=2100L*1024*1024)]
    public async Task<IActionResult> UploadDm(long id,IFormFile? file,[FromForm] int expiresInMinutes=0,[FromForm] string? staged=null,[FromForm] int voiceMs=0,[FromForm] string? waveform=null,[FromForm] bool once=false,[FromForm] string? deleteAfter=null)
    {
        var c=await Conversation(id);if(c==null)return Forbid();
        if(file==null&&!string.IsNullOrEmpty(staged)){file=StagedUploads.Take(extras.StorageRoot,staged,Uid);if(file==null)return BadRequest("O envio em partes não terminou ou expirou. Envie o arquivo de novo.");}   // v6.18
        if(await Discipline.WriteBlock(db,Uid,null) is string wbf)return StatusCode(403,wbf);   // v6.3
        int other=c.User1Id==Uid?c.User2Id:c.User1Id;
        if(await Blocked(Uid,other))return Conflict("DM bloqueada.");
        if(file==null||file.Length<=0)return BadRequest("Arquivo vazio.");
        var maxUp=await HttpContext.RequestServices.GetRequiredService<Entitlements>().MaxUploadBytes(Uid);   // v6.0: limite do plano
        if(file.Length>maxUp)return BadRequest($"Arquivo maior que o limite de {maxUp/1048576} MB"+(maxUp<extras.MaxUploadBytes?" do seu plano (o Premium envia arquivos maiores).":"."));
        var name=SecurityPolicy.CleanFileName(file.FileName);
        if(SecurityPolicy.BlockedExtension(cfg,name))return BadRequest("Esse tipo de arquivo não é permitido por segurança.");
        var ct=SecurityPolicy.SafeContentType(file.ContentType);
        bool voice=voiceMs>0;   // v6.21: mensagem de áudio
        if(voice&&Vyron.Server.Services.MessageExtras.VoiceCheck(file,voiceMs,waveform,ct) is string verr)return BadRequest(verr);
        var stored=await extras.SaveUpload(file);
        var exp=Vyron.Server.Services.MessageExtras.ExpiryFrom(expiresInMinutes);
        bool vonce=!voice&&once&&Vyron.Server.Services.MessageExtras.ViewOnceOk(ct,file.Length);   // v7.73: foto/vídeo de visualização única
        if(!voice&&once&&!vonce){extras.DeleteStored(stored);return BadRequest("Visualização única é só para foto ou vídeo (até 100 MB).");}
        var m=new DirectMessage{ConversationId=id,SenderUserId=Uid,Type=voice?"Voice":extras.TypeOfStored(ct,stored,file.Length),Content=voice?Vyron.Server.Services.MessageExtras.VoiceText(once):vonce?Vyron.Server.Services.MessageExtras.ViewOnceText(ct):name,
            ExpiresAt=Vyron.Server.Services.FileRules.Expiry(voice||vonce?Vyron.Server.Services.MessageExtras.VoiceExpiry(exp,once||vonce):exp,0,voice||vonce?"":Vyron.Server.Services.FileRules.Mode(deleteAfter))};
        db.DirectMessages.Add(m);await db.SaveChangesAsync();
        db.Attachments.Add(new Attachment{MessageId=m.Id,OriginalName=name,StoredName=stored,ContentType=ct,Size=file.Length,Scope="d",DurationMs=voice?voiceMs:0,Waveform=voice?waveform??"":"",Once=(voice&&once)||vonce,DeleteMode=voice||vonce?"":Vyron.Server.Services.FileRules.Mode(deleteAfter)});
        await db.SaveChangesAsync();
        var dto=(await extras.DirectDtos([m]))[0];
        await hub.Clients.Group($"dm:{id}").SendAsync("DirectMessageCreated",dto);
        await Notify(other,id,m);
        return Ok(dto);
    }

    [HttpPost("dms/messages/{mid:long}/pin")] public async Task<IActionResult> PinDm(long mid,PinRequest r)
    {
        var m=await db.DirectMessages.FirstOrDefaultAsync(x=>x.Id==mid);if(m==null)return NotFound();
        var c=await Conversation(m.ConversationId);if(c==null)return Forbid();
        if(m.Type=="Pin")return BadRequest("Esta mensagem não pode ser fixada.");
        if(r.Pinned==(m.PinnedAt!=null))return Ok((await extras.DirectDtos([m]))[0]);
        if(r.Pinned&&await db.DirectMessages.CountAsync(x=>x.ConversationId==m.ConversationId&&x.PinnedAt!=null)>=50)return BadRequest("Esta conversa já tem 50 mensagens fixadas.");
        m.PinnedAt=r.Pinned?DateTime.UtcNow:null;await db.SaveChangesAsync();
        var dto=(await extras.DirectDtos([m]))[0];
        await hub.Clients.Group($"dm:{m.ConversationId}").SendAsync("DirectMessageUpdated",dto);
        await hub.Clients.Group($"dm:{m.ConversationId}").SendAsync("DirectPinsChanged",m.ConversationId);
        if(r.Pinned)
        {
            var sys=new DirectMessage{ConversationId=m.ConversationId,SenderUserId=Uid,Type="Pin",Content=m.Id.ToString()};
            db.DirectMessages.Add(sys);await db.SaveChangesAsync();
            await hub.Clients.Group($"dm:{m.ConversationId}").SendAsync("DirectMessageCreated",(await extras.DirectDtos([sys]))[0]);
        }
        return Ok(dto);
    }

    [HttpGet("dms/{id:long}/pins")] public async Task<IActionResult> DmPins(long id)
    {
        if(await Conversation(id)==null)return Forbid();
        var nowP=DateTime.UtcNow;
        var rows=await db.DirectMessages.Where(x=>x.ConversationId==id&&x.PinnedAt!=null&&(x.ExpiresAt==null||x.ExpiresAt>nowP)).OrderByDescending(x=>x.PinnedAt).Take(50).ToListAsync();
        return Ok(await extras.DirectDtos(rows));
    }

    [HttpGet("dms/{id:long}/search")] public async Task<IActionResult> DmSearch(long id,[FromQuery] string? q=null,[FromQuery] int skip=0,[FromQuery] int take=25)
    {
        var c=await Conversation(id);if(c==null)return Forbid();
        var sq=Vyron.Server.Services.MessageExtras.ParseSearch(q);
        var nowS=DateTime.UtcNow;
        var query=db.DirectMessages.AsNoTracking().Where(x=>x.ConversationId==id&&x.Type!="Pin"&&(x.ExpiresAt==null||x.ExpiresAt>nowS));   // v5.5
        if(sq.From!=null)
        {
            var f=sq.From.ToLower();
            var pair=new[]{c.User1Id,c.User2Id};
            var fromIds=await db.Users.AsNoTracking().Where(u=>pair.Contains(u.Id)&&u.Username.ToLower()==f).Select(u=>u.Id).ToListAsync();
            fromIds.AddRange(await db.UserProfiles.AsNoTracking().Where(p=>pair.Contains(p.UserId)&&p.DisplayName.ToLower()==f).Select(p=>p.UserId).ToListAsync());
            query=query.Where(x=>fromIds.Contains(x.SenderUserId));
        }
        foreach(var h in sq.Has)
        {
            switch(h.ToLowerInvariant())
            {
                case "file": case "arquivo": query=query.Where(x=>x.Type=="File"||x.Type=="Image"||x.Type=="Video"); break;
                case "image": case "imagem": query=query.Where(x=>x.Type=="Image"); break;
                case "video": query=query.Where(x=>x.Type=="Video"); break;
                case "link": query=query.Where(x=>x.Content.Contains("http://")||x.Content.Contains("https://")); break;
                case "pin": case "fixada": query=query.Where(x=>x.PinnedAt!=null); break;
            }
        }
        foreach(var t in sq.Terms){var pattern=Vyron.Server.Services.MessageExtras.LikePattern(t);query=query.Where(x=>EF.Functions.Like(x.Content.ToLower(),pattern.ToLower(),"\\"));   /* v6.4: sem diferenciar maiúsculas também no PostgreSQL */}
        if(sq.Terms.Count==0&&sq.From==null&&sq.Has.Count==0)return Ok(new{Total=0,Messages=new List<DirectMessageDto>()});
        var total=await query.CountAsync();
        var rows=await query.OrderByDescending(x=>x.Id).Skip(Math.Max(0,skip)).Take(Math.Clamp(take,1,50)).ToListAsync();
        return Ok(new{Total=total,Messages=await extras.DirectDtos(rows)});
    }

    /// <summary>
    /// v5.6.1: tira caracteres de controle e os invisíveis que invertem o texto (usados para se passar por outra pessoa:
    /// "‮nimda" aparece como "admin"); no nome, quebras de linha viram espaço.
    /// </summary>
    static string CleanText(string? v,bool keepLines)
    {
        var sb=new System.Text.StringBuilder();
        foreach(var ch in v??"")
        {
            if(ch=='\n'&&keepLines){sb.Append(ch);continue;}
            if(char.IsControl(ch)){if(!keepLines||ch!='\r')sb.Append(' ');continue;}
            if(ch is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069' or '\u200E' or '\u200F' or '\u061C' or '\uFEFF')continue;
            sb.Append(ch);
        }
        var t=sb.ToString();
        if(!keepLines)t=System.Text.RegularExpressions.Regex.Replace(t,@"\s+"," ");
        return t.Trim();
    }

    /// <summary>v3.5: avatar só pode ser um arquivo enviado ao próprio servidor (sem links externos que rastreiam IP).</summary>
    static string SafeAvatar(string? requested, string current)
    {
        var v=(requested??"").Trim();
        if(v.Length==0)return "";
        return current;   // trocar o avatar só pelo upload (impede apontar para o arquivo de outra pessoa)
    }
}
