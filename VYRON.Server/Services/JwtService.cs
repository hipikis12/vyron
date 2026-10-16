using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using Vyron.Server.Models;

namespace Vyron.Server.Services;

public class JwtService(IConfiguration c)
{
    /// <summary>Chave efetiva (Program.cs troca a de exemplo por uma aleatória guardada em Data/jwt.key).</summary>
    public static string SigningKey { get; set; } = "";

    /// <summary>v4.0: "manter conectado neste computador" — token de 30 dias, renovado toda vez que o app abre.</summary>
    public const int RememberHours = 24 * 30;

    /// <summary>v6.2: quanto tempo o token (e a sessão) vale.</summary>
    public TimeSpan Lifetime(bool remember) => TimeSpan.FromHours(remember ? RememberHours : Math.Clamp(c.GetValue<int?>("Jwt:ExpiryHours") ?? 168, 1, 24 * 30));

    public string Create(User u, bool remember = false, string? sid = null)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, u.Id.ToString()),
            new Claim(ClaimTypes.NameIdentifier, u.Id.ToString()),
            new Claim(ClaimTypes.Name, u.Username),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new Claim("tv", u.TokenVersion.ToString()),   // v3.5: sobe ao trocar a senha / sair de todos os dispositivos
            new Claim("rm", remember ? "1" : "0")          // v4.0: a renovação mantém o mesmo tipo de sessão
        }.ToList();
        if (!string.IsNullOrEmpty(sid)) claims.Add(new Claim("vsid", sid));   // v6.2: sessão ("vsid": "sid" seria renomeado ao ler o token) (lista de aparelhos, encerrar uma só)
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(c["Jwt:Issuer"], c["Jwt:Audience"], claims, expires: DateTime.UtcNow + Lifetime(remember), signingCredentials: creds));
    }
}
