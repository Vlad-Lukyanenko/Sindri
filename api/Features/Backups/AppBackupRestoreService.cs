using System.Text.Json;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Apps;
using DevOpsTools.Api.Features.Containers;
using DevOpsTools.Api.Features.Overview;
using DevOpsTools.Api.Infrastructure.Ssh;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace DevOpsTools.Api.Features.Backups;

/// <summary>
/// One-click restore: stop the stack, stream the snapshot archive back from the
/// destination through a one-shot rclone container, restore volumes and database dumps,
/// and restart the stack pinned to the images recorded in the manifest.
/// </summary>
public sealed class AppBackupRestoreService(
    AppDbContext db,
    SshClientService ssh,
    AppStackInspector inspector,
    BackupStorageService storage,
    AppDeploymentLock deploymentLock,
    AppStatusService appStatus,
    IMemoryCache cache,
    ILogger<AppBackupRestoreService> logger)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task RestoreAsync(
        Guid appId,
        Guid snapshotId,
        Guid userId,
        Func<BackupOperationEvent, Task>? progress,
        CancellationToken ct)
    {
        var snapshot = await db.BackupSnapshots
            .Include(s => s.Destination)
            .FirstOrDefaultAsync(s => s.Id == snapshotId && s.AppId == appId
                && s.App.Server.OwnerUserId == userId && s.Destination.OwnerUserId == userId, ct)
            ?? throw new KeyNotFoundException("Snapshot not found.");

        if (snapshot.Status != BackupSnapshotStatuses.Success)
        {
            throw new InvalidOperationException("Only successful snapshots can be restored.");
        }

        var app = await db.WebApps.Include(a => a.Server)
            .FirstOrDefaultAsync(a => a.Id == appId, ct) ?? throw new KeyNotFoundException("Application not found.");

        var server = app.Server;
        if (!WebAppValidators.IsValidName(app.Name))
        {
            throw new InvalidOperationException("Invalid application name.");
        }

        using var operation = deploymentLock.TryAcquire(appId);
        if (operation is null)
        {
            throw new InvalidOperationException("Another operation is in progress for this application.");
        }

        if (await deploymentLock.HasActiveDeploymentAsync(db, appId, ct))
        {
            throw new InvalidOperationException("A deployment is in progress; wait for it to finish before restoring.");
        }

        if (progress is not null)
        {
            await progress(new BackupOperationEvent("preflight", "running", "Validating snapshot manifest..."));
        }

        var manifestRel = BackupStorageService.ParentDirectory(snapshot.ArtifactPath) is { } dir ? $"{dir}/manifest.json" : "manifest.json";
        string manifestJson;
        try
        {
            manifestJson = await storage.DownloadTextAsync(snapshot.Destination, manifestRel, ct);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Could not download snapshot manifest: {ex.Message}");
        }

        BackupManifestDocument manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<BackupManifestDocument>(manifestJson, Json)
                ?? throw new InvalidOperationException("Empty manifest.");
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Manifest is invalid: {ex.Message}");
        }

        if (manifest.SchemaVersion != BackupManifest.CurrentSchemaVersion)
        {
            throw new InvalidOperationException($"Unsupported manifest schema version {manifest.SchemaVersion}.");
        }

        var currentInspection = await inspector.InspectAsync(server, app, ct);
        var currentMounts = new List<StackMountInfo>();
        foreach (var c in currentInspection.Containers)
        {
            foreach (var m in c.Mounts)
            {
                if (!currentMounts.Any(existing => existing.Source == m.Source))
                {
                    currentMounts.Add(m);
                }
            }
        }

        var mountRestore = MapMounts(manifest, currentMounts);

        var runId = Guid.NewGuid().ToString("N");
        var configDir = $"/opt/devopstools/.sindri-restore-config-{runId}";
        var extractDir = $"/opt/devopstools/.sindri-restore-{runId}";
        var rcloneName = $"sindri-rclone-{runId[..12]}";
        var sudoPrefix = string.Equals(server.Username, "root", StringComparison.Ordinal) ? string.Empty : "sudo -n ";
        var docker = DockerCommandService.DockerPrefix(server);

        var config = await storage.BuildConfigAsync(snapshot.Destination, "/sindri-config", ct);
        await ssh.RunCommandAsync(server,
            $"{sudoPrefix}mkdir -p {CustomAppCompose.Quote(configDir)} {CustomAppCompose.Quote(extractDir)} && {sudoPrefix}chmod 700 {CustomAppCompose.Quote(configDir)} {CustomAppCompose.Quote(extractDir)}", ct);
        await ssh.WritePrivateFileAsync(server, $"{configDir}/rclone.conf", config.IniContent, ct);
        foreach (var (name, content) in config.AuxiliaryFiles)
        {
            await ssh.WritePrivateFileAsync(server, $"{configDir}/{name}", content, ct);
        }

        var composePath = AppDeploymentPaths.ComposePath(app);
        var workDir = AppDeploymentPaths.WorkingDirectory(app);

        try
        {
            if (progress is not null)
            {
                await progress(new BackupOperationEvent("stop", "running", $"Stopping '{app.Name}'...", snapshot.DestinationId, snapshot.Destination.Name));
            }

            var downCmd = $"cd {CustomAppCompose.Quote(workDir)} && {docker}docker compose -p {CustomAppCompose.Quote(app.Name)} -f {CustomAppCompose.Quote(composePath)} down";
            await ssh.RunCommandAsync(server, downCmd, ct);

            if (progress is not null)
            {
                await progress(new BackupOperationEvent("download", "running", "Downloading snapshot archive...", snapshot.DestinationId, snapshot.Destination.Name));
            }

            var downloadScript = RemoteBackupScriptFactory.BuildDownloadCommand(
                server, configDir, rcloneName, snapshot.ArtifactPath, extractDir);
            var exitCode = -1;
            await foreach (var _ in ssh.StreamCommandAsync(server, downloadScript, code => exitCode = code, ct))
            {
            }

            if (exitCode != 0)
            {
                throw new InvalidOperationException($"Download/extract exited with code {exitCode}.");
            }

            if (progress is not null)
            {
                await progress(new BackupOperationEvent("unpack", "running", "Restoring volumes..."));
            }

            foreach (var (manifestMount, currentMount) in mountRestore)
            {
                var stagingPath = $"{extractDir}/volumes/{manifestMount.Index}";
                var check = await ssh.RunCommandAsync(server, $"{sudoPrefix}test -d {CustomAppCompose.Quote(stagingPath)}", ct);
                if (check.ExitCode != 0)
                {
                    continue;
                }

                var target = currentMount.Source;
                var copyCmd = await HasBinaryAsync(server, "rsync", ct)
                    ? $"{sudoPrefix}rsync -a --delete {CustomAppCompose.Quote(stagingPath.TrimEnd('/') + "/")} {CustomAppCompose.Quote(target.TrimEnd('/') + "/")}"
                    : $"{sudoPrefix}rm -rf {CustomAppCompose.Quote(target)} && {sudoPrefix}mkdir -p {CustomAppCompose.Quote(target)} && {sudoPrefix}cp -a {CustomAppCompose.Quote(stagingPath + "/.")} {CustomAppCompose.Quote(target + "/")}";
                await ssh.RunCommandAsync(server, copyCmd, ct);
            }

            if (progress is not null)
            {
                await progress(new BackupOperationEvent("restart", "running", "Writing configuration and restarting the stack..."));
            }

            if (!string.IsNullOrWhiteSpace(manifest.ComposeContent))
            {
                await ssh.WriteFileAsync(server, composePath, manifest.ComposeContent, ct);
            }

            var envPath = AppDeploymentPaths.EnvPath(app);
            await ssh.WritePrivateFileAsync(server, envPath, manifest.EnvContent ?? string.Empty, ct);

            if (!string.IsNullOrWhiteSpace(manifest.RoutingOverrideContent) && !string.IsNullOrWhiteSpace(manifest.RoutingOverridePath))
            {
                await ssh.WriteFileAsync(server, manifest.RoutingOverridePath, manifest.RoutingOverrideContent, ct);
            }

            var upCmd = $"cd {CustomAppCompose.Quote(workDir)} && {docker}docker compose -p {CustomAppCompose.Quote(app.Name)} -f {CustomAppCompose.Quote(composePath)} up -d --no-build --pull never";
            var upResult = await ssh.RunCommandAsync(server, upCmd, ct);
            if (upResult.ExitCode != 0)
            {
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(upResult.StdErr) ? "docker compose up failed." : upResult.StdErr.Trim());
            }

            if (progress is not null)
            {
                await progress(new BackupOperationEvent("database", "running", "Restoring database dumps..."));
            }

            await RestoreDatabasesAsync(server, manifest, extractDir, docker, sudoPrefix, ct);

            app.LastDeployStatus = "Running";
            app.LastDeployedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);

            try
            {
                await appStatus.RefreshServerAsync(server, ct);
            }
            catch
            {
                // Non-fatal.
            }

            OverviewController.InvalidateCache(cache, app.Server.OwnerUserId);

            if (progress is not null)
            {
                await progress(new BackupOperationEvent("result", "completed", "Restore completed.", snapshot.DestinationId, snapshot.Destination.Name));
            }
        }
        finally
        {
            try
            {
                await ssh.RunCommandAsync(server,
                    $"{sudoPrefix}rm -rf {CustomAppCompose.Quote(extractDir)} {CustomAppCompose.Quote(configDir)}; {docker}docker rm -f {rcloneName} >/dev/null 2>&1 || true",
                    CancellationToken.None);
            }
            catch
            {
                // Best-effort cleanup.
            }
        }
    }

    private static IReadOnlyList<(BackupManifestMount Manifest, StackMountInfo Current)> MapMounts(
        BackupManifestDocument manifest, IReadOnlyList<StackMountInfo> current)
    {
        var result = new List<(BackupManifestMount, StackMountInfo)>();
        foreach (var mm in manifest.Mounts)
        {
            var matches = current.Where(c => string.Equals(c.Destination, mm.Destination, StringComparison.Ordinal)).ToList();
            var target = matches.Count == 1
                ? matches[0]
                : matches.FirstOrDefault(c => string.Equals(c.Source, mm.Source, StringComparison.Ordinal));

            if (target is null)
            {
                throw new InvalidOperationException(
                    $"Could not map snapshot mount '{mm.Destination}' to a current stack mount.");
            }

            result.Add((mm, target));
        }

        return result;
    }

    private async Task RestoreDatabasesAsync(
        Server server,
        BackupManifestDocument manifest,
        string extractDir,
        string docker,
        string sudoPrefix,
        CancellationToken ct)
    {
        foreach (var dump in manifest.DatabaseDumps)
        {
            var engine = dump.Engine.ToLowerInvariant();
            var container = ResolveDbContainer(manifest);
            if (string.IsNullOrWhiteSpace(container) || !ContainerNameValidator.IsValid(container))
            {
                continue;
            }

            var dumpPath = $"{extractDir}/db/{engine}.sql";
            var exists = await ssh.RunCommandAsync(server, $"{sudoPrefix}test -f {CustomAppCompose.Quote(dumpPath)}", ct);
            if (exists.ExitCode != 0)
            {
                continue;
            }

            string? cmd = engine switch
            {
                "postgres" => $"{docker}docker exec -i {container} psql -U postgres -v ON_ERROR_STOP=1 < {CustomAppCompose.Quote(dumpPath)}",
                "mysql" => $"{docker}docker exec -i {container} sh -c 'mysql -u root --force' < {CustomAppCompose.Quote(dumpPath)}",
                _ => null
            };

            if (cmd is not null)
            {
                await ssh.RunCommandAsync(server, cmd, ct);
            }
        }
    }

    private static string? ResolveDbContainer(BackupManifestDocument manifest)
    {
        foreach (var container in manifest.Containers)
        {
            var image = (container.ImageReference ?? string.Empty).ToLowerInvariant();
            if (image.Contains("postgres") || image.Contains("mysql") || image.Contains("mariadb"))
            {
                return container.Name;
            }
        }

        return manifest.Containers.FirstOrDefault(c =>
            string.Equals(c.Role, "db", StringComparison.OrdinalIgnoreCase)
            || string.Equals(c.Role, "postgres", StringComparison.OrdinalIgnoreCase))?.Name;
    }

    private async Task<bool> HasBinaryAsync(Server server, string binary, CancellationToken ct)
    {
        var sudoPrefix = string.Equals(server.Username, "root", StringComparison.Ordinal) ? string.Empty : "sudo -n ";
        var res = await ssh.RunCommandAsync(server, $"command -v {binary} >/dev/null 2>&1 && echo yes || echo no", ct);
        return string.Equals(res.StdOut.Trim(), "yes", StringComparison.Ordinal);
    }
}