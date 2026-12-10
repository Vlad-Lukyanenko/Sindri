using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Apps;
using DevOpsTools.Api.Features.Auth;
using DevOpsTools.Api.Features.Containers;
using DevOpsTools.Api.Features.Services;
using DevOpsTools.Api.Infrastructure.Security;
using DevOpsTools.Api.Infrastructure.Ssh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Hubs;

[Authorize]
public class TerminalHub(
    AppDbContext db,
    SecretProtector secretProtector,
    SshClientService ssh,
    HostGuardService hostGuard,
    DockerCommandService docker,
    AppDeploymentLock deploymentLock,
    AppStatusService appStatus) : Hub
{
    private Task<Server?> FindOwnedServerAsync(Guid serverId, CancellationToken ct)
    {
        var userId = Context.User.GetRequiredUserId();
        return db.Servers.FirstOrDefaultAsync(s => s.Id == serverId && s.OwnerUserId == userId, ct);
    }

    private async Task<string?> CheckHostGuardErrorAsync(Server server, CancellationToken ct)
    {
        var isAdmin = Context.User.IsAdmin();
        if (isAdmin)
        {
            return null;
        }

        try
        {
            await hostGuard.EnsureAllowedHostAsync(server.Host, isAdmin, ct);
            await hostGuard.EnsureRemoteMachineAllowedAsync(ssh, server, isAdmin, ct);
            return null;
        }
        catch (HostGuardException ex)
        {
            return ex.Message;
        }
        catch (HostResolutionException ex)
        {
            return ex.Message;
        }
    }

    public async IAsyncEnumerable<TerminalChunk> StreamDockerInstall(
        Guid serverId,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var server = await FindOwnedServerAsync(serverId, cancellationToken);
        if (server is null)
        {
            yield return new TerminalChunk("stderr", "Server not found.", DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1);
            yield break;
        }

        if (await CheckHostGuardErrorAsync(server, cancellationToken) is { } guardErr)
        {
            yield return new TerminalChunk("stderr", guardErr, DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1);
            yield break;
        }

        yield return new TerminalChunk(
            "system",
            $"Connecting to {server.Name} ({server.Username}@{server.Host}:{server.Port}) to install Docker...",
            DateTimeOffset.UtcNow);

        SshCommandResult? preCheckResult = null;
        string? preCheckError = null;
        try
        {
            preCheckResult = await ssh.RunCommandAsync(
                server,
                "command -v docker >/dev/null 2>&1 && docker --version",
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            yield break;
        }
        catch (Exception ex)
        {
            preCheckError = ex.Message;
        }

        if (preCheckError is not null)
        {
            yield return new TerminalChunk(
                "stderr",
                $"SSH connection failed: {preCheckError}",
                DateTimeOffset.UtcNow,
                IsCompleted: true,
                ExitCode: -1,
                DockerInstalled: server.DockerInstalled);
            yield break;
        }

        if (preCheckResult is not null && preCheckResult.ExitCode == 0)
        {
            var version = preCheckResult.StdOut.Trim();
            server.DockerInstalled = true;
            await db.SaveChangesAsync(cancellationToken);

            yield return new TerminalChunk(
                "system",
                $"Docker is already installed ({version}). Skipping installation and updating server status.",
                DateTimeOffset.UtcNow,
                IsCompleted: true,
                ExitCode: 0,
                DockerInstalled: true);
            yield break;
        }

        var command = DockerCommandService.BuildInstallDockerCommand(server);
        var exitCode = -1;
        string? errorMessage = null;

        await using var enumerator = ssh
            .StreamCommandAsync(server, command, code => exitCode = code, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        while (true)
        {
            bool hasNext;
            try
            {
                hasNext = await enumerator.MoveNextAsync();
            }
            catch (OperationCanceledException)
            {
                yield break;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                break;
            }

            if (!hasNext)
            {
                break;
            }

            yield return enumerator.Current;
        }

        if (errorMessage is not null)
        {
            yield return new TerminalChunk(
                "stderr",
                $"Installation failed: {errorMessage}",
                DateTimeOffset.UtcNow,
                IsCompleted: true,
                ExitCode: -1,
                DockerInstalled: server.DockerInstalled);
            yield break;
        }

        if (exitCode == 0)
        {
            var verifyCmd = $"{DockerCommandService.DockerPrefix(server)}docker --version";
            var verifyResult = await ssh.RunCommandAsync(server, verifyCmd, cancellationToken);
            if (verifyResult.ExitCode == 0)
            {
                server.DockerInstalled = true;
                await db.SaveChangesAsync(cancellationToken);

                yield return new TerminalChunk(
                    "system",
                    $"Docker installed successfully: {verifyResult.StdOut.Trim()}",
                    DateTimeOffset.UtcNow,
                    IsCompleted: true,
                    ExitCode: 0,
                    DockerInstalled: true);
                yield break;
            }
        }

        yield return new TerminalChunk(
            "system",
            $"Docker installation exited with code {exitCode}.",
            DateTimeOffset.UtcNow,
            IsCompleted: true,
            ExitCode: exitCode,
            DockerInstalled: server.DockerInstalled);
    }

    public async IAsyncEnumerable<TerminalChunk> StreamDockerUninstall(
        Guid serverId,
        bool wipeData = true,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var server = await FindOwnedServerAsync(serverId, cancellationToken);
        if (server is null)
        {
            yield return new TerminalChunk("stderr", "Server not found.", DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1);
            yield break;
        }

        if (await CheckHostGuardErrorAsync(server, cancellationToken) is { } guardErr)
        {
            yield return new TerminalChunk("stderr", guardErr, DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1);
            yield break;
        }

        if (await docker.HasProtectedContainersAsync(server, cancellationToken))
        {
            yield return new TerminalChunk(
                "stderr",
                "Cannot uninstall Docker on a server running a protected core container (sindri.protected=true / sindrilab-panel).",
                DateTimeOffset.UtcNow,
                IsCompleted: true,
                ExitCode: -1,
                DockerInstalled: server.DockerInstalled);
            yield break;
        }

        yield return new TerminalChunk(
            "system",
            $"Connecting to {server.Name} ({server.Username}@{server.Host}:{server.Port}) to uninstall Docker{(wipeData ? " and wipe /opt/devopstools" : "")}...",
            DateTimeOffset.UtcNow);

        var command = DockerCommandService.BuildUninstallDockerCommand(server, wipeData);
        var exitCode = -1;
        string? errorMessage = null;

        await using var enumerator = ssh
            .StreamCommandAsync(server, command, code => exitCode = code, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        while (true)
        {
            bool hasNext;
            try
            {
                hasNext = await enumerator.MoveNextAsync();
            }
            catch (OperationCanceledException)
            {
                yield break;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                break;
            }

            if (!hasNext)
            {
                break;
            }

            yield return enumerator.Current;
        }

        if (errorMessage is not null)
        {
            yield return new TerminalChunk(
                "stderr",
                $"Uninstall failed: {errorMessage}",
                DateTimeOffset.UtcNow,
                IsCompleted: true,
                ExitCode: -1,
                DockerInstalled: server.DockerInstalled);
            yield break;
        }

        if (exitCode == 0)
        {
            var apps = await db.WebApps
                .Where(a => a.ServerId == server.Id)
                .ToListAsync(cancellationToken);

            var appIds = apps.Select(a => a.Id).ToList();
            var deployments = await db.DeploymentRecords
                .Where(d => d.ServerId == server.Id || (d.WebAppId.HasValue && appIds.Contains(d.WebAppId.Value)))
                .ToListAsync(cancellationToken);
            if (deployments.Count > 0)
            {
                db.DeploymentRecords.RemoveRange(deployments);
            }

            if (apps.Count > 0)
            {
                db.WebApps.RemoveRange(apps);
            }

            var services = await db.DeployedServices
                .Where(s => s.ServerId == server.Id)
                .ToListAsync(cancellationToken);
            if (services.Count > 0)
            {
                db.DeployedServices.RemoveRange(services);
            }

            server.DockerInstalled = false;
            server.CaddyEnabled = false;
            await db.SaveChangesAsync(cancellationToken);

            yield return new TerminalChunk(
                "system",
                "Docker uninstalled successfully. Server applications, deployments, and managed services were cleared from SindriLab.",
                DateTimeOffset.UtcNow,
                IsCompleted: true,
                ExitCode: 0,
                DockerInstalled: false);
            yield break;
        }

        yield return new TerminalChunk(
            "system",
            $"Docker uninstall exited with code {exitCode}.",
            DateTimeOffset.UtcNow,
            IsCompleted: true,
            ExitCode: exitCode,
            DockerInstalled: server.DockerInstalled);
    }

    public async IAsyncEnumerable<TerminalChunk> StreamContainerLogs(
        Guid serverId,
        string containerId,
        int tail = 100,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (!ContainerIdValidator.IsValid(containerId))
        {
            yield return new TerminalChunk("stderr", "Invalid container ID.", DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1);
            yield break;
        }

        var server = await FindOwnedServerAsync(serverId, cancellationToken);
        if (server is null)
        {
            yield return new TerminalChunk("stderr", "Server not found.", DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1);
            yield break;
        }

        if (await CheckHostGuardErrorAsync(server, cancellationToken) is { } guardErr)
        {
            yield return new TerminalChunk("stderr", guardErr, DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1);
            yield break;
        }

        yield return new TerminalChunk(
            "system",
            $"Streaming logs for {containerId} (tail {Math.Clamp(tail, 1, 5000)})...",
            DateTimeOffset.UtcNow);

        var command = DockerCommandService.BuildContainerLogsCommand(server, containerId, tail);
        var exitCode = 0;
        string? errorMessage = null;

        await using var enumerator = ssh
            .StreamCommandAsync(server, command, code => exitCode = code, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        while (true)
        {
            bool hasNext;
            try
            {
                hasNext = await enumerator.MoveNextAsync();
            }
            catch (OperationCanceledException)
            {
                yield break;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                break;
            }

            if (!hasNext)
            {
                break;
            }

            yield return enumerator.Current;
        }

        if (errorMessage is not null)
        {
            yield return new TerminalChunk("stderr", $"Log stream error: {errorMessage}", DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1);
            yield break;
        }

        yield return new TerminalChunk(
            "system",
            $"Log stream ended (exit code {exitCode}).",
            DateTimeOffset.UtcNow,
            IsCompleted: true,
            ExitCode: exitCode);
    }

    public async IAsyncEnumerable<TerminalChunk> StreamAppStackLogs(
        Guid serverId,
        Guid appId,
        int tail = 300,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var userId = Context.User.GetRequiredUserId();
        var server = await db.Servers.FirstOrDefaultAsync(
            s => s.Id == serverId && s.OwnerUserId == userId, cancellationToken);
        if (server is null)
        {
            yield return new TerminalChunk("stderr", "Server not found.", DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1);
            yield break;
        }

        if (await CheckHostGuardErrorAsync(server, cancellationToken) is { } guardErr)
        {
            yield return new TerminalChunk("stderr", guardErr, DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1);
            yield break;
        }

        var app = await db.WebApps.FirstOrDefaultAsync(
            a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId,
            cancellationToken);
        if (app is null)
        {
            yield return new TerminalChunk("stderr", "Application not found.", DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1);
            yield break;
        }

        var command = DockerCommandService.BuildAppStackLogsCommand(server, app, tail);

        yield return new TerminalChunk(
            "system",
            $"Streaming aggregated logs for '{app.Name}' Compose stack (tail {Math.Clamp(tail, 1, 5000)})...",
            DateTimeOffset.UtcNow);

        var exitCode = 0;
        string? errorMessage = null;

        await using var enumerator = ssh
            .StreamCommandAsync(server, command, code => exitCode = code, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        while (true)
        {
            bool hasNext;
            try
            {
                hasNext = await enumerator.MoveNextAsync();
            }
            catch (OperationCanceledException)
            {
                yield break;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                break;
            }

            if (!hasNext)
            {
                break;
            }

            yield return enumerator.Current;
        }

        if (errorMessage is not null)
        {
            yield return new TerminalChunk("stderr", $"Log stream error: {errorMessage}", DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1);
            yield break;
        }

        yield return new TerminalChunk(
            "system",
            $"Stack log stream ended (exit code {exitCode}).",
            DateTimeOffset.UtcNow,
            IsCompleted: true,
            ExitCode: exitCode);
    }

    public async IAsyncEnumerable<TerminalChunk> StreamDeployService(
        Guid serverId,
        string serviceType,
        string instanceName,
        Dictionary<string, string> parameters,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var normalizedInstance = instanceName?.Trim() ?? string.Empty;
        if (!InstanceNameValidator.IsValid(normalizedInstance))
        {
            yield return new TerminalChunk(
                "stderr",
                "Invalid instance name. Use only lowercase letters, digits, and hyphens (^[a-z0-9-]+$).",
                DateTimeOffset.UtcNow,
                IsCompleted: true,
                ExitCode: -1);
            yield break;
        }

        var server = await FindOwnedServerAsync(serverId, cancellationToken);
        if (server is null)
        {
            yield return new TerminalChunk("stderr", "Server not found.", DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1);
            yield break;
        }

        if (await CheckHostGuardErrorAsync(server, cancellationToken) is { } guardErr)
        {
            yield return new TerminalChunk("stderr", guardErr, DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1);
            yield break;
        }

        var duplicate = await db.DeployedServices
            .AnyAsync(s => s.ServerId == serverId && s.InstanceName == normalizedInstance, cancellationToken);
        if (duplicate)
        {
            yield return new TerminalChunk(
                "stderr",
                $"A service named '{normalizedInstance}' is already deployed on '{server.Name}'.",
                DateTimeOffset.UtcNow,
                IsCompleted: true,
                ExitCode: -1);
            yield break;
        }

        var serviceId = Guid.NewGuid();
        var prefix = DockerCommandService.DockerPrefix(server);
        string? seqHash = null;

        if (string.Equals(serviceType, "seq", StringComparison.OrdinalIgnoreCase)
            && parameters.TryGetValue("AdminPassword", out var rawSeqPass)
            && !string.IsNullOrWhiteSpace(rawSeqPass))
        {
            yield return new TerminalChunk("system", "Generating Seq admin password hash...", DateTimeOffset.UtcNow);
            string? hashError = null;
            try
            {
                var passB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(rawSeqPass.Trim()));
                var hashCmd = $"printf '%s' '{passB64}' | base64 -d | {prefix}docker run --rm -i datalust/seq:latest config hash";
                var hashResult = await ssh.RunCommandAsync(server, hashCmd, cancellationToken);
                if (hashResult.ExitCode == 0 && !string.IsNullOrWhiteSpace(hashResult.StdOut))
                {
                    seqHash = hashResult.StdOut.Trim();
                }
                else
                {
                    hashError = string.IsNullOrWhiteSpace(hashResult.StdErr)
                        ? $"seq config hash failed (exit {hashResult.ExitCode})"
                        : hashResult.StdErr.Trim();
                }
            }
            catch (Exception ex)
            {
                hashError = ex.Message;
            }

            if (hashError is not null)
            {
                yield return new TerminalChunk("stderr", $"Warning: {hashError}. Continuing without password hash.", DateTimeOffset.UtcNow);
            }
        }

        GeneratedServiceDeployment deployment;
        string? genError = null;
        try
        {
            deployment = ServiceCatalog.Generate(serviceId, serviceType, normalizedInstance, server.Host, parameters, seqHash);
        }
        catch (Exception ex)
        {
            deployment = null!;
            genError = ex.Message;
        }

        if (genError is not null)
        {
            yield return new TerminalChunk("stderr", genError, DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1);
            yield break;
        }

        var installPath = $"/opt/devopstools/services/{normalizedInstance}";
        var composePath = $"{installPath}/docker-compose.yml";

        yield return new TerminalChunk(
            "system",
            $"Preparing {installPath} on {server.Name} ({server.Host})...",
            DateTimeOffset.UtcNow);

        string? prepError = null;
        try
        {
            var netResult = await ssh.RunCommandAsync(server, AppComposeGenerator.BuildEnsureNetworkCommand(prefix), cancellationToken);
            if (netResult.ExitCode != 0)
            {
                prepError = string.IsNullOrWhiteSpace(netResult.StdErr)
                    ? $"Failed to ensure Docker network '{AppComposeGenerator.SharedNetworkName}' (exit {netResult.ExitCode})"
                    : netResult.StdErr.Trim();
            }
            else
            {
                var isRoot = string.Equals(server.Username, "root", StringComparison.Ordinal);
                var safeUser = server.Username.Replace("'", "'\\''");
                var dataPath = $"{installPath}/data";
                var isMsSql = string.Equals(serviceType, "mssql", StringComparison.OrdinalIgnoreCase);

                var mkdirCmd = isRoot
                    ? $"mkdir -p '{installPath}'"
                    : $"sudo -n mkdir -p '{installPath}' && sudo -n chown -R '{safeUser}':'{safeUser}' '{installPath}'";

                if (isMsSql)
                {
                    mkdirCmd += isRoot
                        ? $" && mkdir -p '{dataPath}' && chown -R 10001:0 '{dataPath}'"
                        : $" && sudo -n mkdir -p '{dataPath}' && sudo -n chown -R 10001:0 '{dataPath}'";
                }
                else if (string.Equals(serviceType, "mysql", StringComparison.OrdinalIgnoreCase)
                         || string.Equals(serviceType, "mongodb", StringComparison.OrdinalIgnoreCase))
                {
                    mkdirCmd += isRoot
                        ? $" && mkdir -p '{dataPath}'"
                        : $" && sudo -n mkdir -p '{dataPath}'";
                }

                var mkdirResult = await ssh.RunCommandAsync(server, mkdirCmd, cancellationToken);
                if (mkdirResult.ExitCode != 0)
                {
                    prepError = string.IsNullOrWhiteSpace(mkdirResult.StdErr)
                        ? $"Failed to create directory {installPath} (exit {mkdirResult.ExitCode})"
                        : mkdirResult.StdErr.Trim();
                }
                else
                {
                    await ssh.WriteFileAsync(server, composePath, deployment.ComposeYaml, cancellationToken);
                }
            }
        }
        catch (Exception ex)
        {
            prepError = ex.Message;
        }

        if (prepError is not null)
        {
            yield return new TerminalChunk("stderr", $"Preparation failed: {prepError}", DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1);
            yield break;
        }

        yield return new TerminalChunk(
            "system",
            $"Wrote {composePath}. Running docker compose up -d...",
            DateTimeOffset.UtcNow);

        var composeCmd = $"{prefix}docker compose --progress plain -f '{composePath}' up -d";
        var exitCode = -1;
        string? streamError = null;

        await using var enumerator = ssh
            .StreamCommandAsync(server, composeCmd, code => exitCode = code, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        while (true)
        {
            bool hasNext;
            try
            {
                hasNext = await enumerator.MoveNextAsync();
            }
            catch (OperationCanceledException)
            {
                yield break;
            }
            catch (Exception ex)
            {
                streamError = ex.Message;
                break;
            }

            if (!hasNext)
            {
                break;
            }

            yield return enumerator.Current;
        }

        if (streamError is not null)
        {
            yield return new TerminalChunk("stderr", $"Deployment failed: {streamError}", DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1);
            yield break;
        }

        if (exitCode == 0)
        {
            var connJson = JsonSerializer.Serialize(deployment.ConnectionInfo);
            var entity = new DeployedService
            {
                Id = serviceId,
                ServerId = server.Id,
                ServiceType = deployment.ConnectionInfo.ServiceType,
                InstanceName = normalizedInstance,
                InstallPath = installPath,
                EncryptedConnectionInfo = secretProtector.Protect(connJson),
                CreatedAt = DateTime.UtcNow
            };

            db.DeployedServices.Add(entity);
            await db.SaveChangesAsync(cancellationToken);

            yield return new TerminalChunk(
                "system",
                $"Service '{normalizedInstance}' ({deployment.ConnectionInfo.ServiceName}) deployed successfully.",
                DateTimeOffset.UtcNow,
                IsCompleted: true,
                ExitCode: 0,
                ServiceDeployed: true);
            yield break;
        }

        yield return new TerminalChunk(
            "stderr",
            $"docker compose up -d exited with code {exitCode}.",
            DateTimeOffset.UtcNow,
            IsCompleted: true,
            ExitCode: exitCode,
            ServiceDeployed: false);
    }

    public async IAsyncEnumerable<TerminalChunk> StreamRollbackApp(
        Guid serverId,
        Guid appId,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var userId = Context.User.GetRequiredUserId();
        var ownsApp = await db.WebApps.AnyAsync(
            a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId,
            cancellationToken);
        if (!ownsApp)
        {
            yield return new TerminalChunk("stderr", "Application not found.", DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1, AppDeployed: false);
            yield break;
        }

        using var operation = deploymentLock.TryAcquire(appId);
        if (operation is null)
        {
            yield return new TerminalChunk("stderr", "Another operation is in progress for this application.",
                DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1, AppDeployed: false);
            yield break;
        }

        var app = await db.WebApps
            .Include(a => a.Server)
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId, cancellationToken);

        if (app is null)
        {
            yield return new TerminalChunk("stderr", "Application not found.", DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1, AppDeployed: false);
            yield break;
        }

        if (await CheckHostGuardErrorAsync(app.Server, cancellationToken) is { } guardErr)
        {
            yield return new TerminalChunk("stderr", guardErr, DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1, AppDeployed: false);
            yield break;
        }

        if (await deploymentLock.HasActiveDeploymentAsync(db, appId, cancellationToken))
        {
            yield return new TerminalChunk("stderr", "A deployment is already in progress for this application.",
                DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1, AppDeployed: false);
            yield break;
        }

        var server = app.Server;
        var prefix = DockerCommandService.DockerPrefix(server);
        var imageName = AppComposeGenerator.GetAppImageName(app.Name);
        var appPath = $"/opt/devopstools/apps/{app.Name}";
        var envPath = $"{appPath}/.env";
        var composePath = $"{appPath}/docker-compose.devopstools.yml";

        // Verify :previous image exists on VM before starting rollback
        SshCommandResult? inspectResult = null;
        string? inspectErr = null;
        try
        {
            inspectResult = await ssh.RunCommandAsync(
                server,
                $"{prefix}docker image inspect '{imageName}:previous' >/dev/null 2>&1",
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            yield break;
        }
        catch (Exception ex)
        {
            inspectErr = ex.Message;
        }

        if (inspectErr is not null)
        {
            yield return new TerminalChunk("stderr", $"SSH error: {inspectErr}", DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1, AppDeployed: false);
            yield break;
        }

        if (inspectResult is null || inspectResult.ExitCode != 0)
        {
            yield return new TerminalChunk(
                "stderr",
                "No previous release image found on server",
                DateTimeOffset.UtcNow,
                IsCompleted: true,
                ExitCode: -1,
                AppDeployed: false);
            yield break;
        }

        var targetCommit = app.PreviousCommitHash;
        var rollbackMessage = string.IsNullOrEmpty(targetCommit)
            ? "Rollback to previous release"
            : $"Rollback to {targetCommit}";

        var deployment = new DeploymentRecord
        {
            Id = Guid.NewGuid(),
            WebAppId = app.Id,
            Status = "InProgress",
            CommitHash = targetCommit,
            CommitMessage = rollbackMessage,
            Branch = app.Branch,
            Logs = string.Empty,
            StartedAt = DateTime.UtcNow
        };
        db.DeploymentRecords.Add(deployment);
        app.LastDeployStatus = "Building";
        await db.SaveChangesAsync(cancellationToken);

        var logBuffer = new StringBuilder();

        TerminalChunk Emit(
            string stream,
            string text,
            bool isCompleted = false,
            int? exitCode = null,
            bool? appDeployed = null)
        {
            if (logBuffer.Length > 0)
            {
                logBuffer.Append('\n');
            }
            logBuffer.Append(text);
            return new TerminalChunk(stream, text, DateTimeOffset.UtcNow, isCompleted, exitCode, AppDeployed: appDeployed);
        }

        TerminalChunk BufferChunk(TerminalChunk chunk)
        {
            if (logBuffer.Length > 0)
            {
                logBuffer.Append('\n');
            }
            logBuffer.Append(chunk.Text);
            return chunk;
        }

        async Task FinalizeRollbackAsync(string status)
        {
            deployment.Status = status;
            deployment.FinishedAt = DateTime.UtcNow;
            deployment.Logs = logBuffer.ToString();

            if (status == "Success")
            {
                app.LastDeployStatus = "Running";
                app.LastDeployedAt = deployment.FinishedAt;
                app.CurrentCommitHash = targetCommit;
                app.PreviousCommitHash = null;
            }
            else
            {
                app.LastDeployStatus = "Failed";
            }

            await db.SaveChangesAsync(CancellationToken.None);

            var oldRecords = await db.DeploymentRecords
                .Where(d => d.WebAppId == app.Id)
                .OrderByDescending(d => d.StartedAt)
                .Skip(20)
                .ToListAsync(CancellationToken.None);

            if (oldRecords.Count > 0)
            {
                db.DeploymentRecords.RemoveRange(oldRecords);
                await db.SaveChangesAsync(CancellationToken.None);
            }

            try
            {
                await appStatus.RefreshServerAsync(app.Server, CancellationToken.None);
            }
            catch
            {
                // A failed cache refresh must not change the rollback outcome.
            }
        }

        yield return Emit("system", $"Starting instant rollback of '{app.Name}' ({rollbackMessage}) on {server.Name}...");

        // 1. Retag :previous -> :latest and ensure compose/.env are present
        string? prepError = null;
        try
        {
            var tagResult = await ssh.RunCommandAsync(
                server,
                $"{prefix}docker tag '{imageName}:previous' '{imageName}:latest'",
                cancellationToken);
            if (tagResult.ExitCode != 0)
            {
                prepError = string.IsNullOrWhiteSpace(tagResult.StdErr)
                    ? $"Failed to tag {imageName}:previous as :latest (exit {tagResult.ExitCode})."
                    : tagResult.StdErr.Trim();
            }
            else
            {
                var envVars = secretProtector.UnprotectOptional(app.EncryptedEnvVars) ?? string.Empty;
                await ssh.WriteFileAsync(server, envPath, envVars, cancellationToken);
                await ssh.RunCommandAsync(server, $"chmod 600 '{envPath}'", cancellationToken);

                var composeYaml = AppComposeGenerator.GenerateAppCompose(app);
                await ssh.WriteFileAsync(server, composePath, composeYaml, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            Emit("stderr", "Rollback cancelled.");
            await FinalizeRollbackAsync("Failed");
            yield break;
        }
        catch (Exception ex)
        {
            prepError = ex.Message;
        }

        if (prepError is not null)
        {
            var failChunk = Emit("stderr", prepError, isCompleted: true, exitCode: -1, appDeployed: false);
            await FinalizeRollbackAsync("Failed");
            yield return failChunk;
            yield break;
        }

        yield return Emit("system", $"Restored image tag {imageName}:latest from :previous. Recreating container without rebuilding...");

        // 2. Recreate container without --build
        var upCmd = $"{prefix}docker compose --progress plain -f '{composePath}' up -d --no-build --force-recreate";
        var upExit = -1;
        string? upStreamErr = null;

        await using (var upEnum = ssh
            .StreamCommandAsync(server, upCmd, code => upExit = code, cancellationToken)
            .GetAsyncEnumerator(cancellationToken))
        {
            while (true)
            {
                bool hasNext;
                try
                {
                    hasNext = await upEnum.MoveNextAsync();
                }
                catch (OperationCanceledException)
                {
                    Emit("stderr", "Rollback cancelled.");
                    await FinalizeRollbackAsync("Failed");
                    yield break;
                }
                catch (Exception ex)
                {
                    upStreamErr = ex.Message;
                    break;
                }

                if (!hasNext) break;
                yield return BufferChunk(upEnum.Current);
            }
        }

        if (upStreamErr is not null)
        {
            var failChunk = Emit("stderr", $"Rollback failed: {upStreamErr}", isCompleted: true, exitCode: -1, appDeployed: false);
            await FinalizeRollbackAsync("Failed");
            yield return failChunk;
            yield break;
        }

        if (upExit == 0)
        {
            try
            {
                await ssh.RunCommandAsync(server, $"{prefix}docker rmi '{imageName}:previous' 2>/dev/null || true", CancellationToken.None);
            }
            catch
            {
                // Ignore untag cleanup errors
            }

            var okChunk = Emit(
                "system",
                $"Rollback complete. Application '{app.Name}' is running previous release.",
                isCompleted: true,
                exitCode: 0,
                appDeployed: true);
            await FinalizeRollbackAsync("Success");
            yield return okChunk;
            yield break;
        }

        var exitRollbackFailChunk = Emit(
            "stderr",
            $"docker compose up -d --no-build --force-recreate exited with code {upExit}.",
            isCompleted: true,
            exitCode: upExit,
            appDeployed: false);
        await FinalizeRollbackAsync("Failed");
        yield return exitRollbackFailChunk;
    }
}
