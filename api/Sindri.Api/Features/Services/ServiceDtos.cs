using System.Text.RegularExpressions;
using DevOpsTools.Api.Data;

namespace DevOpsTools.Api.Features.Services;

public record CatalogFieldDto(
    string Name,
    string Label,
    string Type,          // "text" | "number" | "password"
    string DefaultValue,
    bool Required = true,
    bool AutoGeneratePassword = false,
    string? Placeholder = null);

public record CatalogServiceDto(
    string Id,
    string Name,
    string Category,
    string Group,
    int SortOrder,
    string Image,
    string Description,
    string DefaultInstanceName,
    int[] DefaultPorts,
    List<CatalogFieldDto> Fields,
    double MinCpuCores,
    int MinRamMb,
    int MinDiskGb,
    int ContainerCount = 1)
{
    public string[] Architectures { get; init; } = ["amd64"];
}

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

public record ConnectionEntryDto(
    string Label,
    string Value,
    bool IsSecret = false,
    bool IsUrl = false);

public record ServiceConnectionInfoDto(
    Guid ServiceId,
    string ServiceType,
    string ServiceName,
    string InstanceName,
    List<ConnectionEntryDto> ConnectionStrings,
    List<ConnectionEntryDto> Credentials,
    List<ConnectionEntryDto> Urls);

public static partial class InstanceNameValidator
{
    [GeneratedRegex(@"^[a-z0-9-]+$", RegexOptions.Compiled)]
    private static partial Regex ValidNameRegex();

    public static bool IsValid(string? instanceName) =>
        !string.IsNullOrWhiteSpace(instanceName)
        && instanceName.Length <= 63
        && !instanceName.StartsWith('-')
        && !instanceName.EndsWith('-')
        && ValidNameRegex().IsMatch(instanceName);
}

public static partial class DatabaseNameValidator
{
    [GeneratedRegex(@"^[a-zA-Z_][a-zA-Z0-9_]{0,62}$", RegexOptions.Compiled)]
    private static partial Regex ValidDbNameRegex();

    public static bool IsValid(string? databaseName) =>
        !string.IsNullOrWhiteSpace(databaseName)
        && ValidDbNameRegex().IsMatch(databaseName);
}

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
