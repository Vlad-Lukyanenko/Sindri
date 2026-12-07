using System.Text.Json;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Containers;
using DevOpsTools.Api.Infrastructure.Security;
using DevOpsTools.Api.Infrastructure.Ssh;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Features.Services;

[ApiController]
public class ServicesController(
    AppDbContext db,
    SecretProtector secretProtector,
    SshClientService ssh) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [HttpGet("api/catalog")]
    public ActionResult<IReadOnlyList<CatalogServiceDto>> GetCatalog()
    {
        return Ok(ServiceCatalog.GetAll());
    }

    [HttpGet("api/servers/{serverId:guid}/services")]
    public async Task<ActionResult<List<DeployedServiceDto>>> ListByServer(Guid serverId, CancellationToken ct)
    {
        var serverExists = await db.Servers.AnyAsync(s => s.Id == serverId, ct);
        if (!serverExists)
        {
            return NotFound(new { error = "Server not found." });
        }

        var services = await db.DeployedServices
            .Where(s => s.ServerId == serverId)
            .OrderByDescending(s => s.CreatedAt)
            .ToListAsync(ct);

        return Ok(services.Select(DeployedServiceDto.FromEntity).ToList());
    }

    [HttpGet("api/servers/{serverId:guid}/services/{serviceId:guid}/connection")]
    public async Task<ActionResult<ServiceConnectionInfoDto>> GetConnectionInfo(
        Guid serverId,
        Guid serviceId,
        CancellationToken ct)
    {
        var service = await db.DeployedServices
            .FirstOrDefaultAsync(s => s.Id == serviceId && s.ServerId == serverId, ct);

        if (service is null)
        {
            return NotFound(new { error = "Deployed service not found." });
        }

        try
        {
            var json = secretProtector.Unprotect(service.EncryptedConnectionInfo);
            var info = JsonSerializer.Deserialize<ServiceConnectionInfoDto>(json, JsonOptions);
            if (info is null)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, new { error = "Stored connection info is corrupted." });
            }

            return Ok(info);
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status500InternalServerError, new { error = $"Failed to decrypt connection info: {ex.Message}" });
        }
    }

    [HttpDelete("api/servers/{serverId:guid}/services/{serviceId:guid}")]
    public async Task<IActionResult> RemoveService(
        Guid serverId,
        Guid serviceId,
        [FromQuery] bool removeVolumes = false,
        CancellationToken ct = default)
    {
        var service = await db.DeployedServices
            .Include(s => s.Server)
            .FirstOrDefaultAsync(s => s.Id == serviceId && s.ServerId == serverId, ct);

        if (service is null)
        {
            return NotFound(new { error = "Deployed service not found." });
        }

        if (!InstanceNameValidator.IsValid(service.InstanceName))
        {
            return BadRequest(new { error = "Invalid service instance name." });
        }

        var prefix = DockerCommandService.DockerPrefix(service.Server);
        var installPath = $"/opt/devopstools/services/{service.InstanceName}";
        var composeFile = $"{installPath}/docker-compose.yml";
        var volumesFlag = removeVolumes ? " -v" : string.Empty;

        try
        {
            var downCmd = $"if [ -f '{composeFile}' ]; then {prefix}docker compose --progress plain -f '{composeFile}' down{volumesFlag}; fi";
            var downResult = await ssh.RunCommandAsync(service.Server, downCmd, ct);
            if (downResult.ExitCode != 0)
            {
                var err = string.IsNullOrWhiteSpace(downResult.StdErr)
                    ? $"docker compose down failed (exit {downResult.ExitCode})"
                    : downResult.StdErr.Trim();
                return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
            }

            var rmCmd = $"{prefix}rm -rf '{installPath}'";
            await ssh.RunCommandAsync(service.Server, rmCmd, ct);

            db.DeployedServices.Remove(service);
            await db.SaveChangesAsync(ct);

            return NoContent();
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }
}
