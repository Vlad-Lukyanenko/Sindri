using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace Sindri.Application.Features.Servers;

public sealed partial class PanelSourceSettings(IConfiguration configuration)
{
    public string OfficialRepoUrl { get; } = ValidateRepository(
        ReadSetting(configuration, "SINDRI_REPO_URL", "OfficialRepoUrl"));
    public string OfficialBranch { get; } = ValidateBranch(
        ReadSetting(configuration, "SINDRI_REPO_BRANCH", "OfficialBranch"));

    public (string? RepoUrl, string? Branch) Normalize(string? repoUrl, string? branch)
    {
        var validatedBranch = string.IsNullOrWhiteSpace(branch) ? OfficialBranch : ValidateBranch(branch.Trim());
        if (string.IsNullOrWhiteSpace(repoUrl))
            return (null, null);

        var repository = ValidateRepository(repoUrl.Trim());
        if (RepositoryIdentity(repository) == RepositoryIdentity(OfficialRepoUrl))
            return (null, null);

        return (repository, validatedBranch);
    }

    public (string? RepoUrl, string? Branch) ReadStored(Server server)
    {
        try
        {
            return Normalize(server.PanelRepoUrl, server.PanelBranch);
        }
        catch (ArgumentException)
        {
            // Some older installations saved HTTP URLs. Keep them editable in the UI.
            return (server.PanelRepoUrl, server.PanelBranch);
        }
    }

    public PanelSourceDto Describe(Server server, string? currentCommitHash)
    {
        var (repoUrl, branch) = ReadStored(server);
        return new(repoUrl is null, OfficialRepoUrl, repoUrl, branch ?? OfficialBranch, currentCommitHash);
    }

    internal static async Task<string?> GetCurrentCommitAsync(AppDbContext db, Guid serverId, CancellationToken ct) =>
        await db.DeploymentRecords.AsNoTracking()
            .Where(d => d.ServerId == serverId && d.WebAppId == null && d.AppName == "SindriLab Panel"
                && d.Status == "Success")
            .OrderByDescending(d => d.StartedAt)
            .Select(d => d.CommitHash)
            .FirstOrDefaultAsync(ct);

    private static string ReadSetting(IConfiguration configuration, string environmentKey, string key) =>
        (string.IsNullOrWhiteSpace(configuration[environmentKey])
            ? configuration[$"Sindri:{key}"]
            : configuration[environmentKey])?.Trim()
        ?? throw new InvalidOperationException($"Sindri:{key} is required.");

    private static string ValidateRepository(string value)
    {
        if (value.Length <= 500 && (SshRepositoryRegex().IsMatch(value)
            || (HttpsRepositoryRegex().IsMatch(value)
                && Uri.TryCreate(value, UriKind.Absolute, out var uri)
                && uri.HostNameType != UriHostNameType.Unknown
                && uri.Port > 0
                && uri.AbsolutePath.Trim('/').Length > 0)))
            return value;

        throw new ArgumentException("Enter a valid HTTPS repository URL or a git@host:path SSH URL.");
    }

    private static string ValidateBranch(string value)
    {
        if (value.Length <= 120 && BranchRegex().IsMatch(value)
            && !value.StartsWith('-') && !value.EndsWith('.')
            && !value.Contains("..", StringComparison.Ordinal)
            && value != "HEAD"
            && value.Split('/').All(part => part.Length > 0 && !part.StartsWith('.')
                && !part.EndsWith(".lock", StringComparison.Ordinal)))
            return value;

        throw new ArgumentException("Invalid Git branch name.");
    }

    private static string RepositoryIdentity(string value)
    {
        var ssh = SshRepositoryRegex().Match(value);
        var uri = ssh.Success ? null : new Uri(value);
        var host = uri?.Host ?? ssh.Groups[1].Value;
        var path = (uri?.AbsolutePath ?? ssh.Groups[2].Value).Trim('/');
        if (path.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            path = path[..^4];

        var port = uri is { IsDefaultPort: false } ? $":{uri.Port}" : "";
        return $"{host.ToLowerInvariant()}{port}/{(host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ? path.ToLowerInvariant() : path)}";
    }

    [GeneratedRegex(@"\Ahttps://[a-zA-Z0-9.\[\]:-]+/[a-zA-Z0-9._~+/-]+/?\z", RegexOptions.IgnoreCase)]
    private static partial Regex HttpsRepositoryRegex();

    [GeneratedRegex(@"\Agit@([a-zA-Z0-9](?:[a-zA-Z0-9.-]*[a-zA-Z0-9])?):([a-zA-Z0-9._~+/-]+)\z")]
    private static partial Regex SshRepositoryRegex();

    [GeneratedRegex(@"\A[a-zA-Z0-9._/-]+\z")]
    private static partial Regex BranchRegex();
}
