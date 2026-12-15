using Microsoft.EntityFrameworkCore;
namespace Vyron.Server.Data;
public static class SchemaUpgrade
{
 public static async Task ApplyAsync(AppDbContext db)
 {
  // Upgrade aditivo para bancos v2.3.x criados com EnsureCreated. Não apaga dados existentes.
  var sql=new[]{
   "CREATE TABLE IF NOT EXISTS ServerBans (Id INTEGER NOT NULL CONSTRAINT PK_ServerBans PRIMARY KEY AUTOINCREMENT, ServerId INTEGER NOT NULL, UserId INTEGER NOT NULL, BannedByUserId INTEGER NOT NULL, Reason TEXT NOT NULL DEFAULT '', CreatedAt TEXT NOT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_ServerBans_ServerId_UserId ON ServerBans (ServerId, UserId)",
   "CREATE TABLE IF NOT EXISTS ServerInvites (Id INTEGER NOT NULL CONSTRAINT PK_ServerInvites PRIMARY KEY AUTOINCREMENT, ServerId INTEGER NOT NULL, Code TEXT NOT NULL, CreatedByUserId INTEGER NOT NULL, CreatedAt TEXT NOT NULL, ExpiresAt TEXT NULL, MaxUses INTEGER NOT NULL DEFAULT 0, Uses INTEGER NOT NULL DEFAULT 0, Revoked INTEGER NOT NULL DEFAULT 0)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_ServerInvites_Code ON ServerInvites (Code)",
   "CREATE TABLE IF NOT EXISTS ChannelAccesses (Id INTEGER NOT NULL CONSTRAINT PK_ChannelAccesses PRIMARY KEY AUTOINCREMENT, ChannelId INTEGER NOT NULL, UserId INTEGER NOT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_ChannelAccesses_ChannelId_UserId ON ChannelAccesses (ChannelId, UserId)",
   "CREATE TABLE IF NOT EXISTS UserProfiles (Id INTEGER NOT NULL CONSTRAINT PK_UserProfiles PRIMARY KEY AUTOINCREMENT, UserId INTEGER NOT NULL, DisplayName TEXT NOT NULL DEFAULT '', Bio TEXT NOT NULL DEFAULT '', AvatarUrl TEXT NOT NULL DEFAULT '', Status TEXT NOT NULL DEFAULT 'Online', UpdatedAt TEXT NOT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_UserProfiles_UserId ON UserProfiles (UserId)",
   "CREATE TABLE IF NOT EXISTS Friendships (Id INTEGER NOT NULL CONSTRAINT PK_Friendships PRIMARY KEY AUTOINCREMENT, RequesterUserId INTEGER NOT NULL, AddresseeUserId INTEGER NOT NULL, Status TEXT NOT NULL DEFAULT 'Pending', CreatedAt TEXT NOT NULL, UpdatedAt TEXT NOT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_Friendships_RequesterUserId_AddresseeUserId ON Friendships (RequesterUserId, AddresseeUserId)",
   "CREATE TABLE IF NOT EXISTS UserBlocks (Id INTEGER NOT NULL CONSTRAINT PK_UserBlocks PRIMARY KEY AUTOINCREMENT, BlockerUserId INTEGER NOT NULL, BlockedUserId INTEGER NOT NULL, CreatedAt TEXT NOT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_UserBlocks_BlockerUserId_BlockedUserId ON UserBlocks (BlockerUserId, BlockedUserId)",
   "CREATE TABLE IF NOT EXISTS DirectConversations (Id INTEGER NOT NULL CONSTRAINT PK_DirectConversations PRIMARY KEY AUTOINCREMENT, User1Id INTEGER NOT NULL, User2Id INTEGER NOT NULL, CreatedAt TEXT NOT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_DirectConversations_User1Id_User2Id ON DirectConversations (User1Id, User2Id)",
   "CREATE TABLE IF NOT EXISTS DirectMessages (Id INTEGER NOT NULL CONSTRAINT PK_DirectMessages PRIMARY KEY AUTOINCREMENT, ConversationId INTEGER NOT NULL, SenderUserId INTEGER NOT NULL, Type TEXT NOT NULL DEFAULT 'Text', Content TEXT NOT NULL DEFAULT '', CreatedAt TEXT NOT NULL)",
   "CREATE INDEX IF NOT EXISTS IX_DirectMessages_ConversationId_Id ON DirectMessages (ConversationId, Id)",
   "CREATE TABLE IF NOT EXISTS DirectReadStates (Id INTEGER NOT NULL CONSTRAINT PK_DirectReadStates PRIMARY KEY AUTOINCREMENT, ConversationId INTEGER NOT NULL, UserId INTEGER NOT NULL, LastReadMessageId INTEGER NOT NULL DEFAULT 0, UpdatedAt TEXT NOT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_DirectReadStates_ConversationId_UserId ON DirectReadStates (ConversationId, UserId)"
  };
  foreach(var x in sql)await db.Database.ExecuteSqlRawAsync(x);
  try{await db.Database.ExecuteSqlRawAsync("ALTER TABLE Channels ADD COLUMN IsPrivate INTEGER NOT NULL DEFAULT 0");}catch{ /* coluna já existe */ }
  // v2.9: convites para um canal ou sala de voz específicos
  try{await db.Database.ExecuteSqlRawAsync("ALTER TABLE ServerInvites ADD COLUMN ChannelId INTEGER NULL");}catch{ /* coluna já existe */ }
  // v3.2: respostas, edição, reações e não lidas por canal
  foreach(var alter in new[]{
   "ALTER TABLE Messages ADD COLUMN ReplyToId INTEGER NULL","ALTER TABLE Messages ADD COLUMN EditedAt TEXT NULL",
   "ALTER TABLE DirectMessages ADD COLUMN ReplyToId INTEGER NULL","ALTER TABLE DirectMessages ADD COLUMN EditedAt TEXT NULL"})
  { try{await db.Database.ExecuteSqlRawAsync(alter);}catch{ /* coluna já existe */ } }
  foreach(var create in new[]{
   "CREATE TABLE IF NOT EXISTS MessageReactions (Id INTEGER NOT NULL CONSTRAINT PK_MessageReactions PRIMARY KEY AUTOINCREMENT, Scope TEXT NOT NULL DEFAULT 'c', MessageId INTEGER NOT NULL, UserId INTEGER NOT NULL, Emoji TEXT NOT NULL DEFAULT '', CreatedAt TEXT NOT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_MessageReactions_Scope_MessageId_UserId_Emoji ON MessageReactions (Scope, MessageId, UserId, Emoji)",
   "CREATE TABLE IF NOT EXISTS ChannelReadStates (Id INTEGER NOT NULL CONSTRAINT PK_ChannelReadStates PRIMARY KEY AUTOINCREMENT, ChannelId INTEGER NOT NULL, UserId INTEGER NOT NULL, LastReadMessageId INTEGER NOT NULL DEFAULT 0, UpdatedAt TEXT NOT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_ChannelReadStates_ChannelId_UserId ON ChannelReadStates (ChannelId, UserId)"})
   await db.Database.ExecuteSqlRawAsync(create);
  // v3.3: anexos em DMs (Scope) e mensagens fixadas
  foreach(var alter in new[]{
   "ALTER TABLE Attachments ADD COLUMN Scope TEXT NOT NULL DEFAULT 'c'",
   "ALTER TABLE Messages ADD COLUMN PinnedAt TEXT NULL","ALTER TABLE Messages ADD COLUMN PinnedByUserId INTEGER NULL",
   "ALTER TABLE DirectMessages ADD COLUMN PinnedAt TEXT NULL"})
  { try{await db.Database.ExecuteSqlRawAsync(alter);}catch{ /* coluna já existe */ } }
  await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS IX_Attachments_Scope_MessageId ON Attachments (Scope, MessageId)");
  await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS IX_Messages_ChannelId_Id ON Messages (ChannelId, Id)");

  // v3.4: ícone do servidor, categorias/ordem dos canais e cargos personalizados
  try{await db.Database.ExecuteSqlRawAsync("ALTER TABLE Servers ADD COLUMN IconUrl TEXT NOT NULL DEFAULT ''");}catch{ }
  try{await db.Database.ExecuteSqlRawAsync("ALTER TABLE Channels ADD COLUMN Position INTEGER NOT NULL DEFAULT 0");}catch{ }
  bool firstCategoryUpgrade=false;
  try{await db.Database.ExecuteSqlRawAsync("ALTER TABLE Channels ADD COLUMN CategoryId INTEGER NULL");firstCategoryUpgrade=true;}catch{ /* já existe */ }
  foreach(var create in new[]{
   "CREATE TABLE IF NOT EXISTS ChannelCategories (Id INTEGER NOT NULL CONSTRAINT PK_ChannelCategories PRIMARY KEY AUTOINCREMENT, ServerId INTEGER NOT NULL, Name TEXT NOT NULL DEFAULT '', Position INTEGER NOT NULL DEFAULT 0)",
   "CREATE INDEX IF NOT EXISTS IX_ChannelCategories_ServerId ON ChannelCategories (ServerId)",
   "CREATE TABLE IF NOT EXISTS ServerRoles (Id INTEGER NOT NULL CONSTRAINT PK_ServerRoles PRIMARY KEY AUTOINCREMENT, ServerId INTEGER NOT NULL, Name TEXT NOT NULL DEFAULT '', Color TEXT NOT NULL DEFAULT '', Position INTEGER NOT NULL DEFAULT 0, Hoist INTEGER NOT NULL DEFAULT 0, Permissions INTEGER NOT NULL DEFAULT 0, CreatedAt TEXT NOT NULL)",
   "CREATE INDEX IF NOT EXISTS IX_ServerRoles_ServerId ON ServerRoles (ServerId)",
   "CREATE TABLE IF NOT EXISTS MemberRoles (Id INTEGER NOT NULL CONSTRAINT PK_MemberRoles PRIMARY KEY AUTOINCREMENT, ServerId INTEGER NOT NULL, UserId INTEGER NOT NULL, RoleId INTEGER NOT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_MemberRoles_ServerId_UserId_RoleId ON MemberRoles (ServerId, UserId, RoleId)"})
   await db.Database.ExecuteSqlRawAsync(create);
  // na primeira atualização, cada servidor ganha as categorias "Canais de texto" e "Canais de voz" (o visual de antes)
  if(firstCategoryUpgrade)
  {
   foreach(var sid in await db.Servers.Select(s=>s.Id).ToListAsync())
   {
    if(await db.ChannelCategories.AnyAsync(c=>c.ServerId==sid))continue;
    var text=new Models.ChannelCategory{ServerId=sid,Name="Canais de texto",Position=0};
    var voice=new Models.ChannelCategory{ServerId=sid,Name="Canais de voz",Position=1};
    db.ChannelCategories.AddRange(text,voice);await db.SaveChangesAsync();
    int t=0,v=0;
    foreach(var c in await db.Channels.Where(c=>c.ServerId==sid).OrderBy(c=>c.Id).ToListAsync())
    {
     bool isVoice=string.Equals(c.Type,"Voice",StringComparison.OrdinalIgnoreCase);
     c.CategoryId=isVoice?voice.Id:text.Id;c.Position=isVoice?v++:t++;
    }
    await db.SaveChangesAsync();
   }
  }
  // v3.5: segurança das contas e registro de auditoria
  foreach(var alter in new[]{
   "ALTER TABLE Users ADD COLUMN TokenVersion INTEGER NOT NULL DEFAULT 0","ALTER TABLE Users ADD COLUMN FailedLogins INTEGER NOT NULL DEFAULT 0",
   "ALTER TABLE Users ADD COLUMN LockoutUntil TEXT NULL","ALTER TABLE Users ADD COLUMN PasswordChangedAt TEXT NULL",
   "ALTER TABLE Users ADD COLUMN LastLoginAt TEXT NULL","ALTER TABLE Users ADD COLUMN Disabled INTEGER NOT NULL DEFAULT 0"})
  { try{await db.Database.ExecuteSqlRawAsync(alter);}catch{ /* coluna já existe */ } }
  await db.Database.ExecuteSqlRawAsync("CREATE TABLE IF NOT EXISTS AuditEntries (Id INTEGER NOT NULL CONSTRAINT PK_AuditEntries PRIMARY KEY AUTOINCREMENT, ServerId INTEGER NOT NULL, ActorUserId INTEGER NOT NULL, Action TEXT NOT NULL DEFAULT '', TargetUserId INTEGER NULL, Detail TEXT NOT NULL DEFAULT '', CreatedAt TEXT NOT NULL)");
  await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS IX_AuditEntries_ServerId_Id ON AuditEntries (ServerId, Id)");
  // v5.2: sala "Ausente" (AFK). Na primeira vez, cria a sala nos servidores que já existem.
  bool afkNew=false;
  try{await db.Database.ExecuteSqlRawAsync("ALTER TABLE Servers ADD COLUMN AfkChannelId INTEGER NULL");afkNew=true;}catch{ /* coluna já existe */ }
  try{await db.Database.ExecuteSqlRawAsync("ALTER TABLE Servers ADD COLUMN AfkTimeoutMinutes INTEGER NOT NULL DEFAULT 10");}catch{ /* coluna já existe */ }
  if(afkNew)
  {
   foreach(var srv in await db.Servers.ToListAsync())
   {
    var voiceCat=await db.Channels.Where(c=>c.ServerId==srv.Id&&c.Type=="Voice"&&c.CategoryId!=null).Select(c=>c.CategoryId).FirstOrDefaultAsync();
    var pos=(await db.Channels.Where(c=>c.ServerId==srv.Id&&c.CategoryId==voiceCat).MaxAsync(c=>(int?)c.Position)??-1)+1;
    var afk=new Models.Channel{ServerId=srv.Id,Name="Ausente",Type="Voice",CategoryId=voiceCat,Position=pos};
    db.Channels.Add(afk);await db.SaveChangesAsync();
    srv.AfkChannelId=afk.Id;
   }
   await db.SaveChangesAsync();
  }
  // v5.5: mensagens temporárias
  foreach(var alter in new[]{"ALTER TABLE Messages ADD COLUMN ExpiresAt TEXT NULL","ALTER TABLE DirectMessages ADD COLUMN ExpiresAt TEXT NULL"})
  { try{await db.Database.ExecuteSqlRawAsync(alter);}catch{ /* coluna já existe */ } }
  await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS IX_Messages_ExpiresAt ON Messages (ExpiresAt) WHERE ExpiresAt IS NOT NULL");
  await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS IX_DirectMessages_ExpiresAt ON DirectMessages (ExpiresAt) WHERE ExpiresAt IS NOT NULL");
  // v5.6: relatórios de erro (app, páginas e servidor)
  await db.Database.ExecuteSqlRawAsync("CREATE TABLE IF NOT EXISTS ErrorReports (Id INTEGER NOT NULL CONSTRAINT PK_ErrorReports PRIMARY KEY AUTOINCREMENT, CreatedAt TEXT NOT NULL, LastAt TEXT NOT NULL, Count INTEGER NOT NULL DEFAULT 1, Source TEXT NOT NULL DEFAULT 'app', Kind TEXT NOT NULL DEFAULT '', Area TEXT NOT NULL DEFAULT '', Message TEXT NOT NULL DEFAULT '', Stack TEXT NOT NULL DEFAULT '', Context TEXT NOT NULL DEFAULT '', Crumbs TEXT NOT NULL DEFAULT '', AppVersion TEXT NOT NULL DEFAULT '', Os TEXT NOT NULL DEFAULT '', UserId INTEGER NULL, Session TEXT NOT NULL DEFAULT '', Fingerprint TEXT NOT NULL DEFAULT '', Users INTEGER NOT NULL DEFAULT 1)");
  await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS IX_ErrorReports_Fingerprint_LastAt ON ErrorReports (Fingerprint, LastAt)");
  await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS IX_ErrorReports_LastAt ON ErrorReports (LastAt)");
  // v5.7: tópicos, emojis personalizados, webhooks e bots
  foreach(var alter in new[]{"ALTER TABLE Messages ADD COLUMN ThreadId INTEGER NULL","ALTER TABLE Messages ADD COLUMN WebhookId INTEGER NULL","ALTER TABLE Messages ADD COLUMN BotName TEXT NULL"})
  { try{await db.Database.ExecuteSqlRawAsync(alter);}catch{ /* coluna já existe */ } }
  foreach(var create in new[]{
   "CREATE INDEX IF NOT EXISTS IX_Messages_ThreadId ON Messages (ThreadId) WHERE ThreadId IS NOT NULL",
   "CREATE TABLE IF NOT EXISTS ServerEmojis (Id INTEGER NOT NULL CONSTRAINT PK_ServerEmojis PRIMARY KEY AUTOINCREMENT, ServerId INTEGER NOT NULL, Name TEXT NOT NULL DEFAULT '', Url TEXT NOT NULL DEFAULT '', CreatedByUserId INTEGER NOT NULL DEFAULT 0, CreatedAt TEXT NOT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_ServerEmojis_ServerId_Name ON ServerEmojis (ServerId, Name)",
   "CREATE TABLE IF NOT EXISTS Webhooks (Id INTEGER NOT NULL CONSTRAINT PK_Webhooks PRIMARY KEY AUTOINCREMENT, ServerId INTEGER NOT NULL, ChannelId INTEGER NOT NULL, Name TEXT NOT NULL DEFAULT '', TokenHash TEXT NOT NULL DEFAULT '', CreatedByUserId INTEGER NOT NULL DEFAULT 0, CreatedAt TEXT NOT NULL, LastUsedAt TEXT NULL, OutgoingUrl TEXT NOT NULL DEFAULT '', CommandPrefix TEXT NOT NULL DEFAULT '!', OutgoingSecret TEXT NOT NULL DEFAULT '')",
   "CREATE INDEX IF NOT EXISTS IX_Webhooks_ChannelId ON Webhooks (ChannelId)"})
   await db.Database.ExecuteSqlRawAsync(create);
  // nomes de usuário sem diferenciar maiúsculas (evita "Ana" e "ana" como pessoas diferentes daqui pra frente)
  await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS IX_Users_Username_Lower ON Users (lower(Username))");
  // v5.8: e-mail e administrador do site
  foreach(var alter in new[]{"ALTER TABLE Users ADD COLUMN Email TEXT NULL","ALTER TABLE Users ADD COLUMN SiteAdmin INTEGER NOT NULL DEFAULT 0",
   "ALTER TABLE Users ADD COLUMN TermsAcceptedAt TEXT NULL","ALTER TABLE Users ADD COLUMN TermsVersion TEXT NULL",
   "ALTER TABLE Users ADD COLUMN StaffRoles TEXT NOT NULL DEFAULT ''","ALTER TABLE Users ADD COLUMN HideIp INTEGER NOT NULL DEFAULT 0"})   // v6.3: funções da equipe e ocultar IP   // v5.9: aceite dos termos
   try{await db.Database.ExecuteSqlRawAsync(alter);}catch{ /* coluna já existe */ }
  await db.Database.ExecuteSqlRawAsync("CREATE UNIQUE INDEX IF NOT EXISTS IX_Users_Email ON Users (Email) WHERE Email IS NOT NULL");
  // v6.0: planos (Premium, servidor com Tencent próprio), pagamentos e minutos do Tencent
  foreach(var alter in new[]{"ALTER TABLE Users ADD COLUMN PremiumUntil TEXT NULL","ALTER TABLE Users ADD COLUMN PremiumPlan TEXT NULL",
   "ALTER TABLE Servers ADD COLUMN TencentEnabled INTEGER NOT NULL DEFAULT 0","ALTER TABLE Servers ADD COLUMN TencentAppId INTEGER NULL",
   "ALTER TABLE Servers ADD COLUMN TencentKeyEnc TEXT NULL","ALTER TABLE Servers ADD COLUMN TencentUpdatedAt TEXT NULL",
   "ALTER TABLE Servers ADD COLUMN TencentStrict INTEGER NOT NULL DEFAULT 0","ALTER TABLE Users ADD COLUMN ThemeJson TEXT NULL",   // v6.1: permissões no TRTC e visual Premium
   "ALTER TABLE Users ADD COLUMN BirthDate TEXT NULL","ALTER TABLE Users ADD COLUMN TotpSecretEnc TEXT NULL","ALTER TABLE Users ADD COLUMN TotpEnabled INTEGER NOT NULL DEFAULT 0",
   "ALTER TABLE Users ADD COLUMN FailedAdminUnlocks INTEGER NOT NULL DEFAULT 0","ALTER TABLE Users ADD COLUMN AdminLockoutUntil TEXT NULL"})   // v6.2: segurança e LGPD
   try{await db.Database.ExecuteSqlRawAsync(alter);}catch{ /* coluna já existe */ }
  foreach(var create in new[]{
   "CREATE TABLE IF NOT EXISTS Payments (Id INTEGER NOT NULL CONSTRAINT PK_Payments PRIMARY KEY AUTOINCREMENT, UserId INTEGER NOT NULL, Plan TEXT NOT NULL DEFAULT 'monthly', Amount TEXT NOT NULL DEFAULT '0', Days INTEGER NOT NULL DEFAULT 0, Status TEXT NOT NULL DEFAULT 'pending', ExternalRef TEXT NOT NULL DEFAULT '', PreferenceId TEXT NULL, ProviderPaymentId TEXT NULL, Method TEXT NULL, CreatedAt TEXT NOT NULL, ApprovedAt TEXT NULL, UpdatedAt TEXT NULL, GrantedByAdmin INTEGER NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_Payments_ExternalRef ON Payments (ExternalRef)",
   "CREATE INDEX IF NOT EXISTS IX_Payments_UserId ON Payments (UserId)",
   "CREATE TABLE IF NOT EXISTS TrtcUsageDays (Id INTEGER NOT NULL CONSTRAINT PK_TrtcUsageDays PRIMARY KEY AUTOINCREMENT, Day TEXT NOT NULL DEFAULT '', Scope TEXT NOT NULL DEFAULT 'vyron', AudioMinutes REAL NOT NULL DEFAULT 0, VideoMinutes REAL NOT NULL DEFAULT 0)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_TrtcUsageDays_Day_Scope ON TrtcUsageDays (Day, Scope)",
   // v6.2: sessões de login e registro do painel admin
   "CREATE TABLE IF NOT EXISTS UserSessions (Id TEXT NOT NULL CONSTRAINT PK_UserSessions PRIMARY KEY, UserId INTEGER NOT NULL, CreatedAt TEXT NOT NULL, LastSeenAt TEXT NOT NULL, ExpiresAt TEXT NOT NULL, RevokedAt TEXT NULL, Client TEXT NOT NULL DEFAULT '', Device TEXT NOT NULL DEFAULT '', IpPrefix TEXT NOT NULL DEFAULT '', AdminUntil TEXT NULL)",
   "CREATE INDEX IF NOT EXISTS IX_UserSessions_UserId ON UserSessions (UserId)",
   "CREATE TABLE IF NOT EXISTS AdminAudit (Id INTEGER NOT NULL CONSTRAINT PK_AdminAudit PRIMARY KEY AUTOINCREMENT, At TEXT NOT NULL, AdminUserId INTEGER NOT NULL, Action TEXT NOT NULL DEFAULT '', Detail TEXT NOT NULL DEFAULT '', IpPrefix TEXT NOT NULL DEFAULT '')",
   "CREATE INDEX IF NOT EXISTS IX_AdminAudit_At ON AdminAudit (At)",
   "CREATE TABLE IF NOT EXISTS AccessLog (Id INTEGER NOT NULL CONSTRAINT PK_AccessLog PRIMARY KEY AUTOINCREMENT, UserId INTEGER NOT NULL, At TEXT NOT NULL, Ip TEXT NOT NULL DEFAULT '', Port INTEGER NOT NULL DEFAULT 0, Event TEXT NOT NULL DEFAULT 'login')",
   "CREATE INDEX IF NOT EXISTS IX_AccessLog_At ON AccessLog (At)",
   // v6.3: moderação — denúncias e filtro de palavras (global e por servidor)
   "CREATE TABLE IF NOT EXISTS Reports (Id INTEGER NOT NULL CONSTRAINT PK_Reports PRIMARY KEY AUTOINCREMENT, CreatedAt TEXT NOT NULL, ReporterUserId INTEGER NOT NULL, TargetUserId INTEGER NOT NULL, Scope TEXT NOT NULL DEFAULT 'message', ServerId INTEGER NULL, ChannelId INTEGER NULL, MessageId INTEGER NULL, ConversationId INTEGER NULL, Reason TEXT NOT NULL DEFAULT 'outro', Note TEXT NOT NULL DEFAULT '', Evidence TEXT NOT NULL DEFAULT '', Level TEXT NOT NULL DEFAULT 'server', Status TEXT NOT NULL DEFAULT 'open', HandledByUserId INTEGER NULL, HandledAt TEXT NULL, Action TEXT NOT NULL DEFAULT '', Resolution TEXT NOT NULL DEFAULT '')",
   "CREATE INDEX IF NOT EXISTS IX_Reports_Level_Status ON Reports (Level, Status)",
   "CREATE INDEX IF NOT EXISTS IX_Reports_ServerId_Status ON Reports (ServerId, Status)",
   "CREATE TABLE IF NOT EXISTS FilterRules (Id INTEGER NOT NULL CONSTRAINT PK_FilterRules PRIMARY KEY AUTOINCREMENT, ServerId INTEGER NULL, Term TEXT NOT NULL DEFAULT '', Match TEXT NOT NULL DEFAULT 'word', Action TEXT NOT NULL DEFAULT 'hide', Category TEXT NOT NULL DEFAULT 'ofensa', CreatedByUserId INTEGER NOT NULL DEFAULT 0, CreatedAt TEXT NOT NULL)",
   "CREATE INDEX IF NOT EXISTS IX_FilterRules_ServerId ON FilterRules (ServerId)",
   // v6.3 passo 3: pontos e punições com prazo
   "CREATE TABLE IF NOT EXISTS Infractions (Id INTEGER NOT NULL CONSTRAINT PK_Infractions PRIMARY KEY AUTOINCREMENT, CreatedAt TEXT NOT NULL, UserId INTEGER NOT NULL, ServerId INTEGER NULL, Points INTEGER NOT NULL DEFAULT 0, Category TEXT NOT NULL DEFAULT 'outro', Source TEXT NOT NULL DEFAULT 'filtro', ReportId INTEGER NULL, ByUserId INTEGER NOT NULL DEFAULT 0, ExpiresAt TEXT NOT NULL, Note TEXT NOT NULL DEFAULT '')",
   "CREATE INDEX IF NOT EXISTS IX_Infractions_UserId_ServerId ON Infractions (UserId, ServerId)",
   "CREATE TABLE IF NOT EXISTS Sanctions (Id INTEGER NOT NULL CONSTRAINT PK_Sanctions PRIMARY KEY AUTOINCREMENT, UserId INTEGER NOT NULL, ServerId INTEGER NULL, Kind TEXT NOT NULL DEFAULT 'timeout', Until TEXT NOT NULL, Reason TEXT NOT NULL DEFAULT '', ByUserId INTEGER NOT NULL DEFAULT 0, Automatic INTEGER NOT NULL DEFAULT 0, CreatedAt TEXT NOT NULL, LiftedAt TEXT NULL, LiftedByUserId INTEGER NULL)",
   "CREATE INDEX IF NOT EXISTS IX_Sanctions_UserId_Until ON Sanctions (UserId, Until)",
   // v6.3: mensagens do VYRON (caixa na barra de servidores)
   "CREATE TABLE IF NOT EXISTS Broadcasts (Id INTEGER NOT NULL CONSTRAINT PK_Broadcasts PRIMARY KEY AUTOINCREMENT, CreatedAt TEXT NOT NULL, ByUserId INTEGER NOT NULL DEFAULT 0, Target TEXT NOT NULL DEFAULT 'all', ServerId INTEGER NULL, ChannelId INTEGER NULL, UserId INTEGER NULL, Kind TEXT NOT NULL DEFAULT 'text', Title TEXT NOT NULL DEFAULT '', Body TEXT NOT NULL DEFAULT '', ImageUrl TEXT NULL, ButtonText TEXT NULL, ButtonUrl TEXT NULL, ExpiresAt TEXT NULL, Deleted INTEGER NOT NULL DEFAULT 0)",
   "CREATE INDEX IF NOT EXISTS IX_Broadcasts_CreatedAt ON Broadcasts (CreatedAt)",
   "CREATE TABLE IF NOT EXISTS BroadcastReads (UserId INTEGER NOT NULL CONSTRAINT PK_BroadcastReads PRIMARY KEY, LastReadId INTEGER NOT NULL DEFAULT 0)",
   // v6.4: esqueci a senha (só o hash do código)
   "CREATE TABLE IF NOT EXISTS PasswordResets (Id INTEGER NOT NULL CONSTRAINT PK_PasswordResets PRIMARY KEY AUTOINCREMENT, UserId INTEGER NOT NULL, TokenHash TEXT NOT NULL DEFAULT '', CreatedAt TEXT NOT NULL, ExpiresAt TEXT NOT NULL, UsedAt TEXT NULL, IpPrefix TEXT NOT NULL DEFAULT '')",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_PasswordResets_TokenHash ON PasswordResets (TokenHash)",
   "CREATE INDEX IF NOT EXISTS IX_PasswordResets_UserId ON PasswordResets (UserId)",
   // v6.18: fale com o VYRON
   "CREATE TABLE IF NOT EXISTS FeedbackMessages (Id INTEGER NOT NULL CONSTRAINT PK_FeedbackMessages PRIMARY KEY AUTOINCREMENT, UserId INTEGER NOT NULL, FromStaff INTEGER NOT NULL DEFAULT 0, StaffUserId INTEGER NULL, Kind TEXT NOT NULL DEFAULT 'opiniao', Text TEXT NOT NULL DEFAULT '', ServerId INTEGER NULL, Client TEXT NOT NULL DEFAULT '', CreatedAt TEXT NOT NULL)",
   "CREATE INDEX IF NOT EXISTS IX_FeedbackMessages_UserId_Id ON FeedbackMessages (UserId, Id)",
   "CREATE TABLE IF NOT EXISTS FeedbackThreads (UserId INTEGER NOT NULL CONSTRAINT PK_FeedbackThreads PRIMARY KEY, Status TEXT NOT NULL DEFAULT 'aberta', LastAt TEXT NOT NULL, LastKind TEXT NOT NULL DEFAULT 'opiniao', LastFromStaff INTEGER NOT NULL DEFAULT 0, StaffReadId INTEGER NOT NULL DEFAULT 0, UserReadId INTEGER NOT NULL DEFAULT 0, Count INTEGER NOT NULL DEFAULT 0)",
   "CREATE INDEX IF NOT EXISTS IX_FeedbackThreads_LastAt ON FeedbackThreads (LastAt)",
   // v6.21: áudio temporário (quem já ouviu)
   "CREATE TABLE IF NOT EXISTS VoiceListens (Id INTEGER NOT NULL CONSTRAINT PK_VoiceListens PRIMARY KEY AUTOINCREMENT, Scope TEXT NOT NULL DEFAULT 'c', MessageId INTEGER NOT NULL, UserId INTEGER NOT NULL, At TEXT NOT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_VoiceListens_Scope_MessageId_UserId ON VoiceListens (Scope, MessageId, UserId)",
   // v6.22: aviso de sala de voz, notificações push e arquivos "apagar depois de baixado"
   "CREATE TABLE IF NOT EXISTS VoiceAlertPrefs (Id INTEGER NOT NULL CONSTRAINT PK_VoiceAlertPrefs PRIMARY KEY AUTOINCREMENT, UserId INTEGER NOT NULL, ServerId INTEGER NOT NULL, Mode TEXT NOT NULL DEFAULT 'open')",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_VoiceAlertPrefs_UserId_ServerId ON VoiceAlertPrefs (UserId, ServerId)",
   "CREATE TABLE IF NOT EXISTS PushSubs (Id INTEGER NOT NULL CONSTRAINT PK_PushSubs PRIMARY KEY AUTOINCREMENT, UserId INTEGER NOT NULL, Endpoint TEXT NOT NULL DEFAULT '', P256dh TEXT NOT NULL DEFAULT '', Auth TEXT NOT NULL DEFAULT '', CreatedAt TEXT NOT NULL, LastOkAt TEXT NULL, Agent TEXT NOT NULL DEFAULT '')",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_PushSubs_Endpoint ON PushSubs (Endpoint)",
   "CREATE INDEX IF NOT EXISTS IX_PushSubs_UserId ON PushSubs (UserId)",
   "CREATE TABLE IF NOT EXISTS FileDownloads (Id INTEGER NOT NULL CONSTRAINT PK_FileDownloads PRIMARY KEY AUTOINCREMENT, AttachmentId INTEGER NOT NULL, UserId INTEGER NOT NULL, At TEXT NOT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_FileDownloads_AttachmentId_UserId ON FileDownloads (AttachmentId, UserId)",
   // v6.23: canal de TV
   "CREATE TABLE IF NOT EXISTS TvConfigs (Id INTEGER NOT NULL CONSTRAINT PK_TvConfigs PRIMARY KEY AUTOINCREMENT, ChannelId INTEGER NOT NULL, Lists TEXT NOT NULL DEFAULT '[]', HideAdult INTEGER NOT NULL DEFAULT 1, UpdatedAt TEXT NOT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_TvConfigs_ChannelId ON TvConfigs (ChannelId)"})
   await db.Database.ExecuteSqlRawAsync(create);
  // v6.21: mensagem de áudio
  foreach(var alter in new[]{"ALTER TABLE Attachments ADD COLUMN DurationMs INTEGER NOT NULL DEFAULT 0","ALTER TABLE Attachments ADD COLUMN Waveform TEXT NOT NULL DEFAULT ''","ALTER TABLE Attachments ADD COLUMN Once INTEGER NOT NULL DEFAULT 0","ALTER TABLE Attachments ADD COLUMN Gone INTEGER NOT NULL DEFAULT 0",
   // v6.22
   "ALTER TABLE Attachments ADD COLUMN DeleteMode TEXT NOT NULL DEFAULT ''","ALTER TABLE Servers ADD COLUMN VoiceAlerts INTEGER NOT NULL DEFAULT 0","ALTER TABLE Servers ADD COLUMN VoiceAlertChannels TEXT NOT NULL DEFAULT ''","ALTER TABLE Servers ADD COLUMN FileRetentionDays INTEGER NOT NULL DEFAULT 0"})
   try{await db.Database.ExecuteSqlRawAsync(alter);}catch{ /* coluna já existe */ }
  foreach(var alter in new[]{"ALTER TABLE Reports ADD COLUMN PointsApplied INTEGER NOT NULL DEFAULT 0","ALTER TABLE Servers ADD COLUMN ModerationJson TEXT NULL","ALTER TABLE Reports ADD COLUMN AiJson TEXT NULL"})   // v6.3 passo 3 (+ passo 5: parecer da IA)
   try{await db.Database.ExecuteSqlRawAsync(alter);}catch{ /* coluna já existe */ }
  // v6.78: quem pode mandar pedido de amizade (vazio = todos)
  try{await db.Database.ExecuteSqlRawAsync("ALTER TABLE UserProfiles ADD COLUMN FriendRequests TEXT NOT NULL DEFAULT ''");}catch{ /* coluna já existe */ }
  // v6.82: avisos do app Android presos à sessão de login
  try{await db.Database.ExecuteSqlRawAsync("ALTER TABLE PushSubs ADD COLUMN SessionId TEXT NOT NULL DEFAULT ''");}catch{ /* coluna já existe */ }
  try{await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS IX_PushSubs_SessionId ON PushSubs (SessionId)");}catch{ /* banco antigo sem a tabela */ }
  // v7.04: itens e pérolas
  foreach(var sql2 in new[]{
   "CREATE TABLE IF NOT EXISTS UserItems (Id INTEGER NOT NULL CONSTRAINT PK_UserItems PRIMARY KEY AUTOINCREMENT, UserId INTEGER NOT NULL, ItemId TEXT NOT NULL DEFAULT '', Serial INTEGER NOT NULL DEFAULT 0, Source TEXT NOT NULL DEFAULT '', Note TEXT NOT NULL DEFAULT '', AcquiredAt TEXT NOT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_UserItems_UserId_ItemId ON UserItems (UserId, ItemId)",
   "CREATE INDEX IF NOT EXISTS IX_UserItems_ItemId_Serial ON UserItems (ItemId, Serial)",
   "CREATE TABLE IF NOT EXISTS PearlEntries (Id INTEGER NOT NULL CONSTRAINT PK_PearlEntries PRIMARY KEY AUTOINCREMENT, UserId INTEGER NOT NULL, Delta INTEGER NOT NULL DEFAULT 0, Balance INTEGER NOT NULL DEFAULT 0, Reason TEXT NOT NULL DEFAULT '', Ref TEXT NOT NULL DEFAULT '', At TEXT NOT NULL)",
   "CREATE INDEX IF NOT EXISTS IX_PearlEntries_UserId_Id ON PearlEntries (UserId, Id)",
   "CREATE INDEX IF NOT EXISTS IX_PearlEntries_Ref ON PearlEntries (Ref)",
   "CREATE TABLE IF NOT EXISTS PearlDays (Id INTEGER NOT NULL CONSTRAINT PK_PearlDays PRIMARY KEY AUTOINCREMENT, UserId INTEGER NOT NULL, Day TEXT NOT NULL DEFAULT '', Login INTEGER NOT NULL DEFAULT 0, Voice INTEGER NOT NULL DEFAULT 0, Msgs INTEGER NOT NULL DEFAULT 0)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_PearlDays_UserId_Day ON PearlDays (UserId, Day)",
   "CREATE TABLE IF NOT EXISTS ItemEvents (Id INTEGER NOT NULL CONSTRAINT PK_ItemEvents PRIMARY KEY AUTOINCREMENT, ItemId TEXT NOT NULL DEFAULT '', Serial INTEGER NOT NULL DEFAULT 0, UserId INTEGER NOT NULL, FromUserId INTEGER NULL, Kind TEXT NOT NULL DEFAULT '', Note TEXT NOT NULL DEFAULT '', At TEXT NOT NULL)",
   "CREATE INDEX IF NOT EXISTS IX_ItemEvents_ItemId_Serial ON ItemEvents (ItemId, Serial)"})
   await db.Database.ExecuteSqlRawAsync(sql2);
  foreach(var alter in new[]{"ALTER TABLE UserProfiles ADD COLUMN Pearls INTEGER NOT NULL DEFAULT 0","ALTER TABLE UserProfiles ADD COLUMN EquipFrame TEXT NOT NULL DEFAULT ''","ALTER TABLE UserProfiles ADD COLUMN EquipBanner TEXT NOT NULL DEFAULT ''",
   "ALTER TABLE UserProfiles ADD COLUMN EquipName TEXT NOT NULL DEFAULT ''","ALTER TABLE UserProfiles ADD COLUMN EquipPet TEXT NOT NULL DEFAULT ''","ALTER TABLE UserProfiles ADD COLUMN EquipBadge TEXT NOT NULL DEFAULT ''",
   "ALTER TABLE UserProfiles ADD COLUMN EquipEntry TEXT NOT NULL DEFAULT ''","ALTER TABLE UserProfiles ADD COLUMN EquipBubble TEXT NOT NULL DEFAULT ''","ALTER TABLE UserProfiles ADD COLUMN Showcase TEXT NOT NULL DEFAULT ''",
   "ALTER TABLE Payments ADD COLUMN Pearls INTEGER NOT NULL DEFAULT 0"})
   try{await db.Database.ExecuteSqlRawAsync(alter);}catch{ /* coluna já existe */ }
  // v7.15: conta da Steam ligada
  foreach(var sql3 in new[]{
   "CREATE TABLE IF NOT EXISTS SteamLinks (Id INTEGER NOT NULL CONSTRAINT PK_SteamLinks PRIMARY KEY AUTOINCREMENT, UserId INTEGER NOT NULL, SteamId TEXT NOT NULL DEFAULT '', PersonaName TEXT NOT NULL DEFAULT '', AvatarUrl TEXT NOT NULL DEFAULT '', ProfileUrl TEXT NOT NULL DEFAULT '', IsPublic INTEGER NOT NULL DEFAULT 0, Level INTEGER NOT NULL DEFAULT 0, GameCount INTEGER NOT NULL DEFAULT 0, TotalMinutes INTEGER NOT NULL DEFAULT 0, TwoWeekMinutes INTEGER NOT NULL DEFAULT 0, GamesJson TEXT NOT NULL DEFAULT '[]', RareJson TEXT NOT NULL DEFAULT '', NowPlaying TEXT NOT NULL DEFAULT '', NowAppId INTEGER NOT NULL DEFAULT 0, Prefs INTEGER NOT NULL DEFAULT 15, LinkedAt TEXT NOT NULL, RefreshedAt TEXT NULL, SummaryAt TEXT NULL, LastError TEXT NOT NULL DEFAULT '')",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_SteamLinks_UserId ON SteamLinks (UserId)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_SteamLinks_SteamId ON SteamLinks (SteamId)"})
   await db.Database.ExecuteSqlRawAsync(sql3);
  // v7.16: confirmação e conferência do e-mail
  foreach(var sql4 in new[]{
   "CREATE TABLE IF NOT EXISTS EmailTokens (Id INTEGER NOT NULL CONSTRAINT PK_EmailTokens PRIMARY KEY AUTOINCREMENT, UserId INTEGER NOT NULL, Email TEXT NOT NULL DEFAULT '', TokenHash TEXT NOT NULL DEFAULT '', CreatedAt TEXT NOT NULL, ExpiresAt TEXT NOT NULL, UsedAt TEXT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_EmailTokens_TokenHash ON EmailTokens (TokenHash)",
   "CREATE INDEX IF NOT EXISTS IX_EmailTokens_UserId ON EmailTokens (UserId)"})
   await db.Database.ExecuteSqlRawAsync(sql4);
  foreach(var sql5 in new[]{
   "CREATE TABLE IF NOT EXISTS SteamStats (Id INTEGER NOT NULL CONSTRAINT PK_SteamStats PRIMARY KEY AUTOINCREMENT, UserId INTEGER NOT NULL, Period TEXT NOT NULL DEFAULT '', StartAt TEXT NOT NULL, BaseJson TEXT NOT NULL DEFAULT '', LastJson TEXT NOT NULL DEFAULT '', LastAt TEXT NOT NULL, PlayMinutes INTEGER NOT NULL DEFAULT 0, AchJson TEXT NOT NULL DEFAULT '', AchPoints INTEGER NOT NULL DEFAULT 0, AchCount INTEGER NOT NULL DEFAULT 0, RareCount INTEGER NOT NULL DEFAULT 0, Claimed TEXT NOT NULL DEFAULT '')",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_SteamStats_UserId_Period ON SteamStats (UserId, Period)",
   "CREATE INDEX IF NOT EXISTS IX_SteamStats_Period ON SteamStats (Period)",
   "CREATE TABLE IF NOT EXISTS SteamAwards (Id INTEGER NOT NULL CONSTRAINT PK_SteamAwards PRIMARY KEY AUTOINCREMENT, ServerId INTEGER NOT NULL, Season TEXT NOT NULL DEFAULT '', UserId INTEGER NOT NULL, Place INTEGER NOT NULL DEFAULT 0, Points INTEGER NOT NULL DEFAULT 0, Pearls INTEGER NOT NULL DEFAULT 0, At TEXT NOT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_SteamAwards_ServerId_Season_Place ON SteamAwards (ServerId, Season, Place)",
   "CREATE INDEX IF NOT EXISTS IX_SteamAwards_UserId ON SteamAwards (UserId)"})
   await db.Database.ExecuteSqlRawAsync(sql5);
  foreach(var alter in new[]{"ALTER TABLE Users ADD COLUMN EmailConfirmedAt TEXT NULL","ALTER TABLE Users ADD COLUMN EmailIssue TEXT NOT NULL DEFAULT ''","ALTER TABLE Servers ADD COLUMN SteamRankingOff INTEGER NOT NULL DEFAULT 0",
   "ALTER TABLE Servers ADD COLUMN BlockExecutables INTEGER NOT NULL DEFAULT 0",   // v7.25
   "ALTER TABLE Messages ADD COLUMN CardJson TEXT NULL",   // v7.31
   "ALTER TABLE ShopTickets ADD COLUMN Warned INTEGER NOT NULL DEFAULT 0","ALTER TABLE ShopTickets ADD COLUMN Disputed INTEGER NOT NULL DEFAULT 0",   // v7.32
   "ALTER TABLE ShopSettings ADD COLUMN PixKey TEXT NOT NULL DEFAULT ''","ALTER TABLE ShopSettings ADD COLUMN PixName TEXT NOT NULL DEFAULT ''","ALTER TABLE ShopSettings ADD COLUMN PixCity TEXT NOT NULL DEFAULT ''","ALTER TABLE ShopSettings ADD COLUMN MpTokenEnc TEXT NULL",
   "ALTER TABLE ShopProducts ADD COLUMN DeliveryEnc TEXT NULL","ALTER TABLE ShopProducts ADD COLUMN DeliveryMode TEXT NOT NULL DEFAULT 'same'","ALTER TABLE ShopProducts ADD COLUMN DeliveryRoleId INTEGER NULL",
   "ALTER TABLE ShopTickets ADD COLUMN MpPaymentId INTEGER NULL","ALTER TABLE ShopTickets ADD COLUMN PixAt TEXT NULL","ALTER TABLE ShopTickets ADD COLUMN PaidAt TEXT NULL","ALTER TABLE ShopTickets ADD COLUMN DeliveredAt TEXT NULL",
   "ALTER TABLE ShopTickets ADD COLUMN DeliveredEnc TEXT NULL","ALTER TABLE ShopTickets ADD COLUMN DeliverySeenAt TEXT NULL",   // v7.33
   "ALTER TABLE ShopSettings ADD COLUMN AssistantEnabled INTEGER NOT NULL DEFAULT 0","ALTER TABLE ShopSettings ADD COLUMN FaqText TEXT NOT NULL DEFAULT ''","ALTER TABLE ShopSettings ADD COLUMN PublicPage INTEGER NOT NULL DEFAULT 0",
   "ALTER TABLE ShopSettings ADD COLUMN PublicInvite TEXT NOT NULL DEFAULT ''","ALTER TABLE ShopSettings ADD COLUMN LiveChannelId INTEGER NULL","ALTER TABLE ShopSettings ADD COLUMN LiveMessageId INTEGER NULL",
   "ALTER TABLE ShopProducts ADD COLUMN RequireSteam INTEGER NOT NULL DEFAULT 0",
   "ALTER TABLE ShopTickets ADD COLUMN FirstReplyAt TEXT NULL","ALTER TABLE ShopTickets ADD COLUMN VoiceChannelId INTEGER NULL","ALTER TABLE ShopTickets ADD COLUMN AssistantReplies INTEGER NOT NULL DEFAULT 0","ALTER TABLE ShopTickets ADD COLUMN LastAssistantAt TEXT NULL",   // v7.34
   "ALTER TABLE ShopSettings ADD COLUMN MpMode TEXT NOT NULL DEFAULT ''","ALTER TABLE ShopSettings ADD COLUMN MpRefreshEnc TEXT NULL","ALTER TABLE ShopSettings ADD COLUMN MpExpiresAt TEXT NULL","ALTER TABLE ShopSettings ADD COLUMN MpUserId INTEGER NULL",
   "ALTER TABLE ShopSettings ADD COLUMN ExtUrl TEXT NOT NULL DEFAULT ''","ALTER TABLE ShopSettings ADD COLUMN ExtSecretEnc TEXT NULL"})   // v7.35
   try{await db.Database.ExecuteSqlRawAsync(alter);}catch{ /* coluna já existe */ }
  // v7.31: lojas
  foreach(var sql6 in new[]{
   "CREATE TABLE IF NOT EXISTS ShopSettings (Id INTEGER NOT NULL CONSTRAINT PK_ShopSettings PRIMARY KEY AUTOINCREMENT, ServerId INTEGER NOT NULL, Enabled INTEGER NOT NULL DEFAULT 0, Name TEXT NOT NULL DEFAULT '', About TEXT NOT NULL DEFAULT '', Hours TEXT NOT NULL DEFAULT '', IsOpen INTEGER NOT NULL DEFAULT 1, ShowcaseChannelId INTEGER NULL, ReviewsChannelId INTEGER NULL, TicketCategoryId INTEGER NULL, LegalEnabled INTEGER NOT NULL DEFAULT 0, LegalText TEXT NOT NULL DEFAULT '', NextTicket INTEGER NOT NULL DEFAULT 1, CreatedAt TEXT NOT NULL, PixKey TEXT NOT NULL DEFAULT '', PixName TEXT NOT NULL DEFAULT '', PixCity TEXT NOT NULL DEFAULT '', MpTokenEnc TEXT NULL, AssistantEnabled INTEGER NOT NULL DEFAULT 0, FaqText TEXT NOT NULL DEFAULT '', PublicPage INTEGER NOT NULL DEFAULT 0, PublicInvite TEXT NOT NULL DEFAULT '', LiveChannelId INTEGER NULL, LiveMessageId INTEGER NULL, MpMode TEXT NOT NULL DEFAULT '', MpRefreshEnc TEXT NULL, MpExpiresAt TEXT NULL, MpUserId INTEGER NULL, ExtUrl TEXT NOT NULL DEFAULT '', ExtSecretEnc TEXT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_ShopSettings_ServerId ON ShopSettings (ServerId)",
   "CREATE TABLE IF NOT EXISTS ShopProducts (Id INTEGER NOT NULL CONSTRAINT PK_ShopProducts PRIMARY KEY AUTOINCREMENT, ServerId INTEGER NOT NULL, Name TEXT NOT NULL DEFAULT '', Description TEXT NOT NULL DEFAULT '', PriceCents INTEGER NOT NULL DEFAULT 0, ImageUrl TEXT NOT NULL DEFAULT '', Stock INTEGER NULL, Active INTEGER NOT NULL DEFAULT 1, Position INTEGER NOT NULL DEFAULT 0, CreatedAt TEXT NOT NULL, DeliveryEnc TEXT NULL, DeliveryMode TEXT NOT NULL DEFAULT 'same', DeliveryRoleId INTEGER NULL, RequireSteam INTEGER NOT NULL DEFAULT 0)",
   "CREATE INDEX IF NOT EXISTS IX_ShopProducts_ServerId ON ShopProducts (ServerId)",
   "CREATE TABLE IF NOT EXISTS ShopTickets (Id INTEGER NOT NULL CONSTRAINT PK_ShopTickets PRIMARY KEY AUTOINCREMENT, ServerId INTEGER NOT NULL, Number INTEGER NOT NULL DEFAULT 0, ProductId INTEGER NULL, ProductName TEXT NOT NULL DEFAULT '', AmountCents INTEGER NOT NULL DEFAULT 0, CustomerUserId INTEGER NOT NULL, ChannelId INTEGER NULL, Status TEXT NOT NULL DEFAULT 'open', Sold INTEGER NOT NULL DEFAULT 0, CreatedAt TEXT NOT NULL, SoldAt TEXT NULL, ClosedAt TEXT NULL, ClosedByUserId INTEGER NULL, Transcript TEXT NOT NULL DEFAULT '', Warned INTEGER NOT NULL DEFAULT 0, Disputed INTEGER NOT NULL DEFAULT 0, MpPaymentId INTEGER NULL, PixAt TEXT NULL, PaidAt TEXT NULL, DeliveredAt TEXT NULL, DeliveredEnc TEXT NULL, DeliverySeenAt TEXT NULL, FirstReplyAt TEXT NULL, VoiceChannelId INTEGER NULL, AssistantReplies INTEGER NOT NULL DEFAULT 0, LastAssistantAt TEXT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_ShopTickets_ServerId_Number ON ShopTickets (ServerId, Number)",
   "CREATE INDEX IF NOT EXISTS IX_ShopTickets_CustomerUserId ON ShopTickets (CustomerUserId)",
   "CREATE INDEX IF NOT EXISTS IX_ShopTickets_ChannelId ON ShopTickets (ChannelId)",
   "CREATE TABLE IF NOT EXISTS ShopReviews (Id INTEGER NOT NULL CONSTRAINT PK_ShopReviews PRIMARY KEY AUTOINCREMENT, ServerId INTEGER NOT NULL, TicketId INTEGER NOT NULL, CustomerUserId INTEGER NOT NULL, ProductId INTEGER NULL, Stars INTEGER NOT NULL DEFAULT 0, Comment TEXT NOT NULL DEFAULT '', CreatedAt TEXT NOT NULL, MessageId INTEGER NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_ShopReviews_TicketId ON ShopReviews (TicketId)",
   "CREATE INDEX IF NOT EXISTS IX_ShopReviews_ServerId ON ShopReviews (ServerId)"})
   await db.Database.ExecuteSqlRawAsync(sql6);
  // v7.32: confiança das lojas
  foreach(var sql7 in new[]{
   "CREATE TABLE IF NOT EXISTS ShopVerifications (Id INTEGER NOT NULL CONSTRAINT PK_ShopVerifications PRIMARY KEY AUTOINCREMENT, ServerId INTEGER NOT NULL, OwnerUserId INTEGER NOT NULL, DocType TEXT NOT NULL DEFAULT '', DocShown TEXT NOT NULL DEFAULT '', DocHash TEXT NOT NULL DEFAULT '', LegalName TEXT NOT NULL DEFAULT '', Contact TEXT NOT NULL DEFAULT '', Status TEXT NOT NULL DEFAULT 'pending', Note TEXT NOT NULL DEFAULT '', CreatedAt TEXT NOT NULL, ReviewedAt TEXT NULL, ReviewedByUserId INTEGER NULL)",
   "CREATE INDEX IF NOT EXISTS IX_ShopVerifications_ServerId ON ShopVerifications (ServerId)",
   "CREATE INDEX IF NOT EXISTS IX_ShopVerifications_DocHash ON ShopVerifications (DocHash)",
   "CREATE TABLE IF NOT EXISTS ScamFlags (Id INTEGER NOT NULL CONSTRAINT PK_ScamFlags PRIMARY KEY AUTOINCREMENT, UserId INTEGER NOT NULL, Reason TEXT NOT NULL DEFAULT '', ByUserId INTEGER NOT NULL, CreatedAt TEXT NOT NULL, Active INTEGER NOT NULL DEFAULT 1)",
   "CREATE INDEX IF NOT EXISTS IX_ScamFlags_UserId ON ScamFlags (UserId)",
   "CREATE TABLE IF NOT EXISTS ShopDisputes (Id INTEGER NOT NULL CONSTRAINT PK_ShopDisputes PRIMARY KEY AUTOINCREMENT, ServerId INTEGER NOT NULL, TicketId INTEGER NOT NULL, OpenedByUserId INTEGER NOT NULL, Reason TEXT NOT NULL DEFAULT '', Transcript TEXT NOT NULL DEFAULT '', Status TEXT NOT NULL DEFAULT 'open', Resolution TEXT NOT NULL DEFAULT '', CreatedAt TEXT NOT NULL, ResolvedAt TEXT NULL, ResolvedByUserId INTEGER NULL)",
   "CREATE INDEX IF NOT EXISTS IX_ShopDisputes_TicketId ON ShopDisputes (TicketId)",
   "CREATE INDEX IF NOT EXISTS IX_ShopDisputes_Status ON ShopDisputes (Status)"})
   await db.Database.ExecuteSqlRawAsync(sql7);
  // v7.33: "avise-me"
  foreach(var sql8 in new[]{
   "CREATE TABLE IF NOT EXISTS ShopWatches (Id INTEGER NOT NULL CONSTRAINT PK_ShopWatches PRIMARY KEY AUTOINCREMENT, ProductId INTEGER NOT NULL, ServerId INTEGER NOT NULL, UserId INTEGER NOT NULL, PriceCents INTEGER NOT NULL DEFAULT 0, CreatedAt TEXT NOT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_ShopWatches_ProductId_UserId ON ShopWatches (ProductId, UserId)",
   "CREATE INDEX IF NOT EXISTS IX_ShopTickets_MpPaymentId ON ShopTickets (MpPaymentId)"})
   await db.Database.ExecuteSqlRawAsync(sql8);
  foreach(var sql9 in new[]{   // v7.34: indicação
   "CREATE TABLE IF NOT EXISTS ShopReferrals (Id INTEGER NOT NULL CONSTRAINT PK_ShopReferrals PRIMARY KEY AUTOINCREMENT, ServerId INTEGER NOT NULL, ReferrerUserId INTEGER NOT NULL, ReferredUserId INTEGER NOT NULL, CreatedAt TEXT NOT NULL, RewardedAt TEXT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_ShopReferrals_ServerId_ReferredUserId ON ShopReferrals (ServerId, ReferredUserId)",
   "CREATE INDEX IF NOT EXISTS IX_ShopReferrals_ReferrerUserId ON ShopReferrals (ReferrerUserId)"})
   await db.Database.ExecuteSqlRawAsync(sql9);
  foreach(var sql11 in new[]{   // v7.43: jogos
   "CREATE TABLE IF NOT EXISTS Games (Id INTEGER NOT NULL CONSTRAINT PK_Games PRIMARY KEY AUTOINCREMENT, Slug TEXT NOT NULL DEFAULT '', Name TEXT NOT NULL DEFAULT '', Description TEXT NOT NULL DEFAULT '', IconUrl TEXT NOT NULL DEFAULT '', Url TEXT NOT NULL DEFAULT '', Enabled INTEGER NOT NULL DEFAULT 0, KeyHash TEXT NOT NULL DEFAULT '', KeyHint TEXT NOT NULL DEFAULT '', CanRoom INTEGER NOT NULL DEFAULT 1, CanEarn INTEGER NOT NULL DEFAULT 0, CanSpend INTEGER NOT NULL DEFAULT 0, EarnPerUserDay INTEGER NOT NULL DEFAULT 50, SpendMaxPerTx INTEGER NOT NULL DEFAULT 100, DefaultAllowance INTEGER NOT NULL DEFAULT 200, Position INTEGER NOT NULL DEFAULT 0, CreatedAt TEXT NOT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_Games_Slug ON Games (Slug)",
   "CREATE TABLE IF NOT EXISTS GamePlayers (Id INTEGER NOT NULL CONSTRAINT PK_GamePlayers PRIMARY KEY AUTOINCREMENT, GameId INTEGER NOT NULL, UserId INTEGER NOT NULL, Pid TEXT NOT NULL DEFAULT '', CreatedAt TEXT NOT NULL, LastAt TEXT NOT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_GamePlayers_GameId_UserId ON GamePlayers (GameId, UserId)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_GamePlayers_GameId_Pid ON GamePlayers (GameId, Pid)",
   "CREATE TABLE IF NOT EXISTS GameAllowances (Id INTEGER NOT NULL CONSTRAINT PK_GameAllowances PRIMARY KEY AUTOINCREMENT, GameId INTEGER NOT NULL, UserId INTEGER NOT NULL, PerDay INTEGER NOT NULL DEFAULT 0, UpdatedAt TEXT NOT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_GameAllowances_GameId_UserId ON GameAllowances (GameId, UserId)",
   "CREATE TABLE IF NOT EXISTS GameTxs (Id INTEGER NOT NULL CONSTRAINT PK_GameTxs PRIMARY KEY AUTOINCREMENT, GameId INTEGER NOT NULL, UserId INTEGER NOT NULL, Kind TEXT NOT NULL DEFAULT 'spend', Amount INTEGER NOT NULL DEFAULT 0, Ref TEXT NOT NULL DEFAULT '', Reason TEXT NOT NULL DEFAULT '', Day TEXT NOT NULL DEFAULT '', At TEXT NOT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_GameTxs_GameId_Ref ON GameTxs (GameId, Ref)",
   "CREATE INDEX IF NOT EXISTS IX_GameTxs_GameId_UserId_Day ON GameTxs (GameId, UserId, Day)",
   "CREATE TABLE IF NOT EXISTS GameSpendRequests (Id INTEGER NOT NULL CONSTRAINT PK_GameSpendRequests PRIMARY KEY AUTOINCREMENT, Code TEXT NOT NULL DEFAULT '', GameId INTEGER NOT NULL, UserId INTEGER NOT NULL, Amount INTEGER NOT NULL DEFAULT 0, Ref TEXT NOT NULL DEFAULT '', Reason TEXT NOT NULL DEFAULT '', Status TEXT NOT NULL DEFAULT 'pending', TxId INTEGER NULL, CreatedAt TEXT NOT NULL, DecidedAt TEXT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_GameSpendRequests_Code ON GameSpendRequests (Code)",
   "CREATE INDEX IF NOT EXISTS IX_GameSpendRequests_GameId_Ref ON GameSpendRequests (GameId, Ref)"})
   await db.Database.ExecuteSqlRawAsync(sql11);
  foreach(var sql10 in new[]{   // v7.40: menções gravadas no envio
   "CREATE TABLE IF NOT EXISTS MessageMentions (Id INTEGER NOT NULL CONSTRAINT PK_MessageMentions PRIMARY KEY AUTOINCREMENT, ChannelId INTEGER NOT NULL, MessageId INTEGER NOT NULL, UserId INTEGER NOT NULL, At TEXT NOT NULL)",
   "CREATE INDEX IF NOT EXISTS IX_MessageMentions_UserId_ChannelId_MessageId ON MessageMentions (UserId, ChannelId, MessageId)",
   "CREATE INDEX IF NOT EXISTS IX_MessageMentions_MessageId ON MessageMentions (MessageId)",
   "CREATE INDEX IF NOT EXISTS IX_MessageMentions_At ON MessageMentions (At)"})
   await db.Database.ExecuteSqlRawAsync(sql10);
  foreach(var sql12 in new[]{   // v7.64: figurinhas
   "CREATE TABLE IF NOT EXISTS Stickers (Id INTEGER NOT NULL CONSTRAINT PK_Stickers PRIMARY KEY AUTOINCREMENT, Key TEXT NOT NULL DEFAULT '', ImageStored TEXT NOT NULL DEFAULT '', ImageType TEXT NOT NULL DEFAULT 'image/webp', Animated INTEGER NOT NULL DEFAULT 0, SoundStored TEXT NOT NULL DEFAULT '', SoundType TEXT NOT NULL DEFAULT '', SoundMs INTEGER NOT NULL DEFAULT 0, CreatedByUserId INTEGER NOT NULL DEFAULT 0, CreatedAt TEXT NOT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_Stickers_Key ON Stickers (Key)",
   "CREATE TABLE IF NOT EXISTS UserStickers (Id INTEGER NOT NULL CONSTRAINT PK_UserStickers PRIMARY KEY AUTOINCREMENT, UserId INTEGER NOT NULL, StickerId INTEGER NOT NULL, CreatedAt TEXT NOT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_UserStickers_UserId_StickerId ON UserStickers (UserId, StickerId)"})
   await db.Database.ExecuteSqlRawAsync(sql12);
  foreach(var sql13 in new[]{   // v7.77: login com Google
   "CREATE TABLE IF NOT EXISTS ExternalLogins (Id INTEGER NOT NULL CONSTRAINT PK_ExternalLogins PRIMARY KEY AUTOINCREMENT, UserId INTEGER NOT NULL, Provider TEXT NOT NULL DEFAULT '', Subject TEXT NOT NULL DEFAULT '', Email TEXT NOT NULL DEFAULT '', CreatedAccount INTEGER NOT NULL DEFAULT 0, CreatedAt TEXT NOT NULL, LastUsedAt TEXT NULL)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_ExternalLogins_Provider_Subject ON ExternalLogins (Provider, Subject)",
   "CREATE UNIQUE INDEX IF NOT EXISTS IX_ExternalLogins_UserId_Provider ON ExternalLogins (UserId, Provider)"})
   await db.Database.ExecuteSqlRawAsync(sql13);
  foreach(var alter in new[]{"ALTER TABLE Messages ADD COLUMN StickerId INTEGER NULL","ALTER TABLE DirectMessages ADD COLUMN StickerId INTEGER NULL"})
  { try{await db.Database.ExecuteSqlRawAsync(alter);}catch{ /* coluna já existe */ } }
  // v7.01: índices das buscas "por pessoa"
  foreach(var ix in new[]{"CREATE INDEX IF NOT EXISTS IX_ServerMembers_UserId ON ServerMembers (UserId)","CREATE INDEX IF NOT EXISTS IX_Channels_ServerId ON Channels (ServerId)",
   "CREATE INDEX IF NOT EXISTS IX_Friendships_AddresseeUserId ON Friendships (AddresseeUserId)","CREATE INDEX IF NOT EXISTS IX_UserBlocks_BlockedUserId ON UserBlocks (BlockedUserId)",
   "CREATE INDEX IF NOT EXISTS IX_DirectConversations_User2Id ON DirectConversations (User2Id)"})
   try{await db.Database.ExecuteSqlRawAsync(ix);}catch{ /* tabela ainda não existe */ }
 }
}
