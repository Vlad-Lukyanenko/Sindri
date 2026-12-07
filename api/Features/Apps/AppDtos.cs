using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using DevOpsTools.Api.Data;

namespace DevOpsTools.Api.Features.Apps;

public record WebAppSummaryDto(
    Guid Id,
    Guid ServerId,
    string Name,
    string RepoUrl,
    string Branch,
    bool HasGitToken,
    string DockerfilePath,
    int InternalPort,
    string? Domain,
    int? HostPort,
    bool HasEnvVars,
    string LastDeployStatus,
    string? CurrentCommitHash,
    string? PreviousCommitHash,
    DateTime? LastDeployedAt,
    DateTime CreatedAt)
{
    public static WebAppSummaryDto FromEntity(WebApp app) => new(
        app.Id,
        app.ServerId,
        app.Name,
        app.RepoUrl,
        app.Branch,
        !string.IsNullOrEmpty(app.EncryptedGitToken),
        app.DockerfilePath,
        app.InternalPort,
        app.Domain,
        app.HostPort,
        !string.IsNullOrEmpty(app.EncryptedEnvVars),
        app.LastDeployStatus,
        app.CurrentCommitHash,
        app.PreviousCommitHash,
        app.LastDeployedAt,
        app.CreatedAt);
}

public record WebAppDetailDto(
    Guid Id,
    Guid ServerId,
    string Name,
    string RepoUrl,
    string Branch,
    bool HasGitToken,
    string DockerfilePath,
    int InternalPort,
    string? Domain,
    int? HostPort,
    string EnvVars,
    string LastDeployStatus,
    string? CurrentCommitHash,
    string? PreviousCommitHash,
    DateTime? LastDeployedAt,
    DateTime CreatedAt);

public record CreateWebAppRequest(
    [Required, MaxLength(64)] string Name,
    [Required, MaxLength(500)] string RepoUrl,
    [MaxLength(120)] string? Branch,
    string? GitToken,
    [MaxLength(255)] string? DockerfilePath,
    [Range(1, 65535)] int InternalPort = 8080,
    [MaxLength(255)] string? Domain = null,
    [Range(1, 65535)] int? HostPort = null,
    string? EnvVars = null);

public record UpdateWebAppRequest(
    [Required, MaxLength(500)] string RepoUrl,
    [MaxLength(120)] string? Branch,
    string? GitToken,
    bool ClearGitToken = false,
    [MaxLength(255)] string? DockerfilePath = "Dockerfile",
    [Range(1, 65535)] int InternalPort = 8080,
    [MaxLength(255)] string? Domain = null,
    [Range(1, 65535)] int? HostPort = null,
    string? EnvVars = null);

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

public record DeploymentSummaryDto(
    Guid Id,
    string Status,
    string? CommitHash,
    string? CommitMessage,
    string Branch,
    DateTime StartedAt,
    DateTime? FinishedAt,
    int? DurationSeconds);

public record DeploymentDetailDto(
    Guid Id,
    Guid WebAppId,
    string Status,
    string? CommitHash,
    string? CommitMessage,
    string Branch,
    DateTime StartedAt,
    DateTime? FinishedAt,
    int? DurationSeconds,
    string Logs);
