namespace Sindri.Core.Models;

public record SshCommandResult(int ExitCode, string StdOut, string StdErr);

public record TerminalChunk(
    string Stream,
    string Text,
    DateTimeOffset Timestamp,
    bool IsCompleted = false,
    int? ExitCode = null,
    bool? DockerInstalled = null,
    bool? ServiceDeployed = null,
    bool? AppDeployed = null);