using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;

namespace Payments.Api.Auth;

public static class Roles
{
    public const string Enter = "payments:enter";
    public const string Approve = "payments:approve";
}

public static class TokenFactory
{
    public const string Issuer = "supplier-payments-dev";
    public const string Audience = "payments-api";

    public static string Create(string signingKeyBase64, Guid userId, Guid companyId, IEnumerable<string> roles, DateTimeOffset expires)
    {
        var key = new SymmetricSecurityKey(Convert.FromBase64String(signingKeyBase64));
        var claims = new List<Claim>
        {
            new("sub", userId.ToString()),
            new("company_id", companyId.ToString()),
        };
        claims.AddRange(roles.Select(r => new Claim("role", r)));
        var now = DateTime.UtcNow;
        var expiry = expires.UtcDateTime;
        var token = new JwtSecurityToken(Issuer, Audience, claims,
            notBefore: expiry < now ? expiry.AddMinutes(-30) : now.AddMinutes(-1),
            expires: expiry,
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
