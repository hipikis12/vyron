using System.Security.Claims; using Microsoft.AspNetCore.Authorization; using Microsoft.AspNetCore.Mvc; using Microsoft.AspNetCore.SignalR; using Microsoft.EntityFrameworkCore; using Vyron.Server.Data; using Vyron.Server.Dtos; using Vyron.Server.Hubs; using Vyron.Server.Models; using Vyron.Server.Services; using Microsoft.AspNetCore.RateLimiting;
namespace Vyron.Server.Controllers;
[Authorize,ApiController,Route("api")] public class ChatController(AppDbContext db,IHubContext<ChatHub> hub,IConfiguration cfg,ServerPermissionService perms,MessageExtras extras,ServerEvents events,AuditLog audit,OutgoingBots bots,PushSender push):ControllerBase {
 int Uid=>int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
 [HttpGet("servers")] public async Task<object> Servers()
 {
  if(await PublicServer.EnsureMember(db,Uid)&&PublicServer.Id is int pubId)await events.RolesChanged(pubId);   // v7.30: servidor geral aparece para todo mundo
  var list=await db.ServerMembers.AsNoTracking().Where(m=>m.UserId==Uid).Join(db.Servers.AsNoTracking(),m=>m.ServerId,s=>s.Id,(m,s)=>new{s.Id,s.Name,m.Role,s.IconUrl,s.AfkChannelId,s.AfkTimeoutMinutes,s.VoiceAlerts,s.FileRetentionDays}).ToListAsync();
  var modes=await db.VoiceAlertPrefs.AsNoTracking().Where(p=>p.UserId==Uid).ToDictionaryAsync(p=>p.ServerId,p=>p.Mode);   // v6.22: como você quer o aviso de sala em cada servidor
  return list.Select(x=>new{x.Id,x.Name,x.Role,x.IconUrl,x.AfkChannelId,x.AfkTimeoutMinutes,x.VoiceAlerts,x.FileRetentionDays,AlertMode=modes.GetValueOrDefault(x.Id,"open")}).ToList();
 }
 /// <summary>v6.3: servidor do canal (para o filtro do servidor).</summary>
 async Task<int?> ServerOf(int channelId)=>await HotCache.ServerOf(db,channelId);   // v7.40: da memória (muda quando o canal muda)
 [HttpPost("servers"),Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("servercreate")] public async Task<IActionResult> CreateServer(CreateServerRequest r)
 {
  var name=(r.Name??"").Trim();if(name.Length==0)return BadRequest("Dê um nome ao servidor.");if(name.Length>100)name=name[..100];
  if(await this.Filter().NameProblem(name) is string np)return BadRequest(np);   // v6.3
  if(await Discipline.WriteBlock(db,Uid,null) is string wbs)return StatusCode(403,wbs);   // v6.3: conta suspensa não cria servidor
  if(await ServerCap.Problem(db,cfg,Uid) is string cap)return BadRequest(cap);   // v7.56: limite de servidores por conta
  // v7.56: tudo numa transação só — antes, uma queda no meio deixava um servidor pela metade (sem canais ou sem sala "Ausente").
  // O bloco pode rodar de novo se o banco piscar: por isso limpa o que sobrou da tentativa anterior e cria os objetos de novo.
  ChatServer? s=null;Channel? afk=null;
  await DbTx.Run(db,async()=>
  {
   db.ChangeTracker.Clear();
   s=new ChatServer{Name=name,OwnerUserId=Uid};db.Servers.Add(s);await db.SaveChangesAsync();
   db.ServerMembers.Add(new ServerMember{ServerId=s.Id,UserId=Uid,Role="Owner"});
   // v3.4: como no Discord — categorias de texto e voz com "geral" em cada uma
   var text=new ChannelCategory{ServerId=s.Id,Name="Canais de texto",Position=0};var voice=new ChannelCategory{ServerId=s.Id,Name="Canais de voz",Position=1};
   db.ChannelCategories.AddRange(text,voice);await db.SaveChangesAsync();
   db.Channels.Add(new Channel{ServerId=s.Id,Name="geral",Type="Text",CategoryId=text.Id,Position=0});
   db.Channels.Add(new Channel{ServerId=s.Id,Name="Geral",Type="Voice",CategoryId=voice.Id,Position=0});
   // v5.2: sala "Ausente" — quem fica muito tempo silenciado vai para ela (e lá ninguém fala)
   afk=new Channel{ServerId=s.Id,Name="Ausente",Type="Voice",CategoryId=voice.Id,Position=1};db.Channels.Add(afk);
   await db.SaveChangesAsync();
   s.AfkChannelId=afk.Id;await db.SaveChangesAsync();
  });
  return Ok(new{s!.Id,s.Name,Role="Owner",s.IconUrl,s.AfkChannelId,s.AfkTimeoutMinutes});
 }
 [HttpGet("servers/{serverId:int}/channels")] public async Task<IActionResult> Channels(int serverId){var role=await perms.Role(serverId,Uid);if(role==null)return Forbid();var elevated=ServerPermissionService.AtLeast(role,"Moderator");if(!elevated)elevated=await perms.Has(serverId,Uid,Perm.ManageChannels);return Ok(await db.Channels.Where(c=>c.ServerId==serverId&&(!c.IsPrivate||elevated||db.ChannelAccesses.Any(a=>a.ChannelId==c.Id&&a.UserId==Uid))).OrderBy(c=>c.Position).ThenBy(c=>c.Id).ToListAsync());}
 // v3.0: quem está em cada sala de voz do servidor (só salas que o usuário pode ver)
 [HttpGet("servers/{serverId:int}/voice")] public async Task<IActionResult> Voice(int serverId){var role=await perms.Role(serverId,Uid);if(role==null)return Forbid();var elevated=ServerPermissionService.AtLeast(role,"Moderator")||await perms.Has(serverId,Uid,Perm.ManageChannels);var visible=await db.Channels.Where(c=>c.ServerId==serverId&&(!c.IsPrivate||elevated||db.ChannelAccesses.Any(a=>a.ChannelId==c.Id&&a.UserId==Uid))).Select(c=>c.Id).ToListAsync();return Ok(VoiceTracker.InServer(serverId).Where(v=>visible.Contains(v.ChannelId)));}
 [HttpPost("servers/{serverId:int}/channels")] public async Task<IActionResult> CreateChannel(int serverId,CreateChannelRequest r)
 {
  if(!await perms.CanManageChannels(serverId,Uid))return Forbid();
  var name=(r.Name??"").Trim();if(name.Length==0)return BadRequest("Dê um nome ao canal.");if(name.Length>100)name=name[..100];
  if(await this.Filter().NameProblem(name,serverId) is string np)return BadRequest(np);   // v6.3
  var type=string.Equals(r.Type,"Voice",StringComparison.OrdinalIgnoreCase)?"Voice":string.Equals(r.Type,"Tv",StringComparison.OrdinalIgnoreCase)?"Tv":"Text";   // v6.23: canal de TV
  int? cat=r.CategoryId is int cid&&await db.ChannelCategories.AnyAsync(x=>x.Id==cid&&x.ServerId==serverId)?cid:null;
  var pos=(await db.Channels.Where(x=>x.ServerId==serverId&&x.CategoryId==cat).MaxAsync(x=>(int?)x.Position)??-1)+1;
  var c=new Channel{ServerId=serverId,Name=name,Type=type,IsPrivate=r.IsPrivate,CategoryId=cat,Position=pos};
  db.Channels.Add(c);await db.SaveChangesAsync();
  await audit.Add(serverId,Uid,"Criou canal",null,(type=="Voice"?"🔊 ":type=="Tv"?"📺 ":"#")+c.Name);
  await events.ChannelsChanged(serverId);
  return Ok(c);
 }
 // v2.9: ?before={id} carrega mensagens mais antigas (rolagem infinita)
 // v3.3: ?around={id} carrega a vizinhança de uma mensagem (pular para resultado da busca / fixada / resposta antiga)
 [HttpGet("channels/{channelId:int}/messages")] public async Task<IActionResult> History(int channelId,[FromQuery] long? before=null,[FromQuery] int take=60,[FromQuery] long? around=null)
 {
  if(!await perms.CanAccessChannel(channelId,Uid))return Forbid();
  take=Math.Clamp(take,1,100);
  var now=DateTime.UtcNow;
  var q=db.Messages.AsNoTracking().Where(m=>m.ChannelId==channelId&&m.ThreadId==null&&(m.ExpiresAt==null||m.ExpiresAt>now));   // v5.5: temporárias vencidas não aparecem; v5.7: respostas de tópicos ficam no tópico
  List<Message> rows;
  if(around is long mid)
  {
   int half=Math.Max(10,take/2);
   var older=await q.Where(m=>m.Id<=mid).OrderByDescending(m=>m.Id).Take(half).ToListAsync();
   var newer=await q.Where(m=>m.Id>mid).OrderBy(m=>m.Id).Take(half).ToListAsync();
   older.Reverse(); rows=older.Concat(newer).ToList();
  }
  else
  {
   if(before is long b)q=q.Where(m=>m.Id<b);
   rows=await q.OrderByDescending(m=>m.Id).Take(take).ToListAsync();
   rows.Reverse();
  }
  return Ok(await Rich(rows));
 }

 /// <summary>Mensagens com autor, anexo, resposta, reações e fixação (formato usado pelo histórico, fixadas e busca).</summary>
 async Task<List<object>> Rich(List<Message> rows)
 {
  var authors=await Authors(rows.Select(m=>m.UserId));
  var ids=rows.Select(m=>m.Id).ToList();
  var atts=await extras.AttachmentsOf("c",ids);
  var reactions=await extras.Reactions("c",ids);
  var replies=await extras.ChannelReplies(rows.Select(m=>m.ReplyToId));
  var threads=await ThreadStats(rows.Where(m=>m.ThreadId==null).Select(m=>m.Id));   // v5.7
  var stks=await StickersController.Of(db,rows.Select(m=>m.StickerId));   // v7.64
  return rows.Select(m=>{var a=AuthorOf(authors,m);atts.TryGetValue(m.Id,out var at);threads.TryGetValue(m.Id,out var th);return (object)new{m.Id,m.ChannelId,m.UserId,m.Type,m.Content,m.CreatedAt,a.Username,a.DisplayName,a.AvatarUrl,Attachment=at,
   m.ReplyToId,Reply=m.ReplyToId is long rid&&replies.TryGetValue(rid,out var rp)?rp:null,m.EditedAt,Reactions=reactions.TryGetValue(m.Id,out var rs)?rs:new List<ReactionDto>(),m.PinnedAt,m.ExpiresAt,
   m.ThreadId,ThreadCount=th.Count,ThreadLastAt=th.Count>0?th.Last:(DateTime?)null,Bot=m.WebhookId!=null,a.Deco,Card=CardOf(m.CardJson),Sticker=m.StickerId is long sk&&stks.TryGetValue(sk,out var sd)?sd:null};}).ToList();
 }
 [HttpPost("channels/{channelId:int}/messages"),EnableRateLimiting("write")] public async Task<IActionResult> Send(int channelId,SendMessageRequest r){if(!await perms.CanAccessChannel(channelId,Uid))return Forbid();Sticker? stk=null;if(!string.IsNullOrEmpty(r.Sticker)){stk=await StickersController.Mine(db,Uid,r.Sticker);if(stk==null)return BadRequest("Essa figurinha não está nas suas figurinhas.");r=r with{Content=StickersController.Text,Type="Text"};}   /* v7.64 */if(string.IsNullOrWhiteSpace(r.Content))return BadRequest("Mensagem vazia.");if(r.Content.Length>SecurityPolicy.MaxMessageLength)return BadRequest($"A mensagem pode ter no máximo {SecurityPolicy.MaxMessageLength} caracteres.");var sid0=await ServerOf(channelId);if(await Discipline.WriteBlock(db,Uid,sid0) is string wb)return StatusCode(403,wb);var fr=await this.Filter().Check(r.Content,sid0);await this.Disc().FromFilter(fr,Uid,sid0);if(fr.Blocked)return BadRequest(fr.BlockMessage);   /* v6.3: filtro de palavras (global + do servidor) */if(AllToken.IsMatch(fr.Text)&&!await perms.Has(sid0??0,Uid,Perm.ManageMessages))return StatusCode(403,AllDenied);   /* v7.75 */long? reply=r.ReplyToId is long rid&&await db.Messages.AnyAsync(x=>x.Id==rid&&x.ChannelId==channelId)?rid:null;var m=new Message{ChannelId=channelId,UserId=Uid,Type=stk!=null?"Sticker":MessageExtras.TextType(r.Type),Content=fr.Text,ReplyToId=reply,ExpiresAt=MessageExtras.ExpiryFrom(r.ExpiresInMinutes),StickerId=stk?.Id};db.Messages.Add(m);await db.SaveChangesAsync();await this.Mod().AutoReport(fr,"message",m.Id,Uid);await this.Care().After(fr,"message",m.Id,Uid,sid0);var dto=await Dto(m,fresh:true);await hub.Clients.Group($"channel:{channelId}").SendAsync("MessageCreated",dto);NotifyLater(channelId,m);   /* v7.40: avisos depois de responder */bots.MaybeDispatch(channelId,m.Id,Uid,m.Content);HttpContext.RequestServices.GetRequiredService<LinkPreviews>().Warm(m.Content);ItemRewards.MessageSent(Uid);
  // v7.32: link de pagamento mandado no ticket por quem não é da equipe da loja → aviso (uma vez por ticket)
  if(await ShopTrust.PaymentLinkFromOutsider(db,perms,channelId,Uid,m.Content) is ShopTicket wt){var wshop=await db.ShopSettings.AsNoTracking().Where(x=>x.ServerId==wt.ServerId).Select(x=>x.Name).FirstOrDefaultAsync()??"Loja";var wm=new Message{ChannelId=channelId,UserId=0,WebhookId=0,BotName=wshop.Length>0?wshop:"Loja",Type="Text",Content=ShopTrust.TicketPayWarning};db.Messages.Add(wm);await db.SaveChangesAsync();await hub.Clients.Group($"channel:{channelId}").SendAsync("MessageCreated",await Dto(wm));}
  ShopAssist.After(HttpContext.RequestServices.GetRequiredService<IServiceScopeFactory>(),channelId,Uid,m.Content);
  GuideAi.After(HttpContext.RequestServices.GetRequiredService<IServiceScopeFactory>(),channelId,m.Id,Uid,m.Content);   // v7.35: VYRON IA no geral do servidor geral   // v7.34: ticket — 1ª resposta da equipe e atendimento automático (sem segurar o envio)
  return Ok(dto);}   // v5.7: comandos para bots; v7.01: prévia dos links já fica pronta
 [HttpPost("channels/{channelId:int}/files"),EnableRateLimiting("upload")] [RequestSizeLimit(2100L*1024*1024)] [RequestFormLimits(MultipartBodyLengthLimit=2100L*1024*1024)] public async Task<IActionResult> Upload(int channelId,IFormFile? file,[FromForm] string? comment=null,[FromForm] int expiresInMinutes=0,[FromForm] string? staged=null,[FromForm] int voiceMs=0,[FromForm] string? waveform=null,[FromForm] bool once=false,[FromForm] string? deleteAfter=null)
 {
  if(!await perms.CanAccessChannel(channelId,Uid))return Forbid();
  if(file==null&&!string.IsNullOrEmpty(staged)){file=StagedUploads.Take(extras.StorageRoot,staged,Uid);if(file==null)return BadRequest("O envio em partes não terminou ou expirou. Envie o arquivo de novo.");}   // v6.18: chegou em pedaços
  if(await Discipline.WriteBlock(db,Uid,await ServerOf(channelId)) is string wbf)return StatusCode(403,wbf);   // v6.3: silenciado não envia arquivo
  if(file==null||file.Length<=0)return BadRequest("Arquivo vazio.");
  // v6.0: limite do plano da pessoa (Grátis/Premium/servidor com Tencent próprio), sem passar do teto do painel
  var ents=HttpContext.RequestServices.GetRequiredService<Entitlements>();var maxUp=await ents.MaxUploadBytes(Uid,await ents.ServerOfChannel(channelId));
  if(file.Length>maxUp)return BadRequest($"Arquivo maior que o limite de {maxUp/1048576} MB"+(maxUp<extras.MaxUploadBytes?" do seu plano (o Premium envia arquivos maiores).":"."));
  var upServer=await ents.ServerOfChannel(channelId);var plansCfg=HttpContext.RequestServices.GetRequiredService<PlanConfig>();
  if(upServer is int usid&&await ServerStorage.Check(db,plansCfg,usid,file.Length) is string full)return BadRequest(full);   // v6.11: espaço do servidor
  var name=SecurityPolicy.CleanFileName(file.FileName);
  if(SecurityPolicy.BlockedExtension(cfg,name))return BadRequest("Esse tipo de arquivo não é permitido por segurança.");
  if(SecurityPolicy.IsExecutable(name)&&await SecurityPolicy.ServerBlocksExecutables(db,upServer))return BadRequest(SecurityPolicy.ExecutableBlocked);   // v7.25
  var ct=SecurityPolicy.SafeContentType(file.ContentType);   // v3.5: SVG/HTML viram download, nunca são mostrados
  bool voice=voiceMs>0;   // v6.21: mensagem de áudio (gravada no app/web)
  if(voice&&MessageExtras.VoiceCheck(file,voiceMs,waveform,ct) is string verr)return BadRequest(verr);
  var stored=await extras.SaveUpload(file);
  bool vonce=!voice&&once&&MessageExtras.ViewOnceOk(ct,file.Length);   // v7.73: foto/vídeo de visualização única
  if(!voice&&once&&!vonce){extras.DeleteStored(stored);return BadRequest("Visualização única é só para foto ou vídeo (até 100 MB).");}
  var delMode=voice||vonce?"":FileRules.Mode(deleteAfter);   // v6.22: apagar depois que baixarem
  var retDays=upServer is int rsid?await FileRules.RetentionDays(db,rsid):0;   // v6.22: prazo dos arquivos do servidor
  var m=new Message{ChannelId=channelId,UserId=Uid,Type=voice?"Voice":extras.TypeOfStored(ct,stored,file.Length),Content=voice?MessageExtras.VoiceText(once):vonce?MessageExtras.ViewOnceText(ct):name,
   ExpiresAt=FileRules.Expiry(voice||vonce?MessageExtras.VoiceExpiry(MessageExtras.ExpiryFrom(expiresInMinutes),once||vonce):MessageExtras.ExpiryFrom(expiresInMinutes),retDays,delMode)};db.Messages.Add(m);await db.SaveChangesAsync();
  var a=new Attachment{MessageId=m.Id,OriginalName=name,StoredName=stored,ContentType=ct,Size=file.Length,Scope="c",DurationMs=voice?voiceMs:0,Waveform=voice?waveform??"":"",Once=(voice&&once)||vonce,DeleteMode=delMode};db.Attachments.Add(a);await db.SaveChangesAsync();
  if(upServer is int asid)ServerStorage.Added(asid,file.Length);
  var dto=await Dto(m);await hub.Clients.Group($"channel:{channelId}").SendAsync("FileCreated",new{message=dto,attachment=a});await NotifyActivity(channelId,m);
  return Ok(new{message=dto,attachment=a});
 }
 [HttpGet("files/{id:long}/text")] public async Task<IActionResult> TextFile(long id){var a=await db.Attachments.FindAsync(id);if(a==null)return NotFound();if(!await CanReadAttachment(a))return Forbid();if(a.Once)return OnceOnly();if(a.DeleteMode.Length>0)return StatusCode(403,"Este arquivo some depois de baixado: sem prévia.");var ext=Path.GetExtension(a.OriginalName).ToLowerInvariant();var allowed=new HashSet<string>{".cs",".py",".js",".ts",".dart",".cpp",".c",".h",".hpp",".java",".html",".htm",".css",".json",".sql",".ps1",".sh",".xml",".yaml",".yml",".go",".rs",".php",".rb",".kt",".swift"};if(!allowed.Contains(ext))return BadRequest("Este anexo não é um arquivo de código suportado.");if(a.Size>2*1024*1024)return BadRequest("Código maior que 2 MB: use o download do arquivo original.");var path=Path.Combine(Path.GetFullPath(cfg["Storage:Root"]??"Uploads"),a.StoredName);string text;if(System.IO.File.Exists(path))text=await System.IO.File.ReadAllTextAsync(path);else if(R2Store.Instance is {} r2t&&await r2t.GetBytesAsync(a.StoredName,2*1024*1024+16) is byte[] rb)text=System.Text.Encoding.UTF8.GetString(rb);else return NotFound();Response.Headers.CacheControl="private, max-age=604800";return Content(text,"text/plain",System.Text.Encoding.UTF8);}
 /// <summary>v6.11: miniatura WebP leve para mostrar na conversa (a original só ao abrir). Sem miniatura (GIF, pequena, não abriu) → a original.</summary>
 [HttpGet("files/{id:long}/thumb")] public async Task<IActionResult> Thumb(long id,CancellationToken ct)
 {
  var a=await db.Attachments.FindAsync(id);if(a==null)return NotFound();if(!await CanReadAttachment(a))return Forbid();if(a.Once)return OnceOnly();if(a.DeleteMode.Length>0)return StatusCode(403,"Este arquivo some depois de baixado: sem prévia.");
  var root=Path.GetFullPath(cfg["Storage:Root"]??"Uploads");var orig=Path.Combine(root,a.StoredName);if(!System.IO.File.Exists(orig)){var tp=Thumbs.PathOf(root,a.StoredName);if(System.IO.File.Exists(tp)){Response.Headers.CacheControl=await TempCache(a,"private, max-age=604800");return PhysicalFile(tp,"image/webp");}return R2Instead(a);}   // v7.57: a original já está no R2; a miniatura fica no disco
  var type=SecurityPolicy.SafeContentType(a.ContentType);
  var t=await Thumbs.GetOrCreate(root,a.StoredName,type,a.Size,ct);
  Response.Headers.CacheControl=await TempCache(a,"private, max-age=604800");   // o nome do arquivo nunca muda: o navegador guarda por 7 dias (v7.70: temporária não fica guardada)
  return t!=null?PhysicalFile(t,"image/webp"):PhysicalFile(orig,type,enableRangeProcessing:true);
 }
 /// <summary>v6.11: espaço de arquivos usado pelo servidor e o limite (plano do dono).</summary>
 [HttpGet("servers/{serverId:int}/storage")] public async Task<IActionResult> ServerStorageInfo(int serverId)
 {
  if(!await db.ServerMembers.AnyAsync(m=>m.ServerId==serverId&&m.UserId==Uid))return Forbid();
  var plansCfg=HttpContext.RequestServices.GetRequiredService<PlanConfig>();
  var used=await ServerStorage.Used(db,serverId,fresh:true);var limit=await ServerStorage.Limit(db,plansCfg,serverId);
  return Ok(new{usedBytes=used,limitBytes=limit==long.MaxValue?(long?)null:limit});
 }
 [HttpGet("files/{id:long}")] public async Task<IActionResult> Download(long id){var a=await db.Attachments.FindAsync(id);if(a==null)return NotFound();if(!await CanReadAttachment(a))return Forbid();if(a.Once)return OnceOnly();if(a.DeleteMode.Length>0&&await DownloadGate(a) is IActionResult gate)return gate;var path=Path.Combine(Path.GetFullPath(cfg["Storage:Root"]??"Uploads"),a.StoredName);if(!System.IO.File.Exists(path))return R2Instead(a);
  Response.Headers.CacheControl=await TempCache(a,"private, max-age=2592000, immutable");   // v6.18: o arquivo nunca muda — abrir de novo a mesma foto/vídeo não baixa tudo outra vez (v7.70: temporária não fica guardada)
  return PhysicalFile(path,SecurityPolicy.SafeContentType(a.ContentType),a.OriginalName,enableRangeProcessing:true);}
 /// <summary>
 /// v6.22 — arquivo "apagar depois de baixado": registra quem baixou (quem enviou não conta) e, quando a condição fecha
 /// (a primeira pessoa ou todos que podem ver), o arquivo some em 10 minutos. No modo "first", depois disso só quem
 /// baixou continua (para terminar o download). Devolve a recusa, ou null para entregar o arquivo.
 /// </summary>
 async Task<IActionResult?> DownloadGate(Attachment a)
 {
  int sender;long room;int? channel=null;DateTime? exp;
  if(a.Scope=="d"){var dm=await db.DirectMessages.AsNoTracking().Where(x=>x.Id==a.MessageId).Select(x=>new{x.SenderUserId,x.ConversationId,x.ExpiresAt}).FirstOrDefaultAsync();if(dm==null)return NotFound();sender=dm.SenderUserId;room=dm.ConversationId;exp=dm.ExpiresAt;}
  else{var cm=await db.Messages.AsNoTracking().Where(x=>x.Id==a.MessageId).Select(x=>new{x.UserId,x.ChannelId,x.ExpiresAt}).FirstOrDefaultAsync();if(cm==null)return NotFound();sender=cm.UserId;room=cm.ChannelId;channel=cm.ChannelId;exp=cm.ExpiresAt;}
  if(sender==Uid)return null;
  var who=await db.FileDownloads.AsNoTracking().Where(d=>d.AttachmentId==a.Id).Select(d=>d.UserId).ToListAsync();
  if(who.Contains(Uid))return null;   // já baixou: pode baixar de novo até sumir
  if(a.DeleteMode=="first"&&who.Count>0)return StatusCode(410,"Este arquivo já foi baixado por outra pessoa e vai ser apagado.");
  db.FileDownloads.Add(new FileDownload{AttachmentId=a.Id,UserId=Uid});
  try{await db.SaveChangesAsync();}catch(DbUpdateException){db.ChangeTracker.Clear();return a.DeleteMode=="first"?StatusCode(410,"Este arquivo já foi baixado por outra pessoa e vai ser apagado."):null;}
  who.Add(Uid);
  bool done=a.DeleteMode=="first"||a.Scope=="d";
  if(!done&&channel is int cid){var audience=(await perms.ChannelAudience(cid)).Where(u=>u!=sender).ToList();done=audience.All(who.Contains);}
  await hub.Clients.Group(a.Scope=="d"?$"dm:{room}":$"channel:{room}").SendAsync("FileDownloaded",new{scope=a.Scope,roomId=room,messageId=a.MessageId,attachmentId=a.Id,userId=Uid,closing=done});
  if(done)
  {
   var until=DateTime.UtcNow+FileRules.Grace;
   if(exp==null||exp>until)
   {
    if(a.Scope=="d"){await db.DirectMessages.Where(x=>x.Id==a.MessageId).ExecuteUpdateAsync(u=>u.SetProperty(x=>x.ExpiresAt,until));var dm=await db.DirectMessages.AsNoTracking().FirstAsync(x=>x.Id==a.MessageId);await hub.Clients.Group($"dm:{room}").SendAsync("DirectMessageUpdated",(await extras.DirectDtos([dm]))[0]);}
    else{await db.Messages.Where(x=>x.Id==a.MessageId).ExecuteUpdateAsync(u=>u.SetProperty(x=>x.ExpiresAt,until));var cm=await db.Messages.AsNoTracking().FirstAsync(x=>x.Id==a.MessageId);await hub.Clients.Group($"channel:{room}").SendAsync("MessageUpdated",await Dto(cm));}
   }
  }
  return null;
 }

 /// <summary>v6.21: áudio temporário não sai pelo download comum (nem miniatura): só por "ouvir", uma vez.</summary>
 /// <summary>v7.57: o arquivo já foi para o R2 → depois de conferir quem pode ver (feito antes de chamar isto), manda o app para um link assinado de poucos minutos.</summary>
 /// <summary>v7.70: arquivo de mensagem que some sozinha não fica guardado no aparelho (nem no cache do navegador/app).</summary>
 async Task<string> TempCache(Attachment a,string normal)
 {
  return await IsTemp(a)?"no-store":normal;
 }
 IActionResult R2Instead(Attachment a)
 {
  if(R2Store.Instance is not {} r2)return NotFound();
  bool temp=IsTemp(a).GetAwaiter().GetResult();   // v7.70 • v7.71: já veio junto da conferência de quem pode ver (sem ir ao banco de novo)
  var url=r2.PresignGet(a.StoredName,a.OriginalName,SecurityPolicy.SafeContentType(a.ContentType),noStore:temp);
  if(temp)Response.Headers.CacheControl="no-store";
  if(Request.Query.ContainsKey("link")){Response.Headers.CacheControl="no-store";return Ok(new{url});}   // v7.58.1: o app (fetch) baixa direto do R2, sem redirecionamento
  Response.Headers.CacheControl=temp?"no-store":"private, max-age="+Math.Max(30,r2.LinkSeconds/2);   // o link vence; o navegador não reaproveita um vencido
  return Redirect(url);
 }
 ObjectResult OnceOnly()=>StatusCode(403,"Mensagem de uma vez só: abra pelo botão da própria mensagem.");

 /// <summary>
 /// v6.21 — ouvir uma mensagem de áudio. Áudio comum: o arquivo, como o download. Áudio temporário: entrega o áudio
 /// inteiro UMA vez por pessoa (quem enviou não ouve de novo) e registra quem ouviu; na DM, o arquivo é apagado assim que a
 /// outra pessoa ouve. Todos com a conversa aberta recebem "VoiceHeard" (o "ouvido" aparece na hora).
 /// </summary>
 [HttpPost("files/{id:long}/listen"),EnableRateLimiting("write")] public async Task<IActionResult> Listen(long id)
 {
  var a=await db.Attachments.FirstOrDefaultAsync(x=>x.Id==id);if(a==null)return NotFound();if(!await CanReadAttachment(a))return Forbid();
  bool media=a.Once&&!a.ContentType.StartsWith("audio/",StringComparison.OrdinalIgnoreCase);   // v7.73: foto/vídeo de visualização única
  if(!media&&!a.ContentType.StartsWith("audio/",StringComparison.OrdinalIgnoreCase))return BadRequest("Este anexo não é um áudio.");
  var what=media?(a.ContentType.StartsWith("video/")?"vídeo":"foto"):"áudio";
  var path=Path.Combine(Path.GetFullPath(cfg["Storage:Root"]??"Uploads"),a.StoredName);
  var type=SecurityPolicy.SafeContentType(a.ContentType);
  if(!a.Once){if(!System.IO.File.Exists(path))return NotFound();Response.Headers.CacheControl="private, max-age=2592000, immutable";return PhysicalFile(path,type,enableRangeProcessing:true);}
  Response.Headers.CacheControl="no-store";
  int sender;long room;
  if(a.Scope=="d"){var dm=await db.DirectMessages.AsNoTracking().Where(x=>x.Id==a.MessageId).Select(x=>new{x.SenderUserId,x.ConversationId}).FirstOrDefaultAsync();if(dm==null)return NotFound();sender=dm.SenderUserId;room=dm.ConversationId;}
  else{var cm=await db.Messages.AsNoTracking().Where(x=>x.Id==a.MessageId).Select(x=>new{x.UserId,x.ChannelId}).FirstOrDefaultAsync();if(cm==null)return NotFound();sender=cm.UserId;room=cm.ChannelId;}
  if(sender==Uid)return StatusCode(403,media?"A visualização única é para quem recebe: quem enviou não abre de novo.":"O áudio temporário é para quem recebe: quem enviou não ouve de novo.");
  if(a.Gone||await db.VoiceListens.AnyAsync(v=>v.Scope==a.Scope&&v.MessageId==a.MessageId&&v.UserId==Uid))return StatusCode(410,media?"Você já abriu esta "+what+" de visualização única.":"Você já ouviu este áudio temporário.");
  if(!System.IO.File.Exists(path))return StatusCode(410,"Est"+(what=="foto"?"a ":"e ")+what+" de uma vez só não existe mais.");
  // v7.73: vídeo pode ser grande — lê do disco aberto (e, se for o último a ver, o arquivo some quando terminar de enviar)
  FileStream? fs=null;byte[]? bytes=null;
  if(media&&a.Size>16L*1024*1024)fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete,81920,FileOptions.Asynchronous);
  else bytes=await System.IO.File.ReadAllBytesAsync(path);
  db.VoiceListens.Add(new VoiceListen{Scope=a.Scope,MessageId=a.MessageId,UserId=Uid});
  if(a.Scope=="d")a.Gone=true;   // DM: só a outra pessoa podia ouvir — ouviu, apagou
  try{await db.SaveChangesAsync();}catch(DbUpdateException){fs?.Dispose();return StatusCode(410,media?"Você já abriu esta "+what+" de visualização única.":"Você já ouviu este áudio temporário.");}   // dois cliques ao mesmo tempo
  if(a.Gone){try{System.IO.File.Delete(path);}catch{}try{System.IO.File.Delete(Thumbs.PathOf(Path.GetFullPath(cfg["Storage:Root"]??"Uploads"),a.StoredName));}catch{}}   // v7.73: e a miniatura
  var ev=new{scope=a.Scope,roomId=room,messageId=a.MessageId,attachmentId=a.Id,userId=Uid,gone=a.Gone};
  await hub.Clients.Group(a.Scope=="d"?$"dm:{room}":$"channel:{room}").SendAsync("VoiceHeard",ev);
  return fs!=null?File(fs,type):File(bytes!,type);
 }

 // v3.3: anexos de DM ("d") só para as duas pessoas da conversa
 async Task<bool> CanReadAttachment(Attachment a)
 {
  // v7.71: a mesma consulta já traz se a mensagem some sozinha (antes era outra ida ao banco para isso)
  if(a.Scope=="d")
  {
   var dm=await db.DirectMessages.AsNoTracking().Where(x=>x.Id==a.MessageId).Select(x=>new{x.ConversationId,Temp=x.ExpiresAt!=null}).FirstOrDefaultAsync();
   if(dm==null)return false;
   attTemp[a.Id]=dm.Temp;
   return await db.DirectConversations.AnyAsync(c=>c.Id==dm.ConversationId&&(c.User1Id==Uid||c.User2Id==Uid));
  }
  var m=await db.Messages.AsNoTracking().Where(x=>x.Id==a.MessageId).Select(x=>new{x.ChannelId,Temp=x.ExpiresAt!=null}).FirstOrDefaultAsync();
  if(m==null)return false;
  attTemp[a.Id]=m.Temp;
  return await ChannelMember(m.ChannelId);
 }
 readonly Dictionary<long,bool> attTemp=new();
 /// <summary>v7.71: a mensagem do anexo some sozinha? (guardado pela conferência de acesso; se não passou por ela, pergunta ao banco)</summary>
 async Task<bool> IsTemp(Attachment a)
 {
  if(attTemp.TryGetValue(a.Id,out var t))return t;
  t=a.Scope=="d"?await db.DirectMessages.AsNoTracking().AnyAsync(m=>m.Id==a.MessageId&&m.ExpiresAt!=null):await db.Messages.AsNoTracking().AnyAsync(m=>m.Id==a.MessageId&&m.ExpiresAt!=null);
  attTemp[a.Id]=t;return t;
 }
 async Task<bool> Member(int sid)=>await db.ServerMembers.AnyAsync(x=>x.ServerId==sid&&x.UserId==Uid); async Task<bool> ChannelMember(int cid)=>await perms.CanAccessChannel(cid,Uid);
 // v2.8: toda mensagem carrega o autor (username, nome de exibição e avatar) para o cliente não mostrar "Usuário 12".
 public sealed record AuthorInfo(string Username,string DisplayName,string AvatarUrl,ItemCatalog.Deco? Deco=null);   // v7.04: itens equipados
 public sealed record MessageDto(long Id,int ChannelId,int UserId,string Type,string Content,DateTime CreatedAt,string Username,string DisplayName,string AvatarUrl,
  long? ReplyToId=null,ReplyDto? Reply=null,DateTime? EditedAt=null,List<ReactionDto>? Reactions=null,DateTime? PinnedAt=null,DateTime? ExpiresAt=null,
  long? ThreadId=null,int ThreadCount=0,DateTime? ThreadLastAt=null,bool Bot=false,ItemCatalog.Deco? Deco=null,System.Text.Json.JsonElement? Card=null,StickerDto? Sticker=null);   // v5.7: tópicos e bots • v7.04: itens • v7.31: cartão com botões
 /// <summary>v7.31: cartão da mensagem (loja: produto, ticket, avaliação) como JSON de verdade (não texto).</summary>
 internal static System.Text.Json.JsonElement? CardOf(string? json){if(string.IsNullOrEmpty(json))return null;try{using var d=System.Text.Json.JsonDocument.Parse(json);return d.RootElement.Clone();}catch{return null;}}
 async Task<Dictionary<int,AuthorInfo>> Authors(IEnumerable<int> userIds)
 {
  var ids=userIds.Distinct().ToList();var map=new Dictionary<int,AuthorInfo>();if(ids.Count==0)return map;
  // v7.01: uma consulta só (usuário + perfil juntos) e sem rastrear as entidades; v7.40: quem escreveu há pouco vem da memória
  foreach(var (id,r) in await HotCache.AuthorRows(db,ids))map[id]=new AuthorInfo(r.Username,r.Display,r.Avatar,ItemCatalog.DecoOf(r.Frame,r.Name,r.Badge,r.Bubble,null,null));
  return map;
 }
 static AuthorInfo Author(Dictionary<int,AuthorInfo> map,int uid)=>map.TryGetValue(uid,out var a)?a:new AuthorInfo($"usuario{uid}",$"Usuário {uid}","");
 /// <summary>v5.7: mensagem de webhook/bot aparece com o nome do bot (também para apps antigos).</summary>
 static AuthorInfo AuthorOf(Dictionary<int,AuthorInfo> map,Message m)=>m.WebhookId!=null?new AuthorInfo("bot",string.IsNullOrWhiteSpace(m.BotName)?"Bot":m.BotName,""):Author(map,m.UserId);
 /// <summary>v5.7: quantas respostas cada tópico tem e quando foi a última.</summary>
 async Task<Dictionary<long,(int Count,DateTime Last)>> ThreadStats(IEnumerable<long> rootIds)
 {
  var ids=rootIds.Distinct().ToList();if(ids.Count==0)return new();
  var rows=await db.Messages.AsNoTracking().Where(x=>x.ThreadId!=null&&ids.Contains(x.ThreadId.Value)).GroupBy(x=>x.ThreadId!.Value).Select(g=>new{g.Key,N=g.Count(),Last=g.Max(x=>x.CreatedAt)}).ToListAsync();
  return rows.ToDictionary(r=>r.Key,r=>(r.N,r.Last));
 }
 /// <param name="fresh">v7.40: mensagem que acabou de ser gravada — ainda não tem tópico nem reação (não precisa ir ao banco ver)</param>
 internal async Task<MessageDto> Dto(Message m,bool fresh=false)
 {
  var a=AuthorOf(m.WebhookId!=null?new():await Authors([m.UserId]),m);
  ReplyDto? reply=m.ReplyToId is long rid&&(await extras.ChannelReplies([rid])).TryGetValue(rid,out var rp)?rp:null;
  var th=!fresh&&m.ThreadId==null&&m.Id>0&&m.Type!="Pin"?(await ThreadStats([m.Id])).GetValueOrDefault(m.Id):default;
  return new MessageDto(m.Id,m.ChannelId,m.UserId,m.Type,m.Content,m.CreatedAt,a.Username,a.DisplayName,a.AvatarUrl,m.ReplyToId,reply,m.EditedAt,fresh?new List<ReactionDto>():await extras.ReactionsOf("c",m.Id),m.PinnedAt,m.ExpiresAt,
   m.ThreadId,th.Count,th.Count>0?th.Last:null,m.WebhookId!=null,a.Deco,CardOf(m.CardJson),m.StickerId!=null?(await StickersController.Of(db,[m.StickerId])).GetValueOrDefault(m.StickerId.Value):null);
 }

 /// <summary>v7.01: lista vazia do mesmo tipo da consulta (sem ir ao banco).</summary>
 static List<T> EmptyOf<T>(IQueryable<T> _)=>new();
 // ── v3.2: avisar quem pode ver o canal (não lidas e menções), mesmo sem estar com ele aberto ──
 /// <summary>v7.40: os avisos (não lidas, menções, notificação no celular) saem depois da resposta, com o próprio acesso ao banco —
 /// quem mandou não espera por eles (antes eram até 6 idas ao banco antes do "enviado").</summary>
 void NotifyLater(int channelId,Message m,Message? threadRoot=null)
 {
  var scopes=HttpContext.RequestServices.GetRequiredService<IServiceScopeFactory>();
  _=Task.Run(async()=>
  {
   try{using var s=scopes.CreateScope();var c=ActivatorUtilities.CreateInstance<ChatController>(s.ServiceProvider);await c.NotifyActivity(channelId,m,threadRoot);}
   catch(Exception e){if(DbGate.IsDbDown(e))DbGate.Saw(e);else ErrorSink.Capture(e,"chat:avisos");}
  });
 }
 /// <summary>v7.75: "@all" marca todo mundo que vê o canal. Só quem tem "Gerenciar mensagens" (dono, admin, moderador ou cargo
 /// com a permissão) pode usar — sem a permissão a mensagem é recusada com o motivo, então todo "@all" salvo é de verdade.</summary>
 internal static readonly System.Text.RegularExpressions.Regex AllToken=new(@"(?:^|[\s(])@all(?![\w]|\.\w)",System.Text.RegularExpressions.RegexOptions.Compiled|System.Text.RegularExpressions.RegexOptions.IgnoreCase);
 internal const string AllDenied="Só quem tem a permissão Gerenciar mensagens neste servidor pode marcar todos com @all.";
 /// <summary>v7.40: os "@nome" escritos na mensagem (em minúsculas), para procurar só essas pessoas.</summary>
 static readonly System.Text.RegularExpressions.Regex MentionToken=new(@"(?:^|[\s(])@([\w.\-]{2,40})",System.Text.RegularExpressions.RegexOptions.Compiled);
 static List<string> MentionTokens(string content)
 {
  var set=new HashSet<string>();
  foreach(System.Text.RegularExpressions.Match x in MentionToken.Matches(content)){var t=x.Groups[1].Value.ToLowerInvariant();set.Add(t);var tr=t.TrimEnd('.','-');if(tr.Length>=2)set.Add(tr);if(set.Count>=40)break;}
  return set.ToList();
 }
 internal async Task NotifyActivity(int channelId,Message m,Message? threadRoot=null)
 {
  var ch=await HotCache.Channel(db,channelId);if(ch==null)return;   // v7.40: da memória
  var audience=await perms.ChannelAudience(channelId);   // v5.6.1: mesma regra de quem pode ver o canal (inclui cargos com "Gerenciar canais"); v7.40: da memória
  // v7.01: sem "@" na mensagem não há menção; v7.40: com "@", procura só os nomes escritos (antes: os nomes de todo o público do canal)
  var tokens=m.Content.Contains('@')?MentionTokens(m.Content):new List<string>();
  var audSet=audience.ToHashSet();
  var names=tokens.Count==0?new List<(int Id,string Username)>():(await db.Users.AsNoTracking().Where(u=>tokens.Contains(u.Username.ToLower())).Select(u=>new{u.Id,u.Username}).ToListAsync())
   .Where(u=>audSet.Contains(u.Id)).Select(u=>(u.Id,u.Username)).ToList();
  // v5.6.1: "@ana" não marca mais a "ana.silva" (o nome termina onde não vem letra, número, "_" nem ".letra")
  var mentioned=names.Where(u=>m.Content.Contains("@"+u.Username,StringComparison.OrdinalIgnoreCase)&&System.Text.RegularExpressions.Regex.IsMatch(m.Content,@"(^|[\s(])@"+System.Text.RegularExpressions.Regex.Escape(u.Username)+@"(?![\w]|\.\w)",System.Text.RegularExpressions.RegexOptions.IgnoreCase)).Select(u=>u.Id).ToList();
  // v7.75: "@all" — todo o público do canal (quem escreveu foi conferido no envio; bots/webhooks e mensagens do sistema não marcam todos)
  if(m.WebhookId==null&&m.UserId>0&&m.Content.Contains('@')&&AllToken.IsMatch(m.Content)&&await perms.Has(ch.ServerId,m.UserId,Perm.ManageMessages))
   foreach(var id in audience)if(id!=m.UserId&&!mentioned.Contains(id))mentioned.Add(id);
  // v7.40: grava quem foi marcado (a contagem de "menções não lidas" vem desta tabela, sem ler o texto das mensagens)
  if(mentioned.Count>0&&m.Id>0){db.MessageMentions.AddRange(mentioned.Where(id=>id!=m.UserId).Distinct().Select(id=>new MessageMention{ChannelId=channelId,MessageId=m.Id,UserId=id}));try{await db.SaveChangesAsync();}catch(Exception e)when(!DbGate.IsDbDown(e)){ErrorSink.Capture(e,"chat:mencoes");}}
  if(m.ReplyToId is long rid){var replied=await db.Messages.AsNoTracking().Where(x=>x.Id==rid).Select(x=>(int?)x.UserId).FirstOrDefaultAsync();if(replied is int ru&&!mentioned.Contains(ru))mentioned.Add(ru);}
  // v5.7: resposta num tópico avisa quem abriu o tópico (como uma menção) e não marca o canal como não lido
  if(threadRoot!=null&&threadRoot.UserId>0&&threadRoot.WebhookId==null&&!mentioned.Contains(threadRoot.UserId)&&audSet.Contains(threadRoot.UserId))mentioned.Add(threadRoot.UserId);
  var targets=HotCache.OnlineOnly(audience.Where(id=>id!=m.UserId));   // v7.40: só quem está conectado (no servidor geral, todo mundo é membro)
  if(targets.Count>0&&threadRoot==null)await hub.Clients.Users(targets).SendAsync("ChannelActivity",ch.ServerId,ch.Id,m.Id,mentioned);
  // v3.3: notificação de área de trabalho para quem foi mencionado (ou respondido)
  var notify=mentioned.Where(id=>id!=m.UserId).Select(id=>id.ToString()).ToList();
  if(notify.Count>0)
  {
   var author=m.WebhookId!=null?(m.BotName??"Bot"):(await extras.Names([m.UserId])).GetValueOrDefault(m.UserId,"Alguém");
   var serverName=await HotCache.ServerName(db,ch.ServerId);   // v7.40: da memória
   var preview=m.Content.Replace("\r","").Replace('\n',' ');if(preview.Length>140)preview=preview[..140]+"…";
   if(threadRoot!=null)preview="(tópico) "+preview;
   await hub.Clients.Users(notify).SendAsync("MentionNotification",new{ServerId=ch.ServerId,ServerName=serverName,ChannelId=ch.Id,ChannelName=ch.Name,MessageId=m.Id,AuthorId=m.UserId,AuthorName=author,Preview=preview,ThreadId=m.ThreadId});
   // v6.82: app Android — só quem ainda pode ver o canal
   var pushIds=mentioned.Where(id=>id!=m.UserId&&audSet.Contains(id)).Distinct().ToList();
   var pdata=new Dictionary<string,string>{["serverId"]=ch.ServerId.ToString(),["channelId"]=ch.Id.ToString(),["messageId"]=m.Id.ToString()};
   if(m.ThreadId is long thrId)pdata["threadId"]=thrId.ToString();
   push.SendApp(pushIds,new AppPush("mention",author+" em #"+ch.Name+(serverName.Length>0?" • "+serverName:""),preview,"mensagens",$"ch-{ch.Id}",3600,pdata));
  }
 }

 // ── v3.2: editar, excluir e reagir ─────────────────────────
 static readonly string[] FileTypes=["File","Image","Video","Voice"];   // v6.21: áudio não se edita

 [HttpPatch("messages/{id:long}"),EnableRateLimiting("write")] public async Task<IActionResult> Edit(long id,EditMessageRequest r)
 {
  var m=await db.Messages.FirstOrDefaultAsync(x=>x.Id==id);if(m==null)return NotFound();
  if(m.UserId!=Uid)return StatusCode(403,"Você só pode editar as suas mensagens.");
  if(!await perms.CanAccessChannel(m.ChannelId,Uid))return Forbid();   // v5.6.1: quem saiu/foi expulso não edita mais
  if(FileTypes.Contains(m.Type)||m.Type=="Pin"||m.Type=="Sticker")return BadRequest("Esta mensagem não pode ser editada.");
  if(string.IsNullOrWhiteSpace(r.Content))return BadRequest("A mensagem não pode ficar vazia.");
  if(r.Content.Length>SecurityPolicy.MaxMessageLength)return BadRequest($"A mensagem pode ter no máximo {SecurityPolicy.MaxMessageLength} caracteres.");
  if(m.Content==r.Content)return Ok(await Dto(m));
  var sid0=await ServerOf(m.ChannelId);if(await Discipline.WriteBlock(db,Uid,sid0) is string wb)return StatusCode(403,wb);var fr=await this.Filter().Check(r.Content,sid0);await this.Disc().FromFilter(fr,Uid,sid0);if(fr.Blocked)return BadRequest(fr.BlockMessage);   // v6.3: editar também passa pelo filtro
  if(AllToken.IsMatch(fr.Text)&&!AllToken.IsMatch(m.Content)&&!await perms.Has(sid0??0,Uid,Perm.ManageMessages))return StatusCode(403,AllDenied);   // v7.75 (editar não avisa de novo)
  m.Content=fr.Text;m.EditedAt=DateTime.UtcNow;
  if(m.Type is "Text" or "Link" or "YouTube" or "Code")m.Type=r.Content.TrimStart().StartsWith("```")&&r.Content.TrimEnd().EndsWith("```")?"Code":m.Type=="Code"?"Text":m.Type;
  await db.SaveChangesAsync();
  await this.Mod().AutoReport(fr,"message",m.Id,Uid);
  var dto=await Dto(m);
  await hub.Clients.Group($"channel:{m.ChannelId}").SendAsync("MessageUpdated",dto);
  return Ok(dto);
 }

 [HttpDelete("messages/{id:long}")] public async Task<IActionResult> Delete(long id)
 {
  var m=await db.Messages.FirstOrDefaultAsync(x=>x.Id==id);if(m==null)return NotFound();
  var ch=await db.Channels.AsNoTracking().FirstOrDefaultAsync(c=>c.Id==m.ChannelId);
  bool mod=ch!=null&&await perms.Has(ch.ServerId,Uid,Perm.ManageMessages);
  if(m.UserId!=Uid&&!mod)return StatusCode(403,"Você só pode excluir as suas mensagens.");
  bool wasPinned=m.PinnedAt!=null;
  var root=Path.GetFullPath(cfg["Storage:Root"]??"Uploads");
  var files=new List<string>();
  foreach(var a in await db.Attachments.Where(a=>a.Scope=="c"&&a.MessageId==id).ToListAsync()){files.Add(a.StoredName);db.Attachments.Remove(a);}
  db.MessageReactions.RemoveRange(db.MessageReactions.Where(x=>x.Scope=="c"&&x.MessageId==id));
  db.VoiceListens.RemoveRange(db.VoiceListens.Where(x=>x.Scope=="c"&&x.MessageId==id));   // v6.21
  var attIds=await db.Attachments.Where(x=>x.Scope=="c"&&x.MessageId==id).Select(x=>x.Id).ToListAsync();db.FileDownloads.RemoveRange(db.FileDownloads.Where(x=>attIds.Contains(x.AttachmentId)));   // v6.22
  if(m.ThreadId==null)   // v5.7: apagar a mensagem que abriu um tópico apaga as respostas dele
  {
   var replies=await db.Messages.Where(x=>x.ThreadId==id).ToListAsync();
   if(replies.Count>0)
   {
    var rids=replies.Select(x=>x.Id).ToList();
    foreach(var ra in await db.Attachments.Where(a=>a.Scope=="c"&&rids.Contains(a.MessageId)).ToListAsync()){files.Add(ra.StoredName);db.Attachments.Remove(ra);}
    db.MessageReactions.RemoveRange(db.MessageReactions.Where(x=>x.Scope=="c"&&rids.Contains(x.MessageId)));
    db.Messages.RemoveRange(replies);
   }
  }
  db.Messages.Remove(m);
  await db.SaveChangesAsync();
  foreach(var f in files){try{System.IO.File.Delete(Path.Combine(root,f));}catch{}R2Store.QueueDelete(f);}   // v7.57: e no R2; v5.6.1: o arquivo só sai do disco depois que o banco confirmou
  if(m.UserId!=Uid&&ch!=null)await audit.Add(ch.ServerId,Uid,"Excluiu mensagem",m.UserId,$"#{ch.Name}: {(m.Content.Length>80?m.Content[..80]+"…":m.Content)}");
  await hub.Clients.Group($"channel:{m.ChannelId}").SendAsync("MessageDeleted",m.ChannelId,id);
  if(wasPinned)await hub.Clients.Group($"channel:{m.ChannelId}").SendAsync("PinsChanged",m.ChannelId);
  if(m.ThreadId is long troot)await ThreadChanged(m.ChannelId,troot);   // v5.7: contador do tópico
  return NoContent();
 }

 [HttpPost("messages/{id:long}/reactions"),EnableRateLimiting("write")] public async Task<IActionResult> React(long id,ReactionRequest r)
 {
  var emoji=(r.Emoji??"").Trim();
  bool custom=System.Text.RegularExpressions.Regex.IsMatch(emoji,"^:[a-z0-9_]{2,32}:$");   // v5.7: emoji personalizado do servidor
  if(!custom&&!MessageExtras.ValidEmoji(emoji))return BadRequest("Emoji inválido.");
  var m=await db.Messages.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==id);if(m==null)return NotFound();
  if(!await perms.CanAccessChannel(m.ChannelId,Uid))return Forbid();
  if(await Discipline.WriteBlock(db,Uid,await ServerOf(m.ChannelId)) is string wbr)return StatusCode(403,wbr);   // v6.3: silenciado não reage
  if(custom)
  {
   var sid=await db.Channels.AsNoTracking().Where(c=>c.Id==m.ChannelId).Select(c=>c.ServerId).FirstOrDefaultAsync();
   var ename=emoji.Trim(':');
   if(!await db.ServerEmojis.AnyAsync(e=>e.ServerId==sid&&e.Name==ename))return BadRequest("Esse emoji não existe neste servidor.");
  }
  try
  {
   var list=await extras.Toggle("c",id,Uid,emoji);
   await hub.Clients.Group($"channel:{m.ChannelId}").SendAsync("ReactionsChanged",m.ChannelId,id,list);
   return Ok(list);
  }
  catch(InvalidOperationException ex){return BadRequest(ex.Message);}
 }

 // ── v3.2: não lidas por canal ──────────────────────────────
 // v6.60: quem pode ser mencionado com "@" neste canal (quem tem acesso a ele) — para a lista que aparece ao digitar "@"
 [HttpGet("channels/{channelId:int}/mentionable")] public async Task<IActionResult> Mentionable(int channelId)
 {
  if(!await perms.CanAccessChannel(channelId,Uid))return Forbid();
  var audience=await perms.ChannelAudience(channelId);
  var rows=await db.Users.AsNoTracking().Where(u=>audience.Contains(u.Id)).Select(u=>new{u.Id,u.Username,P=db.UserProfiles.Where(p=>p.UserId==u.Id).Select(p=>new{p.DisplayName,p.AvatarUrl}).FirstOrDefault()}).Take(1000).ToListAsync();
  return Ok(rows.Select(r=>new{userId=r.Id,username=r.Username,displayName=string.IsNullOrWhiteSpace(r.P?.DisplayName)?r.Username:r.P!.DisplayName,avatarUrl=r.P?.AvatarUrl??""}).OrderBy(r=>r.displayName,StringComparer.CurrentCultureIgnoreCase));
 }
 [HttpPost("channels/{channelId:int}/read")] public async Task<IActionResult> MarkRead(int channelId,ReadRequest r)
 {
  if(!await perms.CanAccessChannel(channelId,Uid))return Forbid();
  var rs=await db.ChannelReadStates.FirstOrDefaultAsync(x=>x.ChannelId==channelId&&x.UserId==Uid);
  if(rs==null){rs=new ChannelReadState{ChannelId=channelId,UserId=Uid};db.ChannelReadStates.Add(rs);}
  if(r.MessageId>rs.LastReadMessageId){rs.LastReadMessageId=r.MessageId;rs.UpdatedAt=DateTime.UtcNow;}
  await db.SaveChangesAsync();
  // v7.87: leu aqui → some o "não lida" e o aviso nos outros aparelhos da pessoa (outro PC, web, celular)
  try{await hub.Clients.User(Uid.ToString()).SendAsync("ReadSync","ch",(long)channelId,rs.LastReadMessageId);}catch{}
  push.ClearApp(Uid,$"ch-{channelId}");
  return Ok();
 }

 /// <summary>Canais de texto com mensagens novas (e quantas mencionam você), em todos os seus servidores.
 /// Canais nunca abertos começam como lidos para não marcar todo o histórico antigo.</summary>
 [HttpGet("unread")] public async Task<IActionResult> Unread()
 {
  // v5.6.1: poucas consultas no total (antes eram 2–3 por canal de cada servidor: abrir o app ficava lento com muitos canais)
  // v7.40: o nome não é mais preciso aqui (menções vêm da tabela MessageMentions)
  // v7.01: os canais de todos os servidores numa consulta só (antes: 1–2 consultas por servidor); "Gerenciar canais" só é
  // conferido no servidor que tem canal privado sem acesso direto
  var visible=new List<(int ServerId,int ChannelId)>();
  var memberships=await db.ServerMembers.AsNoTracking().Where(x=>x.UserId==Uid).Select(x=>new{x.ServerId,x.Role}).ToListAsync();
  var sids=memberships.Select(x=>x.ServerId).ToList();
  var chansQ=db.Channels.AsNoTracking().Where(c=>sids.Contains(c.ServerId)&&c.Type!="Voice")
   .Select(c=>new{c.Id,c.ServerId,Open=!c.IsPrivate||db.ChannelAccesses.Any(a=>a.ChannelId==c.Id&&a.UserId==Uid)});
  var allChans=sids.Count==0?EmptyOf(chansQ):await chansQ.ToListAsync();
  var byServer=allChans.GroupBy(c=>c.ServerId).ToDictionary(g=>g.Key,g=>g.OrderBy(c=>c.Id).ToList());
  foreach(var ms in memberships)
  {
   if(!byServer.TryGetValue(ms.ServerId,out var chans))continue;
   bool? elevated=null;
   foreach(var c in chans)
   {
    if(!c.Open){elevated??=ServerPermissionService.AtLeast(ms.Role,"Moderator")||await perms.Has(ms.ServerId,Uid,Perm.ManageChannels);if(elevated!=true)continue;}
    visible.Add((ms.ServerId,c.Id));
   }
  }
  var ids=visible.Select(v=>v.ChannelId).ToList();
  var now=DateTime.UtcNow;
  var latest=ids.Count==0?new Dictionary<int,long>():await db.Messages.AsNoTracking().Where(m=>ids.Contains(m.ChannelId)&&m.ThreadId==null&&(m.ExpiresAt==null||m.ExpiresAt>now)).GroupBy(m=>m.ChannelId).Select(g=>new{g.Key,Max=g.Max(m=>m.Id)}).ToDictionaryAsync(x=>x.Key,x=>x.Max);
  var states=ids.Count==0?new Dictionary<int,ChannelReadState>():await db.ChannelReadStates.AsNoTracking().Where(x=>x.UserId==Uid&&ids.Contains(x.ChannelId)).ToDictionaryAsync(x=>x.ChannelId);
  var result=new List<object>();var pending=new List<(int Sid,int Cid,long Last)>();
  bool added=false;
  foreach(var (sid,cid) in visible)
  {
   var top=latest.TryGetValue(cid,out var l)?l:0;
   if(!states.TryGetValue(cid,out var rs)){db.ChannelReadStates.Add(new ChannelReadState{ChannelId=cid,UserId=Uid,LastReadMessageId=top});added=true;continue;}   // canal nunca aberto começa como lido
   if(top<=rs.LastReadMessageId)continue;
   var last=rs.LastReadMessageId;
   pending.Add((sid,cid,last));
  }
  // v7.40: as menções de todos os canais com novidade numa consulta só, pela tabela de menções (antes: 1 consulta por canal lendo o texto)
  if(pending.Count>0)
  {
   var pcids=pending.Select(p=>p.Cid).ToList();var minLast=pending.Min(p=>p.Last);
   var marks=await db.MessageMentions.AsNoTracking().Where(x=>x.UserId==Uid&&pcids.Contains(x.ChannelId)&&x.MessageId>minLast&&db.Messages.Any(mm=>mm.Id==x.MessageId&&mm.UserId!=Uid&&(mm.ExpiresAt==null||mm.ExpiresAt>now)))
    .Select(x=>new{x.ChannelId,x.MessageId}).ToListAsync();
   // v7.74: quantas mensagens não lidas em cada canal (de outras pessoas; o app mostra o número no ícone do servidor) — uma consulta só
   var counts=await db.Messages.AsNoTracking().Where(m=>pcids.Contains(m.ChannelId)&&m.Id>minLast&&m.ThreadId==null&&m.UserId!=Uid&&(m.ExpiresAt==null||m.ExpiresAt>now)
     &&db.ChannelReadStates.Any(r=>r.UserId==Uid&&r.ChannelId==m.ChannelId&&m.Id>r.LastReadMessageId))
    .GroupBy(m=>m.ChannelId).Select(g=>new{g.Key,N=g.Count()}).ToDictionaryAsync(x=>x.Key,x=>x.N);
   foreach(var (sid,cid,last) in pending)result.Add(new{ServerId=sid,ChannelId=cid,Mentions=marks.Count(x=>x.ChannelId==cid&&x.MessageId>last),Count=counts.TryGetValue(cid,out var n)?Math.Min(n,999):1});
  }
  if(added)await db.SaveChangesAsync();
  return Ok(result);
 }
 // ── v5.7: tópicos (threads) ─────────────────────────────────
 /// <summary>Mensagem que pode abrir/ter um tópico: de canal, não é resposta de outro tópico nem aviso de fixação.</summary>
 async Task<Message?> ThreadRoot(long id){var r=await db.Messages.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==id);return r==null||r.ThreadId!=null||r.Type=="Pin"?null:r;}

 [HttpGet("messages/{id:long}/thread")] public async Task<IActionResult> Thread(long id,[FromQuery] long? before=null,[FromQuery] int take=100)
 {
  var root=await ThreadRoot(id);if(root==null)return NotFound("Tópico não encontrado.");
  if(!await perms.CanAccessChannel(root.ChannelId,Uid))return Forbid();
  take=Math.Clamp(take,1,100);
  var now=DateTime.UtcNow;
  var q=db.Messages.AsNoTracking().Where(m=>m.ThreadId==id&&(m.ExpiresAt==null||m.ExpiresAt>now));
  if(before is long b)q=q.Where(m=>m.Id<b);
  var rows=await q.OrderByDescending(m=>m.Id).Take(take).ToListAsync();
  rows.Reverse();
  var head=await Rich(new List<Message>{root});
  return Ok(new{Root=head[0],Messages=await Rich(rows),HasMore=rows.Count>=take});
 }

 [HttpPost("messages/{id:long}/thread"),EnableRateLimiting("write")] public async Task<IActionResult> SendThread(long id,SendMessageRequest r)
 {
  var root=await ThreadRoot(id);if(root==null)return NotFound("Tópico não encontrado.");
  if(!await perms.CanAccessChannel(root.ChannelId,Uid))return Forbid();
  if(string.IsNullOrWhiteSpace(r.Content))return BadRequest("Mensagem vazia.");
  if(r.Content.Length>SecurityPolicy.MaxMessageLength)return BadRequest($"A mensagem pode ter no máximo {SecurityPolicy.MaxMessageLength} caracteres.");
  var sid0=await ServerOf(root.ChannelId);if(await Discipline.WriteBlock(db,Uid,sid0) is string wb)return StatusCode(403,wb);var fr=await this.Filter().Check(r.Content,sid0);await this.Disc().FromFilter(fr,Uid,sid0);if(fr.Blocked)return BadRequest(fr.BlockMessage);   // v6.3
  if(AllToken.IsMatch(fr.Text)&&!await perms.Has(sid0??0,Uid,Perm.ManageMessages))return StatusCode(403,AllDenied);   // v7.75
  long? reply=r.ReplyToId is long rid&&await db.Messages.AnyAsync(x=>x.Id==rid&&(x.ThreadId==id||x.Id==id))?rid:null;
  var m=new Message{ChannelId=root.ChannelId,UserId=Uid,ThreadId=id,Type=MessageExtras.TextType(r.Type),Content=fr.Text,ReplyToId=reply,ExpiresAt=MessageExtras.ExpiryFrom(r.ExpiresInMinutes)};
  db.Messages.Add(m);await db.SaveChangesAsync();await this.Mod().AutoReport(fr,"message",m.Id,Uid);await this.Care().After(fr,"message",m.Id,Uid,sid0);
  var dto=await Dto(m,fresh:true);
  // apps v5.7+ mostram no tópico aberto; apps antigos ignoram (não aparece solto no canal)
  await hub.Clients.Group($"channel:{root.ChannelId}").SendAsync("ThreadMessageCreated",new{message=dto,attachment=(AttachmentDto?)null});
  await ThreadChanged(root.ChannelId,id);
  NotifyLater(root.ChannelId,m,root);   // v7.40
  return Ok(dto);
 }

 /// <summary>Avisa o canal que o tópico mudou (contador e última resposta embaixo da mensagem).</summary>
 async Task ThreadChanged(int channelId,long rootId)
 {
  var st=await ThreadStats(new[]{rootId});
  var info=st.TryGetValue(rootId,out var v)?v:(Count:0,Last:DateTime.UtcNow);
  await hub.Clients.Group($"channel:{channelId}").SendAsync("ThreadUpdated",channelId,rootId,info.Count,info.Last);
 }

 // ── v3.5: registro de auditoria ─────────────────────────────
 [HttpGet("servers/{serverId:int}/audit")] public async Task<IActionResult> Audit(int serverId,[FromQuery] long? before=null)
 {
  var p=await perms.PowerOf(serverId,Uid);
  if(p.BaseRank<2&&(p.Permissions&(Perm.ManageServer|Perm.KickMembers|Perm.BanMembers|Perm.ManageRoles))==0)return Forbid();
  var q=db.AuditEntries.AsNoTracking().Where(a=>a.ServerId==serverId);
  if(before is long b)q=q.Where(a=>a.Id<b);
  var rows=await q.OrderByDescending(a=>a.Id).Take(100).ToListAsync();
  var names=await extras.Names(rows.Select(r=>r.ActorUserId).Concat(rows.Where(r=>r.TargetUserId!=null).Select(r=>r.TargetUserId!.Value)));
  return Ok(rows.Select(r=>new{r.Id,r.Action,r.Detail,r.CreatedAt,r.ActorUserId,Actor=names.GetValueOrDefault(r.ActorUserId,"?"),r.TargetUserId,Target=r.TargetUserId is int t?names.GetValueOrDefault(t,"?"):null}));
 }

 // ── v3.3: mensagens fixadas ─────────────────────────────────
 const int MaxPins=50;

 [HttpPost("messages/{id:long}/pin")] public async Task<IActionResult> Pin(long id,PinRequest r)
 {
  var m=await db.Messages.FirstOrDefaultAsync(x=>x.Id==id);if(m==null)return NotFound();
  var ch=await db.Channels.AsNoTracking().FirstOrDefaultAsync(c=>c.Id==m.ChannelId);if(ch==null)return NotFound();
  if(!await perms.CanAccessChannel(ch.Id,Uid))return Forbid();
  if(!await perms.Has(ch.ServerId,Uid,Perm.ManageMessages))return StatusCode(403,"Você precisa da permissão Gerenciar mensagens para fixar.");
  if(m.Type=="Pin")return BadRequest("Esta mensagem não pode ser fixada.");
  if(r.Pinned==(m.PinnedAt!=null))return Ok(await Dto(m));
  if(r.Pinned&&await db.Messages.CountAsync(x=>x.ChannelId==ch.Id&&x.PinnedAt!=null)>=MaxPins)return BadRequest($"Este canal já tem {MaxPins} mensagens fixadas. Desafixe alguma antes.");
  m.PinnedAt=r.Pinned?DateTime.UtcNow:null;m.PinnedByUserId=r.Pinned?Uid:null;
  await db.SaveChangesAsync();
  await audit.Add(ch.ServerId,Uid,r.Pinned?"Fixou mensagem":"Desafixou mensagem",m.UserId,$"#{ch.Name}");
  var dto=await Dto(m);
  await hub.Clients.Group($"channel:{ch.Id}").SendAsync("MessageUpdated",dto);
  await hub.Clients.Group($"channel:{ch.Id}").SendAsync("PinsChanged",ch.Id);
  if(r.Pinned)
  {
   // aviso no canal como no Discord: "Fulano fixou uma mensagem neste canal."
   var sys=new Message{ChannelId=ch.Id,UserId=Uid,Type="Pin",Content=m.Id.ToString()};db.Messages.Add(sys);await db.SaveChangesAsync();
   await hub.Clients.Group($"channel:{ch.Id}").SendAsync("MessageCreated",await Dto(sys));
   await NotifyActivity(ch.Id,sys);
  }
  return Ok(dto);
 }

 [HttpGet("channels/{channelId:int}/pins")] public async Task<IActionResult> Pins(int channelId)
 {
  if(!await perms.CanAccessChannel(channelId,Uid))return Forbid();
  var nowP=DateTime.UtcNow;
  var rows=await db.Messages.Where(m=>m.ChannelId==channelId&&m.PinnedAt!=null&&(m.ExpiresAt==null||m.ExpiresAt>nowP)).OrderByDescending(m=>m.PinnedAt).Take(MaxPins).ToListAsync();
  return Ok(await Rich(rows));
 }

 // ── v3.3: busca de mensagens no servidor ────────────────────
 [HttpGet("servers/{serverId:int}/search")] public async Task<IActionResult> Search(int serverId,[FromQuery] string? q=null,[FromQuery] int? channelId=null,[FromQuery] int skip=0,[FromQuery] int take=25)
 {
  var role=await perms.Role(serverId,Uid);if(role==null)return Forbid();
  var elevated=ServerPermissionService.AtLeast(role,"Moderator");
  var chans=await db.Channels.AsNoTracking().Where(c=>c.ServerId==serverId&&c.Type!="Voice"&&(!c.IsPrivate||elevated||db.ChannelAccesses.Any(a=>a.ChannelId==c.Id&&a.UserId==Uid))).Select(c=>new{c.Id,c.Name}).ToListAsync();
  var sq=MessageExtras.ParseSearch(q);
  var ids=chans.Select(c=>c.Id).ToList();
  if(channelId is int only)ids=ids.Where(x=>x==only).ToList();
  if(sq.In!=null)ids=chans.Where(c=>ids.Contains(c.Id)&&c.Name.Equals(sq.In,StringComparison.OrdinalIgnoreCase)).Select(c=>c.Id).ToList();
  var nowS=DateTime.UtcNow;
  var query=db.Messages.AsNoTracking().Where(m=>ids.Contains(m.ChannelId)&&m.Type!="Pin"&&(m.ExpiresAt==null||m.ExpiresAt>nowS));   // v5.5
  if(sq.From!=null)
  {
   var f=sq.From.ToLower();
   var members=await db.ServerMembers.AsNoTracking().Where(x=>x.ServerId==serverId).Select(x=>x.UserId).ToListAsync();
   var fromIds=await db.Users.AsNoTracking().Where(u=>members.Contains(u.Id)&&u.Username.ToLower()==f).Select(u=>u.Id).ToListAsync();
   fromIds.AddRange(await db.UserProfiles.AsNoTracking().Where(p=>members.Contains(p.UserId)&&p.DisplayName.ToLower()==f).Select(p=>p.UserId).ToListAsync());
   query=query.Where(m=>fromIds.Contains(m.UserId));
  }
  foreach(var h in sq.Has)
  {
   switch(h.ToLowerInvariant())
   {
    case "file": case "arquivo": query=query.Where(m=>m.Type=="File"||m.Type=="Image"||m.Type=="Video"); break;
    case "image": case "imagem": query=query.Where(m=>m.Type=="Image"); break;
    case "video": query=query.Where(m=>m.Type=="Video"); break;
    case "link": query=query.Where(m=>m.Content.Contains("http://")||m.Content.Contains("https://")); break;
    case "pin": case "fixada": query=query.Where(m=>m.PinnedAt!=null); break;
   }
  }
  foreach(var t in sq.Terms){var pattern=MessageExtras.LikePattern(t);query=query.Where(m=>EF.Functions.Like(m.Content.ToLower(),pattern.ToLower(),"\\"));   /* v6.4 */}
  if(sq.Terms.Count==0&&sq.From==null&&sq.Has.Count==0&&sq.In==null)return Ok(new{Total=0,Messages=new List<object>()});
  var total=await query.CountAsync();
  var rows=await query.OrderByDescending(m=>m.Id).Skip(Math.Max(0,skip)).Take(Math.Clamp(take,1,50)).ToListAsync();
  return Ok(new{Total=total,Messages=await Rich(rows)});
 }
}
