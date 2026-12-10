using System.Text.Json.Serialization;

namespace Sindri.Core.Models;

public record ContainerDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("names")] string Names,
    [property: JsonPropertyName("image")] string Image,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("ports")] string Ports,
    [property: JsonPropertyName("createdAt")] string CreatedAt,
    [property: JsonPropertyName("isProtected")] bool IsProtected = false,
    [property: JsonPropertyName("composeProject")] string? ComposeProject = null,
    [property: JsonPropertyName("composeService")] string? ComposeService = null,
    [property: JsonPropertyName("appName")] string? AppName = null,
    [property: JsonPropertyName("appRole")] string? AppRole = null);