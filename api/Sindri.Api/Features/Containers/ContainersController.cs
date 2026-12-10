using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Apps;
using DevOpsTools.Api.Features.Audit;
using DevOpsTools.Api.Features.Auth;
using DevOpsTools.Api.Infrastructure.Security;
using DevOpsTools.Api.Infrastructure.Ssh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Features.Containers;

[Authorize]
[ApiController]
[Route("api/servers/{serverId:guid}/containers")]
public class ContainersController(
    AppDbContext db,
    DockerCommandService docker,
    SshClientService ssh,
    HostGuardService hostGuard,
    AppStatusService appStatus,
    IAuditService audit) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<ContainerDto>>> List(Guid serverId, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var server = await db.Servers.FirstOrDefaultAsync(s => s.Id == serverId && s.OwnerUserId == userId, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        var isAdmin = User.IsAdmin();
        try
        {
            await hostGuard.EnsureAllowedHostAsync(server.Host, isAdmin, ct);
            await hostGuard.EnsureRemoteMachineAllowedAsync(ssh, server, isAdmin, ct);
            var containers = await docker.ListContainersAsync(server, ct);
            return Ok(containers);
        }
        catch (HostGuardException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = ex.Message });
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    [HttpPost("{containerId}/{actionName}")]
    public async Task<IActionResult> PerformAction(
        Guid serverId,
        string containerId,
        string actionName,
        CancellationToken ct)
    {
        if (!ContainerIdValidator.IsValid(containerId))
        {
            return BadRequest(new { error = "Invalid container ID." });
        }

        var userId = User.GetRequiredUserId();
        var server = await db.Servers.FirstOrDefaultAsync(s => s.Id == serverId && s.OwnerUserId == userId, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        var isAdmin = User.IsAdmin();
        try
        {
            await hostGuard.EnsureAllowedHostAsync(server.Host, isAdmin, ct);
            await hostGuard.EnsureRemoteMachineAllowedAsync(ssh, server, isAdmin, ct);
            await docker.ExecuteActionAsync(server, containerId, actionName, ct);
            await LogContainerActionAsync(server, containerId, actionName);
            await RefreshAppStatusBestEffortAsync(server, ct);
            return Ok(new { success = true });
        }
        catch (HostGuardException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = ex.Message });
        }
        catch (ProtectedContainerException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (Exception ex)
        {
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
            // A failed cache refresh must not turn an already-successful container action into a failure.
        }
    }

    private async Task LogContainerActionAsync(Server server, string containerId, string actionName)
    {
        var verb = actionName.ToLowerInvariant();

        // Container-based app start/stop/restart targets the app by its container name.
        var app = await db.WebApps.AsNoTracking()
            .FirstOrDefaultAsync(a => a.ServerId == server.Id
                && (a.Name == containerId || $"{a.Name}-proxy" == containerId));
        if (app is not null)
        {
            var action = verb switch
            {
                "start" => AuditActions.AppStart,
                "stop" => AuditActions.AppStop,
                "restart" => AuditActions.AppRestart,
                "remove" => AuditActions.AppDelete,
                _ => $"app.{verb}"
            };

            await audit.LogAsync(new AuditEvent(
                AuditCategories.App,
                action,
                AuditTargetTypes.Application,
                app.Id.ToString(),
                app.Name,
                $"Container {containerId}"));
            return;
        }

        var service = await db.DeployedServices.AsNoTracking()
            .FirstOrDefaultAsync(s => s.ServerId == server.Id && s.InstanceName == containerId);
        if (service is not null)
        {
            var action = verb switch
            {
                "start" => AuditActions.AppStart,
                "stop" => AuditActions.AppStop,
                "restart" => AuditActions.AppRestart,
                "remove" => AuditActions.ServiceDelete,
                _ => $"service.{verb}"
            };

            await audit.LogAsync(new AuditEvent(
                AuditCategories.App,
                action,
                AuditTargetTypes.Service,
                service.Id.ToString(),
                service.InstanceName,
                $"Container {containerId}"));
            return;
        }

        var containerAction = verb switch
        {
            "start" => AuditActions.ContainerStart,
            "stop" => AuditActions.ContainerStop,
            "restart" => AuditActions.ContainerRestart,
            "remove" => AuditActions.ContainerRemove,
            _ => $"container.{verb}"
        };

        await audit.LogAsync(new AuditEvent(
            AuditCategories.App,
            containerAction,
            AuditTargetTypes.Container,
            containerId,
            containerId));
    }
}
