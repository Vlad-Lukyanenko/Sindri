using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Audit;
using DevOpsTools.Api.Features.Apps;
using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Features.Backups;

/// <summary>
/// Orchestrates a one-shot full-infrastructure backup: build the blueprint, stream each
/// app's data + databases into a single package folder of the selected destination, then
/// upload the final blueprint that references the per-app archives. App failures are
/// isolated so a single broken stack does not abort the rest of the backup.
/// </summary>
public sealed class FullBackupService(
    AppDbContext db,
    BlueprintService blueprint,
    AppBackupService appBackups,
    BackupStorageService storage,
    FullBackupJobRegistry jobs,
    IAuditService audit,
    ILogger<FullBackupService> logger)
{
    private sealed record PlanEntry(Server Server, WebApp App, string DataRel, string ManifestRel);

    public async Task RunAsync(
        FullBackupJob job,
        Guid userId,
        string? userEmail,
        bool isAdmin,
        StartFullBackupRequestDto request,
        CancellationToken ct)
    {
        BackupDestination destination;
        try
        {
            destination = await db.BackupDestinations
                .AsNoTracking()
                .FirstOrDefaultAsync(d => d.Id == job.DestinationId && d.OwnerUserId == userId, ct)
                ?? throw new InvalidOperationException("Destination not found.");
        }
        catch (Exception ex)
        {
            job.Complete(FullBackupStatuses.Failed, null, Truncate(ex.Message, 500));
            return;
        }

        job.SetBlueprintRunning();

        BlueprintDocument document;
        try
        {
            document = await blueprint.BuildDocumentAsync(userId, isAdmin, ct);
        }
        catch (Exception ex)
        {
            job.SetBlueprintFailed(Truncate(ex.Message, 500));
            job.Complete(FullBackupStatuses.Failed, null, Truncate(ex.Message, 500));
            await AuditAsync(job.Snapshot(), destination, userId, userEmail, request);
            return;
        }

        var servers = await db.Servers.AsNoTracking().Where(s => s.OwnerUserId == userId).ToListAsync(ct);
        var apps = await db.WebApps.AsNoTracking().Where(a => a.Server.OwnerUserId == userId).ToListAsync(ct);
        var serverById = servers.ToDictionary(s => s.Id);
        var appById = apps.ToDictionary(a => a.Id);

        var bundleName = FullBackupPackage.NewBundleName(DateTime.UtcNow);
        var items = new List<FullBackupItemStatusDto>();
        var plan = new List<PlanEntry>();

        foreach (var bs in document.Servers)
        {
            if (!Guid.TryParse(bs.SourceId, out var serverId) || !serverById.TryGetValue(serverId, out var server))
            {
                continue;
            }

            var segment = AppBackupService.ServerSlug(server);
            foreach (var ba in bs.Apps)
            {
                if (!Guid.TryParse(ba.SourceId, out var appId) || !appById.TryGetValue(appId, out var app))
                {
                    continue;
                }

                items.Add(new FullBackupItemStatusDto(
                    server.Id, server.Name, app.Id, app.Name, FullBackupStatuses.Pending, null, null));
                plan.Add(new PlanEntry(
                    server, app,
                    FullBackupPackage.DataRelativePath(segment, app.Name),
                    FullBackupPackage.ManifestRelativePath(segment, app.Name)));
            }
        }

        job.SetItems(items);

        var succeeded = new System.Collections.Concurrent.ConcurrentDictionary<(Guid ServerId, Guid AppId), byte>();

        // Serialize per server (single-core VPS protection) while different servers run concurrently.
        await Task.WhenAll(plan
            .GroupBy(p => p.Server.Id)
            .Select(async group =>
            {
                var semaphore = jobs.ForServer(group.Key);
                await semaphore.WaitAsync(ct);
                try
                {
                    foreach (var entry in group)
                    {
                        ct.ThrowIfCancellationRequested();
                        await BackupAppAsync(job, entry, destination, bundleName, request, isAdmin, succeeded, ct);
                    }
                }
                finally
                {
                    semaphore.Release();
                }
            }));

        // Rebuild the document so restored apps advertise only archives that actually exist.
        var rebuiltServers = new List<BlueprintServer>();
        foreach (var bs in document.Servers)
        {
            if (!Guid.TryParse(bs.SourceId, out var serverId))
            {
                rebuiltServers.Add(bs);
                continue;
            }

            var rebuiltApps = bs.Apps.Select(ba =>
            {
                if (Guid.TryParse(ba.SourceId, out var appId)
                    && succeeded.TryGetValue((serverId, appId), out _))
                {
                    var segment = FindSegment(plan, serverId, appId);
                    return ba with
                    {
                        DataArchivePath = segment.dataRel,
                        ManifestPath = segment.manifestRel
                    };
                }

                return ba;
            }).ToList();

            rebuiltServers.Add(bs with { Apps = rebuiltApps });
        }

        var finalDoc = document with { Servers = rebuiltServers };
        var content = BlueprintService.EncryptDocument(
            finalDoc, request.EncryptBlueprint ? request.Passphrase : null);
        var blueprintRemotePath = FullBackupPackage.RemotePath(
            destination, bundleName, FullBackupPackage.BlueprintFileName);

        var statusSnapshot = job.Snapshot();
        try
        {
            job.SetBlueprintRunning();
            await storage.UploadTextAsync(destination, blueprintRemotePath, content, ct);
            job.SetBlueprintDone();
        }
        catch (Exception ex)
        {
            job.SetBlueprintFailed(Truncate(ex.Message, 500));
            job.Complete(FullBackupStatuses.Failed, bundleName, Truncate(ex.Message, 500));
            await AuditAsync(job.Snapshot(), destination, userId, userEmail, request);
            return;
        }

        statusSnapshot = job.Snapshot();
        var anyFailed = statusSnapshot.Items.Any(i => i.Status == FullBackupStatuses.Failed);
        job.Complete(
            anyFailed ? FullBackupStatuses.PartialSuccess : FullBackupStatuses.Success,
            bundleName,
            anyFailed ? "Some application archives failed; the blueprint was still uploaded." : null);

        await AuditAsync(job.Snapshot(), destination, userId, userEmail, request);
    }

    private async Task BackupAppAsync(
        FullBackupJob job,
        PlanEntry entry,
        BackupDestination destination,
        string bundleName,
        StartFullBackupRequestDto request,
        bool isAdmin,
        System.Collections.Concurrent.ConcurrentDictionary<(Guid ServerId, Guid AppId), byte> succeeded,
        CancellationToken ct)
    {
        job.SetItemRunning(entry.App.Id);
        var dataPath = FullBackupPackage.RemotePath(destination, bundleName, entry.DataRel);
        var manifestPath = FullBackupPackage.RemotePath(destination, bundleName, entry.ManifestRel);

        try
        {
            var size = await appBackups.BackupArtifactAsync(
                entry.Server,
                entry.App,
                destination,
                dataPath,
                manifestPath,
                request.IncludeDatabaseDumps,
                request.IncludeVolumes,
                isAdmin,
                ct);
            job.SetItemDone(entry.App.Id, size);
            succeeded.TryAdd((entry.Server.Id, entry.App.Id), 0);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            job.SetItemFailed(entry.App.Id, Truncate(ex.Message, 500));
        }
    }

    private static (string dataRel, string manifestRel) FindSegment(
        IReadOnlyList<PlanEntry> plan, Guid serverId, Guid appId)
    {
        var entry = plan.FirstOrDefault(p => p.Server.Id == serverId && p.App.Id == appId);
        return entry is null ? (string.Empty, string.Empty) : (entry.DataRel, entry.ManifestRel);
    }

    private async Task AuditAsync(
        FullBackupJobStatusDto status,
        BackupDestination destination,
        Guid userId,
        string? userEmail,
        StartFullBackupRequestDto request)
    {
        var failed = status.Items.Count(i => i.Status == FullBackupStatuses.Failed);
        await audit.LogAsync(new AuditEvent(
            AuditCategories.Config,
            AuditActions.FullBackupRun,
            AuditTargetTypes.Blueprint,
            TargetId: status.PackagePath,
            TargetName: destination.Name,
            Details: $"Status={status.Status}; Servers={status.Items.Select(i => i.ServerId).Distinct().Count()}; Apps={status.Items.Count}; Failed={failed}; Encrypted={(request.EncryptBlueprint ? "yes" : "no")}",
            Status: failed > 0 ? AuditStatuses.Failed : AuditStatuses.Success,
            UserId: userId,
            UserEmail: userEmail));
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..(max - 3)] + "...";
}