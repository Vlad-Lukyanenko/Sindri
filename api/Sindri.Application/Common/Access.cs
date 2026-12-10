namespace Sindri.Application.Common;

/// <summary>
/// Shared authorization helpers. Kept tiny and pure so handlers apply the exact
/// same ownership/role rules without duplicating them inline.
/// </summary>
public static class Access
{
    public const string AdminRole = Sindri.Core.Enums.UserRoles.Admin;

    public static bool IsAdmin(string? role) =>
        string.Equals(role, Sindri.Core.Enums.UserRoles.Admin, StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the acting user owns the resource. Admins do NOT implicitly own another user's resources.</summary>
    public static bool Owns(Guid ownerUserId, Guid currentUserId) => ownerUserId == currentUserId;

    public static void RequireAdmin(ActorContext actor)
    {
        if (!actor.IsAdmin)
        {
            throw new UnauthorizedAccessException("Administrator access is required.");
        }
    }
}