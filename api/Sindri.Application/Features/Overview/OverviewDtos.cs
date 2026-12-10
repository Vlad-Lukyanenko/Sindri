namespace Sindri.Application.Features.Overview;

public record OverviewAlertDto(
    Guid ServerId,
    string ServerName,
    string Severity,
    string Message);

public record OverviewSummaryDto(
    int TotalServers,
    int OnlineServers,
    int TotalApps,
    int TotalServices,
    double AvgCpuPercent,
    double TotalRamUsedGb,
    double TotalRamTotalGb,
    List<OverviewAlertDto> Alerts);

public record OverviewServerDto(
    Guid Id,
    string Name,
    string Host,
    int Port,
    string Username,
    bool IsOnline,
    bool IsDockerInstalled,
    string? Uptime,
    double CpuPercent,
    double RamPercent,
    double RamUsedGb,
    double RamTotalGb,
    double DiskPercent,
    double DiskUsedGb,
    double DiskTotalGb,
    int AppsCount,
    int ServicesCount,
    string? ErrorMessage = null,
    bool StatusKnown = true,
    bool HasMetrics = true,
    bool AutoMetricsEnabled = true,
    DateTimeOffset? MetricsUpdatedAt = null);

public record OverviewActivityDto(
    Guid Id,
    Guid ServerId,
    string ServerName,
    Guid? AppId,
    string AppName,
    string Status,
    string SourceType,
    string? CatalogImage,
    string? Branch,
    string? CommitHash,
    DateTime StartedAt,
    DateTime? FinishedAt,
    string? Message = null);

public record OverviewResponseDto(
    OverviewSummaryDto Summary,
    List<OverviewServerDto> Servers,
    List<OverviewActivityDto> RecentActivity,
    DateTimeOffset CollectedAt);
