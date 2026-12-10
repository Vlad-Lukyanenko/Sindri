using Microsoft.EntityFrameworkCore;
using Sindri.Application.Common;

namespace Sindri.Application.Features.Backups;

/// <summary>
/// Restores a single application snapshot (one-click restore). Wraps the lower-level
/// <see cref="AppBackupRestoreService"/> pipeline with ownership validation so the
/// transport layer only streams progress events.
/// </summary>
public sealed class RestoreAppBackupHandler(AppDbContext db, AppBackupRestoreService restoreService)
{
    public async Task ExecuteAsync(
        Guid userId,
        Guid appId,
        Guid snapshotId,
        Func<BackupOperationEvent, Task> progress,
        CancellationToken ct)
    {
        var ownsApp = await db.WebApps.AnyAsync(a => a.Id == appId && a.Server.OwnerUserId == userId, ct);
        if (!ownsApp)
        {
            throw new NotFoundException("Application not found.");
        }

        await restoreService.RestoreAsync(appId, snapshotId, userId, progress, ct);
    }
}