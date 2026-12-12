using System.Security.Claims;
using Sindri.Application.Common;

namespace DevOpsTools.Api.Features.Auth;

public static class UserClaimsExtensions
{
    public static ActorContext ToActorContext(this ClaimsPrincipal? principal, HttpContext? httpContext = null) =>
        new(
            principal.GetRequiredUserId(),
            principal?.FindFirstValue(ClaimTypes.Email),
            principal.GetUserRole(),
            httpContext?.Connection.RemoteIpAddress?.ToString());

    public static bool TryGetUserId(this ClaimsPrincipal? principal, out Guid userId)
    {
        var raw = principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(raw, out userId) && userId != Guid.Empty;
    }

    public static Guid GetRequiredUserId(this ClaimsPrincipal? principal)
    {
        if (principal.TryGetUserId(out var userId))
        {
            return userId;
        }

        throw new UnauthorizedAccessException("Authenticated user ID claim is missing.");
    }

    public static string GetUserRole(this ClaimsPrincipal? principal)
    {
        var role = principal?.FindFirstValue(ClaimTypes.Role)
            ?? principal?.FindFirstValue("role");

        return string.Equals(role, UserRoles.Admin, StringComparison.OrdinalIgnoreCase)
            ? UserRoles.Admin
            : UserRoles.User;
    }

    public static bool IsAdmin(this ClaimsPrincipal? principal) =>
        string.Equals(principal.GetUserRole(), UserRoles.Admin, StringComparison.Ordinal);
}

public static class AdminEmailConfig
{
    /// <summary>
    /// Parses a comma/semicolon separated, case-insensitive email list into a
    /// normalized (lowercased) set, skipping blanks.
    /// </summary>
    public static HashSet<string> ParseList(string? raw)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return result;
        }

        foreach (var part in raw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var normalized = part.Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(normalized))
            {
                result.Add(normalized);
            }
        }

        return result;
    }

    public static HashSet<string> GetConfiguredAdminEmails(IConfiguration configuration)
    {
        var raw = configuration["ADMIN_EMAILS"]
            ?? configuration["Auth:AdminEmails"];

        return ParseList(raw);
    }

    public static bool IsAdminEmail(IConfiguration configuration, string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return false;
        }

        var admins = GetConfiguredAdminEmails(configuration);
        return admins.Contains(email.Trim().ToLowerInvariant());
    }
}
