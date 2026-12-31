using System.Security.Claims;
using FreshCart.Domain;

namespace FreshCart.Api.Common;

public static class ClaimsPrincipalExtensions
{
    /// <summary>The subject claim, kept as "sub" because inbound claim mapping is off.</summary>
    public static Guid? UserId(this ClaimsPrincipal principal)
    {
        string? subject = principal.FindFirstValue("sub") ?? principal.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(subject, out var id) ? id : null;
    }

    public static bool IsAdmin(this ClaimsPrincipal principal) =>
        principal.IsInRole(nameof(UserRole.Admin));
}
