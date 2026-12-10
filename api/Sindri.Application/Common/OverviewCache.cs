using Microsoft.Extensions.Caching.Memory;

namespace Sindri.Application.Common;

/// <summary>
/// Cache-key contract for the fleet overview snapshot. Kept in a single place so
/// background workers and handlers can invalidate the controller's cache without
/// reaching back into the HTTP/transport layer.
/// </summary>
public static class OverviewCache
{
    public static string GetKey(Guid userId) => $"fleet_overview_v1:{userId:N}";

    public static void Invalidate(IMemoryCache cache, Guid userId) =>
        cache.Remove(GetKey(userId));
}