using System.ComponentModel.DataAnnotations;
using Sindri.Core.Entities;

namespace Sindri.Core.Models;

public record VerifyDnsRequest([Required, MaxLength(2048)] string Domain);

public record DnsVerificationResult(
    string Domain,
    string? ExpectedIp,
    string[] ResolvedIps,
    string Status,
    bool IsMatch,
    string Message);

public record ServerDto(
    Guid Id,
    string Name,
    string Host,
    int Port,
    string Username,
    bool HasPassphrase,
    bool DockerInstalled,
    bool CaddyEnabled,
    bool IsMonitoringEnabled,
    string? OsInfo,
    string? Architecture,
    string? OsCompatibility,
    string? PanelDomain,
    bool IsOfficialRepo,
    string OfficialRepoUrl,
    string? CustomRepoUrl,
    string Branch,
    string? CurrentCommitHash,
    int SortOrder,
    DateTime CreatedAt,
    string? OsShort = null,
    string DockerStatus = "Unknown",
    bool IsPanelHost = false)
{
    public static ServerDto FromEntity(Server server, PanelSourceDto source) => new(
        server.Id,
        server.Name,
        server.Host,
        server.Port,
        server.Username,
        !string.IsNullOrEmpty(server.EncryptedPassphrase),
        server.DockerInstalled,
        server.CaddyEnabled,
        server.IsMonitoringEnabled,
        server.OsInfo,
        server.Architecture,
        server.OsCompatibility,
        server.PanelDomain,
        source.IsOfficialRepo,
        source.OfficialRepoUrl,
        source.CustomRepoUrl,
        source.Branch,
        source.CurrentCommitHash,
        server.SortOrder,
        server.CreatedAt,
        OsNameFormatter.Short(server.OsInfo),
        server.DockerInstalled ? "Unknown" : "NotInstalled",
        server.IsPanelHost);
}

public record ReorderServersRequest(
    [Required] List<Guid> OrderedIds);

public record CreateServerRequest(
    [Required, MaxLength(120)] string Name,
    [Required, MaxLength(255)] string Host,
    [Range(1, 65535)] int Port,
    [Required, MaxLength(120)] string Username,
    [Required] string PrivateKey,
    string? Passphrase,
    bool IsMonitoringEnabled = false);

public record UpdateServerRequest(
    [Required, MaxLength(120)] string Name,
    [Required, MaxLength(255)] string Host,
    [Range(1, 65535)] int Port,
    [Required, MaxLength(120)] string Username,
    string? PrivateKey,
    string? Passphrase,
    bool ClearPassphrase = false,
    bool? IsMonitoringEnabled = null);

public record ToggleServerMonitoringRequest(
    bool? IsMonitoringEnabled = null);

public record TestConnectionResponse(
    bool Success,
    string Message,
    string? OsInfo,
    bool DockerInstalled,
    bool CaddyEnabled,
    int ImportedServicesCount = 0,
    int ImportedAppsCount = 0,
    string? Architecture = null,
    string? OsCompatibility = null);

public record ServerMetricsDto(
    double CpuPercent,
    int CpuCores,
    string LoadAverage,
    long RamUsedBytes,
    long RamTotalBytes,
    double RamPercent,
    long DiskUsedBytes,
    long DiskTotalBytes,
    double DiskPercent,
    long UptimeSeconds,
    DateTimeOffset CollectedAt,
    long? DiskAvailableBytes = null);

public record ServerMetricsResponse(
    ServerMetricsDto? Metrics,
    bool AutoMetricsEnabled,
    DateTime? MetricsUpdatedAt);

public record UpdateMetricsSettingsRequest(bool AutoMetricsEnabled);

public record DockerPruneResultDto(
    long ReclaimedBytes,
    string Details);

public record PanelSourceDto(
    bool IsOfficialRepo,
    string OfficialRepoUrl,
    string? CustomRepoUrl,
    string Branch,
    string? CurrentCommitHash);

public record UpdatePanelSourceRequest(
    [MaxLength(500)] string? RepoUrl,
    [MaxLength(120)] string? Branch);

public record SelfHostPanelRequest(
    [Required, MaxLength(255)] string Domain);

public record SelfHostPanelResponse(
    bool Success,
    string Action,
    string Domain,
    string Url,
    bool IsOfficialRepo,
    string OfficialRepoUrl,
    string? CustomRepoUrl,
    string Branch,
    string? CurrentCommitHash,
    string Message,
    string Logs,
    bool CaddyEnabled,
    bool SelfRestarting = false);

public record GenerateSshKeyRequest([MaxLength(120)] string? Name);

public record GenerateSshKeyResponse(string KeyType, string Fingerprint, string PublicKey, string PrivateKey);

public record BootstrapSshKeyRequest(
    [Required, MaxLength(120)] string Name,
    [Required, MaxLength(255)] string Host,
    [Range(1, 65535)] int Port,
    [MaxLength(120)] string? Username,
    [Required] string TemporaryPassword,
    string? PrivateKey = null,
    string? Passphrase = null,
    bool IsMonitoringEnabled = false);

public record BootstrapSshKeyResponse(
    ServerDto Server,
    string KeyType,
    string Fingerprint,
    string PublicKey,
    string PrivateKey);

public record ServerSshKeyDto(
    string KeyType,
    string Fingerprint,
    string PublicKey,
    string? PrivateKey);
