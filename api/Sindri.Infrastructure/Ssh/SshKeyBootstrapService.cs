using Renci.SshNet;
using Sindri.Infrastructure.Security;

namespace Sindri.Infrastructure.Ssh;

/// <summary>Thrown when the temporary password is rejected by the target SSH server.</summary>
public sealed class SshBootstrapAuthenticationException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>Thrown when the public key could not be installed on the target server.</summary>
public sealed class SshBootstrapInstallationException(string message)
    : Exception(message);

/// <summary>
/// Connects with a temporary password, applies the remote machine-id guard, and installs
/// a public key into <c>~/.ssh/authorized_keys</c> (idempotent). SSH.NET types stay fully
/// encapsulated here; the controller only sees the two narrow exception types.
/// </summary>
public sealed class SshKeyBootstrapService(HostGuardService hostGuard)
{
    public async Task<string?> InstallPublicKeyAsync(
        string host,
        int port,
        string username,
        string temporaryPassword,
        string publicKey,
        bool isAdmin,
        Func<string, CancellationToken, Task> checkMachineId,
        CancellationToken ct = default)
    {
        var pinnedIp = await hostGuard.ResolveAndValidateHostAsync(host, isAdmin, ct);
        var connectHost = pinnedIp?.ToString() ?? host;

        var passwordAuth = new PasswordAuthenticationMethod(username, temporaryPassword);
        var kbdAuth = new KeyboardInteractiveAuthenticationMethod(username);
        kbdAuth.AuthenticationPrompt += (_, e) =>
        {
            foreach (var prompt in e.Prompts)
            {
                prompt.Response = temporaryPassword;
            }
        };

        var info = new Renci.SshNet.ConnectionInfo(connectHost, port, username, passwordAuth, kbdAuth)
        {
            Timeout = TimeSpan.FromSeconds(15)
        };

        using var client = new SshClient(info);
        try
        {
            await client.ConnectAsync(ct);
        }
        catch (Renci.SshNet.Common.SshAuthenticationException ex)
        {
            throw new SshBootstrapAuthenticationException(
                "Authentication failed. Check the username and temporary password.",
                ex);
        }

        var machineId = await hostGuard.ReadAllowedMachineIdAsync(client, isAdmin, ct);
        if (machineId is not null)
        {
            await checkMachineId(machineId, ct);
        }

        var command =
            "umask 077 && mkdir -p ~/.ssh && chmod 700 ~/.ssh && touch ~/.ssh/authorized_keys && " +
            $"(grep -qxF '{publicKey}' ~/.ssh/authorized_keys || echo '{publicKey}' >> ~/.ssh/authorized_keys) && " +
            "chmod 600 ~/.ssh/authorized_keys";

        using var cmd = client.CreateCommand(command);
        await Task.Run(() => cmd.Execute(), ct).WaitAsync(ct);
        if ((cmd.ExitStatus ?? -1) != 0)
        {
            throw new SshBootstrapInstallationException("Failed to install the public key on the server.");
        }

        return machineId;
    }
}