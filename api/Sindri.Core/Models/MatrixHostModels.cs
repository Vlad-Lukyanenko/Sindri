using Sindri.Core.Entities;

namespace Sindri.Core.Models;

public sealed record MatrixContainerTarget(
    WebApp? App,
    string ContainerName,
    string ServerName);

public sealed record MatrixStateSnapshot(
    bool SearchAllUsers,
    bool DisableFederation,
    bool Msc4140Enabled);

public enum MatrixCaddyModeKind
{
    None,
    DockerCaddyfile,
    HostCaddyfile,
    DockerProxy
}

public sealed record MatrixCaddyMode(
    MatrixCaddyModeKind Kind,
    string? ContainerName,
    string? HostCaddyfilePath);

public sealed record MatrixUserRecord(
    string Name,
    bool Admin,
    bool Deactivated);

public sealed record MatrixCallsState(
    bool CallsEnabled,
    string CallsStatus);

public sealed record MatrixCaddyApplyResult(
    bool Success,
    string Summary,
    string? Error);

public sealed record MatrixRtcProvisionResult(
    bool Success,
    bool ReusedCredentials,
    string? Error);

public sealed record MatrixRegisterUserOutcome(
    bool Success,
    bool AlreadyExists,
    string? Error);
