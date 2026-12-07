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
    string Image,
    string Description,
    string DefaultInstanceName,
    int[] DefaultPorts,
    List<CatalogFieldDto> Fields);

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
