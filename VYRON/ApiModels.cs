namespace Vyron;
// v3.6: estes tipos viram/vêm de JSON (API e SignalR) — o ofuscador não pode renomear nada neles.
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record AuthResponse(string Token,int UserId,string Username);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record GooglePendingInfo(string Email="",string Name="",string Username="");   // v7.78: cadastro com Google no app
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record ServerItem(int Id,string Name,string Role,string IconUrl="",int? AfkChannelId=null,int AfkTimeoutMinutes=10,bool VoiceAlerts=false,int FileRetentionDays=0,string AlertMode="open");   // v6.22: aviso de sala e prazo dos arquivos   // v5.2: sala Ausente
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record ChannelItem(int Id,int ServerId,string Name,string Type,bool IsPrivate=false,int? CategoryId=null,int Position=0);
// v2.8: o servidor envia o autor junto com a mensagem.
// v3.2: respostas, edição, reações e não lidas
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record ReactionItem(string Emoji,int Count,List<int> UserIds);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record ReplyItem(long Id,int UserId,string AuthorName,string Content);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record UnreadItem(int ServerId,int ChannelId,int Mentions);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record ChatMessage(long Id,int ChannelId,int UserId,string Type,string Content,DateTime CreatedAt,string Username="",string DisplayName="",string AvatarUrl="",
    long? ReplyToId=null,ReplyItem? Reply=null,DateTime? EditedAt=null,List<ReactionItem>? Reactions=null,DateTime? PinnedAt=null,DateTime? ExpiresAt=null,
    long? ThreadId=null,int ThreadCount=0,DateTime? ThreadLastAt=null,bool Bot=false,ItemDeco? Deco=null,System.Text.Json.JsonElement? Card=null,StickerItem? Sticker=null)   // v7.64: figurinha • v5.7: tópicos e bots (v7.04: itens; v7.31: cartão da loja)
{
    public string AuthorName => !string.IsNullOrWhiteSpace(DisplayName) ? DisplayName : !string.IsNullOrWhiteSpace(Username) ? Username : $"Usuário {UserId}";
}
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record VoiceSession(uint SdkAppId,uint RoomId,string UserId,string UserSig,int ChannelId,string ChannelName,string? PrivateMapKey=null);   // v6.1: PrivateMapKey = o que o Tencent deixa enviar (controle avançado de permissões)
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
/// <summary>v5.0: como entrar na sala agora — "livekit" (só áudio, servidor próprio) ou "trtc" (modo vídeo, Tencent).</summary>
public record VoiceConnectInfo(string Mode,int ChannelId,string ChannelName,string Identity,string? Url,string? Token,string? Vendor,VoiceSession? Trtc,bool Video=false,PlanInfo? Ent=null,bool OwnTencent=false,ViewerPass? Viewer=null)   // v5.10: Video = câmera e tela no servidor próprio; v6.0: Ent = o que o plano libera, OwnTencent = servidor com Tencent próprio
{
    public bool IsLiveKit => string.Equals(Mode,"livekit",StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(Url) && !string.IsNullOrEmpty(Token);
}
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
/// <summary>v7.92: passe escondido "….app" que só assiste (não publica nada; ?watch=1). Com a voz nativa, a página entra com ele.</summary>
public record ViewerPass(string Identity,string Token);

[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record AttachmentItem(long Id,long MessageId,string OriginalName,string StoredName,string ContentType,long Size,int DurationMs=0,string Waveform="",bool Once=false,bool Gone=false,List<int>? HeardBy=null,string DeleteMode="",List<int>? DownloadedBy=null);   // v6.21: áudio • v6.22: apagar depois de baixado
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record UploadResult(ChatMessage Message,AttachmentItem Attachment);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record TvListInfo(string Name="",string Url="");   // v6.23: lista pública do canal de TV
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record TvConfigInfo(bool HideAdult=true,List<TvListInfo>? Lists=null,bool CanManage=false,bool CanUse=false);   // v6.25: CanUse = permissão "Usar a TV"
/// <summary>v6.22: o que o dono ligou no servidor e como você quer o aviso de sala.</summary>
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record ServerAlertsInfo(bool Enabled=false,List<int>? ChannelIds=null,string Mode="open",int RetentionDays=0,List<int>? RetentionChoices=null,bool BlockExecutables=false);   // v7.25: executáveis bloqueados nos canais
/// <summary>v6.22: "alguém entrou numa sala de voz do servidor".</summary>
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record VoiceAlertEvent(int ServerId,string ServerName,string ServerIcon,int ChannelId,string ChannelName,int UserId,string UserName,string AvatarUrl,bool First,string Title,string Body);
/// <summary>v6.22: alguém baixou um arquivo "apagar depois de baixado" (Closing = vai sumir em 10 min).</summary>
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record FileDownloadedEvent(string Scope,long RoomId,long MessageId,long AttachmentId,int UserId,bool Closing);
/// <summary>v6.21: alguém ouviu um áudio temporário (Scope "c" canal / "d" DM; RoomId = canal ou conversa).</summary>
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record VoiceHeardEvent(string Scope,long RoomId,long MessageId,long AttachmentId,int UserId,bool Gone);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record StickerItem(string Key="",bool Animated=false,bool Sound=false,int SoundMs=0);   // v7.64: figurinha (imagem animada + som ao tocar)
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record ItemDeco(string? Frame=null,string? Name=null,string? Badge=null,string? Bubble=null,string? Pet=null,string? Entry=null);   // v7.04: itens equipados (Arsenal Abissal)
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record RichMessage(long Id,int ChannelId,int UserId,string Type,string Content,DateTime CreatedAt,AttachmentItem? Attachment,string Username="",string DisplayName="",string AvatarUrl="",
    long? ReplyToId=null,ReplyItem? Reply=null,DateTime? EditedAt=null,List<ReactionItem>? Reactions=null,DateTime? PinnedAt=null,DateTime? ExpiresAt=null,
    long? ThreadId=null,int ThreadCount=0,DateTime? ThreadLastAt=null,bool Bot=false,ItemDeco? Deco=null,System.Text.Json.JsonElement? Card=null,StickerItem? Sticker=null);   // v5.7 (v7.04: itens; v7.31: cartão; v7.68: figurinha — faltava aqui e o histórico dos canais mostrava "🏷️ Figurinha")
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record MemberItem(int UserId,string Username,string Role,string DisplayName="",string AvatarUrl="",string Status="Offline",List<int>? RoleIds=null,long Permissions=0,ItemDeco? Deco=null)   // v7.13: itens
{
    public string Name => string.IsNullOrWhiteSpace(DisplayName) ? Username : DisplayName;
}
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record InviteItem(string Code,DateTime? ExpiresAt,int MaxUses,int Uses,int? ChannelId=null);
// v2.9: convites para canal/sala
// v3.0: quem está em cada sala de voz
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record VoiceMemberItem(int ServerId,int ChannelId,int UserId,string Name,string AvatarUrl,bool Muted,bool Deafened,bool Video,bool Streaming,bool ServerMuted=false,bool ServerDeafened=false,bool Hot=false,bool Mobile=false,DateTime? JoinedAt=null,bool Dropping=false,DateTime? RoomSince=null);   // v6.41: Mobile = entrou pelo celular; v7.37: JoinedAt (ordem da lista) e Dropping (caiu, esperando voltar)
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record JoinInviteResult(int ServerId,int? ChannelId,string? ChannelType);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record InvitePreviewItem(string Code,int ServerId,string ServerName,int? ChannelId,string? ChannelName,string? ChannelType,int MemberCount,int OnlineCount,string Inviter,DateTime? ExpiresAt,bool AlreadyMember);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record UserProfileItem(int Id,string Username,string DisplayName,string Bio,string AvatarUrl,string Status);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record SocialUserItem(int Id,string Username,string DisplayName,string Status,string AvatarUrl="",
    // v6.78: busca e sugestões (vazio/0 nas outras listas)
    string Relationship="",long? RequestId=null,int MutualServers=0,int MutualFriends=0,bool CanRequest=true,string Reason="",string Match="");
public record PrivacyItem(string FriendRequests);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record FriendRequestItem(long Id,int UserId,string Username,DateTime CreatedAt,string DisplayName="",bool Incoming=true);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record DmItem(long Id,int OtherUserId,string Username,string LastMessage,DateTime? LastAt,int Unread,string DisplayName="",string AvatarUrl="",string Status="Offline")
{
    public string Name => string.IsNullOrWhiteSpace(DisplayName) ? Username : DisplayName;
}
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record DirectMessageItem(long Id,long ConversationId,int SenderUserId,string Type,string Content,DateTime CreatedAt,
    long? ReplyToId=null,ReplyItem? Reply=null,DateTime? EditedAt=null,List<ReactionItem>? Reactions=null,AttachmentItem? Attachment=null,DateTime? PinnedAt=null,DateTime? ExpiresAt=null,StickerItem? Sticker=null);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record DirectConversationItem(long Id,int User1Id,int User2Id,DateTime CreatedAt);
// v3.3: busca, notificações
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record SearchResult<T>(int Total,List<T> Messages);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record DirectNotificationItem(long ConversationId,long MessageId,int SenderUserId,string SenderName="",string Preview="");
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record MentionNotificationItem(int ServerId,string ServerName,int ChannelId,string ChannelName,long MessageId,int AuthorId,string AuthorName,string Preview,long? ThreadId=null);   // v5.7: menção dentro de um tópico
// v3.4: categorias, cargos personalizados e permissões
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record CategoryItem(int Id,int ServerId,string Name,int Position);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record RoleItem(int Id,int ServerId,string Name,string Color,int Position,bool Hoist,long Permissions,int Members=0);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record LayoutEntry(int Id,int? CategoryId,int Position);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record MediaUploadResult(string? AvatarUrl=null,string? IconUrl=null);
// v5.7: tópicos, emojis do servidor, webhooks e bots
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record ThreadPage(RichMessage Root,List<RichMessage> Messages,bool HasMore);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record ThreadMessageEvent(ChatMessage Message,AttachmentItem? Attachment);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record EmojiItem(int Id,string Name,string Url);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record WebhookItem(int Id,int ChannelId,string Name,DateTime CreatedAt,DateTime? LastUsedAt,string OutgoingUrl,string CommandPrefix,string OutgoingSecret);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record WebhookCreated(WebhookItem Hook,string? Url);
// v5.8: conta (e-mail e administrador do site)
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record AccountInfo(int UserId,string Username,string Email,bool IsAdmin,DateTime CreatedAt,bool EmailConfirmed=true,string? EmailIssue=null,string? EmailIssueLabel=null,bool EmailCanConfirm=false);   // v7.16: confirmação e conferência do e-mail
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record MessageResult(string? Message);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record EmailResult(string Email);

/// <summary>Mesmos valores do servidor (Services/ServerPermissionService.cs).</summary>
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
[Flags]
public enum Perm : long
{
    None = 0, ManageChannels = 1, ManageMessages = 2, KickMembers = 4, BanMembers = 8, ModerateVoice = 16, ManageRoles = 32, ManageServer = 64, UseTv = 128, All = 255
}
// v3.5
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record AuditItem(long Id,string Action,string Detail,DateTime CreatedAt,int ActorUserId,string Actor,int? TargetUserId,string? Target);
// v3.8: cartão de perfil (clique no nome) — Relationship: Self | Friend | Outgoing | Incoming | Blocked | None
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record MutualServerItem(int Id,string Name,string IconUrl="");
/// <summary>v7.13: itens que todo mundo vê no perfil (moldura, nome, mascote, banner, selos, vitrine, itens únicos).</summary>
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record UserCardItems(ItemDeco? Deco=null,string? Banner=null,List<string>? Showcase=null,List<string>? Badges=null,List<UniqueOwned>? Uniques=null);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record UniqueOwned(string ItemId,int Serial);
/// <summary>v7.15: cartão Steam do perfil (só o que a pessoa escolheu mostrar; campos nulos = escondido).</summary>
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record SteamCard(string? Persona,string? ProfileUrl,int Level,bool IsPublic,int GameCount,int? TotalHours,int? TwoWeeksHours,int? Achievements,List<SteamGame>? Games,SteamRare? Rare,SteamNow? NowPlaying);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record SteamGame(int AppId,string Name,int? Hours,bool Recent,int Got,int Total);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record SteamRare(string Name,string Game,int AppId,double Percent);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record SteamNow(string Name,int AppId);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record SteamAwardItem(int Place,string Server,string Month);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record UserCardItem(int Id,string Username,string DisplayName,string Bio,string AvatarUrl,string Status,DateTime MemberSince,string Relationship,long? RequestId=null,List<MutualServerItem>? MutualServers=null,UserCardItems? Items=null,SteamCard? Steam=null,List<SteamAwardItem>? SteamAwards=null)   // v7.13: itens no cartão; v7.15: Steam; v7.16: pódios
{
    public string Name => string.IsNullOrWhiteSpace(DisplayName) ? Username : DisplayName;
}

/// <summary>v6.0: o que o plano da pessoa libera (vem do servidor; ele confere de novo).</summary>
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record PlanInfo(string Plan="premium",bool Camera=true,bool Screen=true,string MaxQuality="1080p30",bool WatchHQ=true,int MaxUploadMB=0,bool CanUseVyronTencent=true,bool Premium=true,DateTime? PremiumUntil=null,bool PlansOn=false,bool Themes=true,bool HideIp=true,int NativeMax=1440);   // v6.58: NativeMax = limite da tela nativa no "até o máximo"   // v6.1: Themes = visual personalizado
// v6.18: fale com o VYRON (conversa particular com a equipe)
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record FeedbackMsg(long Id,bool FromStaff,string Kind,string KindLabel,string Text,DateTime CreatedAt,string? StaffName=null);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record FeedbackThreadInfo(bool Enabled,string? Name,string? Intro,string? Status,List<FeedbackMsg> Messages);
[System.Reflection.Obfuscation(Exclude = true, ApplyToMembers = true)]
public record FeedbackEvent(int Unread,bool FromStaff);
