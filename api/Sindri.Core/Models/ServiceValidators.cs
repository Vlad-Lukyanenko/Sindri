using System.Text.RegularExpressions;

namespace Sindri.Core.Models;

public static partial class InstanceNameValidator
{
    [GeneratedRegex(@"^[a-z0-9-]+$", RegexOptions.Compiled)]
    private static partial Regex ValidNameRegex();

    public static bool IsValid(string? instanceName) =>
        !string.IsNullOrWhiteSpace(instanceName)
        && instanceName.Length <= 63
        && !instanceName.StartsWith('-')
        && !instanceName.EndsWith('-')
        && ValidNameRegex().IsMatch(instanceName);
}

public static partial class DatabaseNameValidator
{
    [GeneratedRegex(@"^[a-zA-Z_][a-zA-Z0-9_]{0,62}$", RegexOptions.Compiled)]
    private static partial Regex ValidDbNameRegex();

    public static bool IsValid(string? databaseName) =>
        !string.IsNullOrWhiteSpace(databaseName)
        && ValidDbNameRegex().IsMatch(databaseName);
}