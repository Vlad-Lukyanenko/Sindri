using System.Collections.Concurrent;
using System.Text;
using DevOpsTools.Api.Features.Audit;
using DevOpsTools.Api.Features.Auth;
using DevOpsTools.Api.Features.Containers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Hubs;

[Authorize]
public class SshShellHub(
    AppDbContext db,
    SshShellService shell,
    HostGuardService hostGuard,
    IHubContext<SshShellHub> hubContext,
    IAuditService audit) : Hub
{
    private static readonly ConcurrentDictionary<string, SshShellSession> Sessions = new();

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

        SshShellSession? session = null;

        try
        {
            session = await shell.OpenAsync(server, isAdmin, safeCols, safeRows, Context.ConnectionAborted);

            if (containerName is not null)
            {
                var command = DockerCommandService.BuildContainerShellCommand(server, containerName);
                session.Write(command + "\n");
            }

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
            session?.Dispose();
            await Clients.Caller.SendAsync("ShellClosed", ex.Message);
        }
        catch (Exception ex)
        {
            session?.Dispose();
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

    private async Task ReadLoopAsync(string connectionId, SshShellSession session)
    {
        var buffer = new byte[4096];
        var charBuffer = new char[4096];
        var decoder = Encoding.UTF8.GetDecoder();
        var closeReason = "Session closed.";

        try
        {
            while (!session.IsCancellationRequested)
            {
                var bytesRead = await session.ReadAsync(buffer.AsMemory(0, buffer.Length), session.Token);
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
}
