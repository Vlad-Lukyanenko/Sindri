namespace Sindri.Application.Features.Servers;

public sealed class CheckServerIdentityHandler(AppDbContext db, HostGuardService hostGuard, SshClientService ssh)
{
    public Task<DuplicateServer?> CheckAddressAsync(
        Guid ownerId, Guid? serverId, string normalizedHost, int port, CancellationToken ct) =>
        ServerIdentity.FindAddressDuplicateAsync(db, ownerId, serverId, normalizedHost, port, ct);

    public Task<DuplicateServer?> CheckMachineAsync(
        Guid ownerId, Guid? serverId, string machineId, CancellationToken ct) =>
        ServerIdentity.FindMachineDuplicateAsync(db, ownerId, serverId, machineId, ct);

    public async Task<DuplicateServer?> ProbeAsync(
        Server server, bool isAdmin, bool allowUnreachable, CancellationToken ct)
    {
        var machineId = allowUnreachable
            ? await hostGuard.TryReadAllowedMachineIdAsync(ssh, server, isAdmin, ct)
            : await hostGuard.ReadAllowedMachineIdAsync(ssh, server, isAdmin, ct);
        machineId ??= server.MachineId;
        if (machineId is null)
        {
            return null;
        }

        var duplicate = await CheckMachineAsync(server.OwnerUserId, server.Id, machineId, ct);
        if (duplicate is null)
        {
            server.MachineId = machineId;
        }
        return duplicate;
    }
}
