using System.Globalization;
using DevOpsTools.Api.Features.Auth;
using DevOpsTools.Api.Features.Servers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace DevOpsTools.Api.Features.Overview;

[Authorize]
[ApiController]
[Route("api/overview")]
public class OverviewController(
    AppDbContext db,
    SshClientService ssh,
    IMemoryCache cache,
    PanelSourceHandler panelSources) : ControllerBase
{
    internal static string GetCacheKey(Guid userId) => $"fleet_overview_v1:{userId:N}";

    internal static void InvalidateCache(IMemoryCache cache, Guid userId) =>
        cache.Remove(GetCacheKey(userId));

    private const double BytesPerGb = 1024.0 * 1024.0 * 1024.0;
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan PerServerTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PerServerConnectTimeout = TimeSpan.FromSeconds(4);

    [HttpGet]
    public async Task<ActionResult<OverviewResponseDto>> GetOverview(
        [FromQuery] string? refresh = null,
        CancellationToken ct = default)
    {
        var userId = User.GetRequiredUserId();
        var userCacheKey = GetCacheKey(userId);

        // none (default): database cache only, no SSH. auto: SSH only for servers with AutoMetricsEnabled.
        // all: SSH for every server. "true" is accepted as a legacy alias of "all".
        var mode = refresh?.ToLowerInvariant() switch
        {
            "all" or "true" => RefreshMode.All,
            "auto" => RefreshMode.Auto,
            _ => RefreshMode.None,
        };

        if (mode == RefreshMode.Auto && cache.TryGetValue<OverviewResponseDto>(userCacheKey, out var cached) && cached is not null)
        {
            return Ok(cached);
        }

        var servers = await db.Servers
            .Where(s => s.OwnerUserId == userId)
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.Id)
            .ToListAsync(ct);

        await panelSources.CompleteRestartsAsync(servers, ct);

        var appCounts = await db.WebApps
            .AsNoTracking()
            .Where(a => a.Server.OwnerUserId == userId)
            .GroupBy(a => a.ServerId)
            .Select(g => new { ServerId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ServerId, x => x.Count, ct);

        var serviceCounts = await db.DeployedServices
            .AsNoTracking()
            .Where(s => s.Server.OwnerUserId == userId)
            .GroupBy(s => s.ServerId)
            .Select(g => new { ServerId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ServerId, x => x.Count, ct);

        var recordedActivities = await db.DeploymentRecords
            .AsNoTracking()
            .Where(d =>
                (d.Server != null && d.Server.OwnerUserId == userId) ||
                (d.WebApp != null && d.WebApp.Server.OwnerUserId == userId))
            .OrderByDescending(d => d.StartedAt)
            .Take(6)
            .Select(d => new OverviewActivityDto(
                d.Id,
                d.ServerId ?? (d.WebApp != null ? d.WebApp.ServerId : Guid.Empty),
                d.Server != null
                    ? d.Server.Name
                    : (d.WebApp != null ? d.WebApp.Server.Name : "Unknown Server"),
                d.WebAppId,
                d.AppName ?? (d.WebApp != null ? d.WebApp.Name : "Unknown App"),
                d.Status,
                string.IsNullOrEmpty(d.SourceType)
                    ? (d.WebApp != null && d.WebApp.SourceType == "Catalog" ? "Catalog" : "Git")
                    : d.SourceType,
                d.CatalogImage ?? (d.WebApp != null ? d.WebApp.DockerImage : null),
                d.Branch,
                d.CommitHash,
                d.StartedAt,
                d.FinishedAt,
                d.CommitMessage))
            .ToListAsync(ct);

        var legacyCatalogActivities = await db.WebApps
            .AsNoTracking()
            .Where(a => a.Server.OwnerUserId == userId
                && a.SourceType == "Catalog"
                && !db.DeploymentRecords.Any(d => d.WebAppId == a.Id))
            .OrderByDescending(a => a.LastDeployedAt ?? a.CreatedAt)
            .Take(6)
            .Select(a => new OverviewActivityDto(
                a.Id,
                a.ServerId,
                a.Server.Name,
                a.Id,
                a.Name,
                a.LastDeployStatus == "Running" ? "Success" : a.LastDeployStatus,
                "Catalog",
                a.DockerImage,
                null,
                null,
                a.LastDeployedAt ?? a.CreatedAt,
                a.LastDeployedAt ?? a.CreatedAt))
            .ToListAsync(ct);

        var recentActivity = recordedActivities
            .Concat(legacyCatalogActivities)
            .OrderByDescending(a => a.StartedAt)
            .Take(6)
            .ToList();

        var pollTasks = servers.Select(server => PollServerAsync(
            server,
            appCounts.GetValueOrDefault(server.Id, 0),
            serviceCounts.GetValueOrDefault(server.Id, 0),
            mode,
            ct));

        var serverDtos = (await Task.WhenAll(pollTasks)).ToList();
        if (db.ChangeTracker.HasChanges())
        {
            await db.SaveChangesAsync(ct);
        }

        var alerts = new List<OverviewAlertDto>();
        foreach (var srv in serverDtos)
        {
            if (!srv.StatusKnown && !srv.HasMetrics)
            {
                continue;
            }

            if (!srv.IsOnline)
            {
                alerts.Add(new OverviewAlertDto(
                    srv.Id,
                    srv.Name,
                    "critical",
                    "Server is offline / unreachable"));
                continue;
            }

            if (!srv.IsDockerInstalled)
            {
                alerts.Add(new OverviewAlertDto(
                    srv.Id,
                    srv.Name,
                    "warning",
                    "Docker is not installed"));
            }

            if (srv.DiskPercent > 85)
            {
                var pct = srv.DiskPercent.ToString("0.0", CultureInfo.InvariantCulture);
                alerts.Add(new OverviewAlertDto(
                    srv.Id,
                    srv.Name,
                    srv.DiskPercent >= 95 ? "critical" : "warning",
                    $"Disk usage is high ({pct}%)"));
            }

            if (srv.RamPercent > 85)
            {
                var pct = srv.RamPercent.ToString("0.0", CultureInfo.InvariantCulture);
                alerts.Add(new OverviewAlertDto(
                    srv.Id,
                    srv.Name,
                    srv.RamPercent >= 95 ? "critical" : "warning",
                    $"RAM usage is high ({pct}%)"));
            }
        }

        var onlineServers = serverDtos.Where(s => s.IsOnline).ToList();
        // Servers never measured have no metrics and must not drag the average down.
        var measured = serverDtos.Where(s => s.IsOnline && s.HasMetrics).ToList();
        var avgCpu = measured.Count > 0
            ? Math.Round(measured.Average(s => s.CpuPercent), 1)
            : 0;
        var totalRamUsedGb = Math.Round(measured.Sum(s => s.RamUsedGb), 2);
        var totalRamTotalGb = Math.Round(measured.Sum(s => s.RamTotalGb), 2);

        var summary = new OverviewSummaryDto(
            TotalServers: serverDtos.Count,
            OnlineServers: onlineServers.Count,
            TotalApps: appCounts.Values.Sum(),
            TotalServices: serviceCounts.Values.Sum(),
            AvgCpuPercent: avgCpu,
            TotalRamUsedGb: totalRamUsedGb,
            TotalRamTotalGb: totalRamTotalGb,
            Alerts: alerts);

        var response = new OverviewResponseDto(
            summary,
            serverDtos,
            recentActivity,
            DateTimeOffset.UtcNow);

        if (mode == RefreshMode.Auto)
        {
            cache.Set(userCacheKey, response, CacheDuration);
        }

        return Ok(response);
    }

    private async Task<OverviewServerDto> PollServerAsync(
        Server server,
        int appsCount,
        int servicesCount,
        RefreshMode mode,
        CancellationToken requestCt)
    {
        var shouldPoll = mode == RefreshMode.All || (mode == RefreshMode.Auto && server.AutoMetricsEnabled);
        if (!shouldPoll)
        {
            return BuildCachedDto(server, appsCount, servicesCount);
        }

        using var serverCts = CancellationTokenSource.CreateLinkedTokenSource(requestCt);
        serverCts.CancelAfter(PerServerTimeout);

        try
        {
            var collected = await ServerMetricsCollector.CollectAsync(
                ssh,
                server,
                serverCts.Token,
                PerServerConnectTimeout);

            var m = collected.Metrics;
            server.MetricsSnapshotJson = System.Text.Json.JsonSerializer.Serialize(m);
            server.MetricsUpdatedAt = DateTime.UtcNow;
            return new OverviewServerDto(
                Id: server.Id,
                Name: server.Name,
                Host: server.Host,
                Port: server.Port,
                Username: server.Username,
                IsOnline: true,
                IsDockerInstalled: collected.DockerInstalled,
                Uptime: ServerMetricsCollector.FormatUptime(m.UptimeSeconds),
                CpuPercent: m.CpuPercent,
                RamPercent: m.RamPercent,
                RamUsedGb: Math.Round(m.RamUsedBytes / BytesPerGb, 2),
                RamTotalGb: Math.Round(m.RamTotalBytes / BytesPerGb, 2),
                DiskPercent: m.DiskPercent,
                DiskUsedGb: Math.Round(m.DiskUsedBytes / BytesPerGb, 2),
                DiskTotalGb: Math.Round(m.DiskTotalBytes / BytesPerGb, 2),
                AppsCount: appsCount,
                ServicesCount: servicesCount,
                ErrorMessage: null,
                StatusKnown: true,
                HasMetrics: true,
                AutoMetricsEnabled: server.AutoMetricsEnabled,
                MetricsUpdatedAt: ToOffset(server.MetricsUpdatedAt));
        }
        catch (OperationCanceledException) when (!requestCt.IsCancellationRequested)
        {
            return BuildOfflineDto(server, appsCount, servicesCount, "SSH connection timed out");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return BuildOfflineDto(server, appsCount, servicesCount, ex.Message);
        }
    }

    private static OverviewServerDto BuildOfflineDto(
        Server server,
        int appsCount,
        int servicesCount,
        string errorMessage) => new(
            Id: server.Id,
            Name: server.Name,
            Host: server.Host,
            Port: server.Port,
            Username: server.Username,
            IsOnline: false,
            IsDockerInstalled: server.DockerInstalled,
            Uptime: null,
            CpuPercent: 0,
            RamPercent: 0,
            RamUsedGb: 0,
            RamTotalGb: 0,
            DiskPercent: 0,
            DiskUsedGb: 0,
            DiskTotalGb: 0,
            AppsCount: appsCount,
            ServicesCount: servicesCount,
            ErrorMessage: errorMessage,
            StatusKnown: true,
            HasMetrics: false,
            AutoMetricsEnabled: server.AutoMetricsEnabled,
            MetricsUpdatedAt: ToOffset(server.MetricsUpdatedAt));

    /// <summary>Builds a DTO from the database snapshot without opening SSH.</summary>
    private static OverviewServerDto BuildCachedDto(Server server, int appsCount, int servicesCount)
    {
        ServerMetricsDto? m = null;
        if (!string.IsNullOrEmpty(server.MetricsSnapshotJson))
        {
            try
            {
                m = System.Text.Json.JsonSerializer.Deserialize<ServerMetricsDto>(server.MetricsSnapshotJson);
            }
            catch (System.Text.Json.JsonException)
            {
                // Corrupt snapshot: treat as not measured yet.
            }
        }

        return new OverviewServerDto(
            Id: server.Id,
            Name: server.Name,
            Host: server.Host,
            Port: server.Port,
            Username: server.Username,
            IsOnline: m is not null,
            IsDockerInstalled: server.DockerInstalled,
            Uptime: m is null ? null : ServerMetricsCollector.FormatUptime(m.UptimeSeconds),
            CpuPercent: m?.CpuPercent ?? 0,
            RamPercent: m?.RamPercent ?? 0,
            RamUsedGb: m is null ? 0 : Math.Round(m.RamUsedBytes / BytesPerGb, 2),
            RamTotalGb: m is null ? 0 : Math.Round(m.RamTotalBytes / BytesPerGb, 2),
            DiskPercent: m?.DiskPercent ?? 0,
            DiskUsedGb: m is null ? 0 : Math.Round(m.DiskUsedBytes / BytesPerGb, 2),
            DiskTotalGb: m is null ? 0 : Math.Round(m.DiskTotalBytes / BytesPerGb, 2),
            AppsCount: appsCount,
            ServicesCount: servicesCount,
            ErrorMessage: null,
            StatusKnown: false,
            HasMetrics: m is not null,
            AutoMetricsEnabled: server.AutoMetricsEnabled,
            MetricsUpdatedAt: ToOffset(server.MetricsUpdatedAt));
    }

    private static DateTimeOffset? ToOffset(DateTime? utc) =>
        utc is null ? null : new DateTimeOffset(DateTime.SpecifyKind(utc.Value, DateTimeKind.Utc));

    private enum RefreshMode { None, Auto, All }
}
