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

        foreach (var serverId in serverIds)
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var server = await db.Servers.FindAsync([serverId], ct);
            if (server is null)
                continue;

            try
            {
                var updates = scope.ServiceProvider.GetRequiredService<AppUpdateService>();
                await updates.CheckAsync(server, scheduled: true, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Scheduled application image check failed on {ServerId}", serverId);
            }
        }
    }
}
