using System.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Vyron.Server.Controllers;

/// <summary>
/// v6.76 — Teste de envio da versão web: antes de transmitir a tela, o navegador manda alguns MB de dados aleatórios (até 6 MB)
/// e mede quanto a internet da pessoa consegue enviar. O servidor só lê e joga fora (nada é guardado).
/// • Só com login; no máximo 8 MB por pedido e 12 testes a cada 10 minutos por pessoa.
/// </summary>
[ApiController]
public sealed class NetTestController : ControllerBase
{
    public const long MaxBytes = 8L * 1024 * 1024;

    [Authorize, EnableRateLimiting("nettest"), RequestSizeLimit(MaxBytes), HttpPost("api/net/up")]
    public async Task<IActionResult> Up(CancellationToken ct)
    {
        if (Request.ContentLength is long len && len > MaxBytes) return StatusCode(413);
        var buf = new byte[64 * 1024];
        long total = 0; var sw = Stopwatch.StartNew();
        try
        {
            int n;
            while ((n = await Request.Body.ReadAsync(buf, ct)) > 0)
            {
                total += n;
                if (total > MaxBytes) return StatusCode(413);
            }
        }
        catch (OperationCanceledException) { return new EmptyResult(); }   // o navegador parou de mandar (tempo esgotado do teste)
        catch (Microsoft.AspNetCore.Http.BadHttpRequestException) { return new EmptyResult(); }
        catch (IOException) { return new EmptyResult(); }   // conexão cortada no meio
        return Ok(new { bytes = total, ms = sw.ElapsedMilliseconds });
    }
}
