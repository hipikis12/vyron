using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Vyron.Server.Data;
using Vyron.Server.Models;

namespace Vyron.Server.Services;

/// <summary>
/// v3.5 — Regras de segurança num lugar só: nomes de usuário, senhas, limites de texto,
/// tipos de arquivo aceitos e a "versão do token" usada para derrubar sessões antigas.
/// </summary>
public static class SecurityPolicy
{
    public const int MaxMessageLength = 4000;
    public const int MaxFailedLogins = 5;
    public static readonly TimeSpan Lockout = TimeSpan.FromMinutes(15);

    static readonly Regex UsernameRx = new("^[A-Za-z0-9_.]{3,32}$");

    /// <summary>Letras sem acento, números, ponto e sublinhado (o nome também vira id da sala de voz no TRTC).</summary>
    public static string? UsernameProblem(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Escolha um nome de usuário.";
        if (!UsernameRx.IsMatch(name)) return "O usuário deve ter de 3 a 32 caracteres: letras sem acento, números, ponto ou sublinhado.";
        if (name.StartsWith('.') || name.EndsWith('.') || name.Contains("..")) return "O usuário não pode começar/terminar com ponto nem ter dois pontos seguidos.";
        return null;
    }

    static readonly HashSet<string> Common = new(StringComparer.OrdinalIgnoreCase)
    {
        "12345678", "123456789", "1234567890", "password", "senha123", "senha1234", "qwerty123", "11111111", "00000000",
        "abcd1234", "12341234", "iloveyou", "admin123", "brasil123", "senhasenha", "87654321", "q1w2e3r4", "aaaaaaaa"
    };

    /// <summary>v5.8: e-mail válido (formato simples, até 254 caracteres). Devolve o e-mail em minúsculas em <paramref name="normalized"/>.</summary>
    public static string? EmailProblem(string? email, out string normalized)
    {
        normalized = (email ?? "").Trim().ToLowerInvariant();
        if (normalized.Length == 0) return "Informe o seu e-mail.";
        if (normalized.Length > 254 || !EmailRx.IsMatch(normalized)) return "Esse e-mail não parece válido (ex.: nome@exemplo.com).";
        return null;
    }
    static readonly System.Text.RegularExpressions.Regex EmailRx = new(@"^[a-z0-9._%+\-]{1,64}@[a-z0-9](?:[a-z0-9\-]{0,61}[a-z0-9])?(?:\.[a-z0-9](?:[a-z0-9\-]{0,61}[a-z0-9])?)+$");

    public static string? PasswordProblem(string? password, string username)
    {
        if (string.IsNullOrEmpty(password) || password.Length < 8) return "A senha precisa ter pelo menos 8 caracteres.";
        if (Encoding.UTF8.GetByteCount(password) > 72) return "A senha pode ter no máximo 72 caracteres.";   // limite do BCrypt
        if (Common.Contains(password)) return "Essa senha é muito comum. Escolha outra.";
        if (password.Equals(username, StringComparison.OrdinalIgnoreCase)) return "A senha não pode ser igual ao nome de usuário.";
        if (password.Distinct().Count() < 4) return "Use uma senha com mais variedade de caracteres.";
        return null;
    }

    public const int BcryptWorkFactor = 12;
    /// <summary>Hash fixo para comparar quando o usuário não existe (o tempo de resposta não revela se a conta existe).</summary>
    public static readonly string DummyHash = BCrypt.Net.BCrypt.HashPassword("dummy-password-for-timing", BcryptWorkFactor);

    // ── versão do token (cache curto para não ir ao banco em toda requisição) ──
    static readonly ConcurrentDictionary<int, (int Version, bool Disabled, DateTime Loaded)> Tokens = new();

    public static async Task<bool> TokenIsCurrent(AppDbContext db, int userId, int version)
    {
        bool cached = Tokens.TryGetValue(userId, out var t);
        if (!cached || DateTime.UtcNow - t.Loaded > TimeSpan.FromSeconds(30))
        {
            try
            {
                var u = await db.Users.AsNoTracking().Where(x => x.Id == userId).Select(x => new { x.TokenVersion, x.Disabled }).FirstOrDefaultAsync();
                if (u == null) return false;
                t = (u.TokenVersion, u.Disabled, DateTime.UtcNow);
                Tokens[userId] = t;
            }
            catch (Exception e) when (DbGate.IsDbDown(e))
            {
                // v6.17: o banco piscou — quem já estava conectado continua (vale o que se sabia da conta; sem nada guardado, vale o
                // próprio token, que é assinado pelo servidor). A conferência completa volta sozinha quando o banco responder.
                DbGate.Saw(e);
                return !cached || (!t.Disabled && t.Version == version);
            }
        }
        return !t.Disabled && t.Version == version;
    }

    public static void Forget(int userId) => Tokens.TryRemove(userId, out _);

    // ── arquivos ───────────────────────────────────────────────
    static readonly HashSet<string> SafeInline = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/png", "image/jpeg", "image/gif", "image/webp", "image/bmp",
        "video/mp4", "video/webm", "video/quicktime", "audio/mpeg", "audio/ogg", "audio/wav", "audio/webm", "audio/mp4", "audio/aac", "application/pdf", "text/plain"
    };

    /// <summary>Só tipos que o navegador mostra sem rodar código; o resto vira download (SVG/HTML podem ter script).</summary>
    public static string SafeContentType(string? contentType)
    {
        var ct = (contentType ?? "").Split(';')[0].Trim().ToLowerInvariant();
        return SafeInline.Contains(ct) ? ct : "application/octet-stream";
    }

    static readonly string[] DefaultBlocked = { ".scr", ".pif", ".com", ".hta", ".lnk", ".vbs", ".vbe", ".jse", ".wsf", ".wsh", ".cpl", ".msc" };

    public static bool BlockedExtension(IConfiguration cfg, string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        var list = cfg.GetSection("Security:BlockedExtensions").Get<string[]>() ?? DefaultBlocked;
        return list.Any(x => x.Equals(ext, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Nome de arquivo limpo (sem caminho, sem caracteres de controle, até 180 caracteres).</summary>
    public static string CleanFileName(string? name)
    {
        var n = Path.GetFileName(name ?? "arquivo");
        n = new string(n.Where(c => !char.IsControl(c) && !Path.GetInvalidFileNameChars().Contains(c)).ToArray()).Trim();
        if (n.Length == 0) n = "arquivo";
        if (n.Length > 180) n = n[..150] + Path.GetExtension(n);
        return n;
    }
}

/// <summary>v3.5 — Grava o registro de auditoria do servidor.</summary>
public sealed class AuditLog(AppDbContext db)
{
    public async Task Add(int serverId, int actorId, string action, int? targetUserId = null, string detail = "")
    {
        db.AuditEntries.Add(new AuditEntry { ServerId = serverId, ActorUserId = actorId, Action = action, TargetUserId = targetUserId, Detail = detail.Length > 300 ? detail[..300] : detail });
        await db.SaveChangesAsync();
    }
}
