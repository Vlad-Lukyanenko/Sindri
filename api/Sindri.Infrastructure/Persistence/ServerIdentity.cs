using Microsoft.EntityFrameworkCore;
using Sindri.Core.Entities;
using Sindri.Core.Models;

namespace Sindri.Infrastructure.Persistence;

public static class ServerIdentity
{
    public static string NormalizeHost(string host) => host.Trim().ToLowerInvariant();

    public static int NormalizePort(int port) => port > 0 ? port : 22;

    public static bool MatchesAddress(Server server, string normalizedHost, int port) =>
        server.Port == port && NormalizeHost(server.Host) == normalizedHost;

    public static async Task<DuplicateServer?> FindAddressDuplicateAsync(
        AppDbContext db, Guid ownerId, Guid? serverId, string host, int port, CancellationToken ct)
    {
        var candidates = await db.Servers.AsNoTracking()
            .Where(s => s.OwnerUserId == ownerId && s.Id != serverId && s.Port == port)
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.Id)
            .Select(s => new { s.Id, s.Name, s.Host })
            .ToListAsync(ct);
        var match = candidates.FirstOrDefault(s => NormalizeHost(s.Host) == host);
        return match is null ? null : new DuplicateServer(match.Id, match.Name);
    }

    public static Task<DuplicateServer?> FindMachineDuplicateAsync(
        AppDbContext db, Guid ownerId, Guid? serverId, string machineId, CancellationToken ct) =>
        db.Servers.AsNoTracking()
            .Where(s => s.OwnerUserId == ownerId && s.Id != serverId && s.MachineId == machineId)
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.Id)
            .Select(s => new DuplicateServer(s.Id, s.Name))
            .FirstOrDefaultAsync(ct);

    public static Task BackfillMachineIdAsync(AppDbContext db, Server server, string machineId, CancellationToken ct) =>
        db.Servers
            .Where(s => s.Id == server.Id && s.OwnerUserId == server.OwnerUserId
                && s.MachineId == null && s.Host == server.Host && s.Port == server.Port
                && !db.Servers.Any(other => other.OwnerUserId == s.OwnerUserId
                    && other.Id != s.Id && other.MachineId == machineId))
            .ExecuteUpdateAsync(setters => setters.SetProperty(s => s.MachineId, machineId), ct);
}
