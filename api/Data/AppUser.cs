namespace DevOpsTools.Api.Data;

public class AppUser
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public bool IsEmailConfirmed { get; set; }
    public string Theme { get; set; } = "midnight";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
