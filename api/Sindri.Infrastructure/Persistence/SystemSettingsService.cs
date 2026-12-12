using Sindri.Infrastructure.Persistence;

using Sindri.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace Sindri.Infrastructure.Persistence;

/// <summary>
/// Effective panel settings with an explicit per-field flag describing whether the
/// value was inherited from the environment (`.env`) because the database held no
/// value. The Google client secret itself is never exposed through this snapshot —
/// only a boolean describing whether one is configured.
/// </summary>
public sealed record SystemSettingsSnapshot(
    bool GoogleAuthEnabled,
    string? GoogleClientId,
    string? AdminEmails,
    bool GoogleClientIdFromEnv,
    bool AdminEmailsFromEnv,
    bool HasGoogleClientSecret,
    bool GoogleClientSecretFromEnv,
    bool? AllowRegistration,
    string? RegistrationMode = null,
    bool EnforceTwoFactor = false);

/// <summary>
/// Reads and persists the global SystemSettings row, resolving database → environment
/// fallback for the Google client id and admin email list.
/// </summary>
public sealed class SystemSettingsService(
    AppDbContext db,
    IConfiguration configuration,
    SecretProtector secretProtector)
{
    public async Task<SystemSettingsSnapshot> GetSnapshotAsync(CancellationToken ct)
    {
        var row = await db.SystemSettings.AsNoTracking().FirstOrDefaultAsync(ct);

        var envClientId = ReadEnv("GOOGLE_CLIENT_ID", "Auth:GoogleClientId");
        var envClientSecret = ReadEnv("GOOGLE_CLIENT_SECRET", "Auth:GoogleClientSecret");
        var envAdminEmails = ReadEnv("ADMIN_EMAILS", "Auth:AdminEmails");

        var dbClientId = Clean(row?.GoogleClientId);
        var dbClientSecret = Clean(row?.GoogleClientSecret);
        var dbAdminEmails = Clean(row?.AdminEmails);

        return new SystemSettingsSnapshot(
            GoogleAuthEnabled: row?.GoogleAuthEnabled ?? false,
            GoogleClientId: dbClientId ?? envClientId,
            AdminEmails: dbAdminEmails ?? envAdminEmails,
            GoogleClientIdFromEnv: dbClientId is null && envClientId is not null,
            AdminEmailsFromEnv: dbAdminEmails is null && envAdminEmails is not null,
            HasGoogleClientSecret: dbClientSecret is not null || envClientSecret is not null,
            GoogleClientSecretFromEnv: dbClientSecret is null && envClientSecret is not null,
            AllowRegistration: row?.AllowRegistration,
            RegistrationMode: row?.RegistrationMode,
            EnforceTwoFactor: row?.EnforceTwoFactor ?? false);
    }

    /// <summary>
    /// Effective registration mode. Falls back to the legacy boolean (Public/Disabled) so
    /// settings saved before RegistrationMode existed keep their behaviour.
    /// </summary>
    public string GetRegistrationMode(SystemSettingsSnapshot settings)
    {
        if (RegistrationModes.IsValid(settings.RegistrationMode))
        {
            return settings.RegistrationMode!;
        }

        var legacy = settings.AllowRegistration ?? configuration.GetValue("Auth:AllowRegistration", false);
        return legacy ? RegistrationModes.Public : RegistrationModes.Disabled;
    }

    /// <summary>
    /// Returns the effective Google OAuth Client ID and the decrypted Client Secret,
    /// resolving the database (with Data Protection decryption) first and then the environment.
    /// </summary>
    public async Task<(string? ClientId, string? ClientSecret)> GetGoogleOAuthCredentialsAsync(CancellationToken ct)
    {
        var row = await db.SystemSettings.AsNoTracking().FirstOrDefaultAsync(ct);

        var envClientId = ReadEnv("GOOGLE_CLIENT_ID", "Auth:GoogleClientId");
        var envClientSecret = ReadEnv("GOOGLE_CLIENT_SECRET", "Auth:GoogleClientSecret");

        var clientId = Clean(row?.GoogleClientId) ?? envClientId;

        string? clientSecret = null;
        if (!string.IsNullOrWhiteSpace(row?.GoogleClientSecret))
        {
            clientSecret = secretProtector.Unprotect(row.GoogleClientSecret);
        }

        clientSecret ??= envClientSecret;

        return (clientId, clientSecret);
    }

    /// <summary>Loads the singleton row for writing, creating it on first use.</summary>
    public async Task<SystemSettings> GetOrCreateAsync(CancellationToken ct)
    {
        var row = await db.SystemSettings.FirstOrDefaultAsync(ct);
        if (row is null)
        {
            row = new SystemSettings { Id = SystemSettings.SingletonId };
            db.SystemSettings.Add(row);
        }

        return row;
    }

    private string? ReadEnv(string primaryKey, string secondaryKey)
    {
        var raw = configuration[primaryKey] ?? configuration[secondaryKey];
        return Clean(raw);
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
