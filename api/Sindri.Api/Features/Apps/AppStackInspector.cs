using System.Text.Json;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Containers;
using DevOpsTools.Api.Infrastructure.Ssh;

namespace DevOpsTools.Api.Features.Apps;

public sealed record StackMountInfo(
    string Type,           // "bind" | "volume"
    string? Name,          // volume name (only for volumes)
    string Source,         // host path (bind) or volume _data host path
    string Destination,
    bool ReadOnly);

public sealed record StackContainerInfo(
    string Id,
    string Name,
    string? ComposeService,
    string? Role,
    string State,
    string? ImageReference,
    string? ImageId,
    IReadOnlyList<string> RepoDigests,
    IReadOnlyDictionary<string, string> Env,
    IReadOnlyList<StackMountInfo> Mounts);

public sealed record AppStackInspection(
    string ComposePath,
    string EnvPath,
    string? RoutingOverridePath,
    string? ComposeContent,
    string? EnvContent,
    string? RoutingOverrideContent,
    IReadOnlyList<StackContainerInfo> Containers,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Reads the live on-disk Compose/.env files and inspects the running Docker stack of an
/// application. Used by both the infrastructure blueprint export and app snapshots.
/// </summary>
public sealed class AppStackInspector(
    SshClientService ssh,
    DockerCommandService docker)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public async Task<AppStackInspection> InspectAsync(Server server, WebApp app, CancellationToken ct)
    {
        var warnings = new List<string>();
        var composePath = AppDeploymentPaths.ComposePath(app);
        var envPath = AppDeploymentPaths.EnvPath(app);
        var overridePath = AppDeploymentPaths.RoutingOverridePath(app);

        var composeContent = await ReadSoftAsync(server, composePath, warnings, ct);
        var envContent = await ReadSoftAsync(server, envPath, warnings, ct);
        var overrideContent = await ReadSoftAsync(server, overridePath, warnings, ct);

        var containers = await InspectContainersAsync(server, app, warnings, ct);

        return new AppStackInspection(
            composePath,
            envPath,
            overrideContent is null ? null : overridePath,
            composeContent,
            envContent,
            overrideContent,
            containers,
            warnings);
    }

    private async Task<List<StackContainerInfo>> InspectContainersAsync(
        Server server, WebApp app, List<string> warnings, CancellationToken ct)
    {
        var result = new List<StackContainerInfo>();
        var prefix = DockerCommandService.DockerPrefix(server);

        ContainerDto[] all;
        try
        {
            all = (await docker.ListContainersAsync(server, ct)).ToArray();
        }
        catch (Exception ex)
        {
            warnings.Add($"Could not list Docker containers: {ex.Message}");
            return result;
        }

        var stack = all.Where(c =>
                string.Equals(c.ComposeProject, app.Name, StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.AppName, app.Name, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (stack.Count == 0)
        {
            return result;
        }

        var ids = stack
            .Where(c => ContainerIdValidator.IsValid(c.Id))
            .Select(c => c.Id)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        // Docker `inspect` returns an array mirroring the argument order.
        var inspectCmd = $"{prefix}docker inspect {string.Join(' ', ids)} 2>/dev/null || true";
        var inspectResult = await ssh.RunCommandAsync(server, inspectCmd, ct);
        JsonElement[] inspected;
        try
        {
            using var doc = JsonDocument.Parse(inspectResult.StdOut);
            inspected = doc.RootElement.ValueKind == JsonValueKind.Array
                ? doc.RootElement.EnumerateArray().ToArray()
                : [];
        }
        catch
        {
            inspected = [];
        }

        var imageIds = new List<string>();
        var containers = new List<JsonElement>(inspected);
        foreach (var raw in inspected)
        {
            string? imageId = null;
            if (raw.TryGetProperty("Image", out var img) && img.ValueKind == JsonValueKind.String)
            {
                imageId = img.GetString();
            }

            if (!string.IsNullOrWhiteSpace(imageId)
                && imageId.StartsWith("sha256:", StringComparison.Ordinal)
                && IsHex(imageId["sha256:".Length..])
                && !imageIds.Contains(imageId, StringComparer.Ordinal))
            {
                imageIds.Add(imageId);
            }
        }

        var digestsByImage = await InspectImageDigestsAsync(server, prefix, imageIds, ct);

        foreach (var c in stack)
        {
            var raw = inspected.FirstOrDefault(e =>
                e.TryGetProperty("Id", out var idProp)
                && idProp.ValueKind == JsonValueKind.String
                && string.Equals(idProp.GetString(), c.Id, StringComparison.Ordinal));

            result.Add(BuildContainerInfo(c, raw, digestsByImage));
        }

        return result;
    }

    private async Task<Dictionary<string, List<string>>> InspectImageDigestsAsync(
        Server server, string prefix, List<string> imageIds, CancellationToken ct)
    {
        var map = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        if (imageIds.Count == 0)
        {
            return map;
        }

        var cmd = $"{prefix}docker image inspect {string.Join(' ', imageIds)} 2>/dev/null || true";
        var res = await ssh.RunCommandAsync(server, cmd, ct);
        try
        {
            using var doc = JsonDocument.Parse(res.StdOut);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return map;
            }

            foreach (var img in doc.RootElement.EnumerateArray())
            {
                var id = img.TryGetProperty("Id", out var idProp) ? idProp.GetString() : null;
                if (string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }

                var digests = new List<string>();
                if (img.TryGetProperty("RepoDigests", out var rd) && rd.ValueKind == JsonValueKind.Array)
                {
                    foreach (var d in rd.EnumerateArray())
                    {
                        if (d.GetString() is { } ds && !string.IsNullOrWhiteSpace(ds))
                        {
                            digests.Add(ds);
                        }
                    }
                }

                map[id] = digests;
            }
        }
        catch
        {
            // Fall through with an empty map — digests are best-effort.
        }

        return map;
    }

    private static StackContainerInfo BuildContainerInfo(
        ContainerDto c, JsonElement raw, Dictionary<string, List<string>> digestsByImage)
    {
        var name = string.IsNullOrWhiteSpace(c.Names)
            ? string.Empty
            : c.Names.Split(',')[0].Trim().TrimStart('/');

        string? imageReference = null;
        string? imageId = null;
        string state = c.State;
        var env = new Dictionary<string, string>(StringComparer.Ordinal);
        var mounts = new List<StackMountInfo>();

        if (raw.ValueKind == JsonValueKind.Object)
        {
            if (raw.TryGetProperty("Config", out var cfg) && cfg.ValueKind == JsonValueKind.Object)
            {
                if (cfg.TryGetProperty("Image", out var img) && img.ValueKind == JsonValueKind.String)
                {
                    imageReference = string.IsNullOrWhiteSpace(img.GetString()) ? null : img.GetString();
                }

                if (cfg.TryGetProperty("Env", out var envArr) && envArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var entry in envArr.EnumerateArray())
                    {
                        var s = entry.GetString();
                        if (string.IsNullOrEmpty(s)) continue;
                        var eq = s.IndexOf('=');
                        if (eq > 0)
                        {
                            env[s[..eq]] = s[(eq + 1)..];
                        }
                    }
                }
            }

            if (raw.TryGetProperty("Image", out var idProp) && idProp.ValueKind == JsonValueKind.String)
            {
                imageId = idProp.GetString();
            }

            if (raw.TryGetProperty("State", out var stateEl)
                && stateEl.ValueKind == JsonValueKind.Object
                && stateEl.TryGetProperty("Status", out var statusEl))
            {
                state = statusEl.GetString() ?? state;
            }

            if (raw.TryGetProperty("Mounts", out var mountsEl) && mountsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in mountsEl.EnumerateArray())
                {
                    var type = m.TryGetProperty("Type", out var t) ? t.GetString() ?? string.Empty : string.Empty;
                    var src = m.TryGetProperty("Source", out var s) ? s.GetString() ?? string.Empty : string.Empty;
                    var dst = m.TryGetProperty("Destination", out var d) ? d.GetString() ?? string.Empty : string.Empty;
                    var readOnly = m.TryGetProperty("RW", out var rw) && rw.ValueKind == JsonValueKind.False;
                    var volName = type == "volume" && m.TryGetProperty("Name", out var n)
                        ? n.GetString()
                        : null;

                    if (string.IsNullOrWhiteSpace(src) || string.IsNullOrWhiteSpace(dst))
                    {
                        continue;
                    }

                    mounts.Add(new StackMountInfo(type, volName, src, dst, readOnly));
                }
            }
        }

        var digests = new List<string>();
        if (imageId is not null && digestsByImage.TryGetValue(imageId, out var found))
        {
            digests.AddRange(found);
        }

        return new StackContainerInfo(
            c.Id,
            name,
            c.ComposeService,
            c.AppRole,
            state,
            imageReference,
            imageId,
            digests,
            env,
            mounts);
    }

    private async Task<string?> ReadSoftAsync(Server server, string path, List<string> warnings, CancellationToken ct)
    {
        try
        {
            return await ssh.ReadFileAsync(server, path, ct);
        }
        catch (Exception ex)
        {
            warnings.Add($"Could not read '{path}': {ex.Message}");
            return null;
        }
    }

    private static bool IsHex(string s)
    {
        if (s.Length == 0) return false;
        foreach (var ch in s)
        {
            if (!Uri.IsHexDigit(ch)) return false;
        }

        return true;
    }
}