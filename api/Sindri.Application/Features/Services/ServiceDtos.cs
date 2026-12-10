using System.Text.RegularExpressions;

namespace Sindri.Application.Features.Services;

public record DeployedServiceDto(
    Guid Id,
    Guid ServerId,
    string ServiceType,
    string ServiceName,
    string InstanceName,
    string InstallPath,
    DateTime CreatedAt)
{
    public static DeployedServiceDto FromEntity(DeployedService entity) => new(
        entity.Id,
        entity.ServerId,
        entity.ServiceType,
        ServiceCatalog.GetById(entity.ServiceType)?.Name ?? entity.ServiceType,
        entity.InstanceName,
        entity.InstallPath,
        entity.CreatedAt);
}

public record ServiceConfigDto(string EnvVars, string ComposeContent);

public record UpdateServiceConfigRequest(
    string? EnvVars = null,
    string? ComposeContent = null);

public record ServiceLinkPresetOptionDto(
    string Id,
    string Label,
    string EnvLines);

public record ServiceLinkPresetDto(
    Guid ServiceId,
    string ServiceType,
    string ServiceName,
    string InstanceName,
    bool SupportsCustomDatabase,
    bool AutoCreatesDatabase,
    bool SupportsRedisDbIndex,
    string? DefaultDatabaseName,
    List<ServiceLinkPresetOptionDto> Presets);

public record LinkServiceRequest(
    string? PresetId = null,
    string? DatabaseName = null,
    int? RedisDbIndex = null,
    bool CreateDatabase = true);

public record LinkServiceResponse(
    string EnvLines,
    bool DatabaseCreated,
    string? Message = null);
