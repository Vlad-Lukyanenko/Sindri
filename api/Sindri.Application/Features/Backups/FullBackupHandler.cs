using Microsoft.EntityFrameworkCore;
using Sindri.Application.Common;

namespace Sindri.Application.Features.Backups;

public sealed record FullBackupStartResult(Guid JobId);

/// <summary>
/// Starts and polls an infrastructure-wide full backup via the in-memory job registry.
/// </summary>
public sealed class FullBackupHandler(ResourceAuthorizationService authz, FullBackupJobRegistry jobs)
{
    public async Task<FullBackupStartResult> StartAsync(
        Guid userId,
        bool isAdmin,
        string? email,
        StartFullBackupRequestDto request,
        CancellationToken ct)
    {
        var actor = new ActorContext(userId, email, isAdmin ? Access.AdminRole : UserRoles.User, null);
        await authz.RequireOwnedDestinationAsync(actor, request.DestinationId, ct);

        if (!request.EncryptBlueprint)
        {
            throw new BadRequestException("Full backups must encrypt the blueprint with a passphrase.");
        }

        if (BlueprintCrypto.ValidatePassphrase(request.Passphrase) is { } passphraseError)
        {
            throw new BadRequestException(passphraseError);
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