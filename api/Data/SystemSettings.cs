namespace DevOpsTools.Api.Data;

/// <summary>
/// Global, panel-wide settings stored as a single row (id <see cref="SingletonId"/>).
/// Values left empty fall back to environment variables at read time.
/// </summary>
public class SystemSettings
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;

    /// <summary>Master switch for Google Sign-In. No environment fallback.</summary>
    public bool GoogleAuthEnabled { get; set; }

    /// <summary>Google OAuth Client ID, or null to inherit from GOOGLE_CLIENT_ID.</summary>
    public string? GoogleClientId { get; set; }

    /// <summary>Comma-separated admin emails, or null to inherit from ADMIN_EMAILS.</summary>
    public string? AdminEmails { get; set; }
}