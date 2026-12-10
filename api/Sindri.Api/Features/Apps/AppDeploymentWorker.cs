using System.Collections.Concurrent;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Overview;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace DevOpsTools.Api.Features.Apps;

internal sealed class AppDeploymentWorker(
    IServiceScopeFactory scopeFactory,
    IMemoryCache cache,
    ILogger<AppDeploymentWorker> logger) : BackgroundService
{
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await RecoverInterruptedDeploymentsAsync(db, deploymentId: null, cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Guid? interruptedId = null;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                if (interruptedId is { } id)
                {
                    await RecoverInterruptedDeploymentsAsync(db, id, stoppingToken);
                    interruptedId = null;
                }

                var deployment = await db.DeploymentRecords
                    .Include(d => d.WebApp!)
                    .ThenInclude(a => a.Server)
                    .Where(d => d.Status == "Queued" && d.WebAppId != null)
                    .OrderBy(d => d.StartedAt)
                    .ThenBy(d => d.Id)
                    .FirstOrDefaultAsync(stoppingToken);
                if (deployment?.WebApp is not { } app)
                {
                    continue;
                }

                deployment.Status = "InProgress";
                app.LastDeployStatus = "Building";
                await db.SaveChangesAsync(stoppingToken);

                try
                {
                    var runner = scope.ServiceProvider.GetRequiredService<GitAppDeployment>();
                    await runner.RunAsync(deployment, app, stoppingToken);
                }
                catch (Exception ex)
                {
                    logger.LogError("Could not finalize deployment {DeploymentId} ({ErrorType}).",
                        deployment.Id, ex.GetType().Name);
                    interruptedId = deployment.Id;
                }
                finally
                {
                    OverviewController.InvalidateCache(cache, app.Server.OwnerUserId);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unable to process the application deployment queue.");
            }
        } while (!stoppingToken.IsCancellationRequested && await timer.WaitForNextTickAsync(stoppingToken));
    }

    private static async Task RecoverInterruptedDeploymentsAsync(
        AppDbContext db, Guid? deploymentId, CancellationToken ct)
    {
        var interrupted = await db.DeploymentRecords.Include(d => d.WebApp)
            .Where(d => d.Status == "InProgress" && d.SourceType == "Git"
                && d.WebAppId != null && d.FinishedAt == null &&
                (deploymentId == null || d.Id == deploymentId))
            .ToListAsync(ct);

        foreach (var deployment in interrupted)
        {
            deployment.Status = "Failed";
            deployment.FinishedAt = DateTime.UtcNow;
            deployment.Logs += "\nDeployment was interrupted before SindriLab recorded a result. Check the VM before retrying.";
            if (deployment.WebApp is { LastDeployStatus: "Building" } app)
            {
                app.LastDeployStatus = "Failed";
            }
        }

        if (interrupted.Count > 0)
        {
            await db.SaveChangesAsync(ct);
        }
    }
}

public sealed class AppDeploymentLock
{
    private readonly ConcurrentDictionary<Guid, byte> operations = new();

    public IDisposable? TryAcquire(Guid appId) =>
        operations.TryAdd(appId, 0) ? new Lease(operations, appId) : null;

    internal Task<bool> HasActiveDeploymentAsync(AppDbContext db, Guid appId, CancellationToken ct) =>
        db.DeploymentRecords.AnyAsync(d => d.WebAppId == appId && d.ServerId != null
            && d.FinishedAt == null && (d.Status == "Queued" || d.Status == "InProgress"), ct);

    private sealed class Lease(ConcurrentDictionary<Guid, byte> operations, Guid appId) : IDisposable
    {
        public void Dispose() => operations.TryRemove(appId, out _);
    }
}
