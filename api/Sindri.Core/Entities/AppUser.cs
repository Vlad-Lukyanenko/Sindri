using Sindri.Core.Enums;

namespace Sindri.Core.Entities;

public class AppUser
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Email { get; set; } = string.Empty;
    public string? PasswordHash { get; set; }
    public bool IsEmailConfirmed { get; set; }
    public string Role { get; set; } = UserRoles.User;
    public string? GoogleSub { get; set; }
    public string? AvatarUrl { get; set; }
    public string Theme { get; set; } = "midnight";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? DisplayName { get; set; }

    /// <summary>"Local" (email + password) or "Google".</summary>
    public string AuthProvider { get; set; } = AuthProviders.Local;

    public DateTimeOffset? LastLoginAt { get; set; }
    public bool IsActive { get; set; } = true;
    public Guid? InvitedByInviteId { get; set; }
    public InviteLink? InvitedByInvite { get; set; }

    public bool IsTwoFactorEnabled { get; set; }
    public string? TwoFactorSecretEncrypted { get; set; }
    public string? TwoFactorPendingSecretEncrypted { get; set; }
    public string? RecoveryCodesHashesJson { get; set; }
    public long? LastUsedTotpTimeStep { get; set; }
}

public static class AuthProviders
{
    public const string Local = "Local";
    public const string Google = "Google";
}
