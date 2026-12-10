using Sindri.Core.Entities;
using Sindri.Core.Models;

namespace Sindri.Core.Abstractions;

/// <summary>
/// BCL-only surface for running commands over SSH. Implementations (backed by e.g.
/// SSH.NET) may expose additional Renci-specific members, but consumers depending only
/// on the domain layer rely on this contract.
/// </summary>
public interface ISshRunner
{
    Task<SshCommandResult> RunCommandAsync(
        Server server,
        string command,
        CancellationToken cancellationToken = default,
        TimeSpan? connectTimeout = null);

    Task<string?> ReadFileAsync(
        Server server,
        string remotePath,
        CancellationToken cancellationToken = default);

    Task WriteFileAsync(
        Server server,
        string remotePath,
        string content,
        CancellationToken cancellationToken = default);

    Task WritePrivateFileAsync(
        Server server,
        string remotePath,
        string content,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<TerminalChunk> StreamCommandAsync(
        Server server,
        string command,
        Action<int>? onExitCode = null,
        CancellationToken cancellationToken = default);
}