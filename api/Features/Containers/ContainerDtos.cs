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
    [property: JsonPropertyName("isProtected")] bool IsProtected = false,
    [property: JsonPropertyName("composeProject")] string? ComposeProject = null,
    [property: JsonPropertyName("composeService")] string? ComposeService = null,
    [property: JsonPropertyName("appName")] string? AppName = null,
    [property: JsonPropertyName("appRole")] string? AppRole = null);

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

/// <summary>
/// Validator for Docker container names used when constructing an interactive
/// container shell command. Unlike <see cref="ContainerIdValidator"/>, names are
/// not length-capped and leading punctuation is rejected, which mirrors the
/// <c>^[a-zA-Z0-9][a-zA-Z0-9_.-]*$</c> shape Docker itself enforces for names.
/// </summary>
public static partial class ContainerNameValidator
{
    [GeneratedRegex(@"^[a-zA-Z0-9][a-zA-Z0-9_.-]*$", RegexOptions.Compiled)]
    private static partial Regex ValidNameRegex();

    public static bool IsValid(string? containerName) =>
        !string.IsNullOrEmpty(containerName) && ValidNameRegex().IsMatch(containerName);
}
