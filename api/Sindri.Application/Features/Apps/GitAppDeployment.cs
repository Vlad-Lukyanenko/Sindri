using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Sindri.Application.Features.Apps;

internal sealed class GitAppDeployment(
    AppDbContext db,
    SecretProtector secretProtector,
    SshClientService ssh,
    SyncAppStatusHandler appStatus,
    ILogger<GitAppDeployment> logger)
{
    public async Task RunAsync(DeploymentRecord deployment, WebApp app, CancellationToken ct)
    {
        const int maxLogLength = 256 * 1024;
        var server = app.Server;
        var prefix = DockerCommandService.DockerPrefix(server);
        var isRoot = string.Equals(server.Username, "root", StringComparison.Ordinal);
        var sudoPrefix = isRoot ? string.Empty : "sudo -n ";
        var appPath = $"/opt/devopstools/apps/{app.Name}";
        var isCompose = app.DeploymentMode != AppDeploymentMode.Dockerfile;
        var isInline = app.DeploymentMode == AppDeploymentMode.InlineCompose;
        var repoPath = app.DeploymentMode == AppDeploymentMode.GitCompose ? $"{appPath}/repo" : appPath;
        var envPath = $"{appPath}/.env";
        var composePath = $"{appPath}/docker-compose.devopstools.yml";
        var log = new StringBuilder(deployment.Logs);
        var lastSaved = DateTime.UtcNow;
        string? gitToken = null;
        string? escapedToken = null;

        string Redact(string text)
        {
            if (!string.IsNullOrEmpty(gitToken))
            {
                text = text.Replace(gitToken, "***", StringComparison.Ordinal);
            }
            if (!string.IsNullOrEmpty(escapedToken))
            {
                text = text.Replace(escapedToken, "***", StringComparison.Ordinal);
            }
            return text;
        }

        void AppendLog(string text)
        {
            log.AppendLine(Redact(text));
            if (log.Length > maxLogLength)
            {
                log.Remove(0, log.Length - maxLogLength + 4096);
            }
        }

        async Task SaveProgressAsync(string text)
        {
            AppendLog(text);
            deployment.Logs = log.ToString();
            await db.SaveChangesAsync(ct);
            lastSaved = DateTime.UtcNow;
        }

        async Task RunStepAsync(string command, string failureMessage)
        {
            var result = await ssh.RunCommandAsync(server, command, ct);
            if (result.ExitCode != 0)
            {
                throw new InvalidOperationException($"{failureMessage}: {result.StdErr.Trim()}");
            }
        }

        async Task StreamStepAsync(string command, string operation)
        {
            var exitCode = -1;
            await foreach (var chunk in ssh.StreamCommandAsync(server, command, code => exitCode = code, ct))
            {
                if (DateTime.UtcNow - lastSaved >= TimeSpan.FromSeconds(1))
                {
                    await SaveProgressAsync(chunk.Text);
                }
                else
                {
                    AppendLog(chunk.Text);
                }
            }

            ct.ThrowIfCancellationRequested();
            if (exitCode != 0)
            {
                throw new InvalidOperationException($"{operation} failed with exit code {exitCode}.");
            }
        }

        try
        {
            if (!isInline)
            {
                gitToken = secretProtector.UnprotectOptional(app.EncryptedGitToken);
                escapedToken = string.IsNullOrEmpty(gitToken) ? null : Uri.EscapeDataString(gitToken);
            }

            await SaveProgressAsync(isInline
                ? $"Starting deployment of '{app.Name}' (inline Compose) on {server.Name}..."
                : $"Starting deployment of '{app.Name}' ({app.RepoUrl} @ {app.Branch}) on {server.Name}...");
            var quoteAppPath = CustomAppCompose.Quote(appPath);
            var mkdirCmd = isRoot
                ? $"mkdir -p {quoteAppPath}"
                : $"if [ ! -d {quoteAppPath} ]; then sudo -n mkdir -p {quoteAppPath} && sudo -n chown \"$(id -u):$(id -g)\" {quoteAppPath}; fi";
            await RunStepAsync(mkdirCmd, $"Failed to prepare '{appPath}'");

            if (!isInline)
                await CheckoutRepositoryAsync();

            if (isCompose)
                await DeployComposeAsync();
            else
                await DeployDockerfileAsync();

            AppendLog($"Application '{app.Name}' deployed and running.");
            deployment.Status = "Success";
            app.LastDeployStatus = "Running";
            app.LastDeployedAt = DateTime.UtcNow;
            if (!string.IsNullOrEmpty(deployment.CommitHash))
            {
                app.PreviousCommitHash = app.CurrentCommitHash ?? app.PreviousCommitHash;
                app.CurrentCommitHash = deployment.CommitHash;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            AppendLog("Deployment interrupted because SindriLab stopped.");
            deployment.Status = "Failed";
            app.LastDeployStatus = "Failed";
        }
        catch (Exception ex)
        {
            AppendLog($"Deployment failed: {ex.Message}");
            logger.LogWarning("Deployment {DeploymentId} failed for application {AppId}.", deployment.Id, app.Id);
            deployment.Status = "Failed";
            app.LastDeployStatus = "Failed";
        }

        deployment.FinishedAt = DateTime.UtcNow;
        deployment.Logs = log.ToString();
        await db.SaveChangesAsync(CancellationToken.None);

        var oldIds = await db.DeploymentRecords
            .Where(d => d.WebAppId == app.Id && d.FinishedAt != null)
            .OrderByDescending(d => d.StartedAt)
            .Skip(20)
            .Select(d => d.Id)
            .ToListAsync(CancellationToken.None);
        if (oldIds.Count > 0)
        {
            await db.DeploymentRecords.Where(d => oldIds.Contains(d.Id)).ExecuteDeleteAsync(CancellationToken.None);
        }

        await RefreshAppStatusBestEffortAsync(server, CancellationToken.None);

        async Task CheckoutRepositoryAsync()
        {
            var gitCheck = await ssh.RunCommandAsync(server, "command -v git >/dev/null 2>&1", ct);
            if (gitCheck.ExitCode != 0)
            {
                await RunStepAsync($"{sudoPrefix}apt-get update && {sudoPrefix}apt-get install -y git", "Failed to install git");
            }

            await SaveProgressAsync($"Fetching branch '{app.Branch}' from repository...");
            var authUrl = CustomAppCompose.Quote(BuildAuthenticatedRepoUrl(app.RepoUrl, gitToken));
            var cleanUrl = CustomAppCompose.Quote(app.RepoUrl);
            var branch = CustomAppCompose.Quote(app.Branch);
            var branchRef = CustomAppCompose.Quote($"refs/heads/{app.Branch}");
            var repo = CustomAppCompose.Quote(repoPath);
            var gitCmd = $"""
                if [ -d {repo}/.git ]; then
                  git -C {repo} remote set-url origin {cleanUrl} &&
                  git -C {repo} fetch {authUrl} {branchRef} &&
                  git -C {repo} reset --hard FETCH_HEAD
                else
                  git clone --branch {branch} --single-branch {authUrl} {repo} &&
                  git -C {repo} remote set-url origin {cleanUrl}
                fi
                """;
            await StreamStepAsync(gitCmd, "Git fetch/clone");

            try
            {
                var commit = await ssh.RunCommandAsync(server, $"git -C {repo} log -1 --format='%h|%s'", ct);
                if (commit.ExitCode == 0 && !string.IsNullOrWhiteSpace(commit.StdOut))
                {
                    var parts = commit.StdOut.Trim().Split('\n', 2)[0].Split('|', 2);
                    var hash = parts[0].Trim();
                    var message = parts.Length > 1 ? Redact(parts[1].Trim()) : string.Empty;
                    deployment.CommitHash = hash.Length > 64 ? hash[..64] : hash;
                    deployment.CommitMessage = message.Length > 500 ? message[..500] : message;
                    AppendLog($"Checked out commit {hash} — {message}".TrimEnd(' ', '—'));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Commit metadata is optional.
            }
        }

        async Task DeployDockerfileAsync()
        {
            await RunStepAsync(AppComposeGenerator.BuildEnsureNetworkCommand(prefix),
                $"Failed to ensure network '{AppComposeGenerator.SharedNetworkName}'");
            await SaveProgressAsync("Writing .env and docker-compose.devopstools.yml...");
            var envVars = secretProtector.UnprotectOptional(app.EncryptedEnvVars) ?? string.Empty;
            await ssh.WriteFileAsync(server, envPath, envVars, ct);
            await RunStepAsync($"chmod 600 '{envPath}'", "Failed to set .env permissions");
            await ssh.WriteFileAsync(server, composePath, AppComposeGenerator.GenerateAppCompose(app), ct);

            var imageName = AppComposeGenerator.GetAppImageName(app.Name);
            try
            {
                var backupTagCmd = $"""
                    if {prefix}docker image inspect '{imageName}:latest' >/dev/null 2>&1; then
                      {prefix}docker tag '{imageName}:latest' '{imageName}:previous' 2>/dev/null || true
                    elif {prefix}docker image inspect '{app.Name}-{app.Name}:latest' >/dev/null 2>&1; then
                      {prefix}docker tag '{app.Name}-{app.Name}:latest' '{imageName}:previous' 2>/dev/null || true
                    fi
                    """;
                await ssh.RunCommandAsync(server, backupTagCmd, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Failure to tag the previous image does not prevent deployment.
            }

            await SaveProgressAsync("Building image (docker compose build)...");
            await StreamStepAsync($"{prefix}docker compose --progress plain -f '{composePath}' build", "Docker build");

            var resolvedPort = await GitPortDetector.ResolveAsync(ssh, server, app, prefix, $"{imageName}:latest",
                $"{appPath}/{app.DockerfilePath}", ct);
            AppendLog(app.ContainerPort is > 0
                ? $"Using configured container port {resolvedPort}."
                : $"Auto-detected container port {resolvedPort} (fallback {ContainerPortResolver.DefaultPort}).");
            await ssh.WriteFileAsync(server, composePath, AppComposeGenerator.GenerateAppCompose(app), ct);

            await SaveProgressAsync("Starting container (docker compose up -d)...");
            await StreamStepAsync($"{prefix}docker compose --progress plain -f '{composePath}' up -d", "Docker compose up");
        }

        async Task DeployComposeAsync()
        {
            var path = isInline ? CustomAppCompose.DefaultFileName : CustomAppCompose.NormalizePath(app.ComposeFilePath);
            var baseFile = $"{repoPath}/{path}";
            var workingDirectory = Path.GetDirectoryName(baseFile)!;
            var quoteFile = CustomAppCompose.Quote(baseFile);
            if (isInline)
            {
                await SaveProgressAsync("Writing inline Compose YAML...");
                await ssh.WritePrivateFileAsync(server, baseFile, app.ComposeContent!, ct);
            }
            else
            {
                await RunStepAsync($"[ -f {quoteFile} ] && [ \"$(realpath -e -- {quoteFile})\" = {quoteFile} ]",
                    $"Compose file '{path}' is missing or resolves through a symbolic link");
            }

            await SaveProgressAsync("Writing .env and validating the Compose project...");
            await ssh.WritePrivateFileAsync(server, $"{workingDirectory}/.env",
                secretProtector.UnprotectOptional(app.EncryptedEnvVars) ?? string.Empty, ct);

            var compose = $"cd {CustomAppCompose.Quote(workingDirectory)} && {CustomAppCompose.BuildPrefix(prefix, app)} --env-file .env -f {quoteFile}";
            // Use Compose's resolved model to identify services and preserve their existing networks.
            // Config stdout may contain interpolated secrets and must stay out of deployment logs.
            var result = await ssh.RunCommandAsync(server, $"{compose} config --format json --no-env-resolution", ct);
            if (result.ExitCode != 0)
                throw new InvalidOperationException($"Compose configuration is invalid (exit {result.ExitCode}). Check the YAML and required .env variables.");
            using var model = JsonDocument.Parse(result.StdOut);
            if (!model.RootElement.TryGetProperty("services", out var services) || !services.EnumerateObject().Any())
                throw new InvalidOperationException("The Compose file must define at least one active service.");

            if (app.Domain is not null)
            {
                if (app.TargetServiceName is null || !services.TryGetProperty(app.TargetServiceName, out var service))
                    throw new InvalidOperationException($"The Compose project has no active service named '{app.TargetServiceName}'.");

                var overridePath = $"{appPath}/{CustomAppCompose.OverrideFileName}";
                await ssh.WritePrivateFileAsync(server, overridePath,
                    CustomAppCompose.GenerateRoutingOverride(app, model.RootElement, service), ct);
                compose += $" -f {CustomAppCompose.Quote(overridePath)}";
                await RunStepAsync(AppComposeGenerator.BuildEnsureNetworkCommand(prefix),
                    $"Failed to ensure network '{AppComposeGenerator.SharedNetworkName}'");
            }

            var removalPath = $"{appPath}/{CustomAppCompose.RemovalFileName}";
            var removal = CustomAppCompose.GenerateRemovalFile(model.RootElement);
            var hasRemovalFile = await ssh.RunCommandAsync(server, $"test -f {CustomAppCompose.Quote(removalPath)}", ct);
            if (hasRemovalFile.ExitCode != 0)
                await ssh.WritePrivateFileAsync(server, removalPath, removal, ct);

            await SaveProgressAsync("Building images and starting the Compose project...");
            await StreamStepAsync($"{compose} up -d --build --remove-orphans", "Docker Compose deployment");
            await ssh.WritePrivateFileAsync(server, removalPath, removal, ct);
        }
    }

    private async Task RefreshAppStatusBestEffortAsync(Server server, CancellationToken ct)
    {
        try
        {
            await appStatus.RefreshServerAsync(server, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // A failed cache refresh must not change the deployment outcome.
        }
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
