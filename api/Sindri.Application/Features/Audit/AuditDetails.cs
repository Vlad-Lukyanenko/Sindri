namespace Sindri.Application.Features.Audit;

/// <summary>
/// Builds human-readable, secret-free audit "Details" strings. Env values are
/// compared in memory only so a change can be reported by key name, but never
/// persisted to the audit log.
/// </summary>
public static class AuditDetails
{
    private const int MaxKeys = 30;

    /// <summary>
    /// Returns a description of which environment variable keys were added,
    /// removed or changed between two "KEY=value" documents, or null when the
    /// documents hold the same keys and values. Never returns secret values.
    /// </summary>
    public static string? DescribeEnvChanges(string? previousEnv, string? nextEnv)
    {
        if (nextEnv is null)
        {
            return null;
        }

        var previous = ParseEntries(previousEnv);
        var next = ParseEntries(nextEnv);

        var previousKeys = previous.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var nextKeys = next.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);

        var added = nextKeys.Except(previousKeys, StringComparer.OrdinalIgnoreCase).OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
        var removed = previousKeys.Except(nextKeys, StringComparer.OrdinalIgnoreCase).OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();

        var changed = new List<string>();
        foreach (var key in previousKeys.Intersect(nextKeys, StringComparer.OrdinalIgnoreCase))
        {
            if (previous.TryGetValue(key, out var oldValue)
                && next.TryGetValue(key, out var newValue)
                && !string.Equals(oldValue, newValue, StringComparison.Ordinal))
            {
                changed.Add(key);
            }
        }

        changed.Sort(StringComparer.OrdinalIgnoreCase);

        var parts = new List<string>(3);
        if (added.Count > 0)
        {
            parts.Add($"added: {JoinKeys(added)}");
        }

        if (removed.Count > 0)
        {
            parts.Add($"removed: {JoinKeys(removed)}");
        }

        if (changed.Count > 0)
        {
            parts.Add($"changed: {JoinKeys(changed)}");
        }

        return parts.Count == 0 ? null : string.Join("; ", parts);
    }

    /// <summary>
    /// Joins an arbitrary set of non-empty descriptions with "; ", skipping blanks.
    /// </summary>
    public static string? Combine(params string?[] parts)
    {
        var values = parts
            .Where(part => !string.IsNullOrWhiteSpace(part))
            .Select(part => part!.Trim())
            .ToList();

        return values.Count == 0 ? null : string.Join("; ", values);
    }

    private static Dictionary<string, string> ParseEntries(string? env)
    {
        var entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(env))
        {
            return entries;
        }

        foreach (var rawLine in env.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var eqIdx = line.IndexOf('=');
            if (eqIdx <= 0)
            {
                continue;
            }

            var key = line[..eqIdx].Trim();
            if (key.Length == 0)
            {
                continue;
            }

            var value = line[(eqIdx + 1)..].Trim();
            entries[key] = value;
        }

        return entries;
    }

    private static string JoinKeys(List<string> keys)
    {
        if (keys.Count <= MaxKeys)
        {
            return string.Join(", ", keys);
        }

        return string.Join(", ", keys.Take(MaxKeys)) + $" (and {keys.Count - MaxKeys} more)";
    }
}
