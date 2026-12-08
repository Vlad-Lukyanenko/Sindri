using DevOpsTools.Api.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DevOpsTools.Api.Features.Containers;

[Authorize]
[ApiController]
[Route("api/servers/{serverId:guid}/containers")]
public class ContainersController(
    AppDbContext db,
    DockerCommandService docker) : ControllerBase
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
}
