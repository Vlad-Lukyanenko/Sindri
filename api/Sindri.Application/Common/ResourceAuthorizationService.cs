using Microsoft.EntityFrameworkCore;

namespace Sindri.Application.Common;

/// <summary>
/// Centralized tenant-ownership, role, and SSRF host-guard enforcement for handlers,
/// controllers, and hubs.
/// </summary>
public sealed class ResourceAuthorizationService(
    AppDbContext db,
    HostAccessGuard hostAccessGuard)
{
    public void RequireAdmin(ActorContext actor) => Access.RequireAdmin(actor);

    public async Task<Server> RequireOwnedServerAsync(
        ActorContext actor,
        Guid serverId,
        bool checkHost = false,
        bool checkRemoteMachine = false,
        CancellationToken ct = default)
    {
        var server = await db.Servers
            .FirstOrDefaultAsync(s => s.Id == serverId && s.OwnerUserId == actor.UserId, ct);
        if (server is null || !Access.Owns(server.OwnerUserId, actor.UserId))
        {
            throw new NotFoundException("Server not found.");
        }

        if (checkRemoteMachine)
        {
            await hostAccessGuard.EnsureServerAllowedAsync(server, actor.IsAdmin, ct);
        }
        else if (checkHost)
        {
            await hostAccessGuard.EnsureHostAllowedAsync(server, actor.IsAdmin, ct);
        }

        return server;
    }

    public async Task<WebApp> RequireOwnedAppAsync(
        ActorContext actor,
        Guid appId,
        Guid? serverId = null,
        bool checkHost = false,
        bool checkRemoteMachine = false,
        CancellationToken ct = default)
    {
        var app = await db.WebApps
            .Include(a => a.Server)
            .FirstOrDefaultAsync(
                a => a.Id == appId
                    && (!serverId.HasValue || a.ServerId == serverId.Value)
                    && a.Server.OwnerUserId == actor.UserId,
                ct);
        if (app is null || !Access.Owns(app.Server.OwnerUserId, actor.UserId))
        {
            throw new NotFoundException("Application not found.");
        }

        if (checkRemoteMachine)
        {
            await hostAccessGuard.EnsureServerAllowedAsync(app.Server, actor.IsAdmin, ct);
        }
        else if (checkHost)
        {
            await hostAccessGuard.EnsureHostAllowedAsync(app.Server, actor.IsAdmin, ct);
        }

        return app;
    }

    public async Task<BackupDestination> RequireOwnedDestinationAsync(
        ActorContext actor,
        Guid destinationId,
        CancellationToken ct = default)
    {
        var destination = await db.BackupDestinations
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == destinationId && d.OwnerUserId == actor.UserId, ct);
        if (destination is null || !Access.Owns(destination.OwnerUserId, actor.UserId))
        {
            throw new NotFoundException("Destination not found.");
        }

        return destination;
    }
}
