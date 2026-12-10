using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sindri.Application.Common;

namespace Sindri.Application.Features.Backups;

/// <summary>
/// Owns the persistence of per-app backup policies and snapshot history.
/// </summary>
public sealed class AppBackupHandler(AppDbContext db)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task<bool> OwnsAppAsync(Guid appId, Guid userId, CancellationToken ct) =>
        db.WebApps.AnyAsync(a => a.Id == appId && a.Server.OwnerUserId == userId, ct);

    public async Task<AppBackupPolicyDto> GetPolicyAsync(Guid userId, Guid appId, CancellationToken ct)
    {
        if (!await OwnsAppAsync(appId, userId, ct))
        {
            throw new NotFoundException("Application not found.");
        }

        var policy = await db.AppBackupPolicies.FirstOrDefaultAsync(p => p.AppId == appId, ct);
        return ToPolicyDto(policy);
    }

    public async Task<AppBackupPolicyDto> SavePolicyAsync(
        Guid userId, Guid appId, UpdateAppBackupPolicyRequest request, CancellationToken ct)
    {
        if (!await OwnsAppAsync(appId, userId, ct))
        {
            throw new NotFoundException("Application not found.");
        }

        if (!CronSchedule.TryParse(request.CronExpression, out _, out var cronError))
        {
            throw new BadRequestException(cronError ?? "Invalid cron expression.");
        }

        var retention = Math.Clamp(request.RetentionCount, 1, 500);
        var ids = (request.DestinationIds ?? []).Distinct().ToList();

        if (ids.Count > 0)
        {
            var validCount = await db.BackupDestinations.CountAsync(
                d => d.OwnerUserId == userId && ids.Contains(d.Id), ct);
            if (validCount != ids.Count)
            {
                throw new BadRequestException("One or more selected destinations do not exist.");
            }
        }

        if (!request.IncludeDatabaseDump && !request.IncludeVolumes)
        {
            throw new BadRequestException("Enable at least one of database dump or volumes.");
        }

        var policy = await db.AppBackupPolicies.FirstOrDefaultAsync(p => p.AppId == appId, ct);
        if (policy is null)
        {
            policy = new AppBackupPolicy { AppId = appId };
            db.AppBackupPolicies.Add(policy);
        }

        policy.Enabled = request.Enabled;
        policy.CronExpression = request.CronExpression.Trim();
        policy.RetentionCount = retention;
        policy.IncludeDatabaseDump = request.IncludeDatabaseDump;
        policy.IncludeVolumes = request.IncludeVolumes;
        policy.DestinationIdsJson = JsonSerializer.Serialize(ids);
        await db.SaveChangesAsync(ct);

        var app = await db.WebApps.AsNoTracking().FirstOrDefaultAsync(a => a.Id == appId, ct);
        return ToPolicyDto(policy) with { };
    }

    public async Task<List<BackupSnapshotDto>> HistoryAsync(
        Guid userId, Guid appId, int take, CancellationToken ct)
    {
        if (!await OwnsAppAsync(appId, userId, ct))
        {
            throw new NotFoundException("Application not found.");
        }

        var snapshots = await db.BackupSnapshots
            .AsNoTracking()
            .Where(s => s.AppId == appId)
            .OrderByDescending(s => s.StartedAt)
            .Take(Math.Clamp(take, 1, 500))
            .Select(s => new
            {
                Snapshot = s,
                DestinationName = s.Destination.Name,
                ProviderType = s.Destination.ProviderType
            })
            .ToListAsync(ct);

        return snapshots.Select(x => new BackupSnapshotDto(
            x.Snapshot.Id,
            x.Snapshot.AppId,
            x.Snapshot.DestinationId,
            x.DestinationName,
            x.ProviderType,
            x.Snapshot.TriggerType,
            x.Snapshot.Status,
            x.Snapshot.ArtifactPath,
            x.Snapshot.SizeBytes,
            x.Snapshot.StartedAt,
            x.Snapshot.FinishedAt,
            ComputeDurationSeconds(x.Snapshot.StartedAt, x.Snapshot.FinishedAt),
            x.Snapshot.ErrorMessage)).ToList();
    }

    private static int? ComputeDurationSeconds(DateTime startedAt, DateTime? finishedAt) =>
        finishedAt is null
            ? null
            : (int)Math.Max(0, Math.Round((finishedAt.Value - startedAt).TotalSeconds));

    private static AppBackupPolicyDto ToPolicyDto(AppBackupPolicy? policy)
    {
        List<Guid> ids = [];
        if (policy?.DestinationIdsJson is not null)
        {
            try
            {
                ids = JsonSerializer.Deserialize<List<Guid>>(policy.DestinationIdsJson) ?? [];
            }
            catch
            {
                ids = [];
            }
        }

        return new AppBackupPolicyDto(
            policy?.Id,
            policy?.AppId ?? Guid.Empty,
            policy?.Enabled ?? false,
            policy?.CronExpression ?? "0 2 * * *",
            ids,
            policy?.RetentionCount ?? 7,
            policy?.IncludeDatabaseDump ?? true,
            policy?.IncludeVolumes ?? true);
    }
}