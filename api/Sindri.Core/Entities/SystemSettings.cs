namespace Sindri.Core.Entities;

/// <summary>
/// Global, panel-wide settings stored as a single row (id <see cref="SingletonId"/>).
/// Values left empty fall back to environment variables at read time.
/// </summary>
public class SystemSettings
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;

    /// <summary>Public signup preference, or null to keep the existing configuration.</summary>
    public bool? AllowRegistration { get; set; }

    /// <summary>
    /// Disabled / InviteOnly / Public. Null means "derive from <see cref="AllowRegistration"/>"
    /// (legacy installations), so existing settings keep working.
    /// </summary>
    public string? RegistrationMode { get; set; }

    /// <summary>Master switch for Google Sign-In. No environment fallback.</summary>
    public bool GoogleAuthEnabled { get; set; }

    /// <summary>Google OAuth Client ID, or null to inherit from GOOGLE_CLIENT_ID.</summary>
    public string? GoogleClientId { get; set; }

    /// <summary>
    /// Google OAuth Client Secret, or null to inherit from GOOGLE_CLIENT_SECRET.
    /// Stored encrypted via ASP.NET Core Data Protection (never plaintext in the database).
    /// </summary>
    public string? GoogleClientSecret { get; set; }

    /// <summary>Comma-separated admin emails, or null to inherit from ADMIN_EMAILS.</summary>
    public string? AdminEmails { get; set; }

    /// <summary>When true, prompts/requires users to enable TOTP two-factor authentication.</summary>
    public bool EnforceTwoFactor { get; set; }
}
