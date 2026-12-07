using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Apps;
using DevOpsTools.Api.Features.Containers;
using DevOpsTools.Api.Features.Services;
using DevOpsTools.Api.Infrastructure.Security;
using DevOpsTools.Api.Infrastructure.Ssh;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Hubs;

public class TerminalHub(
    AppDbContext db,
    SecretProtector secretProtector,
    SshClientService ssh) : Hub
{
    public async IAsyncEnumerable<TerminalChunk> StreamDockerInstall(
        Guid serverId,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var server = await db.Servers.FindAsync([serverId], cancellationToken);
        if (server is null)
        {
            yield return new TerminalChunk("stderr", "Server not found.", DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1);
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

        var server = await db.Servers.FindAsync([serverId], cancellationToken);
        if (server is null)
        {
            yield return new TerminalChunk("stderr", "Server not found.", DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1);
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

        var server = await db.Servers.FindAsync([serverId], cancellationToken);
        if (server is null)
        {
            yield return new TerminalChunk("stderr", "Server not found.", DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1);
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
                var mkdirCmd = isRoot
                    ? $"mkdir -p '{installPath}'"
                    : $"sudo -n mkdir -p '{installPath}' && sudo -n chown -R '{safeUser}':'{safeUser}' '{installPath}'";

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

    public async IAsyncEnumerable<TerminalChunk> StreamDeployApp(
        Guid serverId,
        Guid appId,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var app = await db.WebApps
            .Include(a => a.Server)
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId, cancellationToken);

        if (app is null)
        {
            yield return new TerminalChunk("stderr", "Application not found.", DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1, AppDeployed: false);
            yield break;
        }

        var server = app.Server;
        var prefix = DockerCommandService.DockerPrefix(server);
        var isRoot = string.Equals(server.Username, "root", StringComparison.Ordinal);
        var sudoPrefix = isRoot ? string.Empty : "sudo -n ";
        var appPath = $"/opt/devopstools/apps/{app.Name}";
        var envPath = $"{appPath}/.env";
        var composePath = $"{appPath}/docker-compose.devopstools.yml";

        var gitToken = secretProtector.UnprotectOptional(app.EncryptedGitToken);
        var escapedToken = string.IsNullOrEmpty(gitToken) ? null : Uri.EscapeDataString(gitToken);

        string Redact(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var clean = text;
            if (!string.IsNullOrEmpty(gitToken))
            {
                clean = clean.Replace(gitToken, "***", StringComparison.Ordinal);
            }
            if (!string.IsNullOrEmpty(escapedToken))
            {
                clean = clean.Replace(escapedToken, "***", StringComparison.Ordinal);
            }
            return clean;
        }

        app.LastDeployStatus = "Building";
        await db.SaveChangesAsync(cancellationToken);

        yield return new TerminalChunk(
            "system",
            $"Starting deployment of '{app.Name}' ({app.RepoUrl} @ {app.Branch}) on {server.Name}...",
            DateTimeOffset.UtcNow);

        // 1. Prerequisites: git, shared network, app directory
        string? stepError = null;
        try
        {
            var gitCheck = await ssh.RunCommandAsync(server, "command -v git >/dev/null 2>&1", cancellationToken);
            if (gitCheck.ExitCode != 0)
            {
                var installGit = await ssh.RunCommandAsync(
                    server,
                    $"{sudoPrefix}apt-get update && {sudoPrefix}apt-get install -y git",
                    cancellationToken);
                if (installGit.ExitCode != 0)
                {
                    stepError = $"Failed to install git: {installGit.StdErr.Trim()}";
                }
            }

            if (stepError is null)
            {
                var netResult = await ssh.RunCommandAsync(server, AppComposeGenerator.BuildEnsureNetworkCommand(prefix), cancellationToken);
                if (netResult.ExitCode != 0)
                {
                    stepError = $"Failed to ensure network '{AppComposeGenerator.SharedNetworkName}': {netResult.StdErr.Trim()}";
                }
            }

            if (stepError is null)
            {
                var safeUser = server.Username.Replace("'", "'\\''");
                var mkdirCmd = isRoot
                    ? $"mkdir -p '{appPath}'"
                    : $"sudo -n mkdir -p '{appPath}' && sudo -n chown -R '{safeUser}':'{safeUser}' '{appPath}'";
                var mkdirResult = await ssh.RunCommandAsync(server, mkdirCmd, cancellationToken);
                if (mkdirResult.ExitCode != 0)
                {
                    stepError = $"Failed to prepare '{appPath}': {mkdirResult.StdErr.Trim()}";
                }
            }
        }
        catch (OperationCanceledException)
        {
            yield break;
        }
        catch (Exception ex)
        {
            stepError = Redact(ex.Message);
        }

        if (stepError is not null)
        {
            app.LastDeployStatus = "Failed";
            await db.SaveChangesAsync(CancellationToken.None);
            yield return new TerminalChunk("stderr", Redact(stepError), DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1, AppDeployed: false);
            yield break;
        }

        // 2. Fetch source code via Git
        yield return new TerminalChunk("system", $"Fetching branch '{app.Branch}' from repository...", DateTimeOffset.UtcNow);

        var authUrl = BuildAuthenticatedRepoUrl(app.RepoUrl, gitToken);
        var safeAuthUrl = authUrl.Replace("'", "'\\''");
        var safeCleanUrl = app.RepoUrl.Replace("'", "'\\''");
        var safeBranch = app.Branch.Replace("'", "'\\''");

        var gitCmd = $"""
            if [ -d '{appPath}/.git' ]; then
              git -C '{appPath}' remote set-url origin '{safeAuthUrl}' &&
              git -C '{appPath}' fetch origin '{safeBranch}' &&
              git -C '{appPath}' reset --hard 'origin/{safeBranch}' &&
              git -C '{appPath}' remote set-url origin '{safeCleanUrl}'
            else
              git clone --branch '{safeBranch}' --single-branch '{safeAuthUrl}' '{appPath}' &&
              git -C '{appPath}' remote set-url origin '{safeCleanUrl}'
            fi
            """;

        var gitExit = -1;
        string? gitStreamErr = null;
        await using (var gitEnum = ssh
            .StreamCommandAsync(server, gitCmd, code => gitExit = code, cancellationToken)
            .GetAsyncEnumerator(cancellationToken))
        {
            while (true)
            {
                bool hasNext;
                try
                {
                    hasNext = await gitEnum.MoveNextAsync();
                }
                catch (OperationCanceledException)
                {
                    yield break;
                }
                catch (Exception ex)
                {
                    gitStreamErr = Redact(ex.Message);
                    break;
                }

                if (!hasNext) break;
                var chunk = gitEnum.Current;
                yield return chunk with { Text = Redact(chunk.Text) };
            }
        }

        if (gitStreamErr is not null || gitExit != 0)
        {
            app.LastDeployStatus = "Failed";
            await db.SaveChangesAsync(CancellationToken.None);
            yield return new TerminalChunk(
                "stderr",
                gitStreamErr ?? $"Git fetch/clone failed with exit code {gitExit}.",
                DateTimeOffset.UtcNow,
                IsCompleted: true,
                ExitCode: gitExit == 0 ? -1 : gitExit,
                AppDeployed: false);
            yield break;
        }

        // 3. Write .env and docker-compose.devopstools.yml
        yield return new TerminalChunk("system", "Writing .env and docker-compose.devopstools.yml...", DateTimeOffset.UtcNow);

        string? writeError = null;
        try
        {
            var envVars = secretProtector.UnprotectOptional(app.EncryptedEnvVars) ?? string.Empty;
            await ssh.WriteFileAsync(server, envPath, envVars, cancellationToken);
            await ssh.RunCommandAsync(server, $"chmod 600 '{envPath}'", cancellationToken);

            var composeYaml = AppComposeGenerator.GenerateAppCompose(app);
            await ssh.WriteFileAsync(server, composePath, composeYaml, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            yield break;
        }
        catch (Exception ex)
        {
            writeError = Redact(ex.Message);
        }

        if (writeError is not null)
        {
            app.LastDeployStatus = "Failed";
            await db.SaveChangesAsync(CancellationToken.None);
            yield return new TerminalChunk("stderr", $"Failed to write deployment files: {writeError}", DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1, AppDeployed: false);
            yield break;
        }

        // 4. Build and start container
        yield return new TerminalChunk("system", "Building image and starting container (docker compose up -d --build)...", DateTimeOffset.UtcNow);

        var buildCmd = $"{prefix}docker compose --progress plain -f '{composePath}' up -d --build";
        var buildExit = -1;
        string? buildStreamErr = null;

        await using (var buildEnum = ssh
            .StreamCommandAsync(server, buildCmd, code => buildExit = code, cancellationToken)
            .GetAsyncEnumerator(cancellationToken))
        {
            while (true)
            {
                bool hasNext;
                try
                {
                    hasNext = await buildEnum.MoveNextAsync();
                }
                catch (OperationCanceledException)
                {
                    yield break;
                }
                catch (Exception ex)
                {
                    buildStreamErr = Redact(ex.Message);
                    break;
                }

                if (!hasNext) break;
                var chunk = buildEnum.Current;
                yield return chunk with { Text = Redact(chunk.Text) };
            }
        }

        if (buildStreamErr is not null)
        {
            app.LastDeployStatus = "Failed";
            await db.SaveChangesAsync(CancellationToken.None);
            yield return new TerminalChunk("stderr", $"Build failed: {buildStreamErr}", DateTimeOffset.UtcNow, IsCompleted: true, ExitCode: -1, AppDeployed: false);
            yield break;
        }

        if (buildExit == 0)
        {
            app.LastDeployStatus = "Running";
            app.LastDeployedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);

            yield return new TerminalChunk(
                "system",
                $"Application '{app.Name}' deployed and running.",
                DateTimeOffset.UtcNow,
                IsCompleted: true,
                ExitCode: 0,
                AppDeployed: true);
            yield break;
        }

        app.LastDeployStatus = "Failed";
        await db.SaveChangesAsync(CancellationToken.None);
        yield return new TerminalChunk(
            "stderr",
            $"docker compose up -d --build exited with code {buildExit}.",
            DateTimeOffset.UtcNow,
            IsCompleted: true,
            ExitCode: buildExit,
            AppDeployed: false);
    }

    private static string BuildAuthenticatedRepoUrl(string repoUrl, string? gitToken)
    {
        if (string.IsNullOrWhiteSpace(gitToken))
        {
            return repoUrl;
        }

        var builder = new UriBuilder(repoUrl)
        {
            UserName = "oauth2",
            Password = Uri.EscapeDataString(gitToken)
        };
        return builder.Uri.AbsoluteUri;
    }
}
