namespace Sindri.Application.Common;

/// <summary>
/// Encapsulates the local-network / self-hosting protections from
/// <see cref="HostGuardService"/> so handlers and hubs apply the same checks
/// without reaching for <c>HttpContext</c> or duplicating the two-call sequence.
/// </summary>
public sealed class HostAccessGuard(HostGuardService hostGuard, SshClientService ssh)
{
    public Task EnsureHostAllowedAsync(Server server, bool isAdmin, CancellationToken ct = default) =>
        hostGuard.EnsureAllowedHostAsync(server.Host, isAdmin, ct);

    public async Task EnsureServerAllowedAsync(Server server, bool isAdmin, CancellationToken ct = default)
    {
        await hostGuard.EnsureAllowedHostAsync(server.Host, isAdmin, ct);
        await hostGuard.EnsureRemoteMachineAllowedAsync(ssh, server, isAdmin, ct);
    }

    public Task VerifyRemoteIfReachableAsync(Server server, bool isAdmin, CancellationToken ct = default) =>
        hostGuard.TryVerifyRemoteMachineIfReachableAsync(ssh, server, isAdmin, ct);
}