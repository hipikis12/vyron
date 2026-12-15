using System.Text.RegularExpressions;

namespace Vyron.Server.Services;

/// <summary>
/// v7.56 — arquivos grandes e públicos (pacotes de atualização e instaladores) podem sair direto do Cloudflare R2
/// (domínio próprio do bucket) em vez de passar pelo servidor. Desligado por padrão: só age com R2:PublicBase preenchido
/// (ex.: https://arquivos.seudominio.com). O bucket tem a MESMA estrutura da pasta Releases (nomes iguais).
/// O arquivo de lista do Velopack (releases.win.json) e os .sha256 continuam sempre no servidor — a lista é o que manda.
/// Nada secreto aqui: só um endereço público. O bucket de cópias de segurança (vyron-backup) nunca entra nisso.
/// </summary>
public static class R2Public
{
    static readonly Regex Safe = new(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,150}$", RegexOptions.Compiled);

    /// <summary>Base https configurada (sem barra no fim) ou null.</summary>
    public static string? Base(IConfiguration cfg)
    {
        var s = (cfg["R2:PublicBase"] ?? "").Trim().TrimEnd('/');
        return s.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(s, UriKind.Absolute, out var u) && string.IsNullOrEmpty(u.Query) && string.IsNullOrEmpty(u.Fragment) ? s : null;
    }

    /// <summary>Endereço no R2 para um arquivo de Releases, ou null para continuar servindo daqui.</summary>
    public static string? UrlFor(IConfiguration cfg, string name)
    {
        var b = Base(cfg);
        if (b == null || !Safe.IsMatch(name) || name.Contains("..")) return null;
        var big = name.EndsWith(".nupkg", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
               || name.EndsWith(".AppImage", StringComparison.Ordinal) || name.EndsWith(".deb", StringComparison.Ordinal) || name.EndsWith(".dmg", StringComparison.Ordinal)
               || name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        return big ? b + "/" + name : null;
    }
}
