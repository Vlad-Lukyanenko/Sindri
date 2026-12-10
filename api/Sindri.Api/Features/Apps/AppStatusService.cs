using System.Text.Json;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Containers;
using DevOpsTools.Api.Infrastructure.Ssh;
using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Features.Apps;

/// <summary>
/// Caches the live Docker state of each installed application in SQLite so the app
/// list can render instantly (Stale-While-Revalidate) and only a background call
/// reaches out over SSH.
/// </summary>
public sealed class AppStatusService(
    AppDbContext db,
    DockerCommandService docker,
    SshClientService ssh,
    ILogger<AppStatusService> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    /// <summary>
    /// Runs a single lightweight <c>docker ps -a</c> against the VM, updates each
    /// application's cached status, and saves it to SQLite. On SSH/Docker failure it
    /// rethrows so callers leave any previous cache intact.
    /// </summary>
    public async Task<IReadOnlyList<WebApp>> RefreshServerAsync(Server server, CancellationToken ct)
    {
        var apps = await db.WebApps
            .Where(a => a.ServerId == server.Id)
            .OrderByDescending(a => a.CreatedAt)
            .ToListAsync(ct);

        if (apps.Count == 0 || !server.DockerInstalled)
        {
            return apps;
        }

        var containers = await docker.ListContainersAsync(server, ct);
        var now = DateTime.UtcNow;

        foreach (var app in apps)
        {
            if (!WebAppValidators.IsValidName(app.Name))
            {
                continue;
            }

            var status = await BuildStatusAsync(server, app, containers, ct);
            app.CachedContainersJson = JsonSerializer.Serialize(status, JsonOptions);
            app.LastKnownStatus = DeriveStatus(app, status.Containers);
            app.StatusUpdatedAt = now;
        }

        await db.SaveChangesAsync(ct);
        return apps;
    }

    public static string? Serialize(CachedAppStatus status) =>
        JsonSerializer.Serialize(status, JsonOptions);

    public CachedAppStatus? Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<CachedAppStatus>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            // Old or malformed payloads must not break the whole app list.
            logger.LogDebug(ex, "Could not deserialize cached app status.");
            return null;
        }
    }

    public CachedAppStatus? ReadCache(WebApp app) => Deserialize(app.CachedContainersJson);

    /// <summary>
    /// Reconstructs the "Stack (X/Y)" summary from the cached containers. Returns
    /// <c>null</c> when there is nothing cached for this app yet.
    /// </summary>
    public AppStackSummaryDto? BuildStackSummary(WebApp app)
    {
        var cache = ReadCache(app);
        if (cache is null || cache.Containers.Count == 0)
        {
            return null;
        }

        var running = cache.Containers.Count(c => IsRunning(c) && !IsUnhealthy(c));
        return new AppStackSummaryDto(running, cache.Containers.Count, cache.Containers);
    }

    private async Task<CachedAppStatus> BuildStatusAsync(
        Server server,
        WebApp app,
        IReadOnlyList<ContainerDto> containers,
        CancellationToken ct)
    {
        var matched = MatchContainers(app, containers);
        var stack = BuildStackContainers(app, matched);

        bool? adGuardConfigured = null;
        if (IsAdGuardHomeApp(app))
        {
            adGuardConfigured = await IsAdGuardConfiguredAsync(server, app, ct);
        }

        return new CachedAppStatus(stack, adGuardConfigured);
    }

    private static IReadOnlyList<ContainerDto> MatchContainers(WebApp app, IReadOnlyList<ContainerDto> containers)
    {
        var name = app.Name;
        var proxyName = $"{name}-proxy";
        var result = new List<ContainerDto>();

        foreach (var container in containers)
        {
            if (string.Equals(container.AppName, name, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(container.ComposeProject, name, StringComparison.OrdinalIgnoreCase))
            {
                result.Add(container);
                continue;
            }

            foreach (var containerName in Names(container))
            {
                if (string.Equals(containerName, name, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(containerName, proxyName, StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(container);
                    break;
                }
            }
        }

        return result;
    }

    private static IReadOnlyList<StackContainerStatusDto> BuildStackContainers(
        WebApp app,
        IReadOnlyList<ContainerDto> matched)
    {
        var expected = ExpectedRoles(app);
        if (expected.Count == 0)
        {
            // Custom / single-container apps: report whatever live containers we matched,
            // excluding the Plane migrator that exits successfully as part of startup.
            return matched
                .Where(c => !(app.TemplateId == DeveloperToolsCatalog.PlaneId &&
                              string.Equals(c.ComposeService, DeveloperToolsCatalog.PlaneMigratorService, StringComparison.OrdinalIgnoreCase) &&
                              string.Equals(c.State, "exited", StringComparison.OrdinalIgnoreCase) &&
                              string.Equals(c.Status, "Exited (0)", StringComparison.OrdinalIgnoreCase)))
                .Select(ToStackStatus)
                .ToList();
        }

        if (matched.Count == 0)
        {
            return IsConsideredDeployed(app)
                ? expected.Select(r => new StackContainerStatusDto(r.Role, r.ContainerName, "missing", "Not created")).ToList()
                : [];
        }

        var byName = new Dictionary<string, ContainerDto>(StringComparer.OrdinalIgnoreCase);
        var byRole = new Dictionary<string, ContainerDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var container in matched)
        {
            foreach (var containerName in Names(container))
            {
                byName.TryAdd(containerName, container);
            }
            if (!string.IsNullOrWhiteSpace(container.AppRole))
            {
                byRole.TryAdd(container.AppRole, container);
            }
        }

        var result = new List<StackContainerStatusDto>(expected.Count);
        foreach (var (role, containerName) in expected)
        {
            if (byName.TryGetValue(containerName, out var byNameContainer) ||
                byRole.TryGetValue(role, out byNameContainer))
            {
                result.Add(new StackContainerStatusDto(role, containerName, NormalizeState(byNameContainer.State), byNameContainer.Status));
            }
            else
            {
                result.Add(new StackContainerStatusDto(role, containerName, "missing", "Not created"));
            }
        }

        return result;
    }

    private static StackContainerStatusDto ToStackStatus(ContainerDto container)
    {
        var role = string.IsNullOrWhiteSpace(container.AppRole)
            ? string.IsNullOrWhiteSpace(container.ComposeService)
                ? (Names(container).FirstOrDefault() ?? container.Id)
                : container.ComposeService
            : container.AppRole;
        return new StackContainerStatusDto(role, Names(container).FirstOrDefault() ?? container.Id, NormalizeState(container.State), container.Status);
    }

    private static string DeriveStatus(WebApp app, IReadOnlyList<StackContainerStatusDto> containers)
    {
        if (containers.Count == 0)
        {
            return IsConsideredDeployed(app) ? "Stopped" : "Unknown";
        }

        var running = containers.Count(c => IsRunning(c) && !IsUnhealthy(c));
        var hasUnhealthy = containers.Any(IsUnhealthy);
        if (running == containers.Count && !hasUnhealthy)
        {
            return "Running";
        }
        if (running > 0)
        {
            return "Partial";
        }
        return "Stopped";
    }

    private static IReadOnlyList<(string Role, string ContainerName)> ExpectedRoles(WebApp app)
    {
        if (IsNextcloudApp(app))
        {
            return [("app", app.Name), ("db", $"{app.Name}-db"), ("redis", $"{app.Name}-redis"), ("cron", $"{app.Name}-cron")];
        }
        if (IsMattermostApp(app))
        {
            return [("mattermost", app.Name), ("postgres", $"{app.Name}-postgres")];
        }
        if (IsMatrixApp(app))
        {
            return [("synapse", app.Name)];
        }
        return [];
    }

    private static IEnumerable<string> Names(ContainerDto container)
    {
        if (string.IsNullOrWhiteSpace(container.Names))
        {
            return [];
        }

        return container.Names
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(name => name.TrimStart('/'))
            .Where(name => name.Length > 0);
    }

    private static string NormalizeState(string state) => string.IsNullOrWhiteSpace(state) ? "unknown" : state.Trim();

    private static bool IsRunning(StackContainerStatusDto container) =>
        string.Equals(container.State, "running", StringComparison.OrdinalIgnoreCase);

    private static bool IsUnhealthy(StackContainerStatusDto container) =>
        container.Status?.Contains("unhealthy", StringComparison.OrdinalIgnoreCase) == true;

    private static bool IsUnhealthy(ContainerDto container) =>
        container.Status?.Contains("unhealthy", StringComparison.OrdinalIgnoreCase) == true;

    private static bool IsConsideredDeployed(WebApp app) =>
        app.LastDeployedAt is not null ||
        app.LastDeployStatus is "Running" or "Failed";

    private static bool IsCatalogApp(WebApp app) =>
        string.Equals(app.SourceType, "Catalog", StringComparison.OrdinalIgnoreCase);

    private static bool IsAdGuardHomeApp(WebApp app) =>
        IsCatalogApp(app) && string.Equals(app.TemplateId, AppCatalogRegistry.AdGuardHomeTemplateId, StringComparison.OrdinalIgnoreCase);

    private static bool IsNextcloudApp(WebApp app) =>
        IsCatalogApp(app) && string.Equals(app.TemplateId, AppCatalogRegistry.NextcloudTemplateId, StringComparison.OrdinalIgnoreCase);

    private static bool IsMattermostApp(WebApp app) =>
        IsCatalogApp(app) && string.Equals(app.TemplateId, AppCatalogRegistry.MattermostTemplateId, StringComparison.OrdinalIgnoreCase);

    private static bool IsMatrixApp(WebApp app) =>
        IsCatalogApp(app) && string.Equals(app.TemplateId, AppCatalogRegistry.MatrixTemplateId, StringComparison.OrdinalIgnoreCase);

    private async Task<bool> IsAdGuardConfiguredAsync(Server server, WebApp adGuardApp, CancellationToken ct)
    {
        if (!server.DockerInstalled || !WebAppValidators.IsValidName(adGuardApp.Name))
        {
            return false;
        }

        try
        {
            var configFile = $"/opt/devopstools/apps/{adGuardApp.Name}/conf/AdGuardHome.yaml";
            var check = await ssh.RunCommandAsync(
                server,
                $"if [ -f '{configFile}' ]; then echo YES; else echo NO; fi",
                ct);
            return string.Equals(check.StdOut.Trim(), "YES", StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Could not check AdGuard configuration for {App} on {ServerId}.", adGuardApp.Name, server.Id);
            return false;
        }
    }

    public sealed record CachedAppStatus(
        IReadOnlyList<StackContainerStatusDto> Containers,
        bool? AdGuardConfigured);
}