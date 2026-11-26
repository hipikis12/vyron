using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Dtos;
using Vyron.Server.Models;

namespace Vyron.Server.Services;

/// <summary>v3.2: reações, prévia da mensagem respondida e nomes de autores (canais e DMs).</summary>
public sealed class MessageExtras(AppDbContext db, IConfiguration cfg, SiteConfig site)
{
    public async Task<Dictionary<long, List<ReactionDto>>> Reactions(string scope, IEnumerable<long> messageIds)
    {
        var ids = messageIds.Distinct().ToList();
        if (ids.Count == 0) return new();
        var rows = await db.MessageReactions.AsNoTracking().Where(r => r.Scope == scope && ids.Contains(r.MessageId)).OrderBy(r => r.Id).ToListAsync();
        return rows.GroupBy(r => r.MessageId).ToDictionary(g => g.Key,
            g => g.GroupBy(r => r.Emoji).Select(e => new ReactionDto(e.Key, e.Count(), e.Select(x => x.UserId).ToList())).ToList());
    }

    public async Task<List<ReactionDto>> ReactionsOf(string scope, long messageId) =>
        (await Reactions(scope, [messageId])).TryGetValue(messageId, out var l) ? l : new();

    public async Task<Dictionary<int, string>> Names(IEnumerable<int> userIds)
    {
        var ids = userIds.Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.Username }).ToListAsync();
        var profiles = await db.UserProfiles.AsNoTracking().Where(p => ids.Contains(p.UserId)).ToDictionaryAsync(p => p.UserId, p => p.DisplayName);
        return users.ToDictionary(u => u.Id, u => profiles.TryGetValue(u.Id, out var d) && !string.IsNullOrWhiteSpace(d) ? d : u.Username);
    }

    static string Snippet(string s) { s = s.Replace("\r", "").Replace('\n', ' '); return s.Length > 120 ? s[..120] + "…" : s; }

    /// <summary>Prévia das mensagens respondidas; mensagem apagada vira "Mensagem original excluída".</summary>
    public async Task<Dictionary<long, ReplyDto>> ChannelReplies(IEnumerable<long?> replyIds)
    {
        var ids = replyIds.Where(x => x != null).Select(x => x!.Value).Distinct().ToList();
        if (ids.Count == 0) return new();
        var rows = await db.Messages.AsNoTracking().Where(m => ids.Contains(m.Id)).Select(m => new { m.Id, m.UserId, m.Content, m.BotName, m.WebhookId }).ToListAsync();
        var names = await Names(rows.Select(r => r.UserId));
        // v5.7: resposta a uma mensagem de bot mostra o nome do bot
        var map = rows.ToDictionary(r => r.Id, r => new ReplyDto(r.Id, r.WebhookId != null ? -1 : r.UserId, r.WebhookId != null ? (r.BotName ?? "Bot") : names.TryGetValue(r.UserId, out var n) ? n : "Usuário", Snippet(r.Content)));
        foreach (var id in ids) if (!map.ContainsKey(id)) map[id] = new ReplyDto(id, 0, "", "Mensagem original excluída");
        return map;
    }

    public async Task<Dictionary<long, ReplyDto>> DirectReplies(IEnumerable<long?> replyIds)
    {
        var ids = replyIds.Where(x => x != null).Select(x => x!.Value).Distinct().ToList();
        if (ids.Count == 0) return new();
        var rows = await db.DirectMessages.AsNoTracking().Where(m => ids.Contains(m.Id)).Select(m => new { m.Id, m.SenderUserId, m.Content }).ToListAsync();
        var names = await Names(rows.Select(r => r.SenderUserId));
        var map = rows.ToDictionary(r => r.Id, r => new ReplyDto(r.Id, r.SenderUserId, names.TryGetValue(r.SenderUserId, out var n) ? n : "Usuário", Snippet(r.Content)));
        foreach (var id in ids) if (!map.ContainsKey(id)) map[id] = new ReplyDto(id, 0, "", "Mensagem original excluída");
        return map;
    }

    /// <summary>v5.5: mensagens temporárias — só estes prazos (minutos): 1 hora, 1 dia, 1 semana. 0 = não some.</summary>
    public static DateTime? ExpiryFrom(int minutes) => minutes is 60 or 1440 or 10080 ? DateTime.UtcNow.AddMinutes(minutes) : null;

    public async Task<List<DirectMessageDto>> DirectDtos(IReadOnlyList<DirectMessage> rows)
    {
        var reactions = await Reactions("d", rows.Select(r => r.Id));
        var replies = await DirectReplies(rows.Select(r => r.ReplyToId));
        var atts = await AttachmentsOf("d", rows.Select(r => r.Id));
        var stks = await Vyron.Server.Controllers.StickersController.Of(db, rows.Select(r => r.StickerId));   // v7.64
        return rows.Select(m => new DirectMessageDto(m.Id, m.ConversationId, m.SenderUserId, m.Type, m.Content, m.CreatedAt, m.ReplyToId,
            m.ReplyToId is long rid && replies.TryGetValue(rid, out var rp) ? rp : null, m.EditedAt,
            reactions.TryGetValue(m.Id, out var rs) ? rs : new(),
            atts.TryGetValue(m.Id, out var a) ? a : null, m.PinnedAt, m.ExpiresAt,
            m.StickerId is long sk && stks.TryGetValue(sk, out var sd) ? sd : null)).ToList();
    }

    // ── v3.3: anexos (canal "c" e DM "d") ──────────────────────
    public async Task<Dictionary<long, AttachmentDto>> AttachmentsOf(string scope, IEnumerable<long> messageIds)
    {
        var ids = messageIds.Distinct().ToList();
        if (ids.Count == 0) return new();
        var rows = await db.Attachments.AsNoTracking().Where(a => a.Scope == scope && ids.Contains(a.MessageId)).ToListAsync();
        // v6.21: áudio temporário — quem já ouviu (o app/web mostra "ouvido" e não deixa ouvir de novo)
        var onceIds = rows.Where(a => a.Once).Select(a => a.MessageId).ToList();
        var heard = onceIds.Count == 0 ? new Dictionary<long, List<int>>()
            : (await db.VoiceListens.AsNoTracking().Where(v => v.Scope == scope && onceIds.Contains(v.MessageId)).Select(v => new { v.MessageId, v.UserId }).ToListAsync())
                .GroupBy(v => v.MessageId).ToDictionary(g => g.Key, g => g.Select(v => v.UserId).ToList());
        // v6.22: "apagar depois de baixado" — quem já baixou
        var dlIds = rows.Where(a => a.DeleteMode.Length > 0).Select(a => a.Id).ToList();
        var dls = dlIds.Count == 0 ? new Dictionary<long, List<int>>()
            : (await db.FileDownloads.AsNoTracking().Where(d => dlIds.Contains(d.AttachmentId)).Select(d => new { d.AttachmentId, d.UserId }).ToListAsync())
                .GroupBy(d => d.AttachmentId).ToDictionary(g => g.Key, g => g.Select(d => d.UserId).ToList());
        return rows.GroupBy(a => a.MessageId).ToDictionary(g => g.Key, g => { var a = g.First(); return new AttachmentDto(a.Id, a.MessageId, a.OriginalName, a.StoredName, a.ContentType, a.Size,
            a.DurationMs, a.Waveform, a.Once, a.Gone, a.Once ? heard.GetValueOrDefault(a.MessageId) ?? new List<int>() : null,
            a.DeleteMode, a.DeleteMode.Length > 0 ? dls.GetValueOrDefault(a.Id) ?? new List<int>() : null); });
    }

    public string StorageRoot => Path.GetFullPath(cfg["Storage:Root"] ?? "Uploads");
    public long MaxUploadBytes => site.MaxUploadBytes;   // v5.10: definido no painel de administração

    /// <summary>Grava o arquivo enviado na pasta de uploads e devolve o nome interno.</summary>
    public async Task<string> SaveUpload(IFormFile file)
    {
        var root = StorageRoot; Directory.CreateDirectory(root);
        // v5.6.1: extensão limpa (só letras/números, até 10) — o nome interno nunca leva nada estranho do nome original
        if (file is StagedFile { Remote: true } rem) { rem.Finish(); return rem.RemoteKey; }   // v7.58: já está no R2 com o nome final
        var stored = NewStoredName(file.FileName);
        if (file is StagedFile staged) { staged.MoveTo(Path.Combine(root, stored)); return stored; }   // v6.18: chegou em pedaços — só move
        await using (var fs = File.Create(Path.Combine(root, stored))) await file.CopyToAsync(fs);
        return stored;
    }

    /// <summary>Nome interno novo (GUID + extensão limpa: só letras/números, até 10).</summary>
    public static string NewStoredName(string fileName)
    {
        var ext = Path.GetExtension(SecurityPolicy.CleanFileName(fileName)).TrimStart('.').ToLowerInvariant();
        ext = new string(ext.Where(char.IsAsciiLetterOrDigit).Take(10).ToArray());
        return $"{Guid.NewGuid():N}{(ext.Length > 0 ? "." + ext : "")}";
    }

    public void DeleteStored(string storedName) { try { File.Delete(Path.Combine(StorageRoot, storedName)); } catch { } R2Store.QueueDelete(storedName); }   // v7.57: e no R2, se estiver lá

    /// <summary>Mensagens de texto só podem ter tipos de texto (o cliente não cria avisos de fixação nem anexos falsos).</summary>
    public static string TextType(string? t) => t is "Text" or "Link" or "YouTube" or "Code" ? t : "Text";

    // ── v6.21: mensagem de áudio ───────────────────────────────
    public const int VoiceMaxMs = 15 * 60 * 1000;            // 15 minutos
    public const long VoiceMaxBytes = 25L * 1024 * 1024;     // 25 MB (Opus a 32 kbps: ~4 MB em 15 min)
    static readonly System.Text.RegularExpressions.Regex WaveRx = new("^[0-9a-v]{0,64}$", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Áudio gravado no app/web: confere duração, tipo e tamanho. Devolve o erro para a pessoa (ou null).</summary>
    public static string? VoiceCheck(IFormFile file, int voiceMs, string? waveform, string contentType)
    {
        if (voiceMs < 300 || voiceMs > VoiceMaxMs) return "O áudio precisa ter de 1 segundo a 15 minutos.";
        if (!contentType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase)) return "Mensagem de áudio precisa ser um arquivo de áudio.";
        if (file.Length > VoiceMaxBytes) return "Áudio grande demais (máximo 25 MB).";
        if (waveform != null && !WaveRx.IsMatch(waveform)) return "Áudio inválido.";
        return null;
    }

    /// <summary>Texto da mensagem de áudio (aparece em avisos, buscas e versões antigas do app).</summary>
    /// <summary>v7.73: foto/vídeo de visualização única (abre uma vez por pessoa, sem prévia, sem baixar). Até 100 MB.</summary>
    public static bool ViewOnceOk(string contentType, long size) => (contentType.StartsWith("image/") || contentType.StartsWith("video/")) && size <= 100L * 1024 * 1024;
    public static string ViewOnceText(string contentType) => contentType.StartsWith("video/") ? "🎬 Vídeo de visualização única" : "📷 Foto de visualização única";

    public static string VoiceText(bool once) => once ? "🎙 Áudio temporário (ouvir uma vez)" : "🎙 Mensagem de áudio";

    /// <summary>Áudio temporário que ninguém ouviu some em 14 dias (se não tiver um prazo menor).</summary>
    public static DateTime? VoiceExpiry(DateTime? chosen, bool once) => once ? (chosen is DateTime c && c < DateTime.UtcNow.AddDays(14) ? c : DateTime.UtcNow.AddDays(14)) : chosen;

    public static string TypeOf(string contentType) => contentType.StartsWith("video/") ? "Video" : contentType.StartsWith("image/") ? "Image" : "File";

    /// <summary>
    /// v7.54: tipo da mensagem olhando o arquivo que chegou. Imagem que o navegador não mostra (HEIC/HEIF) ou que não abre
    /// (cortada no meio, extensão trocada) vira "File" — antes aparecia uma imagem vazia na conversa e parecia enviada.
    /// Cada caso vai para /admin › Erros (sem o conteúdo, só tipo, extensão e tamanho).
    /// </summary>
    public string TypeOfStored(string contentType, string stored, long size)
    {
        var t = TypeOf(contentType);
        if (t != "Image") return t;
        var ct = contentType.ToLowerInvariant();
        string? why = null;
        if (ct.Contains("heic") || ct.Contains("heif")) why = "formato HEIC/HEIF (o navegador não mostra)";
        else
        {
            try
            {
                using var codec = SkiaSharp.SKCodec.Create(Path.Combine(StorageRoot, stored));
                if (codec == null || codec.Info.Width <= 0 || codec.Info.Height <= 0) why = "a imagem não abre (arquivo incompleto ou de outro tipo)";
            }
            catch (Exception ex) { why = "a imagem não abre: " + ex.GetType().Name; }
        }
        if (why == null) return t;
        ErrorSink.CaptureMessage("warning", "upload: imagem", "Imagem enviada virou arquivo: " + why,
            $"tipo {ErrorSink.Clip(contentType, 60)} • extensão {Path.GetExtension(stored)} • {size / 1024} KB");
        return "File";
    }

    /// <summary>Filtros da busca no estilo do Discord: from:usuario, in:canal, has:file|image|video|link|pin e palavras soltas.</summary>
    public sealed record SearchQuery(List<string> Terms, string? From, string? In, HashSet<string> Has);

    public static SearchQuery ParseSearch(string? q)
    {
        var terms = new List<string>(); string? from = null, inCh = null; var has = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(q ?? "", "\"([^\"]+)\"|(\\S+)"))
        {
            var t = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
            var i = t.IndexOf(':');
            var key = i > 0 ? t[..i].ToLowerInvariant() : "";
            var val = i > 0 ? t[(i + 1)..].TrimStart('@', '#') : "";
            if (key == "from" && val.Length > 0) from = val;
            else if (key == "in" && val.Length > 0) inCh = val;
            else if (key == "has" && val.Length > 0) has.Add(val);
            else if (t.Length > 0 && terms.Count < 8) terms.Add(t);
        }
        return new SearchQuery(terms, from, inCh, has);
    }

    public static string LikePattern(string term) => "%" + term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

    /// <summary>Alterna a reação do usuário (adiciona se não tem, remove se tem). Limite de 20 emojis diferentes por mensagem.</summary>
    public async Task<List<ReactionDto>> Toggle(string scope, long messageId, int userId, string emoji)
    {
        var existing = await db.MessageReactions.FirstOrDefaultAsync(r => r.Scope == scope && r.MessageId == messageId && r.UserId == userId && r.Emoji == emoji);
        if (existing != null) db.MessageReactions.Remove(existing);
        else
        {
            var distinct = await db.MessageReactions.Where(r => r.Scope == scope && r.MessageId == messageId).Select(r => r.Emoji).Distinct().CountAsync();
            var already = await db.MessageReactions.AnyAsync(r => r.Scope == scope && r.MessageId == messageId && r.Emoji == emoji);
            if (distinct >= 20 && !already) throw new InvalidOperationException("Limite de reações diferentes nesta mensagem.");
            db.MessageReactions.Add(new MessageReaction { Scope = scope, MessageId = messageId, UserId = userId, Emoji = emoji });
        }
        await db.SaveChangesAsync();
        return await ReactionsOf(scope, messageId);
    }

    public static bool ValidEmoji(string? e) => !string.IsNullOrWhiteSpace(e) && e.Length <= 16 && !e.Any(char.IsLetterOrDigit);
}
