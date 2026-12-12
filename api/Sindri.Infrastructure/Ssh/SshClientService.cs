using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Renci.SshNet;
using Sindri.Core.Enums;
using Sindri.Infrastructure.Persistence;
using Sindri.Infrastructure.Security;

namespace Sindri.Infrastructure.Ssh;

public class SshClientService(
    SecretProtector secretProtector,
    HostGuardService hostGuard,
    IServiceScopeFactory scopeFactory) : ISshRunner, IDisposable
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);

    private readonly SshClientPool _pool = new();

    internal SshClient CreateClient(Server server, TimeSpan? connectTimeout = null, string? hostOverride = null)
    {
        var privateKeyText = secretProtector.Unprotect(server.EncryptedPrivateKey);
        var passphrase = secretProtector.UnprotectOptional(server.EncryptedPassphrase);
        return BuildClient(server, hostOverride ?? server.Host, connectTimeout, privateKeyText, passphrase);
    }

    private static SshClient BuildClient(
        Server server,
        string host,
        TimeSpan? connectTimeout,
        string privateKeyText,
        string? passphrase)
    {
        using var keyStream = new MemoryStream(Encoding.UTF8.GetBytes(privateKeyText));
        var keyFile = string.IsNullOrEmpty(passphrase)
            ? new PrivateKeyFile(keyStream)
            : new PrivateKeyFile(keyStream, passphrase);

        var authMethod = new PrivateKeyAuthenticationMethod(server.Username, keyFile);
        var connectionInfo = new Renci.SshNet.ConnectionInfo(host, server.Port, server.Username, authMethod)
        {
            Timeout = connectTimeout ?? ConnectTimeout
        };

        return new SshClient(connectionInfo);
    }

    /// <summary>
    /// Resolves and validates the target host (preserving the host guard), then leases a
    /// pooled connection for the resolved target. Reuses a healthy idle connection and
    /// transparently reconnects when a connection has dropped.
    /// </summary>
    private async Task<SshClientLease> AcquireClientAsync(
        Server server,
        TimeSpan? connectTimeout,
        CancellationToken ct)
    {
        var isAdmin = await ResolveIsAdminAsync(server, ct);
        var pinnedIp = await hostGuard.ResolveAndValidateHostAsync(server.Host, isAdmin, ct);
        var host = pinnedIp?.ToString() ?? server.Host;

        var privateKeyText = secretProtector.Unprotect(server.EncryptedPrivateKey);
        var passphrase = secretProtector.UnprotectOptional(server.EncryptedPassphrase);
        var key = new SshPoolKey(
            host,
            server.Port,
            server.Username,
            SshPoolKey.ComputeFingerprint(privateKeyText, passphrase));

        return await _pool.AcquireAsync(key, async connectCt =>
        {
            var client = BuildClient(server, host, connectTimeout, privateKeyText, passphrase);
            try
            {
                await client.ConnectAsync(connectCt);
            }
            catch
            {
                client.Dispose();
                throw;
            }

            return client;
        }, ct);
    }

    public void Dispose() => _pool.Dispose();

    private async Task<SshClient> CreatePinnedClientAsync(
        Server server,
        TimeSpan? connectTimeout,
        CancellationToken ct)
    {
        var isAdmin = await ResolveIsAdminAsync(server, ct);
        var pinnedIp = await hostGuard.ResolveAndValidateHostAsync(server.Host, isAdmin, ct);
        return CreateClient(server, connectTimeout, pinnedIp?.ToString());
    }

    private async Task<bool> ResolveIsAdminAsync(Server server, CancellationToken ct)
    {
        if (server.OwnerUser is not null)
        {
            return string.Equals(server.OwnerUser.Role, UserRoles.Admin, StringComparison.OrdinalIgnoreCase);
        }

        if (server.OwnerUserId == Guid.Empty)
        {
            return false;
        }

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var role = await db.Users
            .AsNoTracking()
            .Where(u => u.Id == server.OwnerUserId)
            .Select(u => u.Role)
            .FirstOrDefaultAsync(ct);
        return string.Equals(role, UserRoles.Admin, StringComparison.OrdinalIgnoreCase);
    }

    public async Task<SshCommandResult> RunCommandAsync(
        Server server,
        string command,
        CancellationToken cancellationToken = default,
        TimeSpan? connectTimeout = null)
    {
        using var lease = await AcquireClientAsync(server, connectTimeout, cancellationToken);
        var client = lease.Client;

        using var cmd = client.CreateCommand(command);
        using var cancelReg = cancellationToken.Register(() =>
        {
            try { cmd.CancelAsync(); } catch { /* ignore */ }
        });

        try
        {
            return await Task.Run(() =>
            {
                var stdOut = cmd.Execute();
                return new SshCommandResult(cmd.ExitStatus ?? -1, stdOut, cmd.Error);
            }, cancellationToken).WaitAsync(cancellationToken);
        }
        catch
        {
            // Cancellation/timeout: the connection may hold an in-flight cancelled channel.
            // Close it instead of returning a potentially-poisoned connection to the pool.
            lease.Close();
            throw;
        }
    }

    public async Task<string?> ReadFileAsync(
        Server server,
        string remotePath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(remotePath) || remotePath.Any(char.IsControl))
            throw new ArgumentException("Remote file path is invalid.", nameof(remotePath));

        var safePath = ShellQuote.Single(remotePath);
        const string missingMarker = "__SINDRI_FILE_MISSING__";
        var command = $"if [ -f {safePath} ]; then base64 -w 0 -- {safePath}; else printf '%s' '{missingMarker}'; fi";
        var result = await RunCommandAsync(server, command, cancellationToken);
        if (result.ExitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(result.StdErr)
                ? $"Failed to read remote file '{remotePath}' (exit {result.ExitCode})"
                : result.StdErr.Trim();
            throw new InvalidOperationException(err);
        }

        var output = result.StdOut.Trim();
        if (output == missingMarker)
            return null;

        try
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(output));
        }
        catch (FormatException ex)
        {
            throw new InvalidOperationException($"Failed to decode remote file '{remotePath}'.", ex);
        }
    }

    public async Task WriteFileAsync(
        Server server,
        string remotePath,
        string content,
        CancellationToken cancellationToken = default)
    {
        var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(content));
        var safePath = ShellQuote.Single(remotePath);
        var command = $"printf '%s' '{b64}' | base64 -d > {safePath}";
        var result = await RunCommandAsync(server, command, cancellationToken);
        if (result.ExitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(result.StdErr)
                ? $"Failed to write remote file '{remotePath}' (exit {result.ExitCode})"
                : result.StdErr.Trim();
            throw new InvalidOperationException(err);
        }
    }

    public async Task WritePrivateFileAsync(Server server, string remotePath, string content, CancellationToken ct)
    {
        var safePath = ShellQuote.Single(remotePath);
        var safeTmpPrefix = ShellQuote.Single($"{remotePath}.sindri.XXXXXXXX");
        var bytes = Encoding.UTF8.GetBytes(content);
        var command = $"""
            set -eu
            tmp=$(mktemp -- {safeTmpPrefix})
            trap 'rm -f -- "$tmp"' EXIT
            chmod 600 "$tmp"
            cat > "$tmp"
            [ "$(wc -c < "$tmp")" -eq {bytes.Length} ]
            mv -fT -- "$tmp" {safePath}
            """;

        using var client = await CreatePinnedClientAsync(server, null, ct);
        await client.ConnectAsync(ct);
        using var cmd = client.CreateCommand(command);
        var execution = cmd.ExecuteAsync(ct);
        using (var input = cmd.CreateInputStream())
        {
            await input.WriteAsync(bytes, ct);
        }

        await execution;
        if (cmd.ExitStatus != 0)
            throw new InvalidOperationException($"Failed to write remote file '{remotePath}': {cmd.Error.Trim()}");
    }

    public async IAsyncEnumerable<TerminalChunk> StreamCommandAsync(
        Server server,
        string command,
        Action<int>? onExitCode = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var client = await CreatePinnedClientAsync(server, null, cancellationToken);
        await client.ConnectAsync(cancellationToken);

        using var cmd = client.CreateCommand(command);
        var channel = Channel.CreateUnbounded<TerminalChunk>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });

        using var cancelReg = cancellationToken.Register(() =>
        {
            try { cmd.CancelAsync(); } catch { /* ignore */ }
            try { if (client.IsConnected) client.Disconnect(); } catch { /* ignore */ }
            channel.Writer.TryComplete();
        });

        var asyncResult = cmd.BeginExecute();

        var pumpTask = Task.Run(async () =>
        {
            try
            {
                var stdoutTask = PumpStreamAsync(cmd.OutputStream, "stdout", channel.Writer, cancellationToken);
                var stderrTask = PumpStreamAsync(cmd.ExtendedOutputStream, "stderr", channel.Writer, cancellationToken);

                await Task.WhenAll(stdoutTask, stderrTask);

                if (!cancellationToken.IsCancellationRequested)
                {
                    cmd.EndExecute(asyncResult);
                    onExitCode?.Invoke(cmd.ExitStatus ?? -1);
                }
            }
            catch (OperationCanceledException)
            {
                // Clean cancellation when client disconnects or closes modal
            }
            catch (ObjectDisposedException)
            {
                // Expected when socket/command is disposed on cancellation
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                channel.Writer.TryWrite(new TerminalChunk("stderr", $"SSH stream error: {ex.Message}", DateTimeOffset.UtcNow));
            }
            finally
            {
                channel.Writer.TryComplete();
            }
        }, CancellationToken.None);

        try
        {
            await foreach (var chunk in channel.Reader.ReadAllAsync(cancellationToken))
            {
                yield return chunk;
            }
        }
        finally
        {
            try { cmd.CancelAsync(); } catch { /* ignore */ }
            try { if (client.IsConnected) client.Disconnect(); } catch { /* ignore */ }
            try { await pumpTask; } catch { /* ignore */ }
        }
    }

    private static async Task PumpStreamAsync(
        Stream stream,
        string streamName,
        ChannelWriter<TerminalChunk> writer,
        CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);

        while (!cancellationToken.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(cancellationToken);
            if (line is null)
            {
                break;
            }

            await writer.WriteAsync(new TerminalChunk(streamName, line, DateTimeOffset.UtcNow), cancellationToken);
        }
    }
}
