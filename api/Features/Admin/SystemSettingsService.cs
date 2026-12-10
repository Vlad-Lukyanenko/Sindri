using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Auth;
using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Features.Admin;

/// <summary>
/// Effective panel settings with an explicit per-field flag describing whether the
/// value was inherited from the environment (`.env`) because SQLite held no value.
/// </summary>
public sealed record SystemSettingsSnapshot(
    bool GoogleAuthEnabled,
    string? GoogleClientId,
    string? AdminEmails,
    bool GoogleClientIdFromEnv,
    bool AdminEmailsFromEnv);

/// <summary>
/// Reads and persists the global SystemSettings row, resolving SQLite → environment
/// fallback for the Google client id and admin email list.
/// </summary>
public sealed class SystemSettingsService(AppDbContext db, IConfiguration configuration)
{
    public async Task<SystemSettingsSnapshot> GetSnapshotAsync(CancellationToken ct)
    {
        var row = await db.SystemSettings.AsNoTracking().FirstOrDefaultAsync(ct);

        var envClientId = ReadEnv("GOOGLE_CLIENT_ID", "Auth:GoogleClientId");
        var envAdminEmails = ReadEnv("ADMIN_EMAILS", "Auth:AdminEmails");

        var dbClientId = Clean(row?.GoogleClientId);
        var dbAdminEmails = Clean(row?.AdminEmails);

        return new SystemSettingsSnapshot(
            GoogleAuthEnabled: row?.GoogleAuthEnabled ?? false,
            GoogleClientId: dbClientId ?? envClientId,
            AdminEmails: dbAdminEmails ?? envAdminEmails,
            GoogleClientIdFromEnv: dbClientId is null && envClientId is not null,
            AdminEmailsFromEnv: dbAdminEmails is null && envAdminEmails is not null);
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