using System.Collections.Concurrent;

namespace Sindri.Application.Features.Servers;

// Serializes registration checks and writes for the same account, including blueprint imports.
public sealed class ServerRegistrationLock
{
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> locks = new();

    public async Task<IDisposable> AcquireAsync(Guid ownerId, CancellationToken ct)
    {
        var gate = locks.GetOrAdd(ownerId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        return new Lease(gate);
    }

    private sealed class Lease(SemaphoreSlim gate) : IDisposable
    {
        private SemaphoreSlim? current = gate;

        public void Dispose() => Interlocked.Exchange(ref current, null)?.Release();
    }
}
