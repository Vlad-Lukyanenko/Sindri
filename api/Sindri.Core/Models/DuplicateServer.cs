namespace Sindri.Core.Models;

public sealed record DuplicateServer(Guid ExistingServerId, string ExistingServerName)
{
    public string Code => "DUPLICATE_SERVER";
    public string Message => $"This server is already added as \"{ExistingServerName}\".";
}

public sealed class DuplicateServerException(DuplicateServer duplicate) : Exception(duplicate.Message)
{
    public DuplicateServer Duplicate { get; } = duplicate;
}
