namespace DevOpsTools.Api.Data;

public static class UserRoles
{
    public const string Admin = "Admin";
    public const string User = "User";
}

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
}
