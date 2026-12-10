using System.Text.RegularExpressions;

namespace Sindri.Core.Models;

public static partial class WebAppValidators
{
    [GeneratedRegex(@"^[a-z0-9-]+$", RegexOptions.Compiled)]
    private static partial Regex AppNameRegex();

    [GeneratedRegex(@"^[a-zA-Z0-9._/-]+$", RegexOptions.Compiled)]
    private static partial Regex BranchRegex();

    [GeneratedRegex(@"^[a-zA-Z0-9._/-]+$", RegexOptions.Compiled)]
    private static partial Regex DockerfilePathRegex();

    [GeneratedRegex(@"^(?=.{1,253}$)(?:[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?\.)+[a-zA-Z]{2,63}$", RegexOptions.Compiled)]
    private static partial Regex DomainRegex();

    [GeneratedRegex(@"^[a-z0-9._=-]{1,64}$", RegexOptions.Compiled)]
    private static partial Regex MatrixUsernameRegex();

    [GeneratedRegex(@"^[a-zA-Z0-9_.-]+$", RegexOptions.Compiled)]
    private static partial Regex ContainerNameRegex();

    public static bool IsValidMatrixUsername(string? username) =>
        !string.IsNullOrEmpty(username)
        && MatrixUsernameRegex().IsMatch(username);

    public static bool IsValidMatrixPassword(string? password) =>
        !string.IsNullOrEmpty(password)
        && password.Length is >= 8 and <= 256
        && !password.Contains('\r')
        && !password.Contains('\n')
        && !password.Contains('\0');

    public static bool IsValidContainerName(string? containerName) =>
        !string.IsNullOrWhiteSpace(containerName)
        && containerName.Length <= 128
        && ContainerNameRegex().IsMatch(containerName);

    public static bool IsValidName(string? name) =>
        !string.IsNullOrWhiteSpace(name)
        && name.Length <= 63
        && !name.StartsWith('-')
        && !name.EndsWith('-')
        && AppNameRegex().IsMatch(name);

    public static bool IsValidRepoUrl(string? url) =>
        Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
        && !string.IsNullOrWhiteSpace(uri.Host);

    public static bool IsValidBranch(string? branch) =>
        !string.IsNullOrWhiteSpace(branch)
        && !branch.Contains("..")
        && !branch.StartsWith('-')
        && BranchRegex().IsMatch(branch);

    public static bool IsValidDockerfilePath(string? path) =>
        !string.IsNullOrWhiteSpace(path)
        && !path.Contains("..")
        && !path.StartsWith('/')
        && !path.StartsWith('-')
        && DockerfilePathRegex().IsMatch(path);

    public static bool IsValidDomain(string? domain) =>
        string.IsNullOrWhiteSpace(domain) || DomainRegex().IsMatch(domain.Trim());
}