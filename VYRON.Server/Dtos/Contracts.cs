namespace Vyron.Server.Dtos;
public record AuthRequest(string Username,string Password,bool Remember=false,string? Email=null,bool AcceptTerms=false,string? BirthDate=null,string? Pow=null,string? Website=null);   /* v6.98: Pow = desafio anti-robô resolvido; Website = campo-isca (pessoas não veem; robô preenche) */   /* v6.2: BirthDate = data de nascimento (aaaa-mm-dd) no cadastro */ public record DeleteAccountRequest(string Password,string Confirm); public record ReportRequest(string Scope,long? MessageId,int? UserId,string Reason,string? Note); public record ResolveReportRequest(string Action,string? Note,int Minutes=0); public record SanctionRequest(int Minutes,string? Reason); public record ServerModRequest(bool AutoPunish,List<Vyron.Server.Services.LadderStep>? Ladder); public record FilterRuleRequest(string Term,string Match="word",string Action="hide",string Category="ofensa"); public record FilterTestRequest(string Text); public record ConcernRequest(int UserId);   /* v6.3: moderação (ConcernRequest = passo 4, "estou preocupado") */ public record AdminUnlockRequest(string Password,string? Code=null); public record TotpCodeRequest(string Code);   /* v5.9: aceite dos Termos de uso */   /* v5.8: e-mail no cadastro */ public record EmailChangeRequest(string Email,string Password);   /* v4.0: Remember = "manter conectado" (token de 30 dias, renovado ao abrir o app) */ public record AuthResponse(string Token,int UserId,string Username);
public record CreateServerRequest(string Name); public record CreateChannelRequest(string Name,string Type="Text",bool IsPrivate=false,int? CategoryId=null); public record SendMessageRequest(string Content,string Type="Text",long? ReplyToId=null,int ExpiresInMinutes=0,string? Sticker=null);   /* v7.64: Sticker = chave de uma figurinha da coleção */
public record CreateInviteRequest(int ExpiresInHours=24,int MaxUses=0,int? ChannelId=null); public record JoinInviteRequest(string Code); public record ChangeRoleRequest(string Role); public record BanRequest(string Reason=""); public record ChannelAccessRequest(int UserId,bool Allowed=true);

public record UpdateProfileRequest(string DisplayName,string Bio,string AvatarUrl,string Status="Online");
public record FriendRequestDto(int UserId); public record FriendActionRequest(string Action); public record DirectMessageRequest(string Content,string Type="Text",long? ReplyToId=null,int ExpiresInMinutes=0,string? Sticker=null);
// v3.2
public record EditMessageRequest(string Content); public record ReactionRequest(string Emoji); public record ReadRequest(long MessageId);
public record ReactionDto(string Emoji,int Count,List<int> UserIds);
public record ReplyDto(long Id,int UserId,string AuthorName,string Content);
public record DirectMessageDto(long Id,long ConversationId,int SenderUserId,string Type,string Content,DateTime CreatedAt,long? ReplyToId,ReplyDto? Reply,DateTime? EditedAt,List<ReactionDto> Reactions,AttachmentDto? Attachment=null,DateTime? PinnedAt=null,DateTime? ExpiresAt=null,Vyron.Server.Controllers.StickerDto? Sticker=null); public record BlockRequestDto(int UserId);
// v3.3: anexos em DMs, mensagens fixadas e busca
public record AttachmentDto(long Id,long MessageId,string OriginalName,string StoredName,string ContentType,long Size,int DurationMs=0,string Waveform="",bool Once=false,bool Gone=false,List<int>? HeardBy=null,string DeleteMode="",List<int>? DownloadedBy=null);   // v6.22: apagar depois de baixado (quem já baixou)   // v6.21: áudio (HeardBy = quem já ouviu o temporário)
public record PinRequest(bool Pinned=true);
// v3.4: servidor, categorias, ordem dos canais e cargos personalizados
public record UpdateServerRequest(string Name);
public record AfkSettingsRequest(int? ChannelId, int TimeoutMinutes);   // v5.2
public record UpdateChannelRequest(string Name);
public record CategoryRequest(string Name);
public record LayoutItem(int Id,int? CategoryId,int Position);
public record LayoutRequest(List<LayoutItem> Categories,List<LayoutItem> Channels);
public record RoleRequest(string Name,string Color="",bool Hoist=false,long Permissions=0);
public record RoleOrderRequest(List<int> RoleIds);
public record MemberRolesRequest(List<int> RoleIds);
// v3.5: segurança da conta
public record ChangePasswordRequest(string CurrentPassword,string NewPassword);
public record PasswordConfirmRequest(string Password);
