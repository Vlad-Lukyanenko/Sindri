using System.Text.Json;
using Sindri.Infrastructure.Persistence;

namespace Sindri.Infrastructure.Docker;

public class DockerCommandService(ISshRunner ssh)
{
    public const string ProtectedLabelKey = "sindri.protected";
    public const string ProtectedContainerName = "sindrilab-panel";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static bool IsProtectedContainer(string? names, string? labels)
    {
        if (!string.IsNullOrWhiteSpace(names))
        {
            foreach (var rawName in names.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var normalized = rawName.Trim().TrimStart('/');
                if (string.Equals(normalized, ProtectedContainerName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(labels))
        {
            foreach (var entry in labels.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var sepIndex = entry.IndexOf('=');
                if (sepIndex <= 0)
                {
                    continue;
                }

                var key = entry[..sepIndex].Trim();
                var value = entry[(sepIndex + 1)..].Trim();
                if (string.Equals(key, ProtectedLabelKey, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static string DockerPrefix(Server server) =>
        string.Equals(server.Username, "root", StringComparison.Ordinal) ? string.Empty : "sudo -n ";

    public static string BuildInstallDockerCommand(Server server) =>
        string.Equals(server.Username, "root", StringComparison.Ordinal)
            ? "bash -o pipefail -c 'curl -fsSL https://get.docker.com | sh'"
            : "bash -o pipefail -c 'curl -fsSL https://get.docker.com | sudo -n sh'";

    public async Task<bool> EnsureRunningAsync(Server server, CancellationToken ct)
    {
        var sudo = DockerPrefix(server);
        var dockerInfo = $"{sudo}docker --host unix:///var/run/docker.sock info";
        var check = await ssh.RunCommandAsync(server, $"{dockerInfo} >/dev/null 2>&1", ct);
        if (check.ExitCode == 0)
            return true;

        var command = $"""
            set -e
            if ! command -v docker >/dev/null 2>&1 || ! systemctl cat docker.service >/dev/null 2>&1; then
              {BuildInstallDockerCommand(server)}
            fi
            {sudo}systemctl enable --now docker
            {dockerInfo} >/dev/null
            """;
        var result = await ssh.RunCommandAsync(server, command, ct);
        if (result.ExitCode != 0)
        {
            var detail = result.StdErr.Trim();
            throw new InvalidOperationException(string.IsNullOrEmpty(detail)
                ? $"Docker failed to start (exit {result.ExitCode})."
                : detail);
        }

        return false;
    }

    public static string BuildUninstallDockerCommand(Server server, bool wipeData)
    {
        var sudo = DockerPrefix(server);
        var lines = new List<string>
        {
            "set -e",
            "echo '==> [1/5] Stopping and removing all Docker containers...'",
            $"if command -v docker >/dev/null 2>&1; then ({sudo}docker ps -aq | xargs -r {sudo}docker rm -f) || true; else echo 'Docker CLI not found, skipping containers.'; fi",
            "echo '==> [2/5] Stopping Docker and containerd services...'",
            $"{sudo}systemctl stop docker docker.socket containerd 2>/dev/null || true",
            "echo '==> [3/5] Purging Docker packages...'",
            $"{sudo}DEBIAN_FRONTEND=noninteractive apt-get purge -y docker-ce docker-ce-cli containerd.io docker-buildx-plugin docker-compose-plugin docker-ce-rootless-extras docker.io || true",
            $"{sudo}DEBIAN_FRONTEND=noninteractive apt-get autoremove -y || true",
            "echo '==> [4/5] Removing Docker system directories...'",
            $"{sudo}rm -rf /var/lib/docker /var/lib/containerd /etc/docker",
            wipeData
                ? "echo '==> [5/5] Wiping SindriLab data directory (/opt/devopstools)...'"
                : "echo '==> [5/5] Keeping /opt/devopstools (wipeData=false).'",
        };

        if (wipeData)
        {
            lines.Add($"{sudo}rm -rf /opt/devopstools");
        }

        lines.Add("echo '==> Docker uninstall completed.'");
        return string.Join("\n", lines);
    }

    public static string BuildContainerLogsCommand(Server server, string containerId, int tail)
    {
        if (!ContainerIdValidator.IsValid(containerId))
        {
            throw new ArgumentException("Invalid container ID.", nameof(containerId));
        }

        var safeTail = Math.Clamp(tail, 1, 5000);
        return $"{DockerPrefix(server)}docker logs -f --tail {safeTail} {containerId}";
    }

    /// <summary>
    /// Builds a <c>docker compose logs -f</c> command for the entire Compose stack of an
    /// application. Compose natively prefixes every line with <c>&lt;service&gt; | </c> and
    /// follows container restarts within the stack. The project name is always pinned to
    /// <c>app.Name</c> (explicit <c>-p</c>), which matches how deployments create it.
    /// </summary>
    public static string BuildAppStackLogsCommand(Server server, WebApp app, int tail)
    {
        if (!WebAppValidators.IsValidName(app.Name))
        {
            throw new ArgumentException("Invalid application name.", nameof(app));
        }

        var safeTail = Math.Clamp(tail, 1, 5000);
        var docker = DockerPrefix(server);
        var appPath = $"/opt/devopstools/apps/{app.Name}";
        // OpenClaw manages its own env via systemd and Compose's env interpolation must not
        // re-read credentials; mirror the isolated --env-file used by the update flow.
        var envFlag = OpenClawCatalog.Matches(app) ? " --env-file /dev/null" : string.Empty;

        string workingDirectory;
        string composeFileAbs;
        if (app.DeploymentMode == AppDeploymentMode.GitCompose)
        {
            var relative = string.IsNullOrWhiteSpace(app.ComposeFilePath)
                ? CustomAppCompose.DefaultFileName
                : CustomAppCompose.NormalizePath(app.ComposeFilePath);
            var relativeDir = Path.GetDirectoryName(relative.Replace('\\', '/'))?.Replace('\\', '/');
            workingDirectory = string.IsNullOrEmpty(relativeDir)
                ? $"{appPath}/repo"
                : $"{appPath}/repo/{relativeDir}";
            composeFileAbs = $"{appPath}/repo/{relative}";
        }
        else if (app.SourceType == "Catalog" || app.DeploymentMode == AppDeploymentMode.InlineCompose)
        {
            workingDirectory = appPath;
            composeFileAbs = $"{appPath}/docker-compose.yml";
        }
        else
        {
            workingDirectory = appPath;
            composeFileAbs = $"{appPath}/docker-compose.devopstools.yml";
        }

        return $"cd {CustomAppCompose.Quote(workingDirectory)} && {docker}docker compose{envFlag} " +
               $"-p {CustomAppCompose.Quote(app.Name)} -f {CustomAppCompose.Quote(composeFileAbs)} " +
               $"logs -f --tail {safeTail} --no-color";
    }

    public static string BuildContainerShellCommand(Server server, string containerName)
    {
        if (!ContainerNameValidator.IsValid(containerName))
        {
            throw new ArgumentException("Invalid container name.", nameof(containerName));
        }

        var docker = $"{DockerPrefix(server)}docker";
        // Choose the shell solely from the availability probe (via `if`), then exec
        // into the container. `exec` replaces the host shell so an interactive exit
        // (non-zero or otherwise) closes the SSH channel without launching a second shell.
        return $"if {docker} exec {containerName} test -x /bin/sh; then " +
               $"exec {docker} exec -it {containerName} /bin/sh; " +
               $"else exec {docker} exec -it {containerName} /bin/bash; fi";
    }

    public async Task<List<ContainerDto>> ListContainersAsync(Server server, CancellationToken ct)
    {
        var cmd = $"{DockerPrefix(server)}docker ps -a --format '{{{{json .}}}}'";
        var result = await ssh.RunCommandAsync(server, cmd, ct);

        if (result.ExitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(result.StdErr)
                ? $"docker ps failed with exit code {result.ExitCode}"
                : result.StdErr.Trim();
            throw new InvalidOperationException(err);
        }

        var containers = new List<ContainerDto>();
        using var reader = new StringReader(result.StdOut);
        string? line;
        while ((line = await reader.ReadLineAsync(ct)) is not null)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var parsed = JsonSerializer.Deserialize<DockerPsLine>(line, JsonOptions);
            if (parsed is null)
            {
                continue;
            }

            containers.Add(new ContainerDto(
                parsed.ID ?? string.Empty,
                parsed.Names ?? string.Empty,
                parsed.Image ?? string.Empty,
                parsed.State ?? string.Empty,
                parsed.Status ?? string.Empty,
                parsed.Ports ?? string.Empty,
                parsed.CreatedAt ?? string.Empty,
                IsProtectedContainer(parsed.Names, parsed.Labels),
                GetLabel(parsed.Labels, "com.docker.compose.project"),
                GetLabel(parsed.Labels, "com.docker.compose.service"),
                GetLabel(parsed.Labels, "sindri.app"),
                GetLabel(parsed.Labels, "sindri.role")));
        }

        return containers;
    }

    public async Task<IReadOnlyList<DockerContainerStats>> ListContainerStatsAsync(Server server, CancellationToken ct)
    {
        var command = $"{DockerPrefix(server)}docker stats --no-stream --format '{{{{json .}}}}'";
        var result = await ssh.RunCommandAsync(server, command, ct);
        if (result.ExitCode != 0)
        {
            var error = string.IsNullOrWhiteSpace(result.StdErr)
                ? $"docker stats failed with exit code {result.ExitCode}"
                : result.StdErr.Trim();
            throw new InvalidOperationException(error);
        }

        return await DockerStatsParser.ParseAsync(result.StdOut, ct);
    }

    private static string? GetLabel(string? labels, string key)
    {
        if (string.IsNullOrWhiteSpace(labels))
        {
            return null;
        }

        foreach (var entry in labels.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var sepIndex = entry.IndexOf('=');
            if (sepIndex <= 0)
            {
                continue;
            }

            var entryKey = entry[..sepIndex].Trim();
            if (!string.Equals(entryKey, key, StringComparison.Ordinal))
            {
                continue;
            }

            var value = entry[(sepIndex + 1)..].Trim();
            return string.IsNullOrEmpty(value) ? null : value;
        }

        return null;
    }

    public async Task<bool> IsContainerProtectedAsync(Server server, string containerId, CancellationToken ct)
    {
        if (!ContainerIdValidator.IsValid(containerId))
        {
            return false;
        }

        if (string.Equals(containerId.TrimStart('/'), ProtectedContainerName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var inspectCmd =
            $"{DockerPrefix(server)}docker inspect --format '{{{{.Name}}}}|{{{{index .Config.Labels \"{ProtectedLabelKey}\"}}}}' {containerId}";
        var inspectResult = await ssh.RunCommandAsync(server, inspectCmd, ct);
        if (inspectResult.ExitCode != 0)
        {
            return false;
        }

        var parts = inspectResult.StdOut.Trim().Split('|', 2);
        var name = parts.Length > 0 ? parts[0].Trim().TrimStart('/') : string.Empty;
        var protectedLabel = parts.Length > 1 ? parts[1].Trim() : string.Empty;

        return string.Equals(name, ProtectedContainerName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(protectedLabel, "true", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<bool> HasProtectedContainersAsync(Server server, CancellationToken ct)
    {
        try
        {
            var containers = await ListContainersAsync(server, ct);
            return containers.Any(c => c.IsProtected);
        }
        catch
        {
            return false;
        }
    }

    public async Task ExecuteActionAsync(Server server, string containerId, string action, CancellationToken ct)
    {
        if (!ContainerIdValidator.IsValid(containerId))
        {
            throw new ArgumentException("Invalid container ID.", nameof(containerId));
        }

        var normalizedAction = action.ToLowerInvariant();
        var subCommand = normalizedAction switch
        {
            "start" => "start",
            "stop" => "stop",
            "restart" => "restart",
            "remove" => "rm -f",
            _ => throw new ArgumentException($"Unsupported action '{action}'. Allowed: start, stop, restart, remove.", nameof(action))
        };

        if (normalizedAction is "stop" or "remove"
            && await IsContainerProtectedAsync(server, containerId, ct))
        {
            throw new ProtectedContainerException(
                "Cannot stop or remove a protected core container (sindri.protected=true).");
        }

        var cmd = $"{DockerPrefix(server)}docker {subCommand} {containerId}";
        var result = await ssh.RunCommandAsync(server, cmd, ct);

        if (result.ExitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(result.StdErr)
                ? $"docker {subCommand} failed with exit code {result.ExitCode}"
                : result.StdErr.Trim();
            throw new InvalidOperationException(err);
        }
    }
}
