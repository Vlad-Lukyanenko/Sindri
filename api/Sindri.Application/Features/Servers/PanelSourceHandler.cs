using Microsoft.EntityFrameworkCore;

namespace Sindri.Application.Features.Servers;

public sealed class PanelSourceHandler(
    AppDbContext db,
    PanelSourceSettings settings,
    PanelDeployment deployment,
    IAuditService audit,
    ILogger<PanelSourceHandler> logger)
{
    public async Task<PanelSourceDto?> SaveAsync(Guid userId, Guid serverId, UpdatePanelSourceRequest request, CancellationToken ct)
    {
        var server = await db.Servers.FirstOrDefaultAsync(s => s.Id == serverId && s.OwnerUserId == userId, ct);
        if (server is null)
            return null;

        (server.PanelRepoUrl, server.PanelBranch) = settings.Normalize(request.RepoUrl, request.Branch);
        await db.SaveChangesAsync(ct);
        return await DescribeAsync(server, ct);
    }

    public async Task<PanelSourceDto> DescribeAsync(Server server, CancellationToken ct)
    {
        await CompleteRestartsAsync([server], ct);
        return settings.Describe(server, await PanelSourceSettings.GetCurrentCommitAsync(db, server.Id, ct));
    }

    public async Task<List<ServerDto>> DescribeAsync(List<Server> servers, CancellationToken ct)
    {
        await CompleteRestartsAsync(servers, ct);
        var ids = servers.Select(s => s.Id).ToArray();
        var commits = await db.DeploymentRecords.AsNoTracking()
            .Where(d => d.ServerId != null && ids.Contains(d.ServerId.Value) && d.WebAppId == null
                && d.AppName == "SindriLab Panel" && d.Status == "Success")
            .GroupBy(d => d.ServerId!.Value)
            .Select(g => new { ServerId = g.Key, Commit = g.OrderByDescending(d => d.StartedAt).Select(d => d.CommitHash).FirstOrDefault() })
            .ToDictionaryAsync(d => d.ServerId, d => d.Commit, ct);

        return servers.Select(s => ServerDto.FromEntity(s, settings.Describe(s, commits.GetValueOrDefault(s.Id)))).ToList();
    }

    public async Task CompleteRestartsAsync(List<Server> servers, CancellationToken ct)
    {
        var ownedServers = servers.ToDictionary(s => s.Id);
        var ids = ownedServers.Keys.ToArray();
        var pending = await db.DeploymentRecords.AsNoTracking()
            .Where(d => d.ServerId != null && ids.Contains(d.ServerId.Value) && d.WebAppId == null
                && d.AppName == RedeployPanelHandler.PanelName && d.Status == RedeployPanelHandler.PendingRestart)
            .ToListAsync(ct);
        var outcomes = await Task.WhenAll(pending.Select(async record =>
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(4));
            var server = ownedServers[record.ServerId!.Value];
            try
            {
                return (Record: record, Server: server, Success: await deployment.ReadResultAsync(server, record.Id, timeout.Token));
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogDebug(ex, "Panel restart result unavailable for operation {OperationId}.", record.Id);
                return (Record: record, Server: server, Success: (bool?)null);
            }
        }));

        foreach (var (record, server, success) in outcomes)
        {
            if (success is null)
                continue;

            var status = success.Value ? "Success" : "Failed";
            var details = success.Value
                ? "The panel started with the new image."
                : "Panel swap failed. See redeploy.log on the server for details.";
            var finishedAt = DateTime.UtcNow;
            var count = await db.DeploymentRecords
                .Where(d => d.Id == record.Id && d.Status == RedeployPanelHandler.PendingRestart)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(d => d.Status, status)
                    .SetProperty(d => d.CommitMessage, details)
                    .SetProperty(d => d.FinishedAt, finishedAt), ct);
            if (count > 0)
                await RedeployPanelHandler.LogAuditAsync(audit, record, server, details,
                    success.Value ? AuditStatuses.Success : AuditStatuses.Failed);
        }
    }
}
