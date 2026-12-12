using Renci.SshNet;

namespace Sindri.Infrastructure.Ssh;

/// <summary>
/// Thread-safe pool of idle SSH connections keyed by connection identity. Commands
/// acquire an exclusive lease (one command per connection at a time), reuse an idle
/// connection instead of paying a TCP + SSH handshake for every small command, and
/// return the connection to the pool for the next caller. Connections that stay idle
/// past a short timeout are disposed (idle eviction), and connections whose socket is
/// no longer healthy are closed instead of being pooled.
/// </summary>
internal sealed class SshClientPool : IDisposable
{
    private static readonly TimeSpan IdleEvictionTimeout = TimeSpan.FromMinutes(2);
    private const int MaxIdlePerKey = 2;

    private readonly object _gate = new();
    private readonly Dictionary<SshPoolKey, List<PooledConnection>> _idle = new();

    public async Task<SshClientLease> AcquireAsync(
        SshPoolKey key,
        Func<CancellationToken, Task<SshClient>> connectFactory,
        CancellationToken ct)
    {
        var client = TakeIdle(key);
        if (client is null)
        {
            client = await connectFactory(ct).ConfigureAwait(false);
        }

        return new SshClientLease(this, key, client);
    }

    public void Return(SshPoolKey key, SshClient client)
    {
        List<SshClient>? toDispose = null;
        lock (_gate)
        {
            if (!client.IsConnected)
            {
                toDispose = [client];
            }
            else
            {
                if (!_idle.TryGetValue(key, out var list))
                {
                    list = [];
                    _idle[key] = list;
                }

                var now = DateTime.UtcNow;
                var expired = list
                    .Where(e => now - e.LastUsedUtc > IdleEvictionTimeout)
                    .Select(e => e.Client)
                    .ToList();
                list.RemoveAll(e => now - e.LastUsedUtc > IdleEvictionTimeout);
                toDispose = expired;

                if (list.Count < MaxIdlePerKey)
                {
                    list.Add(new PooledConnection(client, now));
                }
                else
                {
                    toDispose.Add(client);
                }
            }
        }

        foreach (var connection in toDispose!)
        {
            TryDispose(connection);
        }
    }

    public void Close(SshClient client) => TryDispose(client);

    public void Dispose()
    {
        List<SshClient> all;
        lock (_gate)
        {
            all = _idle.Values.SelectMany(list => list).Select(e => e.Client).ToList();
            _idle.Clear();
        }

        foreach (var connection in all)
        {
            TryDispose(connection);
        }
    }

    private SshClient? TakeIdle(SshPoolKey key)
    {
        SshClient? disconnected = null;
        lock (_gate)
        {
            if (!_idle.TryGetValue(key, out var list) || list.Count == 0)
            {
                return null;
            }

            while (list.Count > 0)
            {
                var entry = list[^1];
                list.RemoveAt(list.Count - 1);
                if (entry.Client.IsConnected)
                {
                    return entry.Client;
                }

                disconnected = entry.Client;
            }
        }

        TryDispose(disconnected);
        return null;
    }

    private static void TryDispose(SshClient? client)
    {
        try
        {
            client?.Dispose();
        }
        catch
        {
            // Ignore disposal errors for stale connections.
        }
    }

    private sealed record PooledConnection(SshClient Client, DateTime LastUsedUtc);
}

/// <summary>
/// Identity of a pooled connection: the resolved connection target (host, port, user)
/// plus a fingerprint of the SSH private key material, so a server whose address or
/// credentials change never reuses a connection established with the old identity.
/// </summary>
internal readonly record struct SshPoolKey(string Host, int Port, string Username, string KeyFingerprint)
{
    public static string ComputeFingerprint(string privateKeyText, string? passphrase)
    {
        var payload = privateKeyText + "\n" + (passphrase ?? string.Empty);
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(hash);
    }
}

/// <summary>
/// Exclusive lease over a pooled connection. Disposing returns the connection to the
/// pool; <see cref="Close"/> disposes it instead (used when a command was cancelled and
/// the connection may hold an in-flight, cancelled channel).
/// </summary>
internal sealed class SshClientLease : IDisposable
{
    private readonly SshClientPool _pool;
    private readonly SshPoolKey _key;
    private SshClient? _client;

    internal SshClientLease(SshClientPool pool, SshPoolKey key, SshClient client)
    {
        _pool = pool;
        _key = key;
        _client = client;
    }

    public SshClient Client => _client ?? throw new ObjectDisposedException(nameof(SshClientLease));

    public void Dispose()
    {
        var client = Interlocked.Exchange(ref _client, null);
        if (client is not null)
        {
            _pool.Return(_key, client);
        }
    }

    public void Close()
    {
        var client = Interlocked.Exchange(ref _client, null);
        if (client is not null)
        {
            _pool.Close(client);
        }
    }
}
