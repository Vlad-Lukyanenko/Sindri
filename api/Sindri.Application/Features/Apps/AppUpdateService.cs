using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Sindri.Application.Features.Apps;

public sealed record AppUpdateEvent(
    string Step, string State, string? Message = null, AppUpdateStatus? UpdateStatus = null);

public sealed class AppUpdateService(
    AppDbContext db,
    SshClientService ssh,
    AppDeploymentLock deploymentLock,
    IHttpClientFactory clients,
    SyncAppStatusHandler appStatus,
    ILogger<AppUpdateService> logger)
{
    public Task<List<AppUpdateStatus>> ListAsync(Guid serverId, CancellationToken ct) =>
        db.AppUpdateStatuses.AsNoTracking()
            .Where(item => item.ServerId == serverId)
            .OrderBy(item => item.AppName)
            .ToListAsync(ct);

    public async Task<List<AppUpdateStatus>> CheckAsync(Server server, bool scheduled, CancellationToken ct)
    {
        if (!server.DockerInstalled)
            return await ListAsync(server.Id, ct);

        var apps = await db.WebApps.AsNoTracking()
            .Where(app => app.ServerId == server.Id &&
                (app.LastDeployedAt != null || app.LastDeployStatus == "Running"))
            .ToListAsync(ct);
        if (scheduled && (apps.Count == 0 || !await IsReachableAsync(server, ct)))
            return await ListAsync(server.Id, ct);

        using var client = clients.CreateClient(nameof(AppImageRegistry));
        var remoteDigests = new Dictionary<AppImageRegistry, (string? Digest, string? Error)>();
        foreach (var app in apps)
        {
            if (!WebAppValidators.IsValidName(app.Name))
                continue;

            using var operation = deploymentLock.TryAcquire(app.Id);
            if (operation is null ||
                await deploymentLock.HasActiveDeploymentAsync(db, app.Id, ct) ||
                !await db.WebApps.AnyAsync(item => item.Id == app.Id, ct))
                continue;

            var status = await GetStatusAsync(app, ct);
            try
            {
                var (references, images) = await GetRunningImagesAsync(server, app, ct);
                var errors = new List<string>();
                var local = new List<string>();
                var remote = new List<string>();
                var hasUpdate = false;
                foreach (var image in images)
                {
                    if (!remoteDigests.TryGetValue(image.Registry, out var result))
                    {
                        try
                        {
                            result = (await image.Registry.GetDigestAsync(client, ct), null);
                        }
                        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException ||
                                                   (ex is OperationCanceledException && !ct.IsCancellationRequested))
                        {
                            var reason = ex is OperationCanceledException ? "Registry request timed out." : ex.Message;
                            result = (null, reason);
                        }
                        remoteDigests.Add(image.Registry, result);
                    }

                    var isCurrent = result.Digest is not null && image.Digests.Contains(result.Digest, StringComparer.Ordinal);
                    if (result.Error is not null)
                        errors.Add($"{image.Reference}: {result.Error}");
                    else
                        hasUpdate |= !isCurrent;

                    local.Add(isCurrent ? result.Digest! : image.Digests[0]);
                    remote.Add(result.Digest ?? "");
                }

                status.ImageReference = string.Join(", ", references);
                status.LocalDigest = local.Count == 0 ? null : string.Join(',', local);
                status.RemoteDigest = remote.All(string.IsNullOrEmpty) ? null : string.Join(',', remote);
                status.HasUpdate = hasUpdate;
                status.LastError = errors.Count == 0 ? null : string.Join("\n", errors.Distinct());
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Could not inspect running images for {App} on {ServerId}", app.Name, server.Id);
                status.LastError = ex is InvalidOperationException
                    ? ex.Message.Split('\n', 2)[0]
                    : "Could not inspect the running images over SSH.";
            }

            status.LastCheckedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }

        return await ListAsync(server.Id, ct);
    }

    public async Task UpdateAsync(
        Server server, WebApp app, AppUpdateStatus status, Func<AppUpdateEvent, Task> report)
    {
        var prefix = DockerCommandService.DockerPrefix(server);
        var compose = Compose(app, prefix);
        const string snapshotStep = "snapshot";
        const string verifyStep = "verify";
        var step = snapshotStep;
        var recreating = false;

        try
        {
            await report(new(step, "running"));
            var snapshot = await RunAsync(server,
                InspectRunning(compose, prefix, "{{.Name}}={{.Image}}"), CancellationToken.None);
            RequireSuccess(snapshot, "Could not record the current container image IDs.");
            if (string.IsNullOrWhiteSpace(snapshot.StdOut))
                throw new InvalidOperationException("No running containers were found for this application.");

            var services = await RunAsync(server, $"{compose} config --services", CancellationToken.None);
            RequireSuccess(services, "Could not read the Compose services.");
            var expectedServices = Lines(services.StdOut).ToHashSet(StringComparer.Ordinal);
            var expectedNames = Lines(snapshot.StdOut).Select(line => line.Split('=', 2)[0].TrimStart('/'))
                .ToHashSet(StringComparer.Ordinal);
            await report(new(step, "completed", Output(snapshot)));

            step = "pull";
            await report(new(step, "running"));
            var pull = await RunAsync(server, $"{compose} pull --policy always --ignore-buildable",
                CancellationToken.None, TimeSpan.FromMinutes(10));
            RequireSuccess(pull, "Docker could not pull the application images.");
            await report(new(step, "completed", Output(pull)));

            step = "recreate";
            await report(new(step, "running"));
            recreating = true;
            var up = OpenClawCatalog.Matches(app)
                ? OpenClawCatalog.StartCommand(prefix, app.Name)
                : $"{compose} up -d --remove-orphans --no-build --pull never";
            var recreate = await RunAsync(server, $"""
                trap '' HUP
                log=$(mktemp) || exit 1
                trap 'rm -f "$log"' EXIT
                ({up}) </dev/null >"$log" 2>&1
                result=$?
                cat "$log"
                exit "$result"
                """, CancellationToken.None, TimeSpan.FromMinutes(3));
            RequireSuccess(recreate, "Docker could not recreate the application containers.");
            await report(new(step, "completed", Output(recreate)));

            step = verifyStep;
            await report(new(step, "running"));
            await Task.Delay(TimeSpan.FromSeconds(5));
            using var verifyTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(75));
            try
            {
                while (true)
                {
                    var ps = await RunAsync(server, $"{compose} ps --all --orphans=false --format json", verifyTimeout.Token);
                    RequireSuccess(ps, "Could not read the container states.");
                    var containers = ReadContainerStates(ps.StdOut);
                    var failed = containers.Where(item =>
                        (item.State != "running" || item.Health == "unhealthy") &&
                        !(app.TemplateId == DeveloperToolsCatalog.PlaneId &&
                          item.Service == DeveloperToolsCatalog.PlaneMigratorService &&
                          item.State == "exited" && item.ExitCode == 0))
                        .Select(item => $"{item.Name} ({item.State}, health: {item.Health ?? "none"})").ToList();
                    failed.AddRange(expectedServices.Except(containers.Select(item => item.Service))
                        .Select(service => $"{service} (missing service)"));
                    failed.AddRange(expectedNames.Except(containers.Select(item => item.Name))
                        .Select(name => $"{name} (missing container)"));
                    if (containers.Count == 0 || failed.Count > 0)
                        throw new InvalidOperationException("The application did not stay running. " + string.Join(", ", failed));
                    if (containers.All(item => item.Health is null or "" or "healthy"))
                        break;

                    await Task.Delay(TimeSpan.FromSeconds(3), verifyTimeout.Token);
                }
            }
            catch (OperationCanceledException) when (verifyTimeout.IsCancellationRequested)
            {
                throw new InvalidOperationException("The application did not become healthy within the startup window.");
            }

            await report(new(step, "completed", "Application services are ready."));
        }
        catch (Exception ex)
        {
            var message = ex is InvalidOperationException ? ex.Message
                : ex is OperationCanceledException ? "The update step timed out."
                : "The SSH operation failed. Check the server connection and application state.";
            logger.LogWarning(ex, "Application update failed at {Step} for {App} on {ServerId}", step, app.Name, server.Id);
            if (recreating)
            {
                try
                {
                    var logs = await RunAsync(server, $"{compose} logs --tail=40 --no-color", CancellationToken.None);
                    if (Output(logs) is { Length: > 0 } output)
                        message += "\n\n" + output;
                }
                catch (Exception logError)
                {
                    logger.LogDebug(logError, "Could not read logs for {App} on {ServerId}", app.Name, server.Id);
                }
            }

            status.LastError = message.Split('\n', 2)[0];
            await SaveUpdateStatusAsync(app);
            await report(new(step, "failed", message));
            await report(new("result", "failed", status.LastError, status));
            return;
        }

        await report(new("cleanup", "running"));
        try
        {
            var prune = await RunAsync(server, $"{prefix}docker image prune -f", CancellationToken.None);
            RequireSuccess(prune, "Docker could not remove old dangling images.");
            await report(new("cleanup", "completed", Output(prune)));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not prune Docker images on {ServerId}", server.Id);
            await report(new("cleanup", "warning", "The application is running. Docker could not clean up dangling images."));
        }

        // The tag can change between the check and the pull. Record the digests actually running.
        try
        {
            var (references, images) = await GetRunningImagesAsync(server, app, CancellationToken.None);
            status.ImageReference = string.Join(", ", references);
            status.LocalDigest = images.Count == 0 ? null : string.Join(',', images.Select(image => image.Digests[0]));
            status.RemoteDigest = status.LocalDigest;
            status.LastError = null;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not refresh image digests for {App} on {ServerId}", app.Name, server.Id);
            status.LocalDigest = null;
            status.RemoteDigest = null;
            status.LastError = "The containers are running. Their image digests could not be refreshed.";
        }

        status.HasUpdate = false;
        status.LastCheckedAtUtc = DateTime.UtcNow;
        if (await SaveUpdateStatusAsync(app))
        {
            await RefreshAppStatusBestEffortAsync(server, CancellationToken.None);
            await report(new("result", "completed", status.LastError, status));
        }
        else
            await report(new("result", "completed", "Could not save the image update status. Run Check Updates to refresh it."));
    }

    private async Task RefreshAppStatusBestEffortAsync(Server server, CancellationToken ct)
    {
        try
        {
            await appStatus.RefreshServerAsync(server, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // A failed cache refresh must not change the image update outcome.
        }
    }

    private async Task<bool> SaveUpdateStatusAsync(WebApp app)
    {
        try
        {
            await db.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateException ex)
        {
            logger.LogWarning(ex, "Could not save image update status for {App} on {ServerId}", app.Name, app.ServerId);
            return false;
        }
    }

    private async Task<AppUpdateStatus> GetStatusAsync(WebApp app, CancellationToken ct)
    {
        var status = await db.AppUpdateStatuses.SingleOrDefaultAsync(
            item => item.ServerId == app.ServerId && item.AppName == app.Name, ct);
        if (status is not null)
            return status;

        status = new AppUpdateStatus { AppName = app.Name, ServerId = app.ServerId };
        db.AppUpdateStatuses.Add(status);
        return status;
    }

    private async Task<bool> IsReachableAsync(Server server, CancellationToken ct)
    {
        try
        {
            var result = await RunAsync(server, $"{DockerCommandService.DockerPrefix(server)}docker version --format '{{{{.Server.Version}}}}'",
                ct, TimeSpan.FromSeconds(20));
            return result.ExitCode == 0;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogDebug(ex, "Skipping image checks for unreachable server {ServerId}", server.Id);
            return false;
        }
    }

    private async Task<(string[] References, List<RunningImage> Images)> GetRunningImagesAsync(
        Server server, WebApp app, CancellationToken ct)
    {
        var prefix = DockerCommandService.DockerPrefix(server);
        var compose = Compose(app, prefix);
        var containers = await RunAsync(server,
            InspectRunning(compose, prefix, "{{.Config.Image}}|{{.Image}}"), ct);
        RequireSuccess(containers, "Could not inspect the application containers.");

        var candidates = new List<(string Reference, string Id, AppImageRegistry Registry)>();
        var references = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in Lines(containers.StdOut))
        {
            var fields = line.Split('|', 2);
            if (fields.Length != 2 || !AppImageRegistry.DigestPattern.IsMatch(fields[1]))
                throw new InvalidOperationException("Docker returned an invalid container image ID.");

            references.Add(fields[0]);
            // Images built locally from a Git repo (sindri-app-*) are never published to a registry.
            if (fields[0].StartsWith(AppComposeGenerator.GetAppImageName(string.Empty), StringComparison.Ordinal))
                continue;
            if (AppImageRegistry.Parse(fields[0]) is { } registry)
                candidates.Add((fields[0], fields[1], registry));
        }

        if (candidates.Count == 0)
            return (references.ToArray(), []);

        var ids = string.Join(' ', candidates.Select(item => item.Id).Distinct());
        var images = await RunAsync(server, $"{prefix}docker image inspect --format '{{{{.Id}}}}|{{{{json .RepoDigests}}}}' {ids}", ct);
        RequireSuccess(images, "Could not inspect the application images.");
        var repoDigests = Lines(images.StdOut).Select(line => line.Split('|', 2)).ToDictionary(
            fields => fields[0], fields => JsonSerializer.Deserialize<string[]>(fields[1]) ?? []);

        var running = new List<RunningImage>();
        foreach (var candidate in candidates.Distinct())
        {
            var digests = new List<string>();
            foreach (var repoDigest in repoDigests[candidate.Id])
            {
                var parts = repoDigest.Split('@', 2);
                if (parts.Length == 2 && AppImageRegistry.DigestPattern.IsMatch(parts[1]) &&
                    AppImageRegistry.Parse(parts[0]) is { } source &&
                    source.Host == candidate.Registry.Host && source.Repository == candidate.Registry.Repository)
                    digests.Add(parts[1]);
            }
            if (digests.Count > 0)
                running.Add(new(candidate.Reference, candidate.Registry, digests));
        }

        return (references.ToArray(), running);
    }

    private async Task<SshCommandResult> RunAsync(
        Server server, string command, CancellationToken ct, TimeSpan? timeout = null)
    {
        using var commandTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        commandTimeout.CancelAfter(timeout ?? TimeSpan.FromSeconds(45));
        return await ssh.RunCommandAsync(server, command, commandTimeout.Token);
    }

    private static string Compose(WebApp app, string prefix)
    {
        if (!WebAppValidators.IsValidName(app.Name))
            throw new InvalidOperationException("Invalid application name.");

        var file = app.SourceType == "Catalog" ? "docker-compose.yml" : "docker-compose.devopstools.yml";
        var env = OpenClawCatalog.Matches(app) ? " --env-file /dev/null" : "";
        var path = $"/opt/devopstools/apps/{app.Name}";
        return $"cd '{path}' && {prefix}docker compose{env} -f '{path}/{file}'";
    }

    private static string InspectRunning(string compose, string prefix, string format) =>
        $"""
        ids=$({compose} ps --status running -q) || exit $?
        set -f
        for id in $ids; do
            case "$id" in *[!a-f0-9]*) exit 1;; esac
        done
        printf '%s\n' "$ids" | {prefix}xargs -r docker container inspect --format '{format}'
        """;

    private static string[] Lines(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static void RequireSuccess(SshCommandResult result, string message)
    {
        if (result.ExitCode != 0)
            throw new InvalidOperationException($"{message} (exit {result.ExitCode})\n{Output(result)}".TrimEnd());
    }

    private static string? Output(SshCommandResult result)
    {
        var output = $"{result.StdOut.Trim()}\n{result.StdErr.Trim()}".Trim();
        if (output.Length == 0)
            return null;
        return output.Length <= 16_000 ? output : "…\n" + output[^16_000..];
    }

    private static List<ComposeContainer> ReadContainerStates(string output)
    {
        var json = output.Trim();
        if (json.StartsWith('['))
            return JsonSerializer.Deserialize<List<ComposeContainer>>(json) ?? [];
        return Lines(json).Select(line => JsonSerializer.Deserialize<ComposeContainer>(line)
            ?? throw new JsonException("Docker returned a null container state.")).ToList();
    }

    private sealed record RunningImage(string Reference, AppImageRegistry Registry, List<string> Digests);
    private sealed record ComposeContainer(string Name, string Service, string State, string? Health, int? ExitCode);
}
