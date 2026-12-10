using DevOpsTools.Api.Features.Audit;
using DevOpsTools.Api.Features.Auth;
using DevOpsTools.Api.Features.Overview;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Features.Servers;

public partial class ServersController
{
    /// <summary>
    /// Connects with a temporary password, installs a public key, verifies key login and saves the server.
    /// The password lives only in this request's memory; it is never stored or logged.
    /// </summary>
    [HttpPost("bootstrap-ssh-key")]
    public async Task<ActionResult<BootstrapSshKeyResponse>> BootstrapSshKey(
        [FromBody] BootstrapSshKeyRequest request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var isAdmin = User.IsAdmin();
        var name = request.Name.Trim();
        var host = ServerIdentity.NormalizeHost(request.Host);
        var port = ServerIdentity.NormalizePort(request.Port);
        var username = string.IsNullOrWhiteSpace(request.Username) ? "root" : request.Username.Trim();
        var target = $"{username}@{host}:{port}";
        using var registration = await registrationLock.AcquireAsync(userId, ct);
        var duplicate = await serverIdentity.CheckAddressAsync(userId, null, host, port, ct);
        if (duplicate is not null)
        {
            return Conflict(duplicate);
        }

        try
        {
            await hostGuard.EnsureAllowedHostAsync(host, isAdmin, ct);
        }
        catch (HostGuardException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = ex.Message });
        }
        catch (HostResolutionException ex)
        {
            return BadRequest(new { error = ex.Message });
        }

        string privateKey;
        string? passphrase = null;
        SshKeyInfo keyInfo;
        try
        {
            if (string.IsNullOrWhiteSpace(request.PrivateKey))
            {
                var generated = SshKeyService.GenerateEd25519(name);
                privateKey = generated.PrivateKey;
                keyInfo = new SshKeyInfo(generated.KeyType, generated.Fingerprint, generated.PublicKey);
            }
            else
            {
                privateKey = request.PrivateKey.Trim() + "\n";
                passphrase = string.IsNullOrEmpty(request.Passphrase) ? null : request.Passphrase;
                keyInfo = SshKeyService.Inspect(privateKey, passphrase, "sindri-" + name);
            }
        }
        catch (Exception)
        {
            return BadRequest(new { error = "The provided private key could not be parsed." });
        }

        // Connect by password and check the machine before installing any key.
        string? machineId;
        try
        {
            machineId = await bootstrap.InstallPublicKeyAsync(
                host,
                port,
                username,
                request.TemporaryPassword,
                keyInfo.PublicKey,
                isAdmin,
                async (id, token) =>
                {
                    var existing = await serverIdentity.CheckMachineAsync(userId, null, id, token);
                    if (existing is not null)
                    {
                        throw new DuplicateServerException(existing);
                    }
                },
                ct);
        }
        catch (HostGuardException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = ex.Message });
        }
        catch (DuplicateServerException ex)
        {
            return Conflict(ex.Duplicate);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (SshBootstrapAuthenticationException ex)
        {
            await LogBootstrapFailureAsync(name, target);
            return BadRequest(new { error = ex.Message });
        }
        catch (SshBootstrapInstallationException)
        {
            await LogBootstrapFailureAsync(name, target);
            return BadRequest(new { error = "Failed to install the public key on the server." });
        }
        catch (Exception)
        {
            await LogBootstrapFailureAsync(name, target);
            return BadRequest(new { error = "Could not connect to the server over SSH. Check host and port." });
        }

        // Verify login with the new private key before persisting anything.
        var maxSortOrder = await db.Servers
            .Where(s => s.OwnerUserId == userId)
            .MaxAsync(s => (int?)s.SortOrder, ct);
        var server = new Server
        {
            Id = Guid.NewGuid(),
            OwnerUserId = userId,
            Name = name,
            Host = host,
            Port = port,
            MachineId = machineId,
            Username = username,
            EncryptedPrivateKey = secretProtector.Protect(privateKey),
            EncryptedPassphrase = secretProtector.ProtectOptional(passphrase),
            IsMonitoringEnabled = request.IsMonitoringEnabled,
            SortOrder = (maxSortOrder ?? -1) + 1,
            CreatedAt = DateTime.UtcNow
        };

        try
        {
            var check = await ssh.RunCommandAsync(server, "echo sindri-ok", ct);
            if (check.ExitCode != 0 || !check.StdOut.Contains("sindri-ok"))
            {
                throw new InvalidOperationException();
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            await LogBootstrapFailureAsync(name, target);
            return BadRequest(new
            {
                error = "The key was installed, but test login with it failed (the server may disallow public-key auth). The server was not saved."
            });
        }

        db.Servers.Add(server);
        await db.SaveChangesAsync(ct);
        registration.Dispose();
        OverviewController.InvalidateCache(cache, userId);

        await audit.LogAsync(new AuditEvent(
            AuditCategories.Server,
            AuditActions.SshKeyBootstrapped,
            AuditTargetTypes.Server,
            server.Id.ToString(),
            server.Name,
            $"{target}; {keyInfo.KeyType} {keyInfo.Fingerprint}"));

        if (server.IsMonitoringEnabled)
        {
            monitoringControl.WakeUp();
        }

        Response.Headers.CacheControl = "no-store";
        return new BootstrapSshKeyResponse(
            ServerDto.FromEntity(server, await panelSources.DescribeAsync(server, ct)),
            keyInfo.KeyType,
            keyInfo.Fingerprint,
            keyInfo.PublicKey,
            privateKey);
    }

    /// <summary>Key details for a server. The private key is returned (and audited) only with includePrivate=true.</summary>
    [HttpGet("{id:guid}/ssh-key")]
    public async Task<ActionResult<ServerSshKeyDto>> GetSshKey(
        Guid id,
        [FromQuery] bool includePrivate,
        CancellationToken ct)
    {
        var server = await FindOwnedServerAsync(id, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        string privateKey;
        SshKeyInfo info;
        try
        {
            privateKey = secretProtector.Unprotect(server.EncryptedPrivateKey);
            info = SshKeyService.Inspect(
                privateKey,
                secretProtector.UnprotectOptional(server.EncryptedPassphrase),
                "sindri-" + server.Name);
        }
        catch (Exception)
        {
            return BadRequest(new { error = "The stored SSH key could not be read." });
        }

        if (includePrivate)
        {
            await audit.LogAsync(new AuditEvent(
                AuditCategories.Server,
                AuditActions.SshPrivateKeyViewed,
                AuditTargetTypes.Server,
                server.Id.ToString(),
                server.Name,
                info.Fingerprint));
        }

        Response.Headers.CacheControl = "no-store";
        return new ServerSshKeyDto(info.KeyType, info.Fingerprint, info.PublicKey, includePrivate ? privateKey : null);
    }

    private Task LogBootstrapFailureAsync(string name, string target) =>
        audit.LogAsync(new AuditEvent(
            AuditCategories.Server,
            AuditActions.SshKeyBootstrapped,
            AuditTargetTypes.Server,
            null,
            name,
            target,
            AuditStatuses.Failed));
}
