using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;

namespace Sindri.Application.Features.Apps;

/// <summary>
/// In-process mutex keyed by application id that serializes deployments, updates,
/// config applies and rollbacks so only one mutating operation touches an app at a time.
/// </summary>
public sealed class AppDeploymentLock
{
    private readonly ConcurrentDictionary<Guid, byte> operations = new();

    public IDisposable? TryAcquire(Guid appId) =>
        operations.TryAdd(appId, 0) ? new Lease(operations, appId) : null;

    public Task<bool> HasActiveDeploymentAsync(AppDbContext db, Guid appId, CancellationToken ct) =>
        db.DeploymentRecords.AnyAsync(d => d.WebAppId == appId && d.ServerId != null
            && d.FinishedAt == null && (d.Status == "Queued" || d.Status == "InProgress"), ct);

    private sealed class Lease(ConcurrentDictionary<Guid, byte> operations, Guid appId) : IDisposable
    {
        public void Dispose() => operations.TryRemove(appId, out _);
    }
}