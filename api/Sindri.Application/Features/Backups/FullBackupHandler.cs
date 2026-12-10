using Microsoft.EntityFrameworkCore;
using Sindri.Application.Common;

namespace Sindri.Application.Features.Backups;

public sealed record FullBackupStartResult(Guid JobId);

/// <summary>
/// Starts and polls an infrastructure-wide full backup via the in-memory job registry.
/// </summary>
public sealed class FullBackupHandler(AppDbContext db, FullBackupJobRegistry jobs)
{
    public async Task<FullBackupStartResult> StartAsync(
        Guid userId,
        bool isAdmin,
        string? email,
        StartFullBackupRequestDto request,
        CancellationToken ct)
    {
        var destination = await db.BackupDestinations
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == request.DestinationId && d.OwnerUserId == userId, ct);
        if (destination is null)
        {
            throw new NotFoundException("Destination not found.");
        }

        if (request.EncryptBlueprint && string.IsNullOrWhiteSpace(request.Passphrase))
        {
            throw new BadRequestException("A passphrase is required when encrypting the blueprint.");
        }

        if (!request.IncludeDatabaseDumps && !request.IncludeVolumes)
        {
            throw new BadRequestException("Enable at least one of database dumps or volumes.");
        }

        try
        {
            var job = jobs.Start(userId, email, isAdmin, request);
            return new FullBackupStartResult(job.Id);
        }
        catch (InvalidOperationException ex)
        {
            throw new ConflictException(ex.Message);
        }
    }

    public FullBackupJobStatusDto? GetStatus(Guid userId, Guid jobId) =>
        jobs.Get(jobId, userId)?.Snapshot();
}