using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Audit;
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
    IAuditService audit) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<ContainerDto>>> List(Guid serverId, CancellationToken ct)
    {
        var server = await db.Servers.FindAsync([serverId], ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        try
        {
            var containers = await docker.ListContainersAsync(server, ct);
            return Ok(containers);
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

        var server = await db.Servers.FindAsync([serverId], ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        try
        {
            await docker.ExecuteActionAsync(server, containerId, actionName, ct);
            await LogContainerActionAsync(server, containerId, actionName);
            return Ok(new { success = true });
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
