using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace DevOpsTools.Api.Features.Containers;

public record ContainerDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("names")] string Names,
    [property: JsonPropertyName("image")] string Image,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("ports")] string Ports,
    [property: JsonPropertyName("createdAt")] string CreatedAt,
    [property: JsonPropertyName("isProtected")] bool IsProtected = false);

internal sealed record DockerPsLine(
    [property: JsonPropertyName("ID")] string? ID,
    [property: JsonPropertyName("Names")] string? Names,
    [property: JsonPropertyName("Image")] string? Image,
    [property: JsonPropertyName("State")] string? State,
    [property: JsonPropertyName("Status")] string? Status,
    [property: JsonPropertyName("Ports")] string? Ports,
    [property: JsonPropertyName("CreatedAt")] string? CreatedAt,
    [property: JsonPropertyName("Labels")] string? Labels);

public sealed class ProtectedContainerException(string message) : Exception(message);

public static partial class ContainerIdValidator
{
    [GeneratedRegex(@"^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,127}$", RegexOptions.Compiled)]
    private static partial Regex ValidIdRegex();

    public static bool IsValid(string? containerId) =>
        !string.IsNullOrWhiteSpace(containerId) && ValidIdRegex().IsMatch(containerId);
}
