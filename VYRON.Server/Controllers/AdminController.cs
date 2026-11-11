using System.Security.Claims; using System.Security.Cryptography; using Microsoft.AspNetCore.Authorization; using Microsoft.AspNetCore.Mvc; using Microsoft.EntityFrameworkCore; using Vyron.Server.Data; using Vyron.Server.Dtos; using Vyron.Server.Models; using Vyron.Server.Services; using Microsoft.AspNetCore.RateLimiting;
namespace Vyron.Server.Controllers;
[Authorize,ApiController,Route("api")] public class AdminController(AppDbContext db,ServerPermissionService perms,ServerEvents events,AuditLog audit,Membership membership):ControllerBase
{
 int Uid=>int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
 [HttpGet("servers/{serverId:int}/members")] public async Task<IActionResult> Members(int serverId){if(await perms.Role(serverId,Uid)==null)return Forbid();var q=from m in db.ServerMembers join u in db.Users on m.UserId equals u.Id join p in db.UserProfiles on u.Id equals p.UserId into pj from p in pj.DefaultIfEmpty() where m.ServerId==serverId orderby m.Role,u.Username select new{m.UserId,u.Username,m.Role,DisplayName=p!=null&&p.DisplayName!=""?p.DisplayName:u.Username,AvatarUrl=p!=null?p.AvatarUrl:"",ProfileStatus=p!=null?p.Status:"Online",F=p!=null?p.EquipFrame:"",N=p!=null?p.EquipName:"",B=p!=null?p.EquipBadge:"",Bu=p!=null?p.EquipBubble:"",Pe=p!=null?p.EquipPet:"",En=p!=null?p.EquipEntry:""};var rows=await q.ToListAsync();
  // v3.4: cargos personalizados de cada um e permissões efetivas
  var roles=await db.ServerRoles.AsNoTracking().Where(r=>r.ServerId==serverId).ToDictionaryAsync(r=>r.Id);
  var links=(await db.MemberRoles.AsNoTracking().Where(m=>m.ServerId==serverId).ToListAsync()).GroupBy(m=>m.UserId).ToDictionary(g=>g.Key,g=>g.Select(m=>m.RoleId).Where(roles.ContainsKey).ToList());
  return Ok(rows.Select(x=>{var ids=links.TryGetValue(x.UserId,out var l)?l:new List<int>();var p=ServerPermissionService.BasePermissions(x.Role);foreach(var id in ids)p|=(Perm)roles[id].Permissions;
   return new{x.UserId,x.Username,x.Role,x.DisplayName,x.AvatarUrl,Status=Vyron.Server.Hubs.PresenceTracker.Visible(x.UserId,x.ProfileStatus),RoleIds=ids,Permissions=(long)(p&Perm.All),Deco=Vyron.Server.Services.ItemCatalog.DecoOf(x.F,x.N,x.B,x.Bu,x.Pe,x.En)};}));}   // v7.04: itens (moldura, nome, selo...)
 [HttpPatch("servers/{serverId:int}/members/{userId:int}/role")] public async Task<IActionResult> Role(int serverId,int userId,ChangeRoleRequest r){if(!await perms.CanManageRoles(serverId,Uid))return Forbid();if(!ServerPermissionService.Roles.Contains(r.Role,StringComparer.OrdinalIgnoreCase)||r.Role.Equals("Owner",StringComparison.OrdinalIgnoreCase))return BadRequest("Cargo inválido.");var actor=await perms.Role(serverId,Uid);var target=await db.ServerMembers.FirstOrDefaultAsync(x=>x.ServerId==serverId&&x.UserId==userId);if(target==null)return NotFound();if(target.Role=="Owner"||(!ServerPermissionService.AtLeast(actor,"Owner")&&target.Role=="Admin"))return Forbid();if(r.Role.Equals("Admin",StringComparison.OrdinalIgnoreCase)&&!ServerPermissionService.AtLeast(actor,"Owner"))return StatusCode(403,"Só o dono pode tornar alguém Admin.");   /* v5.6.1 */var old=target.Role;target.Role=ServerPermissionService.Roles.First(x=>x.Equals(r.Role,StringComparison.OrdinalIgnoreCase));await db.SaveChangesAsync();await audit.Add(serverId,Uid,"Mudou cargo base",userId,$"{old} → {target.Role}");await events.RolesChanged(serverId);return Ok();}
 [HttpDelete("servers/{serverId:int}/members/{userId:int}")] public async Task<IActionResult> Kick(int serverId,int userId){if(!await perms.Has(serverId,Uid,Perm.KickMembers))return Forbid();var target=await db.ServerMembers.FirstOrDefaultAsync(x=>x.ServerId==serverId&&x.UserId==userId);if(target==null)return NotFound();if(!await perms.Outranks(serverId,Uid,userId))return StatusCode(403,"Você só pode expulsar pessoas com cargo abaixo do seu.");db.ServerMembers.Remove(target);db.MemberRoles.RemoveRange(db.MemberRoles.Where(m=>m.ServerId==serverId&&m.UserId==userId));await db.SaveChangesAsync();await audit.Add(serverId,Uid,"Expulsou membro",userId);await membership.Detach(serverId,userId,notifyRemoved:true);await events.RolesChanged(serverId);return NoContent();}   // v5.6.1: sai dos canais e da voz na hora
 [HttpPost("servers/{serverId:int}/bans/{userId:int}")] public async Task<IActionResult> Ban(int serverId,int userId,BanRequest r){if(!await perms.Has(serverId,Uid,Perm.BanMembers))return Forbid();var target=await db.ServerMembers.FirstOrDefaultAsync(x=>x.ServerId==serverId&&x.UserId==userId);if(target==null)return NotFound();if(!await perms.Outranks(serverId,Uid,userId))return StatusCode(403,"Você só pode banir pessoas com cargo abaixo do seu.");db.MemberRoles.RemoveRange(db.MemberRoles.Where(m=>m.ServerId==serverId&&m.UserId==userId));if(!await db.ServerBans.AnyAsync(x=>x.ServerId==serverId&&x.UserId==userId))db.ServerBans.Add(new ServerBan{ServerId=serverId,UserId=userId,BannedByUserId=Uid,Reason=(r.Reason??"").Trim()});db.ServerMembers.Remove(target);await db.SaveChangesAsync();await audit.Add(serverId,Uid,"Baniu membro",userId,(r.Reason??"").Trim());await membership.Detach(serverId,userId,notifyRemoved:true);await events.RolesChanged(serverId);return Ok();}   // v5.6.1
 [HttpDelete("servers/{serverId:int}/bans/{userId:int}")] public async Task<IActionResult> Unban(int serverId,int userId){if(!await perms.Has(serverId,Uid,Perm.BanMembers))return Forbid();var b=await db.ServerBans.FirstOrDefaultAsync(x=>x.ServerId==serverId&&x.UserId==userId);if(b==null)return NotFound();db.ServerBans.Remove(b);await db.SaveChangesAsync();await audit.Add(serverId,Uid,"Removeu banimento",userId);return NoContent();}
 [HttpPost("servers/{serverId:int}/invites")] public async Task<IActionResult> Invite(int serverId,CreateInviteRequest r)
 {
  if(!await perms.CanInvite(serverId,Uid))return Forbid();
  Channel? channel=null;
  if(r.ChannelId is int cid)
  {
   channel=await db.Channels.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==cid&&x.ServerId==serverId);
   if(channel==null)return NotFound("Canal não encontrado.");
   if(!await perms.CanAccessChannel(cid,Uid))return Forbid();
   // convite para canal privado concede acesso a ele, então exige Moderador ou acima
   if(channel.IsPrivate&&!ServerPermissionService.AtLeast(await perms.Role(serverId,Uid),"Moderator"))return StatusCode(403,"Apenas moderadores podem convidar para canais privados.");
  }
  var code=Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
  var i=new ServerInvite{ServerId=serverId,Code=code,CreatedByUserId=Uid,ExpiresAt=r.ExpiresInHours<=0?null:DateTime.UtcNow.AddHours(Math.Clamp(r.ExpiresInHours,1,24*30)),MaxUses=Math.Max(0,r.MaxUses),ChannelId=channel?.Id};
  db.ServerInvites.Add(i);await db.SaveChangesAsync();
  return Ok(new{i.Code,i.ExpiresAt,i.MaxUses,i.Uses,i.ChannelId});
 }
 static string NormalizeCode(string? c){c=(c??"").Trim();var k=c.LastIndexOf('/');if(k>=0)c=c[(k+1)..];return c.ToLowerInvariant();}
 [HttpGet("invites/{code}"),EnableRateLimiting("invite")] public async Task<IActionResult> Preview(string code)
 {
  code=NormalizeCode(code);
  var i=await db.ServerInvites.AsNoTracking().FirstOrDefaultAsync(x=>x.Code==code);
  if(i==null||i.Revoked||(i.ExpiresAt!=null&&i.ExpiresAt<DateTime.UtcNow)||(i.MaxUses>0&&i.Uses>=i.MaxUses))return NotFound("Convite inválido ou expirado.");
  var server=await db.Servers.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==i.ServerId);if(server==null)return NotFound("Convite inválido ou expirado.");
  var channel=i.ChannelId==null?null:await db.Channels.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==i.ChannelId);
  var memberIds=await db.ServerMembers.Where(x=>x.ServerId==i.ServerId).Select(x=>x.UserId).ToListAsync();
  var inviter=await db.Users.AsNoTracking().Where(x=>x.Id==i.CreatedByUserId).Select(x=>x.Username).FirstOrDefaultAsync();
  return Ok(new{i.Code,ServerId=server.Id,ServerName=server.Name,ChannelId=channel?.Id,ChannelName=channel?.Name,ChannelType=channel?.Type,MemberCount=memberIds.Count,OnlineCount=memberIds.Count(Vyron.Server.Hubs.PresenceTracker.IsOnline),Inviter=inviter??"",i.ExpiresAt,AlreadyMember=memberIds.Contains(Uid)});
 }
 [HttpPost("invites/join"),EnableRateLimiting("invite")] public async Task<IActionResult> Join(JoinInviteRequest r)
 {
  var code=NormalizeCode(r.Code);
  var i=await db.ServerInvites.FirstOrDefaultAsync(x=>x.Code==code);
  if(i==null||i.Revoked||(i.ExpiresAt!=null&&i.ExpiresAt<DateTime.UtcNow)||(i.MaxUses>0&&i.Uses>=i.MaxUses))return BadRequest("Convite inválido ou expirado.");
  if(await db.ServerBans.AnyAsync(x=>x.ServerId==i.ServerId&&x.UserId==Uid))return StatusCode(403,"Usuário banido deste servidor.");
  bool newMember=false;   // v7.40: o uso do convite é somado direto no banco (dois entrando juntos no último uso não passam do limite)
  if(!await db.ServerMembers.AnyAsync(x=>x.ServerId==i.ServerId&&x.UserId==Uid)){db.ServerMembers.Add(new ServerMember{ServerId=i.ServerId,UserId=Uid,Role="Member"});newMember=true;
   // v7.34: entrou pelo convite de indicação de um cliente da loja (a primeira compra dá pérolas para quem indicou)
   if(i.Code.StartsWith("ind-")&&i.CreatedByUserId!=Uid&&!await db.ShopReferrals.AnyAsync(x=>x.ServerId==i.ServerId&&x.ReferredUserId==Uid))db.ShopReferrals.Add(new ShopReferral{ServerId=i.ServerId,ReferrerUserId=i.CreatedByUserId,ReferredUserId=Uid});}
  PublicServer.MarkBack(i.ServerId,Uid);   // v7.30: voltou ao servidor geral pelo convite
  Channel? channel=null;
  if(i.ChannelId!=null)
  {
   channel=await db.Channels.FirstOrDefaultAsync(x=>x.Id==i.ChannelId&&x.ServerId==i.ServerId);
   if(channel!=null&&channel.IsPrivate&&!await db.ChannelAccesses.AnyAsync(x=>x.ChannelId==channel.Id&&x.UserId==Uid))db.ChannelAccesses.Add(new ChannelAccess{ChannelId=channel.Id,UserId=Uid});
  }
  bool full=false;
  await DbTx.Run(db,async()=>
  {
   if(newMember&&await db.ServerInvites.Where(x=>x.Id==i.Id&&(x.MaxUses==0||x.Uses<x.MaxUses)).ExecuteUpdateAsync(s=>s.SetProperty(x=>x.Uses,x=>x.Uses+1))==0){full=true;return;}
   await db.SaveChangesAsync();
  });
  if(full){db.ChangeTracker.Clear();return BadRequest("Convite inválido ou expirado.");}
  await events.RolesChanged(i.ServerId);   // a lista de membros mudou
  return Ok(new{i.ServerId,ChannelId=channel?.Id,ChannelType=channel?.Type});
 }
 [HttpDelete("servers/{serverId:int}/channels/{channelId:int}")] public async Task<IActionResult> DeleteChannel(int serverId,int channelId){if(!await perms.CanManageChannels(serverId,Uid))return Forbid();var c=await db.Channels.FirstOrDefaultAsync(x=>x.Id==channelId&&x.ServerId==serverId);if(c==null)return NotFound();
  // v5.6.1: quem está na sala sai, e mensagens/arquivos do canal são apagados (antes ficavam esquecidos no disco)
  await membership.KickFromVoice(serverId,new[]{channelId},null,"um moderador (a sala foi excluída)");
  var srv=await db.Servers.FirstOrDefaultAsync(x=>x.Id==serverId);if(srv!=null&&srv.AfkChannelId==channelId)srv.AfkChannelId=null;
  db.Channels.Remove(c);await db.SaveChangesAsync();await membership.DeleteChannelContent(new[]{channelId});await audit.Add(serverId,Uid,"Excluiu canal",null,(c.Type=="Voice"?"🔊 ":c.Type=="Tv"?"📺 ":"#")+c.Name);await events.ChannelsChanged(serverId);return NoContent();}
 [HttpPost("servers/{serverId:int}/channels/{channelId:int}/access")] public async Task<IActionResult> Access(int serverId,int channelId,ChannelAccessRequest r){if(!await perms.CanManageChannels(serverId,Uid))return Forbid();var c=await db.Channels.AnyAsync(x=>x.Id==channelId&&x.ServerId==serverId);if(!c)return NotFound();var row=await db.ChannelAccesses.FirstOrDefaultAsync(x=>x.ChannelId==channelId&&x.UserId==r.UserId);if(r.Allowed&&row==null)db.ChannelAccesses.Add(new ChannelAccess{ChannelId=channelId,UserId=r.UserId});else if(!r.Allowed&&row!=null)db.ChannelAccesses.Remove(row);await db.SaveChangesAsync();
  // v5.6.1: perdeu o acesso ao canal privado → para de receber as mensagens dele e sai da sala na hora
  if(!r.Allowed&&!await perms.CanAccessChannel(channelId,r.UserId))await membership.Detach(serverId,r.UserId,new[]{channelId},by:"um moderador (acesso removido)");
  return Ok();}
}
