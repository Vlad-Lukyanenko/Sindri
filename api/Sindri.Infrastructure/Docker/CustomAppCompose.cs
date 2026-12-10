using System.Text;
using System.Text.Json;
using Sindri.Infrastructure.Persistence;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Sindri.Infrastructure.Docker;

internal static class CustomAppCompose
{
    internal const string DefaultFileName = "docker-compose.yml";
    internal const string OverrideFileName = "docker-compose.sindri.override.yml";
    internal const string RemovalFileName = "docker-compose.sindri.remove.yml";

    internal static string NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return DefaultFileName;

        path = path.Trim();
        while (path.StartsWith("./", StringComparison.Ordinal))
            path = path[2..];
        return path;
    }

    internal static string? NormalizeTarget(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : name.Trim();

    internal static string? Validate(AppDeploymentMode mode, string path, string? content, string? target, string? domain)
    {
        if (mode == AppDeploymentMode.Dockerfile)
            return null;

        if (target is not null && !WebAppValidators.IsValidContainerName(target))
            return "Target service name may contain only letters, digits, underscores, periods, and hyphens.";
        if (domain is not null && target is null)
            return "A target service name is required when a domain is configured.";

        if (mode == AppDeploymentMode.GitCompose)
        {
            return !path.Contains('\\') && !path.Any(char.IsControl)
                && path.Split('/').All(segment => segment is not ("" or "." or ".." or ".git"))
                && !path.EndsWith("/.env", StringComparison.Ordinal) && path != ".env"
                ? null : "Compose file path must point to a Compose file inside the repository.";
        }

        return ValidateContent(content, target, domain);
    }

    internal static string? ValidateContent(string? content, string? target = null, string? domain = null)
    {
        if (string.IsNullOrWhiteSpace(content))
            return "Compose file content cannot be empty.";
        try
        {
            var yaml = new YamlStream();
            yaml.Load(new StringReader(content));
            if (yaml.Documents.Count != 1 || yaml.Documents[0].RootNode is not YamlMappingNode root
                || !root.Children.TryGetValue(new YamlScalarNode("services"), out var node)
                || node is not YamlMappingNode services || services.Children.Count == 0)
            {
                return "Compose YAML must contain a non-empty top-level services mapping.";
            }

            return domain is not null && target is not null && !services.Children.ContainsKey(new YamlScalarNode(target))
                ? $"Compose YAML has no service named '{target}'." : null;
        }
        catch (YamlException ex)
        {
            return $"Invalid Compose YAML at line {ex.Start.Line}, column {ex.Start.Column}.";
        }
    }

    internal static string Quote(string value) => $"'{AppCatalogRegistry.EscapeSingleQuotes(value)}'";

    internal static string BuildPrefix(string dockerPrefix, WebApp app) =>
        $"{dockerPrefix}docker compose --progress plain -p {Quote(app.Name)}";

    internal static string GenerateRoutingOverride(WebApp app, JsonElement model, JsonElement service)
    {
        if (service.TryGetProperty("network_mode", out _))
            throw new InvalidOperationException($"Service '{app.TargetServiceName}' uses network_mode and cannot join Caddy's network.");

        var networks = model.TryGetProperty("networks", out var configured)
            ? configured.EnumerateObject().ToList() : [];
        var shared = networks.FirstOrDefault(network =>
            network.Value.TryGetProperty("external", out var external) && external.ValueKind == JsonValueKind.True
            && network.Value.TryGetProperty("name", out var name) && name.GetString() == AppComposeGenerator.SharedNetworkName);
        var networkKey = shared.Value.ValueKind != JsonValueKind.Undefined ? shared.Name : "sindri-caddy";
        if (shared.Value.ValueKind == JsonValueKind.Undefined)
        {
            while (networks.Any(network => network.Name == networkKey))
                networkKey += "-proxy";
        }

        var alias = $"sindri-{app.Id:N}";
        var yaml = new StringBuilder();
        yaml.AppendLine("services:");
        yaml.AppendLine($"  {JsonSerializer.Serialize(app.TargetServiceName)}:");
        yaml.AppendLine("    networks:");
        // Adding an explicit network would otherwise replace Compose's implicit default.
        if (service.TryGetProperty("networks", out var serviceNetworks)
            && serviceNetworks.TryGetProperty("default", out _) && networkKey != "default")
        {
            yaml.AppendLine("      default: {}");
        }
        yaml.AppendLine($"      {JsonSerializer.Serialize(networkKey)}:");
        yaml.AppendLine($"        aliases: [{alias}]");
        yaml.AppendLine("    labels:");
        yaml.AppendLine($"      caddy: {JsonSerializer.Serialize(app.Domain)}");
        yaml.AppendLine($"      caddy_ingress_network: {AppComposeGenerator.SharedNetworkName}");
        yaml.AppendLine($"      caddy.reverse_proxy: \"{alias}:{app.InternalPort}\"");
        if (shared.Value.ValueKind == JsonValueKind.Undefined)
        {
            yaml.AppendLine("networks:");
            yaml.AppendLine($"  {networkKey}:");
            yaml.AppendLine($"    name: {AppComposeGenerator.SharedNetworkName}");
            yaml.AppendLine("    external: true");
        }
        return yaml.ToString();
    }

    internal static string GenerateRemovalFile(JsonElement model)
    {
        // Keep only resource metadata. Uninstall must work even after a broken Compose edit
        // or a Git checkout changes the paths referenced by the last deployment.
        var resources = new Dictionary<string, object>
        {
            ["services"] = model.GetProperty("services").EnumerateObject()
                .ToDictionary(service => service.Name, _ => new { image = "scratch" })
        };
        foreach (var kind in new[] { "networks", "volumes" })
        {
            if (model.TryGetProperty(kind, out var definitions))
            {
                resources[kind] = definitions.EnumerateObject().ToDictionary(
                    definition => definition.Name,
                    definition => new
                    {
                        name = definition.Value.GetProperty("name").GetString()!.Replace("$", "$$"),
                        external = definition.Value.TryGetProperty("external", out var external)
                            && external.ValueKind == JsonValueKind.True
                    });
            }
        }
        return JsonSerializer.Serialize(resources);
    }
}
