namespace Sindri.Core.Models;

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