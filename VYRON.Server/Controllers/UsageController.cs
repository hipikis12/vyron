using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Vyron.Server.Services;

namespace Vyron.Server.Controllers;

/// <summary>
/// v5.11 — Outras VPS mandam o uso delas para cá (script deploy/usage-agent.sh), para aparecerem no painel.
/// Protegido pelo token Usage:NodeToken (em /etc/vyron.env: Usage__NodeToken=...). Sem token configurado, fica desligado.
/// </summary>
[ApiController]
public sealed class UsageController(UsageMonitor usage, IConfiguration cfg) : ControllerBase
{
    public sealed record Report(string Node, string? Role, double CpuPct, double MemPct, long MemUsedMb, long MemTotalMb, double NetInMbps, double NetOutMbps, double DiskPct, double Load1);

    [AllowAnonymous, HttpPost("api/usage/report"), EnableRateLimiting("diag"), RequestSizeLimit(16 * 1024)]
    public IActionResult Post([FromBody] Report r)
    {
        var want = cfg["Usage:NodeToken"] ?? "";
        var got = Request.Headers["X-Vyron-Node-Token"].ToString();
        if (want.Length < 16 || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(want), Encoding.UTF8.GetBytes(got)))
            return Unauthorized();
        static double P(double v) => double.IsFinite(v) ? Math.Clamp(v, 0, 100) : 0;
        static double N(double v) => double.IsFinite(v) ? Math.Clamp(v, 0, 1_000_000) : 0;
        usage.Report(r.Node, r.Role ?? "", new UsageMonitor.Sample(DateTime.UtcNow, P(r.CpuPct), P(r.MemPct), Math.Max(0, r.MemUsedMb), Math.Max(0, r.MemTotalMb),
            N(r.NetInMbps), N(r.NetOutMbps), P(r.DiskPct), N(r.Load1)));
        return NoContent();
    }
}
