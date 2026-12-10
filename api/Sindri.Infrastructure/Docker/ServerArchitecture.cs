using Sindri.Infrastructure.Persistence;
using Sindri.Infrastructure.Ssh;

namespace Sindri.Infrastructure.Docker;

internal static class ServerArchitecture
{
    internal static string? Normalize(string value) => value.Trim().ToLowerInvariant() switch
    {
        "x86_64" or "amd64" => "x86_64",
        "aarch64" or "arm64" => "arm64",
        _ => null
    };

    internal static async Task<string?> DetectAsync(SshClientService ssh, Server server, CancellationToken ct)
    {
        var result = await ssh.RunCommandAsync(server, "uname -m", ct);
        if (result.ExitCode != 0)
            throw new InvalidOperationException("Could not detect the server CPU architecture with uname -m.");

        return Normalize(result.StdOut);
    }
}
