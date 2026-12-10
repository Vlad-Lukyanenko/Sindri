using System.ComponentModel.DataAnnotations;
using DevOpsTools.Api.Data;

namespace DevOpsTools.Api.Features.Servers;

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
    string? PanelRepoUrl,
    string? PanelBranch,
    int SortOrder,
    DateTime CreatedAt)
{
    public static ServerDto FromEntity(Server server) => new(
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
        server.PanelRepoUrl,
        server.PanelBranch,
        server.SortOrder,
        server.CreatedAt);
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

public record SelfHostPanelRequest(
    [Required, MaxLength(255)] string Domain,
    [Required, MaxLength(500)] string GitRepoUrl,
    [MaxLength(120)] string? Branch = "main");

public record SelfHostPanelResponse(
    bool Success,
    string Action,
    string Domain,
    string GitRepoUrl,
    string Url,
    string Branch,
    string? CommitHash,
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
