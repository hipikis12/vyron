using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Vyron.Server.Controllers;

/// <summary>
/// v6.4 — Baixar o app para Windows pela web (página /baixar). v7.09: + Linux (AppImage, .deb) e macOS (.dmg).
///  • O instalador é o mesmo que o publish-release.ps1 gera (Velopack, assinado se houver certificado) e o deploy envia para Releases.
///  • Só por HTTPS (HSTS), sempre como anexo (nunca abre no navegador), sem cache velho, com limite de downloads por IP.
///  • A página mostra versão, tamanho, data e o SHA-256 do arquivo para conferir — e /download/VYRON-Setup.exe.sha256 em texto.
/// </summary>
[ApiController, AllowAnonymous]
public sealed class DownloadController(IConfiguration cfg) : ControllerBase
{
    static readonly ConcurrentDictionary<string, (DateTime Stamp, long Len, string Sha)> Hashes = new();
    static readonly string[] Names = { "VYRON-win-Setup.exe", "VYRON-Setup.exe" };

    string Root => Path.GetFullPath(cfg["Updates:Root"] ?? "Releases");

    FileInfo? Setup()
    {
        foreach (var n in Names) { var f = new FileInfo(Path.Combine(Root, n)); if (f.Exists && f.Length > 0) return f; }
        return null;
    }

    /// <summary>Versão mais nova no releases.win.json do Velopack (ou "" se não achar).</summary>
    string Version()
    {
        try
        {
            var p = Path.Combine(Root, "releases.win.json");
            if (!System.IO.File.Exists(p)) return "";
            var assets = JsonNode.Parse(System.IO.File.ReadAllText(p))?["Assets"] as JsonArray;
            return assets?.Select(a => (string?)a?["Version"]).Where(v => v != null && System.Version.TryParse(v.Split('-')[0], out _))
                .OrderByDescending(v => System.Version.Parse(v!.Split('-')[0])).FirstOrDefault() ?? "";
        }
        catch { return ""; }
    }

    static string Sha256(FileInfo f)
    {
        var key = f.FullName;
        if (Hashes.TryGetValue(key, out var h) && h.Stamp == f.LastWriteTimeUtc && h.Len == f.Length) return h.Sha;
        using var s = f.OpenRead();
        var sha = Convert.ToHexString(SHA256.HashData(s));
        Hashes[key] = (f.LastWriteTimeUtc, f.Length, sha);
        return sha;
    }

    [HttpGet("api/download/info"), DisableRateLimiting]
    public IActionResult Info()
    {
        Response.Headers.CacheControl = "no-cache";
        var f = Setup();
        var desktop = DesktopInfo();   // v7.09: Linux e macOS
        if (f == null) return Ok(new { available = false, desktop });
        return Ok(new
        {
            available = true, version = Version(), size = f.Length, date = f.LastWriteTimeUtc, sha256 = Sha256(f),
            signed = cfg.GetValue<bool?>("Updates:Signed") ?? false, publisher = cfg["Updates:Publisher"] ?? "",
            url = "/download/VYRON-Setup.exe", requirements = "Windows 10 ou 11 (64 bits)", desktop
        });
    }

    [HttpGet("download/VYRON-Setup.exe"), EnableRateLimiting("download")]
    public IActionResult Get()
    {
        var f = Setup();
        if (f == null) return NotFound("O instalador ainda não foi publicado neste servidor.");
        if (Vyron.Server.Services.R2Public.UrlFor(cfg, f.Name) is { } r2) { Response.Headers.CacheControl = "no-cache"; return Redirect(r2); }   // v7.56: sai do R2 se configurado
        var v = Version();
        Response.Headers.CacheControl = "no-cache";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["X-Download-Options"] = "noopen";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        Response.Headers["Digest"] = "sha-256=" + Convert.ToBase64String(Convert.FromHexString(Sha256(f)));
        return PhysicalFile(f.FullName, "application/vnd.microsoft.portable-executable", "VYRON-Setup" + (v.Length > 0 ? "-" + v : "") + ".exe", enableRangeProcessing: true);
    }

    // ── v7.09: app para Linux e macOS (VYRON.Desktop, Electron) — arquivos em Releases/desktop (nomes fixos) ──
    static readonly Dictionary<string, (string Os, string Kind, string Mime, string Req)> DesktopFiles = new(StringComparer.Ordinal)
    {
        ["VYRON-linux-x86_64.AppImage"] = ("linux", "appimage", "application/vnd.appimage", "Linux 64 bits (Ubuntu 22.04+, Fedora, Mint, Debian 12+…)"),
        ["VYRON-linux-amd64.deb"] = ("linux", "deb", "application/vnd.debian.binary-package", "Ubuntu, Debian, Mint e Pop!_OS (64 bits)"),
        ["VYRON-mac-universal.dmg"] = ("mac", "dmg", "application/x-apple-diskimage", "macOS 12 ou mais novo (Apple Silicon e Intel)"),
    };
    string DesktopDir => Path.Combine(Root, "desktop");
    FileInfo? DesktopFile(string name)
    {
        if (!DesktopFiles.ContainsKey(name)) return null;   // só os nomes conhecidos (nada de caminho vindo do pedido)
        var f = new FileInfo(Path.Combine(DesktopDir, name));
        return f.Exists && f.Length > 0 ? f : null;
    }
    object? DesktopInfo()
    {
        var files = DesktopFiles.Select(kv => (kv.Key, kv.Value, F: DesktopFile(kv.Key))).Where(x => x.F != null).ToList();
        if (files.Count == 0) return null;
        string ver = "";
        try { var vp = Path.Combine(DesktopDir, "version.txt"); if (System.IO.File.Exists(vp)) ver = System.IO.File.ReadAllText(vp).Trim(); } catch { }
        if (!System.Text.RegularExpressions.Regex.IsMatch(ver, @"^\d+\.\d+\.\d+$")) ver = "";
        return new
        {
            version = ver,
            files = files.Select(x => new { os = x.Value.Os, kind = x.Value.Kind, name = x.Key, url = "/download/desktop/" + x.Key, size = x.F!.Length, date = x.F.LastWriteTimeUtc, sha256 = Sha256(x.F), requirements = x.Value.Req })
        };
    }

    [HttpGet("download/desktop/{file}"), EnableRateLimiting("download")]
    public IActionResult Desktop(string file)
    {
        var f = DesktopFile(file);
        if (f == null) return NotFound("Esta versão ainda não foi publicada neste servidor.");
        if (Vyron.Server.Services.R2Public.UrlFor(cfg, file) is { } r2) { Response.Headers.CacheControl = "no-cache"; return Redirect(r2); }   // v7.56
        Response.Headers.CacheControl = "no-cache";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        Response.Headers["Digest"] = "sha-256=" + Convert.ToBase64String(Convert.FromHexString(Sha256(f)));
        return PhysicalFile(f.FullName, DesktopFiles[file].Mime, file, enableRangeProcessing: true);
    }

    [HttpGet("download/VYRON-Setup.exe.sha256"), DisableRateLimiting]
    public IActionResult Hash()
    {
        var f = Setup();
        if (f == null) return NotFound();
        Response.Headers.CacheControl = "no-cache";
        return Content(Sha256(f).ToLowerInvariant() + "  VYRON-Setup.exe\n", "text/plain; charset=utf-8");
    }
}
