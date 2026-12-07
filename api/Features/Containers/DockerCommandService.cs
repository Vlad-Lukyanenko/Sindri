using System.Text.Json;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Infrastructure.Ssh;

namespace DevOpsTools.Api.Features.Containers;

public class DockerCommandService(SshClientService ssh)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static string DockerPrefix(Server server) =>
        string.Equals(server.Username, "root", StringComparison.Ordinal) ? string.Empty : "sudo -n ";

    public static string BuildInstallDockerCommand(Server server) =>
        string.Equals(server.Username, "root", StringComparison.Ordinal)
            ? "curl -fsSL https://get.docker.com | sh"
            : "curl -fsSL https://get.docker.com | sudo -n sh";

    public static string BuildContainerLogsCommand(Server server, string containerId, int tail)
    {
        if (!ContainerIdValidator.IsValid(containerId))
        {
            throw new ArgumentException("Invalid container ID.", nameof(containerId));
        }

        var safeTail = Math.Clamp(tail, 1, 5000);
        return $"{DockerPrefix(server)}docker logs -f --tail {safeTail} {containerId}";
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
                parsed.CreatedAt ?? string.Empty));
        }

        return containers;
    }

    public async Task ExecuteActionAsync(Server server, string containerId, string action, CancellationToken ct)
    {
        if (!ContainerIdValidator.IsValid(containerId))
        {
            throw new ArgumentException("Invalid container ID.", nameof(containerId));
        }

        var subCommand = action.ToLowerInvariant() switch
        {
            "start" => "start",
            "stop" => "stop",
            "restart" => "restart",
            "remove" => "rm -f",
            _ => throw new ArgumentException($"Unsupported action '{action}'. Allowed: start, stop, restart, remove.", nameof(action))
        };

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
