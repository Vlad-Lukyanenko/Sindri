using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace Sindri.Application.Features.Apps;

public record AdGuardMetadataDto(
    string SetupUrl,
    string AdminUrl,
    string VpnDnsIp,
    bool IsConfigured,
    bool IsWgEasyLinked,
    string? LinkedWgEasyAppName);

public record AdGuardWireGuardLinkResponseDto(
    WebAppSummaryDto App,
    string Message,
    bool VpnReconnectRecommended);

public record NextcloudMetadataDto(
    string AdminUsername,
    string HealthStatus, // "Healthy" | "Degraded" | "Stopped" | "Unknown"
    int RunningContainers,
    int TotalContainers,
    IReadOnlyList<StackContainerStatusDto> Containers);

public record MattermostMetadataDto(
    string SiteName,
    bool InviteOnly,
    string HealthStatus, // "Healthy" | "Degraded" | "Stopped" | "Unknown"
    int RunningContainers,
    int TotalContainers,
    IReadOnlyList<StackContainerStatusDto> Containers);

public record MatrixMetadataDto(
    string AdminUsername,
    string AdminMatrixId,
    bool PrivateMode,
    string HealthStatus, // "Healthy" | "Degraded" | "Stopped" | "Unknown"
    int RunningContainers,
    int TotalContainers,
    IReadOnlyList<StackContainerStatusDto> Containers);

public record MatrixUserDto(
    string Name,
    bool Admin,
    bool Deactivated);

public record MatrixConfigDto(
    bool SearchAllUsers,
    bool DisableFederation);

public record MatrixUsersResponseDto(
    string ServerName,
    string ContainerName,
    IReadOnlyList<MatrixUserDto> Users,
    MatrixConfigDto Config,
    bool CallsEnabled,
    string CallsStatus); // "running" | "stopped" | "not_installed"

public record UpdateMatrixConfigRequest(
    bool SearchAllUsers,
    bool DisableFederation);

public record UpdateMatrixCallsRequest(bool Enabled);

public record MatrixCallsStatusDto(
    bool CallsEnabled,
    string CallsStatus, // "running" | "stopped" | "not_installed"
    string Message);

public record CreateMatrixUserRequest(
    [Required, MaxLength(64)] string Username,
    [Required, MinLength(8), MaxLength(256)] string Password,
    bool IsAdmin = false);

public record CreateMatrixUserResponseDto(
    string MatrixId,
    string Username,
    string ServerName,
    bool IsAdmin);

public record WebAppSummaryDto(
    Guid Id,
    Guid ServerId,
    string Name,
    string SourceType,
    string? TemplateId,
    string? DockerImage,
    IReadOnlyList<AppExtraPortDto> ExtraPorts,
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
    DateTime CreatedAt,
    AdGuardMetadataDto? AdGuard = null,
    NextcloudMetadataDto? Nextcloud = null,
    MattermostMetadataDto? Mattermost = null,
    MatrixMetadataDto? Matrix = null,
    string? OpenClawUrl = null,
    string? ForgejoAdminUsername = null,
    string DeploymentMode = nameof(AppDeploymentMode.Dockerfile),
    string? ComposeFilePath = null,
    string? TargetServiceName = null,
    string? LastKnownStatus = null,
    AppStackSummaryDto? Stack = null,
    DateTime? StatusUpdatedAt = null,
    int? ContainerPort = null)
{
    public static WebAppSummaryDto FromEntity(
        WebApp app,
        AdGuardMetadataDto? adGuard = null,
        NextcloudMetadataDto? nextcloud = null,
        MattermostMetadataDto? mattermost = null,
        MatrixMetadataDto? matrix = null,
        string? openClawUrl = null,
        string? forgejoAdminUsername = null,
        AppStackSummaryDto? stack = null) => new(
        app.Id,
        app.ServerId,
        app.Name,
        string.IsNullOrWhiteSpace(app.SourceType) ? "Git" : app.SourceType,
        app.TemplateId,
        app.DockerImage,
        AppCatalogRegistry.ParseExtraPorts(app.ExtraPortsJson),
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
        app.CreatedAt,
        adGuard,
        nextcloud,
        mattermost,
        matrix,
        openClawUrl,
        forgejoAdminUsername,
        app.DeploymentMode.ToString(),
        app.ComposeFilePath,
        app.TargetServiceName,
        app.LastKnownStatus,
        stack,
        app.StatusUpdatedAt,
         app.ContainerPort);
}

public record WebAppDetailDto(
    Guid Id,
    Guid ServerId,
    string Name,
    string SourceType,
    string? TemplateId,
    string? DockerImage,
    IReadOnlyList<AppExtraPortDto> ExtraPorts,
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
    DateTime CreatedAt,
    string DeploymentMode,
    string? ComposeFilePath,
    string? ComposeContent,
    string? TargetServiceName,
    int? ContainerPort = null);

public record InstallCatalogAppRequest(
    [Required, MaxLength(64)] string TemplateId,
    [Required, MaxLength(64)] string Name,
    [MaxLength(255)] string? Domain = null,
    [Range(1, 65535)] int? HostPort = null,
    Dictionary<string, string>? ConfigValues = null);

public record CreateWebAppRequest(
    [Required, MaxLength(64)] string Name,
    [MaxLength(500)] string? RepoUrl,
    [MaxLength(120)] string? Branch,
    string? GitToken,
    [MaxLength(255)] string? DockerfilePath,
    [Range(1, 65535)] int InternalPort = 8080,
    [MaxLength(255)] string? Domain = null,
    [Range(1, 65535)] int? HostPort = null,
    string? EnvVars = null,
    [MaxLength(16)] string? DeploymentMode = null,
    [MaxLength(255)] string? ComposeFilePath = null,
    string? ComposeContent = null,
    [MaxLength(128)] string? TargetServiceName = null,
    [Range(1, 65535)] int? ContainerPort = null);

public record UpdateWebAppRequest(
    [MaxLength(500)] string? RepoUrl = null,
    [MaxLength(120)] string? Branch = null,
    string? GitToken = null,
    bool ClearGitToken = false,
    [MaxLength(255)] string? DockerfilePath = "Dockerfile",
    [Range(1, 65535)] int InternalPort = 8080,
    [MaxLength(255)] string? Domain = null,
    [Range(1, 65535)] int? HostPort = null,
    string? EnvVars = null,
    [MaxLength(255)] string? ComposeFilePath = null,
    string? ComposeContent = null,
    [MaxLength(128)] string? TargetServiceName = null,
    [Range(1, 65535)] int? ContainerPort = null);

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

public sealed record ApplyAppConfigResult(
    WebAppSummaryDto App,
    Guid? QueuedDeploymentId = null);
