using Microsoft.EntityFrameworkCore;

namespace Sindri.Infrastructure.Persistence;

public sealed class InitialSetupStore(AppDbContext db, SystemSettingsService systemSettings)
{
    public async Task<bool> NeedsSetupAsync(CancellationToken ct) => !await db.Users.AnyAsync(ct);

    public async Task<AppUser?> TryCreateAsync(
        Func<AppUser> createAdministrator,
        bool allowRegistration,
        string? googleClientId,
        CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (!await NeedsSetupAsync(ct))
        {
            return null;
        }

        var administrator = createAdministrator();
        var settings = await systemSettings.GetOrCreateAsync(ct);
        settings.AllowRegistration = allowRegistration;
        if (!string.IsNullOrWhiteSpace(googleClientId))
        {
            settings.GoogleClientId = googleClientId.Trim();
            settings.GoogleAuthEnabled = true;
        }

        db.Users.Add(administrator);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return administrator;
    }
}
