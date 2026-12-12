using Microsoft.EntityFrameworkCore;
using Sindri.Application.Features.Apps;

namespace Sindri.Application.BackgroundJobs;

internal sealed class AppUpdateBackgroundService(
    IServiceScopeFactory scopes, ILogger<AppUpdateBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CheckServersAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Scheduled application image checks failed");
            }
            await Task.Delay(TimeSpan.FromHours(12), stoppingToken);
        }
    }

    private async Task CheckServersAsync(CancellationToken ct)
    {
        Guid[] serverIds;
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var cutoff = DateTime.UtcNow.AddHours(-12);
            serverIds = await db.Servers.Where(server => server.DockerInstalled &&
                    db.WebApps.Any(app => app.ServerId == server.Id &&
                        (app.LastDeployedAt != null || app.LastDeployStatus == "Running") &&
                        !db.AppUpdateStatuses.Any(status => status.ServerId == server.Id &&
                            status.AppName == app.Name && status.LastCheckedAtUtc >= cutoff)))
                .Select(server => server.Id).ToArrayAsync(ct);
        }

        await Parallel.ForEachAsync(
            serverIds,
            new ParallelOptions
            {
                MaxDegreeOfParallelism = 6,
                CancellationToken = ct
            },
            async (serverId, token) =>
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var server = await db.Servers.FindAsync([serverId], token);
                if (server is null)
                    return;

                // One slow/unreachable server must never stall the rest of the fleet.
                using var serverCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                serverCts.CancelAfter(TimeSpan.FromMinutes(5));

                try
                {
                    var updates = scope.ServiceProvider.GetRequiredService<AppUpdateService>();
                    await updates.CheckAsync(server, scheduled: true, serverCts.Token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Scheduled application image check failed on {ServerId}", serverId);
                }
            });
    }
}
