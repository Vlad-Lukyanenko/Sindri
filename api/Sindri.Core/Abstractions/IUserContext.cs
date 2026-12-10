namespace Sindri.Core.Abstractions;

/// <summary>
/// Ambient identity of the caller for the current scope. The transport layer
/// (Sindri.Api) implements this from the HTTP/SignalR request; the application
/// layer consumes it without taking a dependency on ASP.NET types.
/// </summary>
public interface IUserContext
{
    Guid? UserId { get; }
    string? Email { get; }
    string? IpAddress { get; }
}