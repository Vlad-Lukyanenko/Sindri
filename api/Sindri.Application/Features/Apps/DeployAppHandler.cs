using Microsoft.EntityFrameworkCore;
using Sindri.Application.Common;

namespace Sindri.Application.Features.Apps;

public sealed record DeployAppResult(Guid DeploymentId, bool AlreadyQueued);

/// <summary>
/// Queues a Git/inline-Compose application deployment for the background worker.
/// </summary>
public sealed class DeployAppHandler(AppDbContext db, AppDeploymentLock deploymentLock)
{
    public async Task<DeployAppResult> ExecuteAsync(
        Guid userId, Guid serverId, Guid appId, CancellationToken ct)
    {
        var ownsApp = await db.WebApps.AnyAsync(
            a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId,
            ct);
        if (!ownsApp)
        {
            throw new NotFoundException("Application not found.");
        }

        using var operation = deploymentLock.TryAcquire(appId);
        if (operation is null)
        {
            throw new ConflictException("Another operation is in progress for this application.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var app = await db.WebApps.Include(a => a.Server)
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId, ct);
        if (app is null)
        {
            throw new NotFoundException("Application not found.");
        }

        if (app.SourceType != "Git" || !WebAppValidators.IsValidName(app.Name) || !app.Server.DockerInstalled)
        {
            throw new BadRequestException("Deployment requires a custom application on a server with Docker installed.");
        }

        var existing = await db.DeploymentRecords
            .Where(d => d.WebAppId == appId && d.ServerId == serverId && d.FinishedAt == null
                && (d.Status == "Queued" || d.Status == "InProgress"))
            .OrderByDescending(d => d.StartedAt)
            .FirstOrDefaultAsync(ct);
        if (existing is not null)
        {
            return new DeployAppResult(existing.Id, AlreadyQueued: true);
        }

        var deployment = QueueDeployment(db, app, "Deployment queued.");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new DeployAppResult(deployment.Id, AlreadyQueued: false);
    }

    public static DeploymentRecord QueueDeployment(AppDbContext db, WebApp app, string message)
    {
        var deployment = new DeploymentRecord
        {
            WebAppId = app.Id,
            ServerId = app.ServerId,
            AppName = app.Name,
            Branch = app.DeploymentMode == AppDeploymentMode.InlineCompose ? null : app.Branch,
            Status = "Queued",
            Logs = message + "\n"
        };
        db.DeploymentRecords.Add(deployment);
        app.LastDeployStatus = "Queued";
        return deployment;
    }
}