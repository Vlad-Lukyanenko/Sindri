using System.Collections.Concurrent;
using System.Text;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Audit;
using DevOpsTools.Api.Features.Auth;
using DevOpsTools.Api.Features.Containers;
using DevOpsTools.Api.Infrastructure.Security;
using DevOpsTools.Api.Infrastructure.Ssh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Renci.SshNet;

namespace DevOpsTools.Api.Hubs;

[Authorize]
public class SshShellHub(
    AppDbContext db,
    SshClientService ssh,
    HostGuardService hostGuard,
    IHubContext<SshShellHub> hubContext,
    IAuditService audit) : Hub
{
    private static readonly ConcurrentDictionary<string, ShellSession> Sessions = new();

    public async Task StartShell(Guid serverId, uint cols, uint rows, string? containerName = null)
    {
        if (containerName is not null && !ContainerNameValidator.IsValid(containerName))
        {
            throw new HubException("Invalid container name.");
        }

        var userId = Context.User.GetRequiredUserId();
        var isAdmin = Context.User.IsAdmin();
        var connectionId = Context.ConnectionId;
        CleanupSession(connectionId);

        var server = await db.Servers.FirstOrDefaultAsync(
            s => s.Id == serverId && s.OwnerUserId == userId,
            Context.ConnectionAborted);
        if (server is null)
        {
            await Clients.Caller.SendAsync("ShellClosed", "Server not found.");
            return;
        }

        try
        {
            await hostGuard.EnsureAllowedHostAsync(server.Host, isAdmin, Context.ConnectionAborted);
        }
        catch (HostGuardException ex)
        {
            await Clients.Caller.SendAsync("ShellClosed", ex.Message);
            return;
        }
        catch (HostResolutionException ex)
        {
            await Clients.Caller.SendAsync("ShellClosed", ex.Message);
            return;
        }

        var safeCols = Math.Max(20u, cols);
        var safeRows = Math.Max(5u, rows);

        SshClient? client = null;
        ShellStream? stream = null;
        var cts = new CancellationTokenSource();

        try
        {
            client = ssh.CreateClient(server);
            await client.ConnectAsync(cts.Token);
            await hostGuard.EnsureRemoteMachineAllowedAsync(client, isAdmin, cts.Token);

            stream = client.CreateShellStream("xterm-256color", safeCols, safeRows, 0, 0, 4096);

            if (containerName is not null)
            {
                var command = DockerCommandService.BuildContainerShellCommand(server, containerName);
                stream.Write(command + "\n");
                stream.Flush();
            }

            var session = new ShellSession(client, stream, cts);

            if (!Sessions.TryAdd(connectionId, session))
            {
                session.Dispose();
                return;
            }

            if (containerName is not null)
            {
                await audit.LogAsync(new AuditEvent(
                    AuditCategories.App,
                    AuditActions.ContainerShell,
                    AuditTargetTypes.Container,
                    containerName,
                    containerName,
                    $"Server {server.Name} ({server.Host})"));
            }

            _ = Task.Run(() => ReadLoopAsync(connectionId, session), CancellationToken.None);
        }
        catch (HostGuardException ex)
        {
            cts.Dispose();
            try { stream?.Dispose(); } catch { /* ignore */ }
            try { if (client?.IsConnected == true) client.Disconnect(); } catch { /* ignore */ }
            try { client?.Dispose(); } catch { /* ignore */ }

            await Clients.Caller.SendAsync("ShellClosed", ex.Message);
        }
        catch (Exception ex)
        {
            cts.Dispose();
            try { stream?.Dispose(); } catch { /* ignore */ }
            try { if (client?.IsConnected == true) client.Disconnect(); } catch { /* ignore */ }
            try { client?.Dispose(); } catch { /* ignore */ }

            await Clients.Caller.SendAsync("ShellClosed", $"SSH connection failed: {ex.Message}");
        }
    }

    public Task SendInput(string data)
    {
        if (string.IsNullOrEmpty(data))
        {
            return Task.CompletedTask;
        }

        if (Sessions.TryGetValue(Context.ConnectionId, out var session))
        {
            try
            {
                session.Write(data);
            }
            catch
            {
                // Ignore write errors if stream is closing
            }
        }

        return Task.CompletedTask;
    }

    public Task ResizeShell(uint cols, uint rows)
    {
        if (Sessions.TryGetValue(Context.ConnectionId, out var session))
        {
            var safeCols = Math.Max(20u, cols);
            var safeRows = Math.Max(5u, rows);
            try
            {
                session.Resize(safeCols, safeRows);
            }
            catch
            {
                // Ignore resize errors if stream is closing
            }
        }

        return Task.CompletedTask;
    }

    public Task StopShell()
    {
        CleanupSession(Context.ConnectionId);
        return Task.CompletedTask;
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        CleanupSession(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }

    private async Task ReadLoopAsync(string connectionId, ShellSession session)
    {
        var buffer = new byte[4096];
        var charBuffer = new char[4096];
        var decoder = Encoding.UTF8.GetDecoder();
        var closeReason = "Session closed.";

        try
        {
            while (!session.Cts.IsCancellationRequested)
            {
                var bytesRead = await session.Stream.ReadAsync(buffer.AsMemory(0, buffer.Length), session.Cts.Token);
                if (bytesRead == 0)
                {
                    closeReason = "Remote shell exited.";
                    break;
                }

                var charCount = decoder.GetChars(buffer, 0, bytesRead, charBuffer, 0, flush: false);
                if (charCount > 0)
                {
                    var text = new string(charBuffer, 0, charCount);
                    await hubContext.Clients.Client(connectionId).SendAsync("ReceiveShellOutput", text);
                }
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (ObjectDisposedException)
        {
            return;
        }
        catch (Exception ex)
        {
            closeReason = $"Connection lost: {ex.Message}";
        }
        finally
        {
            var wasActive = Sessions.TryRemove(connectionId, out var removed) && ReferenceEquals(removed, session);
            session.Dispose();

            if (wasActive)
            {
                try
                {
                    await hubContext.Clients.Client(connectionId).SendAsync("ShellClosed", closeReason);
                }
                catch
                {
                    // Client already disconnected
                }
            }
        }
    }

    private static void CleanupSession(string connectionId)
    {
        if (Sessions.TryRemove(connectionId, out var session))
        {
            session.Dispose();
        }
    }

    private sealed class ShellSession(SshClient client, ShellStream stream, CancellationTokenSource cts) : IDisposable
    {
        private readonly object _writeLock = new();
        private int _disposed;

        public SshClient Client { get; } = client;
        public ShellStream Stream { get; } = stream;
        public CancellationTokenSource Cts { get; } = cts;

        public void Write(string data)
        {
            lock (_writeLock)
            {
                if (Volatile.Read(ref _disposed) != 0) return;
                Stream.Write(data);
                Stream.Flush();
            }
        }

        public void Resize(uint cols, uint rows)
        {
            lock (_writeLock)
            {
                if (Volatile.Read(ref _disposed) != 0) return;
                Stream.ChangeWindowSize(cols, rows, 0, 0);
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

            try { Cts.Cancel(); } catch { /* ignore */ }
            try { Stream.Dispose(); } catch { /* ignore */ }
            try { if (Client.IsConnected) Client.Disconnect(); } catch { /* ignore */ }
            try { Client.Dispose(); } catch { /* ignore */ }
            try { Cts.Dispose(); } catch { /* ignore */ }
        }
    }
}
