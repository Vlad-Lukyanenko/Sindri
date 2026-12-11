using Sindri.Core.Entities;

namespace Sindri.Core.Abstractions;

/// <summary>
/// Low-level SSH/Docker/UFW/Caddy host operations shared across application installation,
/// configuration apply, WireGuard/AdGuard reconciliation, and application removal.
/// </summary>
public interface IAppHostOperations
{
    string BuildAtomicRecreateCommand(string prefix, string containerName, string composePath);

    Task WriteCatalogEnvAsync(
        Server server,
        string templateId,
        string path,
        string content,
        CancellationToken ct = default);

    Task<string?> ReloadCaddyAsync(Server server, CancellationToken ct = default);

    /// <summary>
    /// Applies or removes UFW rules when UFW is active on the target server.
    /// Returns the list of formatted port/protocol rules that were applied (empty if UFW is inactive).
    /// </summary>
    Task<IReadOnlyList<string>> ApplyUfwRulesAsync(
        Server server,
        IReadOnlyList<(int HostPort, string Protocol)> ports,
        bool allow,
        CancellationToken ct = default);

    Task<bool> IsAdGuardConfiguredAsync(Server server, WebApp adGuardApp, CancellationToken ct = default);

    Task<bool> IsCaddyRunningAsync(Server server, CancellationToken ct = default);

    Task SeedForgejoAdminAsync(
        Server server,
        string name,
        string composePath,
        string envPath,
        string envContent,
        string email,
        CancellationToken ct = default);
}
