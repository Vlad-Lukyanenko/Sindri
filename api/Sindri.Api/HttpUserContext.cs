using System.Security.Claims;

namespace DevOpsTools.Api;

/// <summary>
/// Exposes the ambient HTTP/SignalR caller to the application layer without leaking
/// <see cref="HttpContext"/> or <see cref="ClaimsPrincipal"/> across the boundary.
/// </summary>
public sealed class HttpUserContext(IHttpContextAccessor httpContextAccessor) : IUserContext
{
    private ClaimsPrincipal? Principal => httpContextAccessor.HttpContext?.User;

    public Guid? UserId
    {
        get
        {
            var raw = Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            return Guid.TryParse(raw, out var parsed) && parsed != Guid.Empty ? parsed : null;
        }
    }

    public string? Email => Principal?.FindFirstValue(ClaimTypes.Email) ?? Principal?.Identity?.Name;

    public string? IpAddress => httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
}