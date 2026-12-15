using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;

namespace Vyron;

/// <summary>
/// v6.72 — O complemento do Estúdio (a página, o leitor do chat do TikTok, o pacote 3D e as peças da cidade) num .zip
/// separado do app. Esta parte não depende do resto do VYRON (o teste do CI usa o mesmo arquivo).
/// • O SHA-256 do .zip certo vem gravado DENTRO do app na compilação: o servidor só entrega; se o arquivo não for
///   exatamente aquele, nada é instalado.
/// • Na instalação: sem caminho estranho (.., absoluto, ":"), no máximo 2000 arquivos e 150 MB, e precisa ter studio.html.
/// • Instala numa pasta temporária e só troca no fim (não fica pela metade); as versões antigas são apagadas.
/// </summary>
internal static class StudioPackCore
{
    public const long MaxZip = 60L * 1024 * 1024;
    public const long MaxUnpacked = 150L * 1024 * 1024;
    public const int MaxEntries = 2000;

    public static string Id(string sha256) => sha256.ToLowerInvariant()[..16];

    public static string FileHash(string path)
    {
        using var f = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(f)).ToLowerInvariant();
    }

    public static bool IsInstalled(string root, string sha256)
    {
        try
        {
            var dir = Path.Combine(root, Id(sha256));
            var ok = Path.Combine(dir, "ok.txt");
            return File.Exists(ok) && string.Equals(File.ReadAllText(ok).Trim(), sha256.Trim(), StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(dir, "studio.html"));
        }
        catch { return false; }
    }

    /// <summary>Instala o .zip (conferindo o SHA-256). Devolve null (deu certo) ou o erro para a pessoa.</summary>
    public static string? InstallFromZip(string zipPath, string sha256, string root)
    {
        sha256 = (sha256 ?? "").Trim().ToLowerInvariant();
        if (sha256.Length != 64) return "Este VYRON não sabe qual é o Estúdio certo (compilação sem o complemento).";
        try { if (FileHash(zipPath) != sha256) return "O arquivo do Estúdio não confere (SHA-256 diferente). Nada foi instalado."; }
        catch (Exception ex) { return "Não deu para ler o arquivo do Estúdio: " + ex.Message; }
        var dir = Path.Combine(root, Id(sha256));
        var tmp = dir + ".tmp";
        try
        {
            Directory.CreateDirectory(root);
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            Directory.CreateDirectory(tmp);
            var full = Path.GetFullPath(tmp).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            using (var z = ZipFile.OpenRead(zipPath))
            {
                if (z.Entries.Count > MaxEntries) return Fail(tmp, "O arquivo do Estúdio tem arquivos demais.");
                long total = 0;
                foreach (var e in z.Entries)
                {
                    var rel = e.FullName.Replace('\\', '/');
                    if (rel.EndsWith("/")) continue;   // pasta
                    if (rel.StartsWith("/") || rel.Contains("..") || rel.Contains(':') || rel.Length > 260) return Fail(tmp, "O arquivo do Estúdio tem um caminho estranho.");
                    var target = Path.GetFullPath(Path.Combine(tmp, rel.Replace('/', Path.DirectorySeparatorChar)));
                    if (!target.StartsWith(full, StringComparison.OrdinalIgnoreCase)) return Fail(tmp, "O arquivo do Estúdio tem um caminho estranho.");
                    total += Math.Max(0, e.Length);
                    if (total > MaxUnpacked) return Fail(tmp, "O arquivo do Estúdio é grande demais.");
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    e.ExtractToFile(target, true);
                }
            }
            if (!File.Exists(Path.Combine(tmp, "studio.html"))) return Fail(tmp, "O arquivo do Estúdio está incompleto.");
            File.WriteAllText(Path.Combine(tmp, "ok.txt"), sha256);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.Move(tmp, dir);
            foreach (var old in Directory.GetDirectories(root))   // as versões antigas saem
                if (!string.Equals(Path.GetFullPath(old).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                    try { Directory.Delete(old, true); } catch { }
            return null;
        }
        catch (Exception ex) { return Fail(tmp, "Não deu para instalar o Estúdio: " + ex.Message); }
    }

    static string Fail(string tmp, string msg) { try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { } return msg; }

    /// <summary>Baixa para dest (no máximo MaxZip). Devolve null ou o erro para a pessoa.</summary>
    public static async Task<string?> Download(HttpClient http, string url, string dest, IProgress<int>? progress, CancellationToken ct)
    {
        try
        {
            using var res = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (res.StatusCode == System.Net.HttpStatusCode.NotFound) return "O Estúdio desta versão ainda não está no servidor. Tente de novo mais tarde.";
            if (!res.IsSuccessStatusCode) return $"O servidor não entregou o Estúdio (erro {(int)res.StatusCode}).";
            var len = res.Content.Headers.ContentLength;
            if (len > MaxZip) return "O arquivo do Estúdio é grande demais.";
            await using var s = await res.Content.ReadAsStreamAsync(ct);
            await using var f = File.Create(dest);
            var buf = new byte[81920];
            long got = 0; int n;
            while ((n = await s.ReadAsync(buf, ct)) > 0)
            {
                got += n;
                if (got > MaxZip) return "O arquivo do Estúdio é grande demais.";
                await f.WriteAsync(buf.AsMemory(0, n), ct);
                if (len > 0) progress?.Report((int)Math.Min(100, got * 100 / len.Value));
            }
            return null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return ""; }
        catch (OperationCanceledException) { return "O download do Estúdio demorou demais."; }
        catch (Exception ex) { return "Não deu para baixar o Estúdio: " + ex.Message; }
    }
}
