using Microsoft.EntityFrameworkCore;
using Sindri.Application.Features.Backups;

namespace Sindri.Application.BackgroundJobs;

/// <summary>
/// Cron-driven scheduler for app backup policies. Polls every 30 seconds, detects stale
/// "Running" snapshots on startup, and runs due policies sequentially with in-memory and
/// database-level de-duplication so a restart can never double-fire the same minute.
/// </summary>
public sealed class BackupBackgroundService(
    IServiceScopeFactory scopeFactory,
    ILogger<BackupBackgroundService> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await MarkStaleRunningFailedAsync(stoppingToken);

        // appId -> last fired minute (UTC, truncated)
        var firedMinutes = new Dictionary<Guid, DateTime>();

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunSchedulerCycleAsync(firedMinutes, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unexpected error during backup scheduler cycle.");
            }

            await Task.Delay(PollInterval, stoppingToken);
        }
    }

    private async Task RunSchedulerCycleAsync(Dictionary<Guid, DateTime> firedMinutes, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var nowMinute = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, DateTimeKind.Utc);

        List<AppBackupPolicy> policies;
        using (var scope = scopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            policies = await db.AppBackupPolicies
                .Include(p => p.App)
                .ThenInclude(a => a.Server)
                .ThenInclude(s => s.OwnerUser)
                .Where(p => p.Enabled && p.App.Server.DockerInstalled)
                .ToListAsync(ct);
        }

        foreach (var policy in policies)
        {
            if (ct.IsCancellationRequested)
            {
                return;
            }

            if (!CronSchedule.TryParse(policy.CronExpression, out var schedule, out _)
                || !schedule!.MatchesMinute(nowMinute))
            {
                continue;
            }

            if (firedMinutes.TryGetValue(policy.AppId, out var last) && last >= nowMinute)
            {
                continue;
            }

            using var checkScope = scopeFactory.CreateScope();
            var checkDb = checkScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var alreadyRunning = await checkDb.BackupSnapshots.AnyAsync(
                s => s.AppId == policy.AppId
                    && s.TriggerType == BackupSnapshotTriggerTypes.Scheduled
                    && s.StartedAt >= nowMinute
                    && (s.Status == BackupSnapshotStatuses.Running || s.Status == BackupSnapshotStatuses.Success),
                ct);
            if (alreadyRunning)
            {
                continue;
            }

            firedMinutes[policy.AppId] = nowMinute;

            var app = policy.App;
            try
            {
                using var runScope = scopeFactory.CreateScope();
                var service = runScope.ServiceProvider.GetRequiredService<AppBackupService>();
                await service.RunAsync(
                    app.Id,
                    BackupSnapshotTriggerTypes.Scheduled,
                    destinationIds: null,
                    actorUserId: app.Server.OwnerUserId,
                    actorEmail: app.Server.OwnerUser.Email,
                    progress: null,
                    ct: ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Scheduled backup failed for app {App} (server {Server}).",
                    app.Name, app.Server.Name);
            }
        }
    }

    private async Task MarkStaleRunningFailedAsync(CancellationToken ct)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            // Bulk update in the database instead of loading every stale snapshot into memory.
            await db.BackupSnapshots
                .Where(s => s.Status == BackupSnapshotStatuses.Running)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(s => s.Status, BackupSnapshotStatuses.Failed)
                    .SetProperty(s => s.FinishedAt, DateTime.UtcNow)
                    .SetProperty(s => s.ErrorMessage,
                        s => s.ErrorMessage ?? "Backup was interrupted before SindriLab recorded a result."),
                    ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to mark stale running snapshots as failed.");
        }
    }
}