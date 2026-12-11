using Sindri.Infrastructure.Persistence;
using Sindri.Infrastructure.Ssh;

namespace Sindri.Infrastructure.Docker;

public record ServerOsInfo(string? Name, OsCompatibility Compatibility);

internal static class ServerOs
{
    public const string UnsupportedMessage =
        "Unsupported OS: Sindri currently supports only Ubuntu 22.04 / 24.04 LTS and Debian 12 / 13.";

    private const string DetectCommand =
        "if [ -f /etc/os-release ]; then . /etc/os-release; " +
        "echo \"PRETTY=$PRETTY_NAME\"; echo \"ID=$ID\"; echo \"VERSION_ID=$VERSION_ID\"; echo \"ID_LIKE=$ID_LIKE\"; " +
        "else echo \"UNAME=$(uname -sr)\"; fi";

    internal static async Task<ServerOsInfo> DetectAsync(SshClientService ssh, Server server, CancellationToken ct)
    {
        var result = await ssh.RunCommandAsync(server, DetectCommand, ct);
        // Non-zero exit (e.g. a Windows SSH shell) means os-release could not be read at all.
        return result.ExitCode == 0 ? Parse(result.StdOut) : new ServerOsInfo(null, OsCompatibility.Unsupported);
    }

    internal static ServerOsInfo Parse(string output)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            values[line[..eq].Trim()] = line[(eq + 1)..].Trim().Trim('"');
        }

        values.TryGetValue("PRETTY", out var pretty);
        values.TryGetValue("UNAME", out var uname);
        var name = !string.IsNullOrWhiteSpace(pretty) ? pretty : string.IsNullOrWhiteSpace(uname) ? null : uname;

        values.TryGetValue("ID", out var id);
        values.TryGetValue("VERSION_ID", out var versionId);
        values.TryGetValue("ID_LIKE", out var idLike);

        return new ServerOsInfo(name, Classify(id, versionId, idLike));
    }

    internal static OsCompatibility Classify(string? id, string? versionId, string? idLike)
    {
        id = id?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(id)) return OsCompatibility.Unsupported;

        if (id == "ubuntu")
            return versionId is "22.04" or "24.04" ? OsCompatibility.Supported : OsCompatibility.Untested;

        if (id == "debian")
            return versionId is "12" or "13" ? OsCompatibility.Supported : OsCompatibility.Untested;

        var likes = (idLike ?? string.Empty).ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return likes.Contains("debian") || likes.Contains("ubuntu")
            ? OsCompatibility.Untested
            : OsCompatibility.Unsupported;
    }
}
