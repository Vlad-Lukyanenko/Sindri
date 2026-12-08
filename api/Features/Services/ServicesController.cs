using System.Text.Json;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Containers;
using DevOpsTools.Api.Infrastructure.Security;
using DevOpsTools.Api.Infrastructure.Ssh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Features.Services;

[Authorize]
[ApiController]
public class ServicesController(
    AppDbContext db,
    SecretProtector secretProtector,
    SshClientService ssh,
    DockerCommandService docker,
    IEnumerable<IServiceLinkProvider> linkProviders) : ControllerBase
{
    private readonly Dictionary<string, IServiceLinkProvider> _linkProviders =
        linkProviders.ToDictionary(p => p.ServiceType, StringComparer.OrdinalIgnoreCase);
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

    [HttpGet("api/servers/{serverId:guid}/services/link-presets")]
    public async Task<ActionResult<List<ServiceLinkPresetDto>>> GetLinkPresets(Guid serverId, CancellationToken ct)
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

        var result = new List<ServiceLinkPresetDto>();
        foreach (var service in services)
        {
            if (!_linkProviders.TryGetValue(service.ServiceType, out var provider))
            {
                continue;
            }

            try
            {
                var json = secretProtector.Unprotect(service.EncryptedConnectionInfo);
                var info = JsonSerializer.Deserialize<ServiceConnectionInfoDto>(json, JsonOptions);
                if (info is null) continue;

                var defaultDb = provider.GetDefaultDatabaseName(info);
                var presets = provider.BuildPresets(service, info, defaultDb, redisDbIndex: 0);

                result.Add(new ServiceLinkPresetDto(
                    service.Id,
                    service.ServiceType,
                    ServiceCatalog.GetById(service.ServiceType)?.Name ?? service.ServiceType,
                    service.InstanceName,
                    provider.SupportsCustomDatabase,
                    provider.AutoCreatesDatabase,
                    provider.SupportsRedisDbIndex,
                    defaultDb,
                    presets));
            }
            catch
            {
                // Skip services with corrupted/unreadable encrypted connection info
            }
        }

        return Ok(result);
    }

    [HttpPost("api/servers/{serverId:guid}/services/{serviceId:guid}/link")]
    public async Task<ActionResult<LinkServiceResponse>> LinkService(
        Guid serverId,
        Guid serviceId,
        [FromBody] LinkServiceRequest? request,
        CancellationToken ct)
    {
        request ??= new LinkServiceRequest();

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

        if (!_linkProviders.TryGetValue(service.ServiceType, out var provider))
        {
            return BadRequest(new { error = $"Service linking is not supported for '{service.ServiceType}'." });
        }

        ServiceConnectionInfoDto? info;
        try
        {
            var json = secretProtector.Unprotect(service.EncryptedConnectionInfo);
            info = JsonSerializer.Deserialize<ServiceConnectionInfoDto>(json, JsonOptions);
            if (info is null)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, new { error = "Stored connection info is corrupted." });
            }
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status500InternalServerError, new { error = $"Failed to decrypt connection info: {ex.Message}" });
        }

        string? effectiveDb = null;
        if (provider.SupportsCustomDatabase)
        {
            var rawDb = string.IsNullOrWhiteSpace(request.DatabaseName)
                ? provider.GetDefaultDatabaseName(info)
                : request.DatabaseName.Trim();

            if (!DatabaseNameValidator.IsValid(rawDb))
            {
                return BadRequest(new
                {
                    error = "Database name must start with a letter or underscore and contain only letters, digits, and underscores (max 63 chars)."
                });
            }

            effectiveDb = rawDb;
        }

        int? effectiveRedisDb = null;
        if (provider.SupportsRedisDbIndex)
        {
            var idx = request.RedisDbIndex ?? 0;
            if (idx < 0 || idx > 15)
            {
                return BadRequest(new { error = "Redis DB index must be between 0 and 15." });
            }

            effectiveRedisDb = idx;
        }

        var dbCreated = false;
        string? message = null;

        if (provider.AutoCreatesDatabase && request.CreateDatabase && !string.IsNullOrEmpty(effectiveDb))
        {
            try
            {
                var ensureResult = await provider.EnsureDatabaseAsync(
                    service.Server,
                    service,
                    info,
                    effectiveDb,
                    ssh,
                    ct);

                if (!ensureResult.Success)
                {
                    return StatusCode(StatusCodes.Status502BadGateway, new { error = ensureResult.Message ?? "Failed to create database." });
                }

                dbCreated = ensureResult.Created;
                message = ensureResult.Message;
            }
            catch (Exception ex)
            {
                return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
            }
        }

        var presets = provider.BuildPresets(service, info, effectiveDb, effectiveRedisDb);
        var chosen = !string.IsNullOrWhiteSpace(request.PresetId)
            ? presets.FirstOrDefault(p => string.Equals(p.Id, request.PresetId, StringComparison.OrdinalIgnoreCase))
            : presets.FirstOrDefault();

        if (chosen is null)
        {
            return BadRequest(new { error = $"Unknown preset '{request.PresetId}'." });
        }

        return Ok(new LinkServiceResponse(chosen.EnvLines, dbCreated, message));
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

        if (await docker.IsContainerProtectedAsync(service.Server, service.InstanceName, ct))
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new { error = "Cannot remove a protected core container (sindri.protected=true)." });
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
