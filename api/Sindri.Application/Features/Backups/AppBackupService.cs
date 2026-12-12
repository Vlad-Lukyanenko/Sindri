using System.Text;
using System.Text.Json;
using Sindri.Application.Features.Apps;
using Sindri.Application.Features.Audit;
using Sindri.Application.Features.Auth;
using Microsoft.EntityFrameworkCore;

namespace Sindri.Application.Features.Backups;

public sealed record BackupRunSummary(
    int Total,
    int Succeeded,
    int Failed);

/// <summary>
/// Executes the Layer 2 snapshot pipeline: inspect the Compose stack, dump databases,
/// stream <c>tar --zstd</c> through a one-shot <c>rclone/rclone</c> container into each
/// destination, upload the manifest, and rotate old copies per destination.
/// </summary>
public sealed class AppBackupService(
    AppDbContext db,
    SshClientService ssh,
    AppStackInspector inspector,
    BackupStorageService storage,
    AppDeploymentLock deploymentLock,
    BackupAlertService alerts,
    HostGuardService hostGuard,
    IAuditService audit,
    ILogger<AppBackupService> logger)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<BackupRunSummary> RunAsync(
        Guid appId,
        string triggerType,
        IReadOnlyList<Guid>? destinationIds,
        Guid? actorUserId,
        string? actorEmail,
        Func<BackupOperationEvent, Task>? progress,
        CancellationToken ct)
    {
        var app = await db.WebApps
            .Include(a => a.Server)
            .ThenInclude(s => s.OwnerUser)
            .FirstOrDefaultAsync(a => a.Id == appId, ct);
        if (app is null)
        {
            throw new InvalidOperationException("Application not found.");
        }

        var server = app.Server;
        var isAdmin = string.Equals(server.OwnerUser.Role, UserRoles.Admin, StringComparison.Ordinal);
        if (!WebAppValidators.IsValidName(app.Name))
        {
            throw new InvalidOperationException("Invalid application name.");
        }

        if (!server.DockerInstalled)
        {
            throw new InvalidOperationException("Docker is not installed on the target server.");
        }

        var destinations = await ResolveDestinationsAsync(appId, destinationIds, ct);
        if (destinations.Count == 0)
        {
            throw new InvalidOperationException("No backup destinations selected.");
        }

        var policy = await db.AppBackupPolicies.AsNoTracking().FirstOrDefaultAsync(p => p.AppId == appId, ct);
        var retention = Math.Clamp(policy?.RetentionCount ?? 7, 1, 500);

        using var operation = deploymentLock.TryAcquire(appId);
        if (operation is null)
        {
            throw new InvalidOperationException("Another operation is in progress for this application.");
        }

        if (await deploymentLock.HasActiveDeploymentAsync(db, appId, ct))
        {
            throw new InvalidOperationException("A deployment is in progress; wait for it to finish before backing up.");
        }

        if (!isAdmin)
        {
            await EnsureAllowedHostAsync(server, ct);
        }

        if (progress is not null)
        {
            await progress(new BackupOperationEvent("inspect", "running", $"Inspecting '{app.Name}' on {server.Name}..."));
        }

        var includeDump = policy?.IncludeDatabaseDump ?? true;
        var includeVolumes = policy?.IncludeVolumes ?? true;

        var prepared = await PrepareAsync(server, app, includeDump, includeVolumes, allowEmpty: false, ct);
        var dumps = prepared.Dumps;
        var mounts = prepared.VolumeSources;
        var manifestMounts = prepared.ManifestMounts;
        var inspection = prepared.Inspection;

        var timestampDir = DateTime.UtcNow.ToString("yyyy-MM-dd_HH-mm-ss");
        var slug = ServerSlug(server);

        var result = new BackupRunSummary(destinations.Count, 0, 0);
        var failed = 0;
        var succeeded = 0;

        foreach (var destination in destinations)
        {
            var rel = $"{slug}/{app.Name}/{timestampDir}";
            var dataPath = BackupStorageService.CombineRel(destination.BasePath, $"{rel}/data.tar.zst");
            var manifestPath = BackupStorageService.CombineRel(destination.BasePath, $"{rel}/manifest.json");

            var snapshot = new BackupSnapshot
            {
                AppId = appId,
                DestinationId = destination.Id,
                TriggerType = triggerType,
                Status = BackupSnapshotStatuses.Running,
                ArtifactPath = dataPath,
                StartedAt = DateTime.UtcNow
            };
            db.BackupSnapshots.Add(snapshot);
            await db.SaveChangesAsync(ct);

            if (progress is not null)
            {
                await progress(new BackupOperationEvent("backup", "running",
                    $"Backing up to {destination.Name}...", destination.Id, destination.Name, snapshot.Id));
            }

            try
            {
                await RunSingleAsync(server, app, destination, dataPath, manifestPath, prepared, ct);

                snapshot.SizeBytes = await storage.SizeAsync(destination, dataPath, ct);
                snapshot.Status = BackupSnapshotStatuses.Success;
                snapshot.FinishedAt = DateTime.UtcNow;
                snapshot.ErrorMessage = null;
                await db.SaveChangesAsync(ct);

                succeeded++;

                if (progress is not null)
                {
                    await progress(new BackupOperationEvent("backup", "completed",
                        $"Backup to {destination.Name} succeeded.", destination.Id, destination.Name, snapshot.Id,
                        BackupSnapshotStatuses.Success, snapshot.SizeBytes));
                }

                await RotateAsync(appId, destination.Id, retention, ct);
            }
            catch (Exception ex)
            {
                snapshot.Status = BackupSnapshotStatuses.Failed;
                snapshot.FinishedAt = DateTime.UtcNow;
                snapshot.ErrorMessage = ex.Message;
                await db.SaveChangesAsync(ct);

                failed++;

                if (progress is not null)
                {
                    await progress(new BackupOperationEvent("backup", "failed",
                        $"Backup to {destination.Name} failed: {ex.Message}", destination.Id, destination.Name,
                        snapshot.Id, BackupSnapshotStatuses.Failed, null));
                }

                await alerts.NotifyBackupFailedAsync(app, destination, snapshot, triggerType, ct);
                await audit.LogAsync(new AuditEvent(
                    AuditCategories.App,
                    AuditActions.BackupRun,
                    AuditTargetTypes.BackupSnapshot,
                    snapshot.Id.ToString(),
                    $"{app.Name} → {destination.Name}",
                    Details: $"Backup failed ({triggerType}).",
                    Status: AuditStatuses.Failed,
                    UserId: actorUserId,
                    UserEmail: actorEmail));
            }
        }

        return result with { Succeeded = succeeded, Failed = failed };
    }

    /// <summary>
    /// Backs up a single application's data (database dumps + volumes) directly into the
    /// package folder of a full-infrastructure backup. Returns the remote archive size.
    /// Unlike <see cref="RunAsync"/>, an app with no dumps and no volumes still yields a
    /// valid (empty) archive rather than being treated as an error.
    /// </summary>
    public async Task<long?> BackupArtifactAsync(
        Server server,
        WebApp app,
        BackupDestination destination,
        string dataPath,
        string manifestPath,
        bool includeDatabaseDump,
        bool includeVolumes,
        bool isAdmin,
        string? manifestPassphrase,
        CancellationToken ct)
    {
        if (!WebAppValidators.IsValidName(app.Name))
        {
            throw new InvalidOperationException("Invalid application name.");
        }

        if (!server.DockerInstalled)
        {
            throw new InvalidOperationException("Docker is not installed on the target server.");
        }

        using var operation = deploymentLock.TryAcquire(app.Id);
        if (operation is null)
        {
            throw new InvalidOperationException("Another operation is in progress for this application.");
        }

        if (await deploymentLock.HasActiveDeploymentAsync(db, app.Id, ct))
        {
            throw new InvalidOperationException("A deployment is in progress; wait for it to finish before backing up.");
        }

        if (!isAdmin)
        {
            await EnsureAllowedHostAsync(server, ct);
        }

        var prepared = await PrepareAsync(server, app, includeDatabaseDump, includeVolumes, allowEmpty: true, ct);
        await RunSingleAsync(server, app, destination, dataPath, manifestPath, prepared, ct, manifestPassphrase);
        return await storage.SizeAsync(destination, dataPath, ct);
    }

    private sealed record PreparedAppBackup(
        AppStackInspection Inspection,
        IReadOnlyList<DbDumpScript> Dumps,
        IReadOnlyList<(string Source, int Index)> VolumeSources,
        IReadOnlyList<BackupManifestMount> ManifestMounts);

    /// <summary>
    /// Inspects the stack, builds database dump scripts and collects volume sources.
    /// When <paramref name="allowEmpty"/> is false an empty result is an error; when
    /// true it is allowed but only when the stack inspection actually succeeded.
    /// </summary>
    private async Task<PreparedAppBackup> PrepareAsync(
        Server server,
        WebApp app,
        bool includeDatabaseDump,
        bool includeVolumes,
        bool allowEmpty,
        CancellationToken ct)
    {
        AppStackInspection inspection;
        try
        {
            inspection = await inspector.InspectAsync(server, app, ct);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Failed to inspect the application stack: {ex.Message}");
        }

        var inspectedContainers = inspection.Containers.Count > 0;
        var volumeSources = CollectVolumeSources(inspection);
        var dumps = includeDatabaseDump ? BuildDumpScripts(server, inspection) : [];
        var mounts = includeVolumes ? volumeSources : [];
        var manifestMounts = includeVolumes
            ? inspection.Containers
                .SelectMany(c => c.Mounts)
                .GroupBy(m => m.Source)
                .Select((g, i) => new BackupManifestMount(i, g.First().Type, g.First().Name, g.Key, g.First().Destination, g.First().ReadOnly))
                .ToList()
            : [];

        if (dumps.Count == 0 && mounts.Count == 0)
        {
            if (!allowEmpty)
            {
                throw new InvalidOperationException("Nothing to back up: the stack has no database dumps and no volumes.");
            }

            if (!inspectedContainers)
            {
                throw new InvalidOperationException("Could not inspect the running application stack; Docker or SSH may be unavailable.");
            }
        }

        return new PreparedAppBackup(inspection, dumps, mounts, manifestMounts);
    }

    private async Task RunSingleAsync(
        Server server,
        WebApp app,
        BackupDestination destination,
        string dataPath,
        string manifestPath,
        PreparedAppBackup prepared,
        CancellationToken ct,
        string? manifestPassphrase = null)
    {
        var inspection = prepared.Inspection;
        var runId = Guid.NewGuid().ToString("N");
        var configDir = $"{AppDeploymentPaths.BaseRoot}/.sindri-config-{runId}";
        var dumpDir = $"{AppDeploymentPaths.BaseRoot}/.sindri-dump-{runId}";
        var rcloneName = $"sindri-rclone-{runId[..12]}";

        try
        {
            var config = await storage.BuildConfigAsync(destination, "/sindri-keys", ct);

            var sudoPrefix = string.Equals(server.Username, "root", StringComparison.Ordinal) ? string.Empty : "sudo -n ";
            await ssh.RunCommandAsync(server,
                $"{sudoPrefix}mkdir -p {CustomAppCompose.Quote($"{configDir}/keys")} && {sudoPrefix}chmod 700 {CustomAppCompose.Quote(configDir)} {CustomAppCompose.Quote($"{configDir}/keys")}", ct);
            await ssh.WritePrivateFileAsync(server, $"{configDir}/rclone.env", config.EnvFileContent, ct);
            foreach (var (name, content) in config.AuxiliaryFiles)
            {
                await ssh.WritePrivateFileAsync(server, $"{configDir}/keys/{name}", content, ct);
            }

            var script = RemoteBackupScriptFactory.BuildBackupScript(
                server, configDir, dumpDir, rcloneName, dataPath, prepared.Dumps, prepared.VolumeSources);

            var exitCode = -1;
            var stderr = new StringBuilder();
            await foreach (var chunk in ssh.StreamCommandAsync(server, script, code => exitCode = code, ct))
            {
                if (chunk.Stream == "stderr")
                {
                    stderr.AppendLine(chunk.Text);
                }
            }

            if (exitCode != 0)
            {
                var err = storage.RedactError(destination, stderr.ToString());
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(err)
                    ? $"Backup pipeline exited with code {exitCode}."
                    : Truncate(err, 500));
            }

            // Upload the manifest (built on the API host, streamed via local rclone).
            // Standalone/scheduled manifests omit plaintext .env secrets; full-backup bundles
            // include them inside the passphrase-encrypted manifest envelope.
            var hasPassphrase = !string.IsNullOrWhiteSpace(manifestPassphrase);
            var manifest = BuildManifest(
                server, app, dataPath, prepared.Dumps, prepared.ManifestMounts, inspection, includeEnvContent: hasPassphrase);
            var manifestPayload = JsonSerializer.Serialize(manifest, Json);
            if (hasPassphrase)
            {
                manifestPayload = BlueprintCrypto.Encrypt(manifestPayload, manifestPassphrase!.Trim());
            }

            await storage.UploadTextAsync(destination, manifestPath, manifestPayload, ct);
        }
        finally
        {
            await CleanupRemoteArtifactsAsync(server, configDir, dumpDir, rcloneName);
        }
    }

    private async Task CleanupRemoteArtifactsAsync(
        Server server, string configDir, string dumpDir, string rcloneContainerName)
    {
        var sudoPrefix = string.Equals(server.Username, "root", StringComparison.Ordinal) ? string.Empty : "sudo -n ";
        var docker = DockerCommandService.DockerPrefix(server);
        try
        {
            await ssh.RunCommandAsync(server,
                $"{sudoPrefix}rm -rf {CustomAppCompose.Quote(configDir)} {CustomAppCompose.Quote(dumpDir)} 2>/dev/null || true; {docker}docker rm -f {rcloneContainerName} >/dev/null 2>&1 || true",
                CancellationToken.None);
        }
        catch
        {
            // Best-effort cleanup of the transient config/dump dirs and one-shot container.
        }
    }

    public static BackupManifestDocument BuildManifest(
        Server server,
        WebApp app,
        string dataPath,
        IReadOnlyList<DbDumpScript> dumps,
        IReadOnlyList<BackupManifestMount> mounts,
        AppStackInspection inspection,
        bool includeEnvContent = false)
    {
        var dumpRecords = dumps.Select(d => new BackupManifestDbDump(
            d.Engine, $"db/{d.Engine.ToLowerInvariant()}.sql", d.Container, d.Service)).ToList();

        var warnings = new List<string>(inspection.Warnings);
        warnings.AddRange(CollectSqliteWarnings(mounts));

        return new BackupManifestDocument(
            BackupManifest.CurrentSchemaVersion,
            app.Id.ToString(),
            app.Name,
            server.Id.ToString(),
            server.Name,
            DateTime.UtcNow.ToString("o"),
            dumps.Count > 0,
            mounts.Count > 0,
            inspection.ComposePath,
            inspection.EnvPath,
            inspection.RoutingOverridePath,
            inspection.ComposeContent,
            includeEnvContent ? inspection.EnvContent : null,
            inspection.RoutingOverrideContent,
            inspection.Containers.Select(c => new BackupManifestContainer(
                c.Id, c.Name, c.ComposeService, c.Role, c.ImageReference, c.ImageId, c.RepoDigests)).ToList(),
            mounts,
            dumpRecords,
            warnings);
    }

    private static IReadOnlyList<string> CollectSqliteWarnings(IReadOnlyList<BackupManifestMount> mounts)
    {
        var sqliteExts = new[] { ".sqlite", ".sqlite3", ".db" };
        return mounts
            .Where(m => sqliteExts.Any(ext => m.Source.EndsWith(ext, StringComparison.OrdinalIgnoreCase)))
            .Select(m => $"Live SQLite file '{m.Source}' is archived directly; point-in-time consistency could be improved later with 'sqlite3 .backup'.")
            .ToList();
    }

    private async Task RotateAsync(Guid appId, Guid destinationId, int retention, CancellationToken ct)
    {
        // Project only the columns needed for rotation instead of loading full entities.
        var snapshots = await db.BackupSnapshots
            .AsNoTracking()
            .Where(s => s.AppId == appId && s.DestinationId == destinationId
                && s.Status == BackupSnapshotStatuses.Success)
            .OrderByDescending(s => s.StartedAt)
            .Select(s => new { s.Id, s.ArtifactPath })
            .ToListAsync(ct);

        var destination = await db.BackupDestinations.FirstOrDefaultAsync(d => d.Id == destinationId, ct);
        if (destination is null)
        {
            return;
        }

        var toDelete = snapshots.Skip(retention).ToList();
        var purgedIds = new List<Guid>(toDelete.Count);
        foreach (var snap in toDelete)
        {
            try
            {
                var dir = BackupStorageService.ParentDirectory(snap.ArtifactPath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    await storage.PurgeDirectoryAsync(destination, dir, ct);
                }

                purgedIds.Add(snap.Id);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Rotation failed removing snapshot {SnapshotId} from destination {DestinationName}.",
                    snap.Id, destination.Name);
            }
        }

        if (purgedIds.Count > 0)
        {
            await db.BackupSnapshots
                .Where(s => purgedIds.Contains(s.Id))
                .ExecuteDeleteAsync(ct);
        }
    }

    public async Task DeleteSnapshotAsync(
        Guid appId, Guid snapshotId, Guid userId, CancellationToken ct)
    {
        var snapshot = await db.BackupSnapshots
            .Include(s => s.Destination)
            .FirstOrDefaultAsync(s => s.Id == snapshotId && s.AppId == appId
                && s.App.Server.OwnerUserId == userId && s.Destination.OwnerUserId == userId, ct);
        if (snapshot is null)
        {
            throw new KeyNotFoundException("Snapshot not found.");
        }

        if (snapshot.Status == BackupSnapshotStatuses.Running)
        {
            throw new InvalidOperationException("Cannot delete a running backup.");
        }

        var dir = BackupStorageService.ParentDirectory(snapshot.ArtifactPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            await storage.PurgeDirectoryAsync(snapshot.Destination, dir, ct);
        }

        db.BackupSnapshots.Remove(snapshot);
        await db.SaveChangesAsync(ct);
    }

    private async Task<List<BackupDestination>> ResolveDestinationsAsync(
        Guid appId, IReadOnlyList<Guid>? destinationIds, CancellationToken ct)
    {
        var userId = await db.WebApps
            .Where(a => a.Id == appId)
            .Select(a => a.Server.OwnerUserId)
            .FirstAsync(ct);

        if (destinationIds is { Count: > 0 })
        {
            var ids = destinationIds.Distinct().ToList();
            return await db.BackupDestinations
                .Where(d => d.OwnerUserId == userId && ids.Contains(d.Id))
                .OrderBy(d => d.Name)
                .ToListAsync(ct);
        }

        var policy = await db.AppBackupPolicies.AsNoTracking().FirstOrDefaultAsync(p => p.AppId == appId, ct);
        if (policy is null)
        {
            return [];
        }

        List<Guid> policyIds;
        try
        {
            policyIds = JsonSerializer.Deserialize<List<Guid>>(policy.DestinationIdsJson, Json) ?? [];
        }
        catch
        {
            policyIds = [];
        }

        return await db.BackupDestinations
            .Where(d => d.OwnerUserId == userId && policyIds.Contains(d.Id))
            .OrderBy(d => d.Name)
            .ToListAsync(ct);
    }

    private static IReadOnlyList<(string Source, int Index)> CollectVolumeSources(AppStackInspection inspection)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<(string, int)>();
        foreach (var container in inspection.Containers)
        {
            foreach (var mount in container.Mounts)
            {
                if (string.IsNullOrWhiteSpace(mount.Source))
                {
                    continue;
                }

                if (seen.Add(mount.Source))
                {
                    result.Add((mount.Source, result.Count));
                }
            }
        }

        return result;
    }

    private static IReadOnlyList<DbDumpScript> BuildDumpScripts(Server server, AppStackInspection inspection)
    {
        var docker = DockerCommandService.DockerPrefix(server);
        var result = new List<DbDumpScript>();

        foreach (var container in inspection.Containers)
        {
            var image = (container.ImageReference ?? string.Empty).ToLowerInvariant();
            var name = container.Name;
            if (!ContainerNameValidator.IsValid(name))
            {
                continue;
            }

            if (image.Contains("postgres"))
            {
                result.Add(new DbDumpScript("postgres",
                    $"{docker}docker exec {name} sh -c 'pg_dumpall --clean --if-exists -U \"${{POSTGRES_USER:-postgres}}\"' > \"$DUMPDIR/db/postgres.sql\"",
                    container.Name, container.ComposeService));
            }
            else if (image.Contains("mariadb"))
            {
                result.Add(new DbDumpScript("mysql",
                    $"{docker}docker exec {name} sh -c 'MYSQL_PWD=\"${{MARIADB_ROOT_PASSWORD:-${{MYSQL_ROOT_PASSWORD:-}}}}\" mariadb-dump --all-databases --single-transaction --quick --routines --events --add-drop-database -u root' > \"$DUMPDIR/db/mysql.sql\"",
                    container.Name, container.ComposeService));
            }
            else if (image.Contains("mysql"))
            {
                result.Add(new DbDumpScript("mysql",
                    $"{docker}docker exec {name} sh -c 'MYSQL_PWD=\"${{MYSQL_ROOT_PASSWORD:-}}\" mysqldump --all-databases --single-transaction --quick --routines --events --add-drop-database -u root' > \"$DUMPDIR/db/mysql.sql\"",
                    container.Name, container.ComposeService));
            }
        }

        return result;
    }

    private async Task EnsureAllowedHostAsync(Server server, CancellationToken ct) =>
        await hostGuard.EnsureAllowedHostAsync(server.Host, isAdmin: false, ct);

    internal static string ServerSlug(Server server)
    {
        var name = new string(server.Name.Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray())
            .Trim('-');
        if (string.IsNullOrWhiteSpace(name))
        {
            name = "server";
        }

        return $"{name}-{server.Id:N}"[..Math.Min($"{name}-{server.Id:N}".Length, 40)];
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..(max - 3)] + "...";
}