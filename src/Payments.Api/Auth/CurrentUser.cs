using System.Security.Claims;

namespace Payments.Api.Auth;

/// <summary>Identity of the caller, read only from the validated JWT.</summary>
public sealed class CurrentUser
{
    private readonly ClaimsPrincipal _user;

    public CurrentUser(IHttpContextAccessor accessor)
    {
        _user = accessor.HttpContext?.User ?? new ClaimsPrincipal();
    }

    public Guid UserId => Required("sub");
    public Guid CompanyId => Required("company_id");
    public bool Has(string role) => _user.Claims.Any(c => c.Type == "role" && c.Value == role);

    private Guid Required(string type) =>
        Guid.TryParse(_user.FindFirst(type)?.Value, out var g) ? g : throw new UnauthorizedClaimsException();
}

public sealed class UnauthorizedClaimsException : Exception { }
