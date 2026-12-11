using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sindri.Infrastructure.Docker;

/// <summary>Resolves the internal container port of a Git-deployed app.</summary>
public static class ContainerPortResolver
{
    public const int DefaultPort = 8080;

    /// <summary>Explicit port (&gt; 0) wins, then the detected one, then 8080.</summary>
    public static int Resolve(int? explicitPort, int? detectedPort) =>
        explicitPort is > 0 ? explicitPort.Value
        : detectedPort is > 0 and <= 65535 ? detectedPort.Value
        : DefaultPort;

    public static string BuildInspectCommand(string dockerPrefix, string image) =>
        $"{dockerPrefix}docker image inspect --format '{{{{json .Config.ExposedPorts}}}}' '{image}'";

    /// <summary>Parses `{"80/tcp":{},"443/tcp":{}}` and returns the lowest-order first TCP port.</summary>
    public static int? ParseExposedPorts(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Trim() == "null")
            return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return null;
            foreach (var property in doc.RootElement.EnumerateObject())
            {
                var parts = property.Name.Split('/');
                if (parts.Length == 2 && !parts[1].Equals("tcp", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (int.TryParse(parts[0], out var port) && port is > 0 and <= 65535)
                    return port;
            }
        }
        catch (JsonException)
        {
        }
        return null;
    }

    /// <summary>Fallback: first numeric TCP port of an EXPOSE directive in the Dockerfile text.</summary>
    public static int? ParseDockerfileExpose(string? dockerfile)
    {
        if (string.IsNullOrWhiteSpace(dockerfile))
            return null;
        foreach (Match line in Regex.Matches(dockerfile, @"^\s*EXPOSE\s+(.+)$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
        {
            foreach (var token in line.Groups[1].Value.Split(' ', '\t', '\r'))
            {
                var parts = token.Trim().Split('/');
                if (parts.Length == 2 && !parts[1].Equals("tcp", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (int.TryParse(parts[0], out var port) && port is > 0 and <= 65535)
                    return port;
            }
        }
        return null;
    }
}
