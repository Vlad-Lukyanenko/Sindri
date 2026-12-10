using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Sindri.Infrastructure.Docker;

internal static class ManagedComposeEditor
{
    internal static string? Validate(string managedContent, string customContent, string appName)
    {
        try
        {
            var managedServices = GetServices(Parse(managedContent));
            var customServices = GetServices(Parse(customContent));
            var primary = FindPrimaryService(managedServices, appName);
            return primary is null
                ? "The managed Compose configuration has no identifiable application service."
                : !customServices.Children.ContainsKey(primary.Value.Key)
                    ? $"Compose YAML must retain the managed application service '{Scalar(primary.Value.Key)}'."
                    : null;
        }
        catch (InvalidDataException ex)
        {
            return ex.Message;
        }
    }

    internal static string Merge(
        string managedContent,
        string customContent,
        string appName,
        bool updateManagedEnvironment,
        bool routingChanged)
    {
        var customDocument = Parse(customContent);
        var managedServices = GetServices(Parse(managedContent));
        var customServices = GetServices(customDocument);
        var primary = FindPrimaryService(managedServices, appName)
            ?? throw new InvalidDataException("The managed Compose configuration has no identifiable application service.");
        if (!customServices.Children.TryGetValue(primary.Key, out var customPrimaryNode)
            || customPrimaryNode is not YamlMappingNode customPrimary)
        {
            throw new InvalidDataException(
                $"Compose YAML must retain the managed application service '{Scalar(primary.Key)}'.");
        }

        if (updateManagedEnvironment)
        {
            foreach (var managedService in managedServices.Children)
            {
                if (managedService.Value is not YamlMappingNode managedServiceMap
                    || !customServices.Children.TryGetValue(managedService.Key, out var customServiceNode)
                    || customServiceNode is not YamlMappingNode customServiceMap)
                {
                    continue;
                }

                if (TryGet(managedServiceMap, "environment", out var managedEnvironment))
                    Set(customServiceMap, "environment", managedEnvironment);
                else
                    Remove(customServiceMap, "environment");
            }
        }

        if (primary.Value is not YamlMappingNode managedPrimary)
            throw new InvalidDataException("The managed application service must be a YAML mapping.");

        MergePrimaryMetadata(customPrimary, managedPrimary, routingChanged);

        if (TryGet(Parse(managedContent), "networks", out var managedNetworks))
        {
            var customNetworks = GetOrCreateMapping(customDocument, "networks");
            MergeMappings(customNetworks, managedNetworks, overwrite: true);
        }

        var output = new YamlStream(new YamlDocument(customDocument));
        using var writer = new StringWriter();
        output.Save(writer, assignAnchors: false);
        return writer.ToString();
    }

    internal static YamlMappingNode Parse(string content)
    {
        var yaml = new YamlStream();
        try
        {
            yaml.Load(new StringReader(content));
        }
        catch (YamlException ex)
        {
            throw new InvalidDataException(
                $"Invalid Compose YAML at line {ex.Start.Line}, column {ex.Start.Column}.", ex);
        }

        return yaml.Documents.Count == 1 && yaml.Documents[0].RootNode is YamlMappingNode root
            ? root
            : throw new InvalidDataException("Compose YAML must contain one document with a mapping at its root.");
    }

    private static void MergePrimaryMetadata(
        YamlMappingNode customPrimary,
        YamlMappingNode managedPrimary,
        bool routingChanged)
    {
        var customLabels = GetOrCreateMapping(customPrimary, "labels");
        foreach (var key in customLabels.Children.Keys
                     .Select(Scalar)
                     .Where(key => key.StartsWith("sindri.", StringComparison.Ordinal)
                         || key.Equals("caddy", StringComparison.Ordinal)
                         || key.StartsWith("caddy.", StringComparison.Ordinal))
                     .ToArray())
        {
            customLabels.Children.Remove(new YamlScalarNode(key));
        }

        if (TryGet(managedPrimary, "labels", out var managedLabels))
            MergeMappings(customLabels, managedLabels, overwrite: true);

        if (TryGet(managedPrimary, "networks", out var managedNetworks))
        {
            var customNetworks = GetOrCreateNetworks(customPrimary);
            MergeNetworks(customNetworks, managedNetworks);
        }

        if (!routingChanged)
            return;

        if (TryGet(managedPrimary, "ports", out var managedPorts))
            Set(customPrimary, "ports", managedPorts);
        else
            Remove(customPrimary, "ports");
    }

    private static KeyValuePair<YamlNode, YamlNode>? FindPrimaryService(YamlMappingNode services, string appName)
    {
        var candidates = services.Children
            .Where(pair => pair.Value is YamlMappingNode)
            .ToList();

        var primary = candidates.FirstOrDefault(pair =>
            Scalar(pair.Key) == appName
            || (GetLabel(pair.Value, "sindri.app") == appName && GetLabel(pair.Value, "sindri.role") is null));
        if (primary.Value is not null)
            return primary;

        primary = candidates.FirstOrDefault(pair =>
            GetLabel(pair.Value, "sindri.app") == appName
            && GetLabel(pair.Value, "sindri.role") is "app" or "mattermost" or "synapse");
        return primary.Value is not null ? primary : null;
    }

    private static string? GetLabel(YamlNode service, string name)
    {
        if (service is not YamlMappingNode map || !TryGet(map, "labels", out var labels))
            return null;
        if (labels is YamlMappingNode labelMap && labelMap.Children.TryGetValue(new YamlScalarNode(name), out var value))
            return Scalar(value);
        if (labels is YamlSequenceNode sequence)
        {
            var prefix = name + "=";
            return sequence.Children.Select(Scalar)
                .FirstOrDefault(item => item.StartsWith(prefix, StringComparison.Ordinal))?[prefix.Length..];
        }
        return null;
    }

    private static YamlMappingNode GetServices(YamlMappingNode root) =>
        TryGet(root, "services", out var services) && services is YamlMappingNode map && map.Children.Count > 0
            ? map
            : throw new InvalidDataException("Compose YAML must contain a non-empty top-level services mapping.");

    private static YamlMappingNode GetOrCreateNetworks(YamlMappingNode service)
    {
        if (!TryGet(service, "networks", out var existing))
        {
            var created = new YamlMappingNode();
            Set(service, "networks", created);
            return created;
        }
        if (existing is YamlMappingNode map)
            return map;

        var converted = new YamlMappingNode();
        if (existing is YamlSequenceNode sequence)
        {
            foreach (var name in sequence.Children.Select(Scalar).Where(name => name.Length > 0))
                converted.Children[new YamlScalarNode(name)] = new YamlMappingNode();
        }
        Set(service, "networks", converted);
        return converted;
    }

    private static void MergeNetworks(YamlMappingNode custom, YamlNode managed)
    {
        if (managed is YamlMappingNode map)
        {
            MergeMappings(custom, map, overwrite: true);
            return;
        }
        if (managed is YamlSequenceNode sequence)
        {
            foreach (var name in sequence.Children.Select(Scalar).Where(name => name.Length > 0))
                custom.Children[new YamlScalarNode(name)] = new YamlMappingNode();
        }
    }

    private static YamlMappingNode GetOrCreateMapping(YamlMappingNode parent, string key)
    {
        if (TryGet(parent, key, out var existing) && existing is YamlMappingNode map)
            return map;
        var created = new YamlMappingNode();
        Set(parent, key, created);
        return created;
    }

    private static void MergeMappings(YamlMappingNode target, YamlNode source, bool overwrite)
    {
        if (source is not YamlMappingNode sourceMap)
            return;
        foreach (var pair in sourceMap.Children)
        {
            if (overwrite || !target.Children.ContainsKey(pair.Key))
                target.Children[pair.Key] = pair.Value;
        }
    }

    private static bool TryGet(YamlMappingNode map, string key, out YamlNode value) =>
        map.Children.TryGetValue(new YamlScalarNode(key), out value!);

    private static void Set(YamlMappingNode map, string key, YamlNode value) =>
        map.Children[new YamlScalarNode(key)] = value;

    private static void Remove(YamlMappingNode map, string key) =>
        map.Children.Remove(new YamlScalarNode(key));

    private static string Scalar(YamlNode node) => (node as YamlScalarNode)?.Value ?? string.Empty;
}
