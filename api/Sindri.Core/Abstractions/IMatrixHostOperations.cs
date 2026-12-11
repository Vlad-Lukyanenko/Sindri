using Sindri.Core.Entities;
using Sindri.Core.Models;

namespace Sindri.Core.Abstractions;

/// <summary>
/// Low-level SSH, Docker, Python and Caddyfile operations for managing a Matrix (Synapse)
/// instance and its optional LiveKit / MatrixRTC voice &amp; video call stack.
/// </summary>
public interface IMatrixHostOperations
{
    Task<string?> ResolveRunningSynapseContainerAsync(
        Server server,
        string? preferredAppName,
        CancellationToken ct = default);

    Task<string?> ReadServerNameFromHomeserverAsync(
        Server server,
        string containerName,
        CancellationToken ct = default);

    Task<IReadOnlyList<MatrixUserRecord>> QueryUsersAsync(
        Server server,
        string containerName,
        CancellationToken ct = default);

    Task<MatrixStateSnapshot> ReadStateAsync(
        Server server,
        string containerName,
        CancellationToken ct = default);

    Task<MatrixCallsState> GetCallsStatusAsync(
        Server server,
        bool msc4140Enabled,
        CancellationToken ct = default);

    Task<(bool SearchAllUsers, bool DisableFederation)> UpdateHomeserverConfigAsync(
        Server server,
        string containerName,
        bool searchAllUsers,
        bool disableFederation,
        CancellationToken ct = default);

    Task RestartSynapseContainerAsync(
        Server server,
        string containerName,
        string fallbackErrorMessage,
        CancellationToken ct = default);

    Task<MatrixCaddyMode> DetectCaddyModeAsync(
        Server server,
        CancellationToken ct = default);

    Task<string> ResolveMatrixDockerNetworkAsync(
        Server server,
        string matrixContainerName,
        string? caddyContainerName,
        CancellationToken ct = default);

    Task<(bool Success, string? Error)> ConfigureSynapseCallsFlagsAsync(
        Server server,
        string containerName,
        bool enable,
        CancellationToken ct = default);

    Task<MatrixRtcProvisionResult> ProvisionMatrixRtcStackAsync(
        Server server,
        string matrixDomain,
        string dockerNetwork,
        MatrixCaddyMode caddyMode,
        CancellationToken ct = default);

    Task<bool> AllowMatrixRtcUfwPortsAsync(
        Server server,
        CancellationToken ct = default);

    Task<(bool Success, string? Error)> TearDownMatrixRtcStackAsync(
        Server server,
        CancellationToken ct = default);

    Task<MatrixCaddyApplyResult> ApplyMatrixRtcCaddyConfigAsync(
        Server server,
        MatrixCaddyMode caddyMode,
        MatrixContainerTarget target,
        string matrixDomain,
        bool enable,
        CancellationToken ct = default);

    Task<MatrixRegisterUserOutcome> RegisterUserAsync(
        Server server,
        string containerName,
        string username,
        string password,
        bool isAdmin,
        string matrixId,
        CancellationToken ct = default);
}
