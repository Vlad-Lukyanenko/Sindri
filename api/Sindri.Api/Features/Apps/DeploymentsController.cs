using System.Text;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Audit;
using DevOpsTools.Api.Features.Auth;
using DevOpsTools.Api.Features.Containers;
using DevOpsTools.Api.Features.Overview;
using DevOpsTools.Api.Hubs;
using DevOpsTools.Api.Infrastructure.Security;
using DevOpsTools.Api.Infrastructure.Ssh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace DevOpsTools.Api.Features.Apps;

[Authorize]
[ApiController]
public class DeploymentsController(
    AppDbContext db,
    SecretProtector secretProtector,
    SshClientService ssh,
    IHubContext<TerminalHub> hubContext,
    AppDeploymentLock deploymentLock,
    IMemoryCache cache,
    AppStatusService appStatus,
    IAuditService audit) : ControllerBase
{
    [HttpPost("api/servers/{serverId:guid}/apps/{appId:guid}/deployments")]
    public async Task<IActionResult> Start(Guid serverId, Guid appId, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var ownsApp = await db.WebApps.AnyAsync(
            a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId,
            ct);
        if (!ownsApp)
        {
            return NotFound(new { error = "Application not found." });
        }

        using var operation = deploymentLock.TryAcquire(appId);
        if (operation is null)
        {
            return Conflict(new { error = "Another operation is in progress for this application." });
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var app = await db.WebApps.Include(a => a.Server)
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId, ct);
        if (app is null)
        {
            return NotFound(new { error = "Application not found." });
        }
        if (app.SourceType != "Git" || !WebAppValidators.IsValidName(app.Name) || !app.Server.DockerInstalled)
        {
            return BadRequest(new { error = "Deployment requires a custom application on a server with Docker installed." });
        }

        var existing = await db.DeploymentRecords
            .Where(d => d.WebAppId == appId && d.ServerId == serverId && d.FinishedAt == null
                && (d.Status == "Queued" || d.Status == "InProgress"))
            .OrderByDescending(d => d.StartedAt)
            .FirstOrDefaultAsync(ct);
        if (existing is not null)
        {
            return AcceptedAtAction(nameof(GetById), new { id = existing.Id }, new { deploymentId = existing.Id });
        }

        var deployment = QueueDeployment(db, app, "Deployment queued.");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        OverviewController.InvalidateCache(cache, userId);

        await audit.LogAsync(new AuditEvent(
            AuditCategories.App,
            AuditActions.AppDeploy,
            AuditTargetTypes.Application,
            app.Id.ToString(),
            app.Name,
            "Deployment queued."));

        return AcceptedAtAction(nameof(GetById), new { id = deployment.Id }, new { deploymentId = deployment.Id });
    }

    internal static DeploymentRecord QueueDeployment(AppDbContext db, WebApp app, string message)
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

    [HttpGet("api/apps/{appId:guid}/deployments")]
    public async Task<ActionResult<List<DeploymentSummaryDto>>> ListByApp(Guid appId, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var appExists = await db.WebApps.AnyAsync(a => a.Id == appId && a.Server.OwnerUserId == userId, ct);
        if (!appExists)
        {
            return NotFound(new { error = "Application not found." });
        }

        var rows = await db.DeploymentRecords
            .AsNoTracking()
            .Where(d => d.WebAppId == appId)
            .OrderByDescending(d => d.StartedAt)
            .Select(d => new
            {
                d.Id,
                d.Status,
                d.CommitHash,
                d.CommitMessage,
                d.Branch,
                d.StartedAt,
                d.FinishedAt
            })
            .ToListAsync(ct);

        var result = rows.Select(d => new DeploymentSummaryDto(
            d.Id,
            d.Status,
            d.CommitHash,
            d.CommitMessage,
            d.Branch ?? string.Empty,
            d.StartedAt,
            d.FinishedAt,
            ComputeDurationSeconds(d.StartedAt, d.FinishedAt)
        )).ToList();

        return Ok(result);
    }

    [HttpGet("api/deployments/{id:guid}")]
    public async Task<ActionResult<DeploymentDetailDto>> GetById(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var deployment = await db.DeploymentRecords
            .AsNoTracking()
            .Where(d => d.Id == id && (
                (d.Server != null && d.Server.OwnerUserId == userId) ||
                (d.WebApp != null && d.WebApp.Server.OwnerUserId == userId)))
            .FirstOrDefaultAsync(ct);

        if (deployment is null)
        {
            return NotFound(new { error = "Deployment record not found." });
        }

        return Ok(new DeploymentDetailDto(
            deployment.Id,
            deployment.WebAppId ?? Guid.Empty,
            deployment.Status,
            deployment.CommitHash,
            deployment.CommitMessage,
            deployment.Branch ?? string.Empty,
            deployment.StartedAt,
            deployment.FinishedAt,
            ComputeDurationSeconds(deployment.StartedAt, deployment.FinishedAt),
            deployment.Logs));
    }

    [HttpPost("api/apps/{id:guid}/rollback")]
    public async Task<ActionResult> Rollback(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var ownsApp = await db.WebApps.AnyAsync(a => a.Id == id && a.Server.OwnerUserId == userId, ct);
        if (!ownsApp)
        {
            return NotFound(new { error = "Application not found." });
        }

        using var operation = deploymentLock.TryAcquire(id);
        if (operation is null)
        {
            return Conflict(new { error = "Another operation is in progress for this application." });
        }

        var app = await db.WebApps
            .Include(a => a.Server)
            .FirstOrDefaultAsync(a => a.Id == id && a.Server.OwnerUserId == userId, ct);

        if (app is null)
        {
            return NotFound(new { error = "Application not found." });
        }

        if (app.DeploymentMode != AppDeploymentMode.Dockerfile)
        {
            return BadRequest(new { error = "Image rollback is only available for Dockerfile deployments." });
        }

        if (!WebAppValidators.IsValidName(app.Name))
        {
            return BadRequest(new { error = "Invalid application name." });
        }
        if (await deploymentLock.HasActiveDeploymentAsync(db, id, ct))
        {
            return Conflict(new { error = "A deployment is already in progress for this application." });
        }

        var server = app.Server;
        var prefix = DockerCommandService.DockerPrefix(server);
        var imageName = AppComposeGenerator.GetAppImageName(app.Name);
        var appPath = $"/opt/devopstools/apps/{app.Name}";
        var envPath = $"{appPath}/.env";
        var composePath = $"{appPath}/docker-compose.devopstools.yml";

        var inspectResult = await ssh.RunCommandAsync(
            server,
            $"{prefix}docker image inspect '{imageName}:previous' >/dev/null 2>&1",
            ct);

        if (inspectResult.ExitCode != 0)
        {
            return BadRequest(new { error = "No previous release image found on server" });
        }

        var targetCommit = app.PreviousCommitHash;
        var rollbackMessage = string.IsNullOrEmpty(targetCommit)
            ? "Rollback to previous release"
            : $"Rollback to {targetCommit}";

        var deployment = new DeploymentRecord
        {
            Id = Guid.NewGuid(),
            WebAppId = app.Id,
            ServerId = app.ServerId,
            AppName = app.Name,
            SourceType = "Git",
            Status = "InProgress",
            CommitHash = targetCommit,
            CommitMessage = rollbackMessage,
            Branch = app.Branch,
            Logs = string.Empty,
            StartedAt = DateTime.UtcNow
        };
        db.DeploymentRecords.Add(deployment);
        app.LastDeployStatus = "Building";
        await db.SaveChangesAsync(ct);

        var logBuffer = new StringBuilder();

        async Task LogAsync(string stream, string text, bool isCompleted = false, int? exitCode = null, bool? appDeployed = null)
        {
            if (logBuffer.Length > 0)
            {
                logBuffer.Append('\n');
            }
            logBuffer.Append(text);
            var chunk = new TerminalChunk(stream, text, DateTimeOffset.UtcNow, isCompleted, exitCode, AppDeployed: appDeployed);
            await hubContext.Clients.User(userId.ToString()).SendAsync("RollbackProgress", app.Id, chunk, CancellationToken.None);
        }

        async Task TrimHistoryAsync()
        {
            var oldRecords = await db.DeploymentRecords
                .Where(d => d.WebAppId == app.Id)
                .OrderByDescending(d => d.StartedAt)
                .Skip(20)
                .ToListAsync(CancellationToken.None);

            if (oldRecords.Count > 0)
            {
                db.DeploymentRecords.RemoveRange(oldRecords);
                await db.SaveChangesAsync(CancellationToken.None);
            }
        }

        try
        {
            await LogAsync("system", $"Starting instant rollback of '{app.Name}' ({rollbackMessage}) on {server.Name}...");

            var tagResult = await ssh.RunCommandAsync(
                server,
                $"{prefix}docker tag '{imageName}:previous' '{imageName}:latest'",
                ct);

            if (tagResult.ExitCode != 0)
            {
                var err = string.IsNullOrWhiteSpace(tagResult.StdErr)
                    ? $"Failed to tag {imageName}:previous as :latest (exit {tagResult.ExitCode})."
                    : tagResult.StdErr.Trim();
                await LogAsync("stderr", err, isCompleted: true, exitCode: tagResult.ExitCode, appDeployed: false);

                deployment.Status = "Failed";
                deployment.FinishedAt = DateTime.UtcNow;
                deployment.Logs = logBuffer.ToString();
                app.LastDeployStatus = "Failed";
                await db.SaveChangesAsync(CancellationToken.None);
                await TrimHistoryAsync();
                return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
            }

            var envVars = secretProtector.UnprotectOptional(app.EncryptedEnvVars) ?? string.Empty;
            await ssh.WriteFileAsync(server, envPath, envVars, ct);
            await ssh.RunCommandAsync(server, $"chmod 600 '{envPath}'", ct);

            var composeYaml = AppComposeGenerator.GenerateAppCompose(app);
            await ssh.WriteFileAsync(server, composePath, composeYaml, ct);

            await LogAsync("system", $"Restored image tag {imageName}:latest from :previous. Recreating container without rebuilding...");

            var upCmd = $"{prefix}docker compose --progress plain -f '{composePath}' up -d --no-build --force-recreate";
            var upExit = -1;
            await foreach (var chunk in ssh.StreamCommandAsync(server, upCmd, code => upExit = code, ct))
            {
                await LogAsync(chunk.Stream, chunk.Text);
            }

            if (upExit != 0)
            {
                var err = $"docker compose up -d --no-build --force-recreate exited with code {upExit}.";
                await LogAsync("stderr", err, isCompleted: true, exitCode: upExit, appDeployed: false);

                deployment.Status = "Failed";
                deployment.FinishedAt = DateTime.UtcNow;
                deployment.Logs = logBuffer.ToString();
                app.LastDeployStatus = "Failed";
                await db.SaveChangesAsync(CancellationToken.None);
                await TrimHistoryAsync();
                return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
            }

            try
            {
                await ssh.RunCommandAsync(server, $"{prefix}docker rmi '{imageName}:previous' 2>/dev/null || true", CancellationToken.None);
            }
            catch
            {
                // Ignore untag cleanup errors
            }

            await LogAsync("system", $"Rollback complete. Application '{app.Name}' is running previous release.", isCompleted: true, exitCode: 0, appDeployed: true);

            deployment.Status = "Success";
            deployment.FinishedAt = DateTime.UtcNow;
            deployment.Logs = logBuffer.ToString();
            app.LastDeployStatus = "Running";
            app.LastDeployedAt = deployment.FinishedAt;
            app.CurrentCommitHash = targetCommit;
            app.PreviousCommitHash = null;
            await db.SaveChangesAsync(CancellationToken.None);
            await TrimHistoryAsync();
            await RefreshAppStatusBestEffortAsync(app.Server, CancellationToken.None);

            return Ok(new
            {
                app = WebAppSummaryDto.FromEntity(app),
                deploymentId = deployment.Id,
                status = deployment.Status
            });
        }
        catch (Exception ex)
        {
            await LogAsync("stderr", $"Rollback failed: {ex.Message}", isCompleted: true, exitCode: -1, appDeployed: false);
            deployment.Status = "Failed";
            deployment.FinishedAt = DateTime.UtcNow;
            deployment.Logs = logBuffer.ToString();
            app.LastDeployStatus = "Failed";
            await db.SaveChangesAsync(CancellationToken.None);
            await TrimHistoryAsync();
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    private async Task RefreshAppStatusBestEffortAsync(Server server, CancellationToken ct)
    {
        try
        {
            await appStatus.RefreshServerAsync(server, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // A failed cache refresh must not change the rollback outcome.
        }
    }

    private static int? ComputeDurationSeconds(DateTime startedAt, DateTime? finishedAt)
    {
        if (!finishedAt.HasValue)
        {
            return null;
        }

        var seconds = (finishedAt.Value - startedAt).TotalSeconds;
        return (int)Math.Max(0, Math.Round(seconds));
    }
}
