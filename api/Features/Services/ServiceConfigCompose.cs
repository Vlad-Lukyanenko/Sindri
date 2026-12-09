using System.Text;
using System.Text.RegularExpressions;
using DevOpsTools.Api.Features.Apps;
using YamlDotNet.RepresentationModel;

namespace DevOpsTools.Api.Features.Services;

internal sealed record ServiceComposeNormalization(string ComposeContent, string EnvVars);

internal static class ServiceConfigCompose
{
    internal static string ExtractLegacyEnv(string composeContent, string serviceType)
    {
        var values = ReadEnvironmentValues(composeContent, serviceType);
        return string.Join('\n', values.Select(pair => $"{pair.Key}={FormatDotEnvValue(pair.Value)}"));
    }

    internal static ServiceComposeNormalization Normalize(
        string composeContent,
        string envContent,
        string serviceType,
        string instanceName)
    {
        var root = ManagedComposeEditor.Parse(composeContent);
        var services = GetServices(root);
        if (!services.Children.TryGetValue(new YamlScalarNode(instanceName), out var primaryNode)
            || primaryNode is not YamlMappingNode primary)
        {
            throw new InvalidDataException($"Compose YAML must retain the managed service '{instanceName}'.");
        }

        var envValues = AppCatalogRegistry.ParseEnvVars(envContent)
            .Select(pair => pair.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var env = new StringBuilder(envContent.TrimEnd());

        foreach (var service in services.Children.Select(pair => pair.Value).OfType<YamlMappingNode>())
        {
            var entries = ReadEnvironment(service);
            foreach (var (key, value) in entries)
            {
                if (!envValues.Contains(key))
                {
                    AppendEnv(env, key, value);
                    envValues.Add(key);
                }
            }

            if (serviceType.Equals("redis", StringComparison.OrdinalIgnoreCase)
                && TryGet(service, "command", out var command)
                && ReadRedisPassword(command) is { } redisPassword)
            {
                if (!envValues.Contains("REDIS_PASSWORD"))
                {
                    AppendEnv(env, "REDIS_PASSWORD", redisPassword);
                    envValues.Add("REDIS_PASSWORD");
                }
                Set(service, "command", new YamlSequenceNode(
                    "sh",
                    "-c",
                    "exec redis-server --appendonly yes --requirepass \"$${REDIS_PASSWORD}\""));
            }

            Remove(service, "environment");
            EnsureEnvFile(service);
        }

        EnsureSindriIntegration(root, primary, serviceType, instanceName);
        var output = new YamlStream(new YamlDocument(root));
        using var writer = new StringWriter();
        output.Save(writer, assignAnchors: false);
        return new ServiceComposeNormalization(writer.ToString(), env.ToString());
    }

    private static Dictionary<string, string> ReadEnvironmentValues(string composeContent, string serviceType)
    {
        var root = ManagedComposeEditor.Parse(composeContent);
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var service in GetServices(root).Children.Select(pair => pair.Value).OfType<YamlMappingNode>())
        {
            foreach (var (key, value) in ReadEnvironment(service))
                values[key] = value;

            if (serviceType.Equals("redis", StringComparison.OrdinalIgnoreCase)
                && TryGet(service, "command", out var command)
                && ReadRedisPassword(command) is { } password)
            {
                values["REDIS_PASSWORD"] = password;
            }
        }
        return values;
    }

    private static List<KeyValuePair<string, string>> ReadEnvironment(YamlMappingNode service)
    {
        var entries = new List<KeyValuePair<string, string>>();
        if (!TryGet(service, "environment", out var environment))
            return entries;

        if (environment is YamlMappingNode map)
        {
            foreach (var pair in map.Children)
                AddEntry(entries, Scalar(pair.Key), Scalar(pair.Value));
        }
        else if (environment is YamlSequenceNode sequence)
        {
            foreach (var item in sequence.Children.Select(Scalar))
            {
                var separator = item.IndexOf('=');
                if (separator > 0)
                    AddEntry(entries, item[..separator], item[(separator + 1)..]);
            }
        }
        return entries;
    }

    private static void AddEntry(List<KeyValuePair<string, string>> entries, string key, string value)
    {
        if (Regex.IsMatch(key, @"\A[A-Za-z_][A-Za-z0-9_]*\z"))
            entries.Add(new(key, value));
    }

    private static string? ReadRedisPassword(YamlNode command)
    {
        if (command is not YamlSequenceNode sequence)
            return null;
        var items = sequence.Children.Select(Scalar).ToList();
        var index = items.IndexOf("--requirepass");
        return index >= 0 && index + 1 < items.Count && !items[index + 1].StartsWith("${", StringComparison.Ordinal)
            ? items[index + 1]
            : null;
    }

    private static void EnsureEnvFile(YamlMappingNode service)
    {
        const string envFile = ".env";
        if (!TryGet(service, "env_file", out var existing))
        {
            Set(service, "env_file", new YamlSequenceNode(envFile));
            return;
        }
        if (existing is YamlScalarNode)
        {
            Set(service, "env_file", new YamlSequenceNode(existing, envFile));
            return;
        }
        if (existing is YamlSequenceNode sequence)
        {
            var present = sequence.Children.Any(node =>
                Scalar(node) == envFile
                || node is YamlMappingNode map && TryGet(map, "path", out var path) && Scalar(path) == envFile);
            if (!present)
                sequence.Children.Add(new YamlScalarNode(envFile));
            return;
        }

        Set(service, "env_file", new YamlSequenceNode(existing, envFile));
    }

    private static void EnsureSindriIntegration(
        YamlMappingNode root,
        YamlMappingNode primary,
        string serviceType,
        string instanceName)
    {
        var labels = GetOrCreateMapping(primary, "labels");
        Set(labels, "sindri.managed", new YamlScalarNode("true"));
        Set(labels, "sindri.service", new YamlScalarNode(serviceType));
        Set(labels, "sindri.instance", new YamlScalarNode(instanceName));

        var serviceNetworks = GetOrCreateNetworks(primary);
        serviceNetworks.Children[new YamlScalarNode(AppComposeGenerator.SharedNetworkName)] = new YamlMappingNode();
        var networks = GetOrCreateMapping(root, "networks");
        var shared = GetOrCreateMapping(networks, AppComposeGenerator.SharedNetworkName);
        Set(shared, "external", new YamlScalarNode("true"));
    }

    private static YamlMappingNode GetOrCreateNetworks(YamlMappingNode service)
    {
        if (TryGet(service, "networks", out var existing))
        {
            if (existing is YamlMappingNode map)
                return map;
            if (existing is YamlSequenceNode sequence)
            {
                var converted = new YamlMappingNode();
                foreach (var name in sequence.Children.Select(Scalar).Where(name => name.Length > 0))
                    converted.Children[new YamlScalarNode(name)] = new YamlMappingNode();
                Set(service, "networks", converted);
                return converted;
            }
        }
        var created = new YamlMappingNode();
        Set(service, "networks", created);
        return created;
    }

    private static YamlMappingNode GetServices(YamlMappingNode root) =>
        TryGet(root, "services", out var services) && services is YamlMappingNode map && map.Children.Count > 0
            ? map
            : throw new InvalidDataException("Compose YAML must contain a non-empty top-level services mapping.");

    private static YamlMappingNode GetOrCreateMapping(YamlMappingNode parent, string key)
    {
        if (TryGet(parent, key, out var existing) && existing is YamlMappingNode map)
            return map;
        var created = new YamlMappingNode();
        Set(parent, key, created);
        return created;
    }

    private static void AppendEnv(StringBuilder env, string key, string value)
    {
        if (env.Length > 0)
            env.Append('\n');
        env.Append(key).Append('=').Append(FormatDotEnvValue(value));
    }

    private static string FormatDotEnvValue(string value)
    {
        if (value.Length > 0 && Regex.IsMatch(value, @"\A[A-Za-z0-9_./:@%+=,-]+\z"))
            return value;
        return $"\"{value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n")}\"";
    }

    private static bool TryGet(YamlMappingNode map, string key, out YamlNode value) =>
        map.Children.TryGetValue(new YamlScalarNode(key), out value!);

    private static void Set(YamlMappingNode map, string key, YamlNode value) =>
        map.Children[new YamlScalarNode(key)] = value;

    private static void Remove(YamlMappingNode map, string key) =>
        map.Children.Remove(new YamlScalarNode(key));

    private static string Scalar(YamlNode node) => (node as YamlScalarNode)?.Value ?? string.Empty;
}
