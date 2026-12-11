using Sindri.Core.Abstractions;

namespace Sindri.Infrastructure.Docker;

/// <summary>Detects whether the VM runs this panel's own container (works behind NAT/Cloudflare).</summary>
internal static class PanelHostDetector
{
    internal const string PanelContainerName = "sindrilab-panel";

    internal static async Task<bool> DetectAsync(ISshRunner ssh, Server server, CancellationToken ct)
    {
        var prefix = DockerCommandService.DockerPrefix(server);
        var result = await ssh.RunCommandAsync(
            server,
            $"{prefix}docker ps --format '{{{{.ID}}}}|{{{{.Names}}}}|{{{{.Label \"sindri.core\"}}}}' 2>/dev/null",
            ct);
        return result.ExitCode == 0 && Match(result.StdOut, Environment.MachineName);
    }

    internal static bool Match(string output, string machineName)
    {
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split('|');
            var id = parts[0];
            if (id.Length > 0 && machineName.Length >= id.Length
                && machineName.StartsWith(id, StringComparison.OrdinalIgnoreCase))
                return true;
            if (parts.Length > 1 && string.Equals(parts[1], PanelContainerName, StringComparison.OrdinalIgnoreCase))
                return true;
            if (parts.Length > 2 && string.Equals(parts[2], "true", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}
