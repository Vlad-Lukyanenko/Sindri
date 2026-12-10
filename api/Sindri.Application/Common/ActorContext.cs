namespace Sindri.Application.Common;

/// <summary>
/// Transport-agnostic snapshot of the caller. The HTTP/SignalR layer builds this
/// from <c>System.Security.Claims.ClaimsPrincipal</c>; handlers never see claims,
/// <c>HttpContext</c> or ASP.NET types.
/// </summary>
public sealed record ActorContext(
    Guid UserId,
    string? Email,
    string? Role,
    string? IpAddress)
{
    public bool IsAdmin => string.Equals(Role, Sindri.Core.Enums.UserRoles.Admin, StringComparison.OrdinalIgnoreCase);
}