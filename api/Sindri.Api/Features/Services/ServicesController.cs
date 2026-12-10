using System.Text.Json;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Apps;
using DevOpsTools.Api.Features.Audit;
using DevOpsTools.Api.Features.Auth;
using DevOpsTools.Api.Features.Containers;
using DevOpsTools.Api.Infrastructure.Security;
using DevOpsTools.Api.Infrastructure.Ssh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YamlDotNet.Core;

namespace DevOpsTools.Api.Features.Services;

[Authorize]
[ApiController]
public class ServicesController(
    AppDbContext db,
    SecretProtector secretProtector,
    SshClientService ssh,
    DockerCommandService docker,
    AppDeploymentLock deploymentLock,
    IEnumerable<IServiceLinkProvider> linkProviders,
    IAuditService audit) : ControllerBase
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
        var userId = User.GetRequiredUserId();
        var serverExists = await db.Servers.AnyAsync(s => s.Id == serverId && s.OwnerUserId == userId, ct);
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
        var userId = User.GetRequiredUserId();
        var service = await db.DeployedServices
            .FirstOrDefaultAsync(s => s.Id == serviceId && s.ServerId == serverId && s.Server.OwnerUserId == userId, ct);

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
        var userId = User.GetRequiredUserId();
        var serverExists = await db.Servers.AnyAsync(s => s.Id == serverId && s.OwnerUserId == userId, ct);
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
        var userId = User.GetRequiredUserId();

        var service = await db.DeployedServices
            .Include(s => s.Server)
            .FirstOrDefaultAsync(s => s.Id == serviceId && s.ServerId == serverId && s.Server.OwnerUserId == userId, ct);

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

    [HttpGet("api/servers/{serverId:guid}/services/{serviceId:guid}/config")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<ServiceConfigDto>> GetConfig(
        Guid serverId,
        Guid serviceId,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var service = await db.DeployedServices
            .Include(s => s.Server)
            .FirstOrDefaultAsync(s => s.Id == serviceId && s.ServerId == serverId && s.Server.OwnerUserId == userId, ct);
        if (service is null)
            return NotFound(new { error = "Deployed service not found." });
        if (!InstanceNameValidator.IsValid(service.InstanceName))
            return BadRequest(new { error = "Invalid service instance name." });

        var installPath = $"/opt/devopstools/services/{service.InstanceName}";
        try
        {
            var compose = await ssh.ReadFileAsync(service.Server, $"{installPath}/docker-compose.yml", ct);
            if (compose is null)
                return NotFound(new { error = "The service Compose file was not found on the VM." });
            var env = await ssh.ReadFileAsync(service.Server, $"{installPath}/.env", ct)
                ?? ServiceConfigCompose.ExtractLegacyEnv(compose, service.ServiceType);
            return Ok(new ServiceConfigDto(env, compose));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return StatusCode(StatusCodes.Status502BadGateway,
                new { error = $"Could not read service configuration from the VM: {ex.Message}" });
        }
    }

    [HttpPost("api/servers/{serverId:guid}/services/{serviceId:guid}/apply-config")]
    public async Task<ActionResult<DeployedServiceDto>> ApplyConfig(
        Guid serverId,
        Guid serviceId,
        [FromBody] UpdateServiceConfigRequest request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var ownsService = await db.DeployedServices
            .AnyAsync(s => s.Id == serviceId && s.ServerId == serverId && s.Server.OwnerUserId == userId, ct);
        if (!ownsService)
            return NotFound(new { error = "Deployed service not found." });

        using var operation = deploymentLock.TryAcquire(serviceId);
        if (operation is null)
            return Conflict(new { error = "Another operation is in progress for this service." });

        var service = await db.DeployedServices
            .Include(s => s.Server)
            .FirstOrDefaultAsync(s => s.Id == serviceId && s.ServerId == serverId && s.Server.OwnerUserId == userId, ct);
        if (service is null)
            return NotFound(new { error = "Deployed service not found." });
        if (!InstanceNameValidator.IsValid(service.InstanceName))
            return BadRequest(new { error = "Invalid service instance name." });
        if (!service.Server.DockerInstalled)
            return BadRequest(new { error = "Docker must be installed on this server before applying service settings." });

        if (request.ComposeContent is not null
            && CustomAppCompose.ValidateContent(request.ComposeContent) is { } requestValidationError)
        {
            return BadRequest(new { error = requestValidationError });
        }

        var installPath = $"/opt/devopstools/services/{service.InstanceName}";
        var envPath = $"{installPath}/.env";
        var composePath = $"{installPath}/docker-compose.yml";
        try
        {
            var currentCompose = await ssh.ReadFileAsync(service.Server, composePath, ct);
            var compose = request.ComposeContent ?? currentCompose;
            if (compose is null)
                return NotFound(new { error = "The service Compose file was not found on the VM." });
            var env = request.EnvVars
                ?? await ssh.ReadFileAsync(service.Server, envPath, ct)
                ?? ServiceConfigCompose.ExtractLegacyEnv(currentCompose ?? compose, service.ServiceType);

            ServiceComposeNormalization normalized;
            try
            {
                normalized = ServiceConfigCompose.Normalize(compose, env, service.ServiceType, service.InstanceName);
                if (CustomAppCompose.ValidateContent(normalized.ComposeContent) is { } validationError)
                    return BadRequest(new { error = validationError });
            }
            catch (Exception ex) when (ex is InvalidDataException or YamlException)
            {
                return BadRequest(new { error = ex.Message });
            }

            var prefix = DockerCommandService.DockerPrefix(service.Server);
            var network = await ssh.RunCommandAsync(service.Server,
                AppComposeGenerator.BuildEnsureNetworkCommand(prefix), ct);
            if (network.ExitCode != 0)
                return StatusCode(StatusCodes.Status502BadGateway,
                    new { error = $"Failed to ensure Docker network '{AppComposeGenerator.SharedNetworkName}'." });

            await ssh.WritePrivateFileAsync(service.Server, envPath, normalized.EnvVars, ct);
            var permissions = await ssh.RunCommandAsync(service.Server, $"chmod 600 '{envPath}'", ct);
            if (permissions.ExitCode != 0)
                return StatusCode(StatusCodes.Status502BadGateway, new { error = "Failed to secure the service .env file." });
            await ssh.WritePrivateFileAsync(service.Server, composePath, normalized.ComposeContent, ct);

            var composeCommand = $"{prefix}docker compose --progress plain --env-file '{envPath}' -f '{composePath}'";
            var validation = await ssh.RunCommandAsync(service.Server, $"{composeCommand} config --quiet", ct);
            if (validation.ExitCode != 0)
            {
                var error = string.IsNullOrWhiteSpace(validation.StdErr) ? validation.StdOut.Trim() : validation.StdErr.Trim();
                return BadRequest(new { error = string.IsNullOrWhiteSpace(error)
                    ? "Docker Compose validation failed." : error });
            }

            var up = await ssh.RunCommandAsync(service.Server,
                $"{composeCommand} up -d --no-build --remove-orphans --force-recreate", ct);
            if (up.ExitCode != 0)
            {
                var error = string.IsNullOrWhiteSpace(up.StdErr) ? up.StdOut.Trim() : up.StdErr.Trim();
                return BadRequest(new { error = string.IsNullOrWhiteSpace(error)
                    ? $"Failed to recreate the service (exit {up.ExitCode})." : error });
            }

            await audit.LogAsync(new AuditEvent(
                AuditCategories.Config,
                AuditActions.ServiceConfigApply,
                AuditTargetTypes.Service,
                service.Id.ToString(),
                service.InstanceName,
                AuditDetails.Combine(
                    AuditDetails.DescribeEnvChanges(env, request.EnvVars),
                    request.ComposeContent is not null ? "Compose updated" : null)));

            return Ok(DeployedServiceDto.FromEntity(service));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    [HttpDelete("api/servers/{serverId:guid}/services/{serviceId:guid}")]
    public async Task<IActionResult> RemoveService(
        Guid serverId,
        Guid serviceId,
        [FromQuery] bool removeVolumes = false,
        CancellationToken ct = default)
    {
        var userId = User.GetRequiredUserId();
        var service = await db.DeployedServices
            .Include(s => s.Server)
            .FirstOrDefaultAsync(s => s.Id == serviceId && s.ServerId == serverId && s.Server.OwnerUserId == userId, ct);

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
        var removedInstanceName = service.InstanceName;
        var removedServiceType = service.ServiceType;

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

            await audit.LogAsync(new AuditEvent(
                AuditCategories.App,
                AuditActions.ServiceDelete,
                AuditTargetTypes.Service,
                service.Id.ToString(),
                removedInstanceName,
                AuditDetails.Combine(removedServiceType, removeVolumes ? "volumes removed" : "volumes preserved")));

            return NoContent();
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }
}
