using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Inventria.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.IdentityModel.Tokens;

namespace Inventria;

/// <summary>
/// The session cookie that carries the JWT. It is HttpOnly, so page scripts -
/// including anything injected through an XSS - cannot read the token or copy
/// it back out to an attacker.
/// </summary>
public static class AuthCookie
{
    public const string Name = "inventria_session";

    public const string TokenVersionClaim = "tv";

    /// <summary>Issues an 8-hour session token for <paramref name="user"/> and sets it as the cookie.</summary>
    public static void SignIn(HttpResponse response, IConfiguration configuration, User user)
    {
        var tokenHandler = new JwtSecurityTokenHandler();
        var key = Encoding.UTF8.GetBytes(configuration["Jwt:Key"]!);
        var expires = DateTime.UtcNow.AddHours(8); // Standard shift length

        var tokenDescriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(ClaimTypes.Name, user.Username), // Using system ID instead of personal names
                new Claim(ClaimTypes.Role, user.Role),
                new Claim(TokenVersionClaim, user.TokenVersion.ToString())
            }),
            Expires = expires,
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256Signature)
        };

        var jwtString = tokenHandler.WriteToken(tokenHandler.CreateToken(tokenDescriptor));
        response.Cookies.Append(Name, jwtString, Build(configuration, expires));
    }

    /// <summary>
    /// A valid signature only proves the token was issued, not that it still should
    /// be honoured: the account must still exist with the same TokenVersion.
    /// </summary>
    public static bool IsCurrent(InventriaDbContext db, ClaimsPrincipal principal) =>
        int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
        && int.TryParse(principal.FindFirstValue(TokenVersionClaim), out var version)
        && db.Users.Any(u => u.Id == id && u.TokenVersion == version);

    /// <summary>
    /// Builds the cookie policy for the current environment. The defaults suit a
    /// frontend served from the same site as this API. A cross-site deployment
    /// needs Auth:CookieSameSite=None, which browsers only honour on a Secure
    /// cookie over HTTPS.
    /// </summary>
    /// <param name="expires">Expiry to stamp on the cookie, or null when clearing it.</param>
    public static CookieOptions Build(IConfiguration configuration, DateTimeOffset? expires = null)
    {
        var configured = configuration["Auth:CookieSameSite"];
        var sameSite = Enum.TryParse<SameSiteMode>(configured, ignoreCase: true, out var parsed)
            ? parsed
            : SameSiteMode.Lax;

        return new CookieOptions
        {
            HttpOnly = true,
            Secure = configuration.GetValue("Auth:CookieSecure", true),
            SameSite = sameSite,
            Path = "/",
            Expires = expires
        };
    }
}
