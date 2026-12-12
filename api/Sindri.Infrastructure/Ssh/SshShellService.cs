using Renci.SshNet;
using Sindri.Infrastructure.Security;

namespace Sindri.Infrastructure.Ssh;

/// <summary>
/// Infrastructure-owned handle over an interactive SSH shell. Owns the SSH client, the
/// shell stream and its cancellation source, and exposes only BCL operations so the
/// SignalR hub never touches SSH.NET types directly.
/// </summary>
public sealed class SshShellSession : IDisposable
{
    private readonly SshClient _client;
    private readonly ShellStream _stream;
    private readonly CancellationTokenSource _cts;
    private readonly object _writeLock = new();
    private int _disposed;

    internal SshShellSession(SshClient client, ShellStream stream, CancellationTokenSource cts)
    {
        _client = client;
        _stream = stream;
        _cts = cts;
    }

    public CancellationToken Token => _cts.Token;
    public bool IsCancellationRequested => _cts.IsCancellationRequested;

    public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct) =>
        _stream.ReadAsync(buffer, ct);

    public void Write(string data)
    {
        lock (_writeLock)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            _stream.Write(data);
            _stream.Flush();
        }
    }

    public void Resize(uint cols, uint rows)
    {
        lock (_writeLock)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            _stream.ChangeWindowSize(cols, rows, 0, 0);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        try { _cts.Cancel(); } catch { /* ignore */ }
        try { _stream.Dispose(); } catch { /* ignore */ }
        try { if (_client.IsConnected) _client.Disconnect(); } catch { /* ignore */ }
        try { _client.Dispose(); } catch { /* ignore */ }
        try { _cts.Dispose(); } catch { /* ignore */ }
    }
}

/// <summary>
/// Opens interactive SSH shell sessions and applies the remote machine-id guard before
/// the shell is created (preserving the connect → guard → shell ordering of the hub).
/// </summary>
public sealed class SshShellService(
    SshClientService ssh,
    HostGuardService hostGuard)
{
    public async Task<SshShellSession> OpenAsync(
        Server server,
        bool isAdmin,
        uint columns,
        uint rows,
        CancellationToken ct)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pinnedIp = await hostGuard.ResolveAndValidateHostAsync(server.Host, isAdmin, cts.Token);
        var client = ssh.CreateClient(server, hostOverride: pinnedIp?.ToString());
        await client.ConnectAsync(cts.Token);

        try
        {
            await hostGuard.EnsureRemoteMachineAllowedAsync(client, isAdmin, cts.Token);

            var stream = client.CreateShellStream("xterm-256color", columns, rows, 0, 0, 4096);
            return new SshShellSession(client, stream, cts);
        }
        catch
        {
            cts.Dispose();
            try { if (client.IsConnected) client.Disconnect(); } catch { /* ignore */ }
            try { client.Dispose(); } catch { /* ignore */ }
            throw;
        }
    }
}