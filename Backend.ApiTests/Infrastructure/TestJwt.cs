using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace Backend.ApiTests.Infrastructure;

/// <summary>
/// Tworzy tokeny JWT dokładnie tak jak AuthController.CreateToken.
/// Parametry pozwalają zbudować tokeny celowo błędne (zły klucz, wystawca, odbiorca, wygasłe).
/// </summary>
public static class TestJwt
{
    public static string Create(
        int userId,
        string username,
        string role,
        string key = NaukaLinuxApiFactory.JwtKey,
        string issuer = NaukaLinuxApiFactory.JwtIssuer,
        string audience = NaukaLinuxApiFactory.JwtAudience,
        DateTime? expires = null)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new(ClaimTypes.Name, username),
            new(ClaimTypes.Role, role)
        };

        var expiresAt = expires ?? DateTime.UtcNow.AddHours(1);

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            IssuedAt = expiresAt.AddHours(-2),
            NotBefore = expiresAt.AddHours(-2),
            Expires = expiresAt,
            Issuer = issuer,
            Audience = audience,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)),
                SecurityAlgorithms.HmacSha256Signature)
        };

        var handler = new JwtSecurityTokenHandler();
        return handler.WriteToken(handler.CreateToken(descriptor));
    }
}
