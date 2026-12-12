using System.Text.Json;
using System.Text.RegularExpressions;
using Sindri.Application.Features.Apps;
using Sindri.Application.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Sindri.Application.Features.Backups;

/// <summary>
/// Restores an application snapshot: download + extract the archive, pin images to the
/// digest recorded in the manifest, restore volumes (directories or bind-mounted files),
/// start only the database services to replay logical dumps, then start the full stack.
/// Shared by the per-app "one-click restore" and the full-package blueprint import.
/// </summary>
public sealed class AppBackupRestoreService(
    AppDbContext db,
    SshClientService ssh,
    AppStackInspector inspector,
    BackupStorageService storage,
    AppDeploymentLock deploymentLock,
    SyncAppStatusHandler appStatus,
    SecretProtector secretProtector,
    IMemoryCache cache)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly Regex ImageRefRegex = new(
        @"^[A-Za-z0-9_][A-Za-z0-9._/:@-]*$", RegexOptions.Compiled);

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

        var manifestRel = BackupStorageService.ParentDirectory(snapshot.ArtifactPath) is { } dir ? $"{dir}/manifest.json" : "manifest.json";

        await RestoreCoreAsync(server, app, snapshot.Destination, snapshot.ArtifactPath, manifestRel, null, null, null, progress, ct);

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

        OverviewCache.Invalidate(cache, app.Server.OwnerUserId);

        if (progress is not null)
        {
            await progress(new BackupOperationEvent("result", "completed", "Restore completed.", snapshot.DestinationId, snapshot.Destination.Name));
        }
    }

    /// <summary>
    /// Restores a full-package archive for an application imported from a blueprint.
    /// Does not persist app state to the database; the caller owns status updates and
    /// <c>SaveChanges</c>. Returns non-fatal warnings.
    /// </summary>
    public async Task<IReadOnlyList<string>> RestoreImportedAppAsync(
        Server server,
        WebApp app,
        BackupDestination destination,
        string dataPath,
        string manifestPath,
        string? composeContentOverride,
        string? envContentOverride,
        string? manifestPassphrase,
        CancellationToken ct)
    {
        if (!WebAppValidators.IsValidName(app.Name))
        {
            throw new InvalidOperationException("Invalid application name.");
        }

        using var operation = deploymentLock.TryAcquire(app.Id);
        if (operation is null)
        {
            throw new InvalidOperationException("Another operation is in progress for this application.");
        }

        if (await deploymentLock.HasActiveDeploymentAsync(db, app.Id, ct))
        {
            throw new InvalidOperationException("A deployment is in progress; wait for it to finish before restoring.");
        }

        return await RestoreCoreAsync(
            server, app, destination, dataPath, manifestPath,
            string.IsNullOrWhiteSpace(composeContentOverride) ? null : composeContentOverride,
            envContentOverride, manifestPassphrase, null, ct);
    }

    private async Task<IReadOnlyList<string>> RestoreCoreAsync(
        Server server,
        WebApp app,
        BackupDestination destination,
        string dataPath,
        string manifestPath,
        string? composeContentOverride,
        string? envContentOverride,
        string? manifestPassphrase,
        Func<BackupOperationEvent, Task>? progress,
        CancellationToken ct)
    {
        var warnings = new List<string>();

        var manifestJson = await storage.DownloadTextAsync(destination, manifestPath, ct);
        if (BlueprintCrypto.LooksEncrypted(manifestJson))
        {
            if (string.IsNullOrWhiteSpace(manifestPassphrase))
            {
                throw new InvalidOperationException("This snapshot manifest is encrypted; provide its passphrase.");
            }

            manifestJson = BlueprintCrypto.Decrypt(manifestJson, manifestPassphrase.Trim());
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

        var runId = Guid.NewGuid().ToString("N");
        var configDir = $"{AppDeploymentPaths.BaseRoot}/.sindri-restore-config-{runId}";
        var extractDir = $"{AppDeploymentPaths.BaseRoot}/.sindri-restore-{runId}";
        var rcloneName = $"sindri-rclone-{runId[..12]}";
        var sudoPrefix = string.Equals(server.Username, "root", StringComparison.Ordinal) ? string.Empty : "sudo -n ";
        var docker = DockerCommandService.DockerPrefix(server);
        var composePath = AppDeploymentPaths.ComposePath(app);
        var workDir = AppDeploymentPaths.WorkingDirectory(app);

        var config = await storage.BuildConfigAsync(destination, "/sindri-keys", ct);
        await ssh.RunCommandAsync(server,
            $"{sudoPrefix}mkdir -p {CustomAppCompose.Quote($"{configDir}/keys")} {CustomAppCompose.Quote(extractDir)} && {sudoPrefix}chmod 700 {CustomAppCompose.Quote(configDir)} {CustomAppCompose.Quote($"{configDir}/keys")} {CustomAppCompose.Quote(extractDir)}", ct);
        await ssh.WritePrivateFileAsync(server, $"{configDir}/rclone.env", config.EnvFileContent, ct);
        foreach (var (name, content) in config.AuxiliaryFiles)
        {
            await ssh.WritePrivateFileAsync(server, $"{configDir}/keys/{name}", content, ct);
        }

        try
        {
            if (progress is not null)
            {
                await progress(new BackupOperationEvent("download", "running", "Downloading snapshot archive...", destination.Id, destination.Name));
            }

            var downloadScript = RemoteBackupScriptFactory.BuildDownloadCommand(
                server, configDir, rcloneName, dataPath, extractDir);
            var exitCode = -1;
            await foreach (var _ in ssh.StreamCommandAsync(server, downloadScript, code => exitCode = code, ct))
            {
            }

            if (exitCode != 0)
            {
                throw new InvalidOperationException($"Download/extract exited with code {exitCode}.");
            }

            // Stop any existing stack before mutating volumes.
            var downCmd = $"cd {CustomAppCompose.Quote(workDir)} && {docker}docker compose -p {CustomAppCompose.Quote(app.Name)} -f {CustomAppCompose.Quote(composePath)} down";
            await ssh.RunCommandAsync(server, downCmd, ct);

            await WriteComposeConfigAsync(
                server, app, manifest, composePath, workDir, docker,
                composeContentOverride, envContentOverride, sudoPrefix, ct);

            warnings.AddRange(await PinImagesAsync(server, manifest, docker, ct));

            // Materialize containers + named volumes without starting them.
            var createCmd = $"cd {CustomAppCompose.Quote(workDir)} && {docker}docker compose -p {CustomAppCompose.Quote(app.Name)} -f {CustomAppCompose.Quote(composePath)} create --no-build --pull never";
            var createResult = await ssh.RunCommandAsync(server, createCmd, ct);
            if (createResult.ExitCode != 0)
            {
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(createResult.StdErr)
                    ? "docker compose create failed."
                    : createResult.StdErr.Trim());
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
            var dbDataDests = ResolveDbDataDestinations(manifest);
            await RestoreVolumesAsync(server, manifest, mountRestore, dbDataDests, extractDir, sudoPrefix, ct);

            await StartAndRestoreDatabasesAsync(server, manifest, docker, sudoPrefix, extractDir, composePath, workDir, app, ct);

            if (progress is not null)
            {
                await progress(new BackupOperationEvent("restart", "running", "Starting the full stack..."));
            }

            var upCmd = $"cd {CustomAppCompose.Quote(workDir)} && {docker}docker compose -p {CustomAppCompose.Quote(app.Name)} -f {CustomAppCompose.Quote(composePath)} up -d --no-build --pull never";
            var upResult = await ssh.RunCommandAsync(server, upCmd, ct);
            if (upResult.ExitCode != 0)
            {
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(upResult.StdErr) ? "docker compose up failed." : upResult.StdErr.Trim());
            }

            return warnings;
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

    private async Task WriteComposeConfigAsync(
        Server server,
        WebApp app,
        BackupManifestDocument manifest,
        string composePath,
        string workDir,
        string docker,
        string? composeContentOverride,
        string? envContentOverride,
        string sudoPrefix,
        CancellationToken ct)
    {
        await ssh.RunCommandAsync(server, $"{sudoPrefix}mkdir -p {CustomAppCompose.Quote(workDir)}", ct);

        var composeContent = composeContentOverride ?? manifest.ComposeContent;
        if (!string.IsNullOrWhiteSpace(composeContent))
        {
            await ssh.WriteFileAsync(server, composePath, composeContent, ct);
        }

        var envPath = AppDeploymentPaths.EnvPath(app);
        var effectiveEnv = envContentOverride
            ?? manifest.EnvContent
            ?? secretProtector.UnprotectOptional(app.EncryptedEnvVars);
        if (effectiveEnv is not null)
        {
            await ssh.WritePrivateFileAsync(server, envPath, effectiveEnv, ct);
        }

        if (!string.IsNullOrWhiteSpace(manifest.RoutingOverrideContent))
        {
            var expectedOverridePath = AppDeploymentPaths.RoutingOverridePath(app);
            if (!string.IsNullOrWhiteSpace(manifest.RoutingOverridePath))
            {
                var validatedPath = AppDeploymentPaths.EnsurePathInsideApp(app, manifest.RoutingOverridePath);
                if (!string.Equals(validatedPath, expectedOverridePath, StringComparison.Ordinal))
                {
                    throw new InvalidDataException("Manifest routing override path escapes the app directory.");
                }
            }

            await ssh.WriteFileAsync(server, expectedOverridePath, manifest.RoutingOverrideContent, ct);
        }

        await ssh.RunCommandAsync(server, AppComposeGenerator.BuildEnsureNetworkCommand(docker), ct);
    }

    private async Task<IReadOnlyList<string>> PinImagesAsync(
        Server server, BackupManifestDocument manifest, string docker, CancellationToken ct)
    {
        var warnings = new List<string>();
        foreach (var container in manifest.Containers)
        {
            var reference = container.ImageReference;
            if (string.IsNullOrWhiteSpace(reference) || !ImageRefRegex.IsMatch(reference))
            {
                continue;
            }

            var digest = container.RepoDigests.FirstOrDefault(d =>
                !string.IsNullOrWhiteSpace(d) && ImageRefRegex.IsMatch(d));
            if (digest is null)
            {
                warnings.Add($"Exact image digest unavailable for '{reference}'; restored image may not match the original.");
                continue;
            }

            var pull = await ssh.RunCommandAsync(server, $"{docker}docker pull {CustomAppCompose.Quote(digest)}", ct);
            if (pull.ExitCode != 0)
            {
                warnings.Add($"Could not pull pinned image '{reference}'; the registry may require credentials on the target host.");
                continue;
            }

            await ssh.RunCommandAsync(server, $"{docker}docker tag {CustomAppCompose.Quote(digest)} {CustomAppCompose.Quote(reference)}", ct);
        }

        return warnings;
    }

    private async Task RestoreVolumesAsync(
        Server server,
        BackupManifestDocument manifest,
        IReadOnlyList<(BackupManifestMount Manifest, StackMountInfo Current)> mountRestore,
        IReadOnlySet<string> skipDestinations,
        string extractDir,
        string sudoPrefix,
        CancellationToken ct)
    {
        foreach (var (manifestMount, currentMount) in mountRestore)
        {
            if (skipDestinations.Contains(manifestMount.Destination))
            {
                continue;
            }

            var stagingPath = $"{extractDir}/volumes/{manifestMount.Index}";
            var stagingStat = await StatKindAsync(server, stagingPath, sudoPrefix, ct);
            if (stagingStat == Kind.Symlink)
            {
                throw new InvalidDataException("Refusing to restore symbolic link from backup archive.");
            }
            if (stagingStat == Kind.Missing)
            {
                continue;
            }

            var target = currentMount.Source;
            if (stagingStat == Kind.File)
            {
                var parent = Path.GetDirectoryName(target.Replace('\\', '/'))?.Replace('\\', '/');
                if (string.IsNullOrEmpty(parent))
                {
                    continue;
                }

                await ssh.RunCommandAsync(server,
                    $"{sudoPrefix}mkdir -p {CustomAppCompose.Quote(parent)} && {sudoPrefix}cp -a {CustomAppCompose.Quote(stagingPath)} {CustomAppCompose.Quote(target)}", ct);
                continue;
            }

            await ssh.RunCommandAsync(server, $"{sudoPrefix}mkdir -p {CustomAppCompose.Quote(target)}", ct);
            var copyCmd = await HasBinaryAsync(server, "rsync", ct)
                ? $"{sudoPrefix}rsync -a --delete {CustomAppCompose.Quote(stagingPath.TrimEnd('/') + "/")} {CustomAppCompose.Quote(target.TrimEnd('/') + "/")}"
                : $"{sudoPrefix}rm -rf {CustomAppCompose.Quote(target)} && {sudoPrefix}mkdir -p {CustomAppCompose.Quote(target)} && {sudoPrefix}cp -a {CustomAppCompose.Quote(stagingPath + "/.")} {CustomAppCompose.Quote(target + "/")}";
            await ssh.RunCommandAsync(server, copyCmd, ct);
        }
    }

    private async Task StartAndRestoreDatabasesAsync(
        Server server,
        BackupManifestDocument manifest,
        string docker,
        string sudoPrefix,
        string extractDir,
        string composePath,
        string workDir,
        WebApp app,
        CancellationToken ct)
    {
        if (manifest.DatabaseDumps.Count == 0)
        {
            return;
        }

        var dbContainers = ResolveDbContainers(manifest);
        var services = dbContainers
            .Select(c => c.Service)
            .OfType<string>()
            .Where(s => !string.IsNullOrWhiteSpace(s) && IsValidServiceName(s))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (services.Count > 0)
        {
            // Start only the DB services so dumps can be replayed against a fresh database.
            var upDbCmd = $"cd {CustomAppCompose.Quote(workDir)} && {docker}docker compose -p {CustomAppCompose.Quote(app.Name)} -f {CustomAppCompose.Quote(composePath)} up -d --no-build --pull never {string.Join(' ', services.Select(CustomAppCompose.Quote))}";
            var upDbResult = await ssh.RunCommandAsync(server, upDbCmd, ct);
            if (upDbResult.ExitCode != 0)
            {
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(upDbResult.StdErr)
                    ? "Failed to start database containers."
                    : upDbResult.StdErr.Trim());
            }

            foreach (var container in dbContainers)
            {
                if (string.IsNullOrWhiteSpace(container.Container))
                {
                    continue;
                }

                await WaitForContainerReadyAsync(server, container.Container, docker, ct);
            }
        }

        foreach (var dump in manifest.DatabaseDumps)
        {
            if (!string.IsNullOrWhiteSpace(dump.ArchivePath)
                && (!FullBackupPackage.IsValidRelativePath(dump.ArchivePath)
                    || !dump.ArchivePath.StartsWith("db/", StringComparison.Ordinal)))
            {
                throw new InvalidDataException($"Manifest database dump path '{dump.ArchivePath}' is invalid.");
            }

            var engine = dump.Engine.ToLowerInvariant();
            var container = ResolveDumpContainer(dump, dbContainers);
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

            var cmd = engine switch
            {
                "postgres" => $"{docker}docker exec -i {container} sh -c 'psql -v ON_ERROR_STOP=1 -U \"${{POSTGRES_USER:-postgres}}\"' < {CustomAppCompose.Quote(dumpPath)}",
                "mysql" => $"{docker}docker exec -i {container} sh -c 'MYSQL_PWD=\"${{MARIADB_ROOT_PASSWORD:-${{MYSQL_ROOT_PASSWORD:-}}}}\" mysql -u root' < {CustomAppCompose.Quote(dumpPath)}",
                _ => null
            };

            if (cmd is null)
            {
                continue;
            }

            var result = await ssh.RunCommandAsync(server, cmd, ct);
            if (result.ExitCode != 0)
            {
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.StdErr)
                    ? $"Database restore ({engine}) failed."
                    : result.StdErr.Trim());
            }
        }
    }

    private async Task WaitForContainerReadyAsync(Server server, string container, string docker, CancellationToken ct)
    {
        // Bounded wait: poll health status, then fall back to basic JSON parsing failure.
        var wait = string.Join('\n',
        [
            "ready=0",
            "for i in $(seq 1 60); do",
            $"  status=$({docker}docker inspect --format '{{{{.State.Health.Status}}}}' {container} 2>/dev/null || echo 'starting')",
            "  if [ \"$status\" = \"healthy\" ]; then ready=1; break; fi",
            "  sleep 2",
            "done",
            "exit 0"
        ]);
        await ssh.RunCommandAsync(server, wait, ct);
    }

    private async Task<Kind> StatKindAsync(Server server, string path, string sudoPrefix, CancellationToken ct)
    {
        var res = await ssh.RunCommandAsync(server,
            $"{sudoPrefix}sh -c 'if [ -L {CustomAppCompose.Quote(path)} ]; then echo symlink; elif [ -f {CustomAppCompose.Quote(path)} ]; then echo file; elif [ -d {CustomAppCompose.Quote(path)} ]; then echo dir; else echo missing; fi'", ct);
        return res.StdOut.Trim() switch
        {
            "symlink" => Kind.Symlink,
            "file" => Kind.File,
            "dir" => Kind.Dir,
            _ => Kind.Missing
        };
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

    private static IReadOnlySet<string> ResolveDbDataDestinations(BackupManifestDocument manifest)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dump in manifest.DatabaseDumps)
        {
            var engine = dump.Engine.ToLowerInvariant();
            if (engine == "postgres")
            {
                result.Add("/var/lib/postgresql/data");
            }
            else if (engine == "mysql")
            {
                result.Add("/var/lib/mysql");
            }
        }

        return result;
    }

    private static IReadOnlyList<(string Container, string? Service)> ResolveDbContainers(BackupManifestDocument manifest)
    {
        var result = new List<(string, string?)>();
        foreach (var container in manifest.Containers)
        {
            var image = (container.ImageReference ?? string.Empty).ToLowerInvariant();
            if (image.Contains("postgres") || image.Contains("mysql") || image.Contains("mariadb"))
            {
                result.Add((container.Name, container.Service));
            }
        }

        if (result.Count == 0)
        {
            foreach (var container in manifest.Containers)
            {
                var role = (container.Role ?? string.Empty).ToLowerInvariant();
                if (role is "db" or "postgres" or "mysql" or "mariadb")
                {
                    result.Add((container.Name, container.Service));
                }
            }
        }

        return result;
    }

    private static string? ResolveDumpContainer(
        BackupManifestDbDump dump, IReadOnlyList<(string Container, string? Service)> dbContainers)
    {
        if (!string.IsNullOrWhiteSpace(dump.Container))
        {
            return dump.Container;
        }

        return dbContainers.FirstOrDefault().Container;
    }

    private static bool IsValidServiceName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && Regex.IsMatch(name, @"^[A-Za-z0-9_][A-Za-z0-9_.-]*$");

    private async Task<bool> HasBinaryAsync(Server server, string binary, CancellationToken ct)
    {
        var sudoPrefix = string.Equals(server.Username, "root", StringComparison.Ordinal) ? string.Empty : "sudo -n ";
        var res = await ssh.RunCommandAsync(server, $"command -v {binary} >/dev/null 2>&1 && echo yes || echo no", ct);
        return string.Equals(res.StdOut.Trim(), "yes", StringComparison.Ordinal);
    }

    private enum Kind
    {
        File,
        Dir,
        Symlink,
        Missing
    }
}