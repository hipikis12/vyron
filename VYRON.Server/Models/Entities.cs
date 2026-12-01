namespace Vyron.Server.Models;
public class User { public int Id {get;set;} public string Username {get;set;}=""; public string PasswordHash {get;set;}=""; public DateTime CreatedAt {get;set;}=DateTime.UtcNow;
 /* v3.5: segurança — versão do token (sobe ao trocar senha / sair de todos), bloqueio por tentativas, conta desativada */
 public int TokenVersion {get;set;} public int FailedLogins {get;set;} public DateTime? LockoutUntil {get;set;} public DateTime? PasswordChangedAt {get;set;} public DateTime? LastLoginAt {get;set;} public bool Disabled {get;set;}
 /* v5.8: e-mail (minúsculo; obrigatório no cadastro novo) e administrador do site (painel /admin) */
 public string? Email {get;set;} public bool SiteAdmin {get;set;}
 /* v5.9: aceite dos Termos de uso no cadastro (data e versão do texto aceito) */
 public DateTime? TermsAcceptedAt {get;set;} public string? TermsVersion {get;set;}
 /* v6.0: plano Premium (pago pelo Mercado Pago ou dado pelo admin) — vale até PremiumUntil */
 public DateTime? PremiumUntil {get;set;} public string? PremiumPlan {get;set;}
  /// <summary>v6.1: visual Premium (JSON validado; só vale com o plano).</summary>
  public string? ThemeJson {get;set;}
  /* v6.2: data de nascimento (idade mínima no cadastro — LGPD/ECA) e verificação em duas etapas (TOTP, cifrada) do painel admin */
  public DateTime? BirthDate {get;set;} public string? TotpSecretEnc {get;set;} public bool TotpEnabled {get;set;}
  public int FailedAdminUnlocks {get;set;} public DateTime? AdminLockoutUntil {get;set;}
  /* v6.3: função na equipe do VYRON (sem ser dono): "mod", "sales", "tech" separados por vírgula. SiteAdmin = dono (vê tudo). */
  public string StaffRoles {get;set;}="";
  /* v6.3: ocultar o IP nas chamadas de DM (recurso de plano; o servidor também filtra os endereços) */
  public bool HideIp {get;set;}
  /* v7.16: e-mail confirmado pelo link e problema achado na conferência (formato, digitacao, descartavel, sem-dominio; vazio = ok) */
  public DateTime? EmailConfirmedAt {get;set;} public string EmailIssue {get;set;}=""; }
/// <summary>v6.2: sessão de login (cada aparelho/navegador). O token leva o Id ("sid"); revogar derruba só ela. IP guardado só pela metade (LGPD).</summary>
public class UserSession { public string Id {get;set;}=""; public int UserId {get;set;} public DateTime CreatedAt {get;set;}=DateTime.UtcNow; public DateTime LastSeenAt {get;set;}=DateTime.UtcNow;
 public DateTime ExpiresAt {get;set;} public DateTime? RevokedAt {get;set;} public string Client {get;set;}=""; public string Device {get;set;}=""; public string IpPrefix {get;set;}="";
 /* painel admin desbloqueado (senha + código) até esta hora, só nesta sessão */ public DateTime? AdminUntil {get;set;} }
/// <summary>v6.2: registro de acesso exigido pelo Marco Civil da Internet (art. 15): IP completo + data/hora de login e cadastro, por 6 meses. Só sai por ordem judicial.</summary>
public class AccessLogEntry { public long Id {get;set;} public int UserId {get;set;} public DateTime At {get;set;}=DateTime.UtcNow; public string Ip {get;set;}=""; public int Port {get;set;} public string Event {get;set;}="login"; }
/// <summary>
/// v6.3: denúncia (mensagem de canal, mensagem direta ou perfil). Level "server" = fila do servidor; "site" = fila do VYRON
/// (motivos graves, DMs, perfis e o que o servidor repassar). Evidence guarda a cópia da mensagem na hora (vale mesmo se ela for apagada).
/// ReporterUserId 0 = criada pelo filtro automático.
/// </summary>
public class Report { /* v6.3 passo 5: parecer da IA (JSON) */ public string? AiJson {get;set;} public long Id {get;set;} public DateTime CreatedAt {get;set;}=DateTime.UtcNow; public int ReporterUserId {get;set;} public int TargetUserId {get;set;}
 public string Scope {get;set;}="message"; public int? ServerId {get;set;} public int? ChannelId {get;set;} public long? MessageId {get;set;} public long? ConversationId {get;set;}
 public string Reason {get;set;}="outro"; public string Note {get;set;}=""; public string Evidence {get;set;}=""; public string Level {get;set;}="server"; public string Status {get;set;}="open";
 public int? HandledByUserId {get;set;} public DateTime? HandledAt {get;set;} public string Action {get;set;}=""; public string Resolution {get;set;}="";
 /* v6.3 passo 3: os pontos desta denúncia já foram contados (o filtro conta na hora em que esconde) */ public bool PointsApplied {get;set;} }
/// <summary>v6.3 passo 3: infração = pontos que vencem (padrão 30 dias). ServerId null = conta para o VYRON inteiro.</summary>
public class Infraction { public long Id {get;set;} public DateTime CreatedAt {get;set;}=DateTime.UtcNow; public int UserId {get;set;} public int? ServerId {get;set;} public int Points {get;set;}
 public string Category {get;set;}="outro"; public string Source {get;set;}="filtro"; public long? ReportId {get;set;} public int ByUserId {get;set;} public DateTime ExpiresAt {get;set;} public string Note {get;set;}=""; }
/// <summary>v6.3 passo 3: punição com prazo. "timeout" = silenciado num servidor; "suspension" = silenciado no VYRON inteiro (lê, não escreve).</summary>
public class Sanction { public long Id {get;set;} public int UserId {get;set;} public int? ServerId {get;set;} public string Kind {get;set;}="timeout"; public DateTime Until {get;set;}
 public string Reason {get;set;}=""; public int ByUserId {get;set;} public bool Automatic {get;set;} public DateTime CreatedAt {get;set;}=DateTime.UtcNow; public DateTime? LiftedAt {get;set;} public int? LiftedByUserId {get;set;} }
/// <summary>v6.3: palavra/expressão do filtro. ServerId null = lista global do VYRON (vale em todo lugar, inclusive DMs).</summary>
public class FilterRule { public int Id {get;set;} public int? ServerId {get;set;} public string Term {get;set;}=""; public string Match {get;set;}="word"; public string Action {get;set;}="hide";
 public string Category {get;set;}="ofensa"; public int CreatedByUserId {get;set;} public DateTime CreatedAt {get;set;}=DateTime.UtcNow; }
/// <summary>v6.2: registro das ações feitas no painel /admin (quem, o quê, quando).</summary>
public class AdminAuditEntry { public long Id {get;set;} public DateTime At {get;set;}=DateTime.UtcNow; public int AdminUserId {get;set;} public string Action {get;set;}=""; public string Detail {get;set;}=""; public string IpPrefix {get;set;}=""; }
public class ChatServer { public int Id {get;set;} public string Name {get;set;}=""; public int OwnerUserId {get;set;} public DateTime CreatedAt {get;set;}=DateTime.UtcNow; /* v3.4 */ public string IconUrl {get;set;}=""; /* v5.2: sala "Ausente" (AFK) e minutos silenciado até ser movido para ela (0 = nunca) */ public int? AfkChannelId {get;set;} public int AfkTimeoutMinutes {get;set;}=10;
 /* v6.3: escada de punição automática do servidor (JSON; vazio = padrão do VYRON) */ public string? ModerationJson {get;set;}
 /* v7.16: o dono desligou o ranking da Steam neste servidor (falso = ligado; coluna nova entra como falso) */ public bool SteamRankingOff {get;set;}
 /* v6.0: servidor com o Tencent (TRTC) do próprio dono — salas de voz 100% Tencent pagas por ele. A chave fica cifrada. */
 public bool TencentEnabled {get;set;} public long? TencentAppId {get;set;} public string? TencentKeyEnc {get;set;} public DateTime? TencentUpdatedAt {get;set;}
  /// <summary>v6.1: o dono ligou o controle avançado de permissões no console do TRTC (cada entrada leva o PrivateMapKey).</summary>
  public bool TencentStrict {get;set;}
  /* v6.22: aviso "alguém entrou numa sala de voz" (ligado pelo dono; salas = ids separados por vírgula, vazio = todas) e prazo dos arquivos (dias; 0 = nunca apaga) */
  public bool VoiceAlerts {get;set;} public string VoiceAlertChannels {get;set;}=""; public int FileRetentionDays {get;set;}
  /* v7.25: o dono bloqueou o envio de executáveis (.exe, .msi, .bat, .apk...) nos canais (falso = só o aviso no chat) */
  public bool BlockExecutables {get;set;} }
/// <summary>v6.0: pagamento do Premium pelo Mercado Pago (um por compra; aprovado = dias somados ao Premium).</summary>
public class Payment { public int Id {get;set;} public int UserId {get;set;} public string Plan {get;set;}="monthly"; public decimal Amount {get;set;} public int Days {get;set;}
 public string Status {get;set;}="pending"; public string ExternalRef {get;set;}=""; public string? PreferenceId {get;set;} public string? ProviderPaymentId {get;set;} public string? Method {get;set;}
 public DateTime CreatedAt {get;set;}=DateTime.UtcNow; public DateTime? ApprovedAt {get;set;} public DateTime? UpdatedAt {get;set;} public int? GrantedByAdmin {get;set;} /* v7.04: pacote de pérolas (Plan "pearls-…") */ public int Pearls {get;set;} }
/// <summary>v6.0: minutos usados no Tencent por dia, contados pelo próprio servidor (Scope "vyron" ou "server:{id}").</summary>
public class TrtcUsageDay { public int Id {get;set;} public string Day {get;set;}=""; public string Scope {get;set;}="vyron"; public double AudioMinutes {get;set;} public double VideoMinutes {get;set;} }
public class ServerMember { public int Id {get;set;} public int ServerId {get;set;} public int UserId {get;set;} public string Role {get;set;}="Member"; }
public class ServerBan { public int Id {get;set;} public int ServerId {get;set;} public int UserId {get;set;} public int BannedByUserId {get;set;} public string Reason {get;set;}=""; public DateTime CreatedAt {get;set;}=DateTime.UtcNow; }
public class ServerInvite { public int Id {get;set;} public int ServerId {get;set;} public string Code {get;set;}=""; public int CreatedByUserId {get;set;} public DateTime CreatedAt {get;set;}=DateTime.UtcNow; public DateTime? ExpiresAt {get;set;} public int MaxUses {get;set;}=0; public int Uses {get;set;}=0; public bool Revoked {get;set;}=false; /* v2.9: convite direto para um canal/sala */ public int? ChannelId {get;set;} }
public class Channel { public int Id {get;set;} public int ServerId {get;set;} public string Name {get;set;}="geral"; public string Type {get;set;}="Text"; public bool IsPrivate {get;set;}=false; /* v3.4: categoria e ordem */ public int? CategoryId {get;set;} public int Position {get;set;} }
public class ChannelAccess { public int Id {get;set;} public int ChannelId {get;set;} public int UserId {get;set;} }
public class Message { public long Id {get;set;} public int ChannelId {get;set;} public int UserId {get;set;} public string Type {get;set;}="Text"; public string Content {get;set;}=""; public DateTime CreatedAt {get;set;}=DateTime.UtcNow; /* v3.2 */ public long? ReplyToId {get;set;} public DateTime? EditedAt {get;set;} /* v3.3 */ public DateTime? PinnedAt {get;set;} public int? PinnedByUserId {get;set;} /* v5.5: mensagem temporária (some sozinha) */ public DateTime? ExpiresAt {get;set;} /* v5.7: resposta dentro de um tópico (id da mensagem que abriu o tópico) */ public long? ThreadId {get;set;} /* v5.7: enviada por um webhook/bot (UserId = 0) */ public int? WebhookId {get;set;} public string? BotName {get;set;}
 /* v7.31: cartão com botões (JSON: título, texto, imagem, preço, botões) — apps antigos mostram o Content (texto) */ public string? CardJson {get;set;} /* v7.64: figurinha (Type "Sticker") */ public long? StickerId {get;set;} }
public class Attachment { public long Id {get;set;} public long MessageId {get;set;} public string OriginalName {get;set;}=""; public string StoredName {get;set;}=""; public string ContentType {get;set;}="application/octet-stream"; public long Size {get;set;} /* v3.3: "c" = mensagem de canal, "d" = mensagem direta */ public string Scope {get;set;}="c"; /* v6.21: mensagem de áudio — duração, ondas (até 64 níveis 0–31, um caractere cada), temporária (cada pessoa ouve uma vez) e arquivo já apagado */ public int DurationMs {get;set;} public string Waveform {get;set;}=""; public bool Once {get;set;} public bool Gone {get;set;} /* v6.22: apagar depois de baixado — "first" (a primeira pessoa baixou) ou "all" (todos baixaram) */ public string DeleteMode {get;set;}=""; }
/// <summary>v6.21: quem já ouviu um áudio temporário (Scope "c" canal / "d" DM). Um registro por pessoa: a segunda vez é recusada.</summary>
/// <summary>v6.22: como cada pessoa quer o aviso de sala de voz num servidor: open (a sala abriu), all (toda entrada), friends (só amigos), off.</summary>
public class VoiceAlertPref { public long Id {get;set;} public int UserId {get;set;} public int ServerId {get;set;} public string Mode {get;set;}="open"; }
/// <summary>v6.22: inscrição de notificação push de um navegador/celular (Web Push). Endpoint só de serviços de push conhecidos.</summary>
public class PushSub { public long Id {get;set;} public int UserId {get;set;} public string Endpoint {get;set;}=""; public string P256dh {get;set;}=""; public string Auth {get;set;}=""; public DateTime CreatedAt {get;set;}=DateTime.UtcNow; public DateTime? LastOkAt {get;set;} public string Agent {get;set;}=""; public string SessionId {get;set;}=""; /* v6.82: app Android — sessão de login que ligou os avisos */ }
/// <summary>v6.22: quem já baixou um arquivo "apagar depois de baixado".</summary>
public class FileDownload { public long Id {get;set;} public long AttachmentId {get;set;} public int UserId {get;set;} public DateTime At {get;set;}=DateTime.UtcNow; }
/// <summary>v6.23: canal de TV — listas públicas que os admins deixam para todos (só https e sem login: cada pessoa usa a própria assinatura no app) e se esconde categorias +18.</summary>
public class TvConfig { public int Id {get;set;} public int ChannelId {get;set;} public string Lists {get;set;}="[]"; public bool HideAdult {get;set;}=true; public DateTime UpdatedAt {get;set;}=DateTime.UtcNow; }
public class VoiceListen { public long Id {get;set;} public string Scope {get;set;}="c"; public long MessageId {get;set;} public int UserId {get;set;} public DateTime At {get;set;}=DateTime.UtcNow; }

public class UserProfile { public int Id {get;set;} public int UserId {get;set;} public string DisplayName {get;set;}=""; public string Bio {get;set;}=""; public string AvatarUrl {get;set;}=""; public string Status {get;set;}="Online"; public DateTime UpdatedAt {get;set;}=DateTime.UtcNow; public string FriendRequests {get;set;}=""; /* v6.78: all (vazio) | mutual | none */
 /* v7.04: itens — saldo de pérolas e o que está equipado em cada espaço (id do catálogo; vazio = nada) e a vitrine (até 3 ids) */
 public int Pearls {get;set;} public string EquipFrame {get;set;}=""; public string EquipBanner {get;set;}=""; public string EquipName {get;set;}=""; public string EquipPet {get;set;}=""; public string EquipBadge {get;set;}=""; public string EquipEntry {get;set;}=""; public string EquipBubble {get;set;}=""; public string Showcase {get;set;}=""; }
/// <summary>v7.04: item que a pessoa tem (um de cada; Serial > 0 = item único Nº serial).</summary>
/// <summary>v7.15: conta da Steam ligada (só de quem conectou; desconectar apaga). Dados públicos lidos pela Steam Web API, guardados como cache.</summary>
/// <summary>v7.16: link de confirmação do e-mail (no banco só o hash; vale 48 h, uma vez, e só para o e-mail daquele momento).</summary>
public class EmailToken { public long Id {get;set;} public int UserId {get;set;} public string Email {get;set;}=""; public string TokenHash {get;set;}=""; public DateTime CreatedAt {get;set;}=DateTime.UtcNow; public DateTime ExpiresAt {get;set;} public DateTime? UsedAt {get;set;} }
/// <summary>v7.16: progresso na Steam por período ("2026-11" = temporada do mês; "2026-W45" = semana dos desafios).
/// Base/Last = minutos de cada jogo ("appid:min;...") no começo e na última leitura; PlayMinutes = minutos contados (no máximo 6 h por dia);
/// Ach = conquistas desbloqueadas no período ("appid:id=pontos;...").</summary>
public class SteamStat { public long Id {get;set;} public int UserId {get;set;} public string Period {get;set;}=""; public DateTime StartAt {get;set;}
 public string BaseJson {get;set;}=""; public string LastJson {get;set;}=""; public DateTime LastAt {get;set;}=DateTime.UtcNow; public long PlayMinutes {get;set;}
 public string AchJson {get;set;}=""; public int AchPoints {get;set;} public int AchCount {get;set;} public int RareCount {get;set;} public string Claimed {get;set;}=""; }
/// <summary>v7.16: pódio de uma temporada num servidor (1º, 2º, 3º) — aparece no perfil.</summary>
public class SteamAward { public long Id {get;set;} public int ServerId {get;set;} public string Season {get;set;}=""; public int UserId {get;set;} public int Place {get;set;} public int Points {get;set;} public int Pearls {get;set;} public DateTime At {get;set;}=DateTime.UtcNow; }
public class SteamLink { public long Id {get;set;} public int UserId {get;set;} public string SteamId {get;set;}=""; public string PersonaName {get;set;}=""; public string AvatarUrl {get;set;}=""; public string ProfileUrl {get;set;}="";
 public bool IsPublic {get;set;} public int Level {get;set;} public int GameCount {get;set;} public long TotalMinutes {get;set;} public long TwoWeekMinutes {get;set;}
 public string GamesJson {get;set;}="[]"; public string RareJson {get;set;}=""; public string NowPlaying {get;set;}=""; public int NowAppId {get;set;}
 /* 1 cartão · 2 jogos · 4 conquistas · 8 jogando agora · 16 horas */ public int Prefs {get;set;}=15;
 public DateTime LinkedAt {get;set;}=DateTime.UtcNow; public DateTime? RefreshedAt {get;set;} public DateTime? SummaryAt {get;set;} public string LastError {get;set;}=""; }
public class UserItem { public long Id {get;set;} public int UserId {get;set;} public string ItemId {get;set;}=""; public int Serial {get;set;} public string Source {get;set;}="loja"; public string Note {get;set;}=""; public DateTime AcquiredAt {get;set;}=DateTime.UtcNow; }
/// <summary>v7.04: extrato de pérolas (toda entrada e saída, com o saldo depois).</summary>
public class PearlEntry { public long Id {get;set;} public int UserId {get;set;} public int Delta {get;set;} public int Balance {get;set;} public string Reason {get;set;}=""; public string Ref {get;set;}=""; public DateTime At {get;set;}=DateTime.UtcNow; }
/// <summary>v7.04: o que a pessoa já ganhou por atividade num dia (limites diários).</summary>
public class PearlDay { public long Id {get;set;} public int UserId {get;set;} public string Day {get;set;}=""; public bool Login {get;set;} public int Voice {get;set;} public int Msgs {get;set;} }
/// <summary>v7.04: história de um item único (forjado, entregue, presenteado).</summary>
public class ItemEvent { public long Id {get;set;} public string ItemId {get;set;}=""; public int Serial {get;set;} public int UserId {get;set;} public int? FromUserId {get;set;} public string Kind {get;set;}=""; public string Note {get;set;}=""; public DateTime At {get;set;}=DateTime.UtcNow; }
public class Friendship { public long Id {get;set;} public int RequesterUserId {get;set;} public int AddresseeUserId {get;set;} public string Status {get;set;}="Pending"; public DateTime CreatedAt {get;set;}=DateTime.UtcNow; public DateTime UpdatedAt {get;set;}=DateTime.UtcNow; }
public class UserBlock { public long Id {get;set;} public int BlockerUserId {get;set;} public int BlockedUserId {get;set;} public DateTime CreatedAt {get;set;}=DateTime.UtcNow; }
public class DirectConversation { public long Id {get;set;} public int User1Id {get;set;} public int User2Id {get;set;} public DateTime CreatedAt {get;set;}=DateTime.UtcNow; }
public class DirectMessage { public long Id {get;set;} public long ConversationId {get;set;} public int SenderUserId {get;set;} public string Type {get;set;}="Text"; public string Content {get;set;}=""; public DateTime CreatedAt {get;set;}=DateTime.UtcNow; /* v3.2 */ public long? ReplyToId {get;set;} public DateTime? EditedAt {get;set;} /* v3.3 */ public DateTime? PinnedAt {get;set;} /* v5.5 */ public DateTime? ExpiresAt {get;set;} /* v7.64 */ public long? StickerId {get;set;} }
/// <summary>v7.64: figurinha (imagem parada ou animada — WEBP/PNG/GIF/JPG até 1 MB — e, se quiser, um som que toca ao tocar nela).
/// Key = 32 letras do SHA-256 da imagem+som (a mesma figurinha enviada por duas pessoas é guardada uma vez só). Arquivos em Uploads/stickers.</summary>
public class Sticker { public long Id {get;set;} public string Key {get;set;}=""; public string ImageStored {get;set;}=""; public string ImageType {get;set;}="image/webp"; public bool Animated {get;set;} public string SoundStored {get;set;}=""; public string SoundType {get;set;}=""; public int SoundMs {get;set;} public int CreatedByUserId {get;set;} public DateTime CreatedAt {get;set;}=DateTime.UtcNow; }
/// <summary>v7.64: figurinhas guardadas por cada pessoa ("Minhas figurinhas").</summary>
public class UserSticker { public long Id {get;set;} public int UserId {get;set;} public long StickerId {get;set;} public DateTime CreatedAt {get;set;}=DateTime.UtcNow; }
// v3.2: reações (Scope "c" = mensagem de canal, "d" = mensagem direta) e última mensagem lida por canal
public class MessageReaction { public long Id {get;set;} public string Scope {get;set;}="c"; public long MessageId {get;set;} public int UserId {get;set;} public string Emoji {get;set;}=""; public DateTime CreatedAt {get;set;}=DateTime.UtcNow; }
public class ChannelReadState { public long Id {get;set;} public int ChannelId {get;set;} public int UserId {get;set;} public long LastReadMessageId {get;set;} public DateTime UpdatedAt {get;set;}=DateTime.UtcNow; }
public class DirectReadState { public long Id {get;set;} public long ConversationId {get;set;} public int UserId {get;set;} public long LastReadMessageId {get;set;} public DateTime UpdatedAt {get;set;}=DateTime.UtcNow; }
// v3.4: categorias de canais e cargos personalizados (cor, exibir separado, permissões)
public class ChannelCategory { public int Id {get;set;} public int ServerId {get;set;} public string Name {get;set;}=""; public int Position {get;set;} }
public class ServerRole { public int Id {get;set;} public int ServerId {get;set;} public string Name {get;set;}="novo cargo"; public string Color {get;set;}=""; public int Position {get;set;} public bool Hoist {get;set;} public long Permissions {get;set;} public DateTime CreatedAt {get;set;}=DateTime.UtcNow; }
public class MemberRole { public long Id {get;set;} public int ServerId {get;set;} public int UserId {get;set;} public int RoleId {get;set;} }
// v3.5: registro de auditoria do servidor (quem fez o quê), como no Discord
/// <summary>v7.40: quem foi marcado (@nome) em cada mensagem de canal — a contagem de menções não lê mais o texto das mensagens.</summary>
public class MessageMention { public long Id {get;set;} public int ChannelId {get;set;} public long MessageId {get;set;} public int UserId {get;set;} public DateTime At {get;set;}=DateTime.UtcNow; }
public class AuditEntry { public long Id {get;set;} public int ServerId {get;set;} public int ActorUserId {get;set;} public string Action {get;set;}=""; public int? TargetUserId {get;set;} public string Detail {get;set;}=""; public DateTime CreatedAt {get;set;}=DateTime.UtcNow; }
/// <summary>v5.6: erro capturado (no app de alguém, numa página de voz/chamada ou no próprio servidor). Erros iguais no mesmo dia viram uma linha com contador.</summary>
public class ErrorReport { public long Id {get;set;} public DateTime CreatedAt {get;set;}=DateTime.UtcNow; public DateTime LastAt {get;set;}=DateTime.UtcNow; public int Count {get;set;}=1; public string Source {get;set;}="app"; public string Kind {get;set;}=""; public string Area {get;set;}=""; public string Message {get;set;}=""; public string Stack {get;set;}=""; public string Context {get;set;}=""; public string Crumbs {get;set;}=""; public string AppVersion {get;set;}=""; public string Os {get;set;}=""; public int? UserId {get;set;} public string Session {get;set;}=""; public string Fingerprint {get;set;}=""; public int Users {get;set;}=1; }
/// <summary>v5.7: emoji personalizado do servidor (usado como :nome: nas mensagens e nas reações).</summary>
public class ServerEmoji { public int Id {get;set;} public int ServerId {get;set;} public string Name {get;set;}=""; public string Url {get;set;}=""; public int CreatedByUserId {get;set;} public DateTime CreatedAt {get;set;}=DateTime.UtcNow; }
/// <summary>v5.7: webhook de um canal — outros sistemas postam avisos; com OutgoingUrl vira um bot que recebe comandos.</summary>
public class Webhook { public int Id {get;set;} public int ServerId {get;set;} public int ChannelId {get;set;} public string Name {get;set;}=""; public string TokenHash {get;set;}=""; public int CreatedByUserId {get;set;} public DateTime CreatedAt {get;set;}=DateTime.UtcNow; public DateTime? LastUsedAt {get;set;} public string OutgoingUrl {get;set;}=""; public string CommandPrefix {get;set;}="!"; public string OutgoingSecret {get;set;}=""; }

/// <summary>v6.3: mensagem do VYRON (caixa "VYRON" na barra de servidores). Target: all, server, channel, user. Kind: text ou promo (cartão com imagem e botão).</summary>
public class Broadcast { public long Id {get;set;} public DateTime CreatedAt {get;set;}=DateTime.UtcNow; public int ByUserId {get;set;} public string Target {get;set;}="all";
 public int? ServerId {get;set;} public int? ChannelId {get;set;} public int? UserId {get;set;} public string Kind {get;set;}="text"; public string Title {get;set;}=""; public string Body {get;set;}="";
 public string? ImageUrl {get;set;} public string? ButtonText {get;set;} public string? ButtonUrl {get;set;} public DateTime? ExpiresAt {get;set;} public bool Deleted {get;set;} }
/// <summary>v6.3: até qual mensagem do VYRON a pessoa já leu (contador de não lidas).</summary>
public class BroadcastRead { public int UserId {get;set;} public long LastReadId {get;set;} }

/// <summary>v6.4: pedido de "esqueci a senha". Só o hash (SHA-256) do código fica no banco; vale 30 minutos e uma vez só.</summary>
public class PasswordReset { public long Id {get;set;} public int UserId {get;set;} public string TokenHash {get;set;}=""; public DateTime CreatedAt {get;set;}=DateTime.UtcNow;
 public DateTime ExpiresAt {get;set;} public DateTime? UsedAt {get;set;} public string IpPrefix {get;set;}=""; }
// v6.18: "fale com o VYRON" — perguntas, reclamações e opiniões; uma conversa por pessoa com a equipe (só a equipe vê)
public class FeedbackMessage { public long Id {get;set;} public int UserId {get;set;} public bool FromStaff {get;set;} public int? StaffUserId {get;set;} public string Kind {get;set;}="opiniao"; public string Text {get;set;}=""; public int? ServerId {get;set;} public string Client {get;set;}=""; public DateTime CreatedAt {get;set;}=DateTime.UtcNow; }
public class FeedbackThread { public int UserId {get;set;} public string Status {get;set;}="aberta"; public DateTime LastAt {get;set;}=DateTime.UtcNow; public string LastKind {get;set;}="opiniao"; public bool LastFromStaff {get;set;} public long StaffReadId {get;set;} public long UserReadId {get;set;} public int Count {get;set;} }
/// <summary>v7.77: conta de fora ligada a uma conta do VYRON (por enquanto só "google"). Subject = o "sub" do Google (não muda, nem se o e-mail mudar).</summary>
public class ExternalLogin { public long Id {get;set;} public int UserId {get;set;} public string Provider {get;set;}=""; public string Subject {get;set;}=""; public string Email {get;set;}=""; public bool CreatedAccount {get;set;} public DateTime CreatedAt {get;set;}=DateTime.UtcNow; public DateTime? LastUsedAt {get;set;} }
