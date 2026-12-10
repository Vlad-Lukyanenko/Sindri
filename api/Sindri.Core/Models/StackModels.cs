namespace Sindri.Core.Models;

public record StackContainerStatusDto(
    string Role,
    string ContainerName,
    string State,
    string Status);

/// <summary>
/// Cached live-state summary for a single application ("Stack (X/Y)" plus per-container
/// detail), reconstructed from a web app's cached containers JSON.
/// </summary>
public record AppStackSummaryDto(
    int RunningContainers,
    int TotalContainers,
    IReadOnlyList<StackContainerStatusDto> Containers);