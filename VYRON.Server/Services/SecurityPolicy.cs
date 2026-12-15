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
        if (name.Equals("all", StringComparison.OrdinalIgnoreCase)) return "Esse nome é reservado (@all marca todos do canal). Escolha outro.";   // v7.75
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
        if (Common.Contains(password) || CommonPasswords.IsCommon(password)) return CommonPasswords.Message;
        if (password.Equals(username, StringComparison.OrdinalIgnoreCase)) return "A senha não pode ser igual ao nome de usuário.";
        if (password.Distinct().Count() < 4) return "Use uma senha com mais variedade de caracteres.";
        return null;
    }

    public const int BcryptWorkFactor = 12;

    /// <summary>
    /// v7.25 — Senhas comuns e vazadas (NIST SP 800-63B-4 / OWASP A07): ~98 mil senhas das listas públicas do SecLists
    /// (inclui a do português) + palavras comuns no Brasil, dentro do próprio servidor (nenhum serviço de fora é consultado).
    /// Recusa também "palavra comum + números/símbolos" (flamengo2026, @gabriel123, s3nha!) — o jeito mais comum de
    /// "fortalecer" uma senha fraca. Vale só ao criar ou trocar a senha: quem já tem conta continua entrando normalmente.
    /// </summary>
    public static class CommonPasswords
    {
        public const string Message = "Essa senha é muito comum ou fácil de adivinhar (aparece nas listas de senhas vazadas). Use uma frase com 3 ou 4 palavras, ou misture palavras que não combinam.";
        static readonly Lazy<HashSet<string>> List = new(Load);

        static HashSet<string> Load()
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                using var s = typeof(CommonPasswords).Assembly.GetManifestResourceStream("senhas-comuns.txt.gz");
                if (s == null) return set;
                using var gz = new System.IO.Compression.GZipStream(s, System.IO.Compression.CompressionMode.Decompress);
                using var rd = new StreamReader(gz, Encoding.UTF8);
                string? line;
                while ((line = rd.ReadLine()) != null) if (line.Length > 0) set.Add(line);
            }
            catch { }
            return set;
        }

        /// <summary>Quantas senhas a lista tem (0 = a lista não carregou).</summary>
        public static int Count => List.Value.Count;

        public static bool IsCommon(string password)
        {
            var set = List.Value;
            if (set.Count == 0) return false;
            var p = password.Trim().ToLowerInvariant();
            if (set.Contains(p)) return true;
            // núcleo: tira números/símbolos do começo e do fim ("@gabriel123!" → "gabriel")
            int a = 0, b = p.Length;
            while (a < b && !char.IsLetter(p[a])) a++;
            while (b > a && !char.IsLetter(p[b - 1])) b--;
            if (b - a < 4) return false;   // só números/símbolos: a lista já pega as sequências conhecidas (12345678...)
            var core = p[a..b];
            if (core.Length < p.Length && set.Contains(core)) return true;
            var leet = Leet(core);                          // s3nh4 → senha
            if (leet != core && set.Contains(leet)) return true;
            var whole = Leet(p);
            return whole != p && set.Contains(whole);
        }

        static string Leet(string s)
        {
            var c = s.ToCharArray();
            for (int i = 0; i < c.Length; i++)
                c[i] = c[i] switch { '4' or '@' => 'a', '3' => 'e', '1' or '!' => 'i', '0' => 'o', '5' or '$' => 's', '7' => 't', _ => c[i] };
            return new string(c);
        }
    }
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

    /// <summary>
    /// v7.25 — Arquivos que rodam programa ao abrir (ou documento com macro). Não são proibidos: o chat mostra o aviso
    /// "só abra se confiar em quem mandou" e o dono do servidor pode bloquear o envio nos canais (Avisos e arquivos).
    /// A mesma lista está em wwwroot/app/app.js e VYRON/Web/chat.html (EXEC).
    /// </summary>
    public static readonly HashSet<string> ExecutableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".msix", ".msixbundle", ".appx", ".appxbundle", ".bat", ".cmd", ".ps1", ".psm1", ".js", ".jar", ".dll", ".sys", ".reg",
        ".apk", ".xapk", ".sh", ".run", ".appimage", ".deb", ".rpm", ".dmg", ".pkg", ".command", ".iso", ".img", ".vhd", ".vhdx",
        ".docm", ".xlsm", ".pptm", ".scr", ".pif", ".com", ".hta", ".lnk", ".vbs", ".vbe", ".jse", ".wsf", ".wsh", ".cpl", ".msc"
    };
    public static bool IsExecutable(string fileName) => ExecutableExtensions.Contains(Path.GetExtension(fileName ?? ""));
    public const string ExecutableBlocked = "Este servidor não aceita arquivos executáveis (.exe, .msi, .bat, .ps1, .apk...). Mande compactado só se o dono permitir, ou por mensagem direta.";

    /// <summary>O dono bloqueou executáveis neste servidor?</summary>
    public static async Task<bool> ServerBlocksExecutables(AppDbContext db, int? serverId) =>
        serverId is int sid && await db.Servers.AsNoTracking().AnyAsync(s => s.Id == sid && s.BlockExecutables);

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
