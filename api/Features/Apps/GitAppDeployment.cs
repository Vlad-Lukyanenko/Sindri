using System.Text;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Containers;
using DevOpsTools.Api.Infrastructure.Security;
using DevOpsTools.Api.Infrastructure.Ssh;
using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Features.Apps;

internal sealed class GitAppDeployment(
    AppDbContext db,
    SecretProtector secretProtector,
    SshClientService ssh,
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
            gitToken = secretProtector.UnprotectOptional(app.EncryptedGitToken);
            escapedToken = string.IsNullOrEmpty(gitToken) ? null : Uri.EscapeDataString(gitToken);
            await SaveProgressAsync($"Starting deployment of '{app.Name}' ({app.RepoUrl} @ {app.Branch}) on {server.Name}...");

            var gitCheck = await ssh.RunCommandAsync(server, "command -v git >/dev/null 2>&1", ct);
            if (gitCheck.ExitCode != 0)
            {
                await RunStepAsync($"{sudoPrefix}apt-get update && {sudoPrefix}apt-get install -y git", "Failed to install git");
            }

            await RunStepAsync(AppComposeGenerator.BuildEnsureNetworkCommand(prefix),
                $"Failed to ensure network '{AppComposeGenerator.SharedNetworkName}'");
            var safeUser = AppCatalogRegistry.EscapeSingleQuotes(server.Username);
            var mkdirCmd = isRoot
                ? $"mkdir -p '{appPath}'"
                : $"sudo -n mkdir -p '{appPath}' && sudo -n chown -R '{safeUser}':'{safeUser}' '{appPath}'";
            await RunStepAsync(mkdirCmd, $"Failed to prepare '{appPath}'");

            await SaveProgressAsync($"Fetching branch '{app.Branch}' from repository...");
            var safeAuthUrl = AppCatalogRegistry.EscapeSingleQuotes(BuildAuthenticatedRepoUrl(app.RepoUrl, gitToken));
            var safeCleanUrl = AppCatalogRegistry.EscapeSingleQuotes(app.RepoUrl);
            var safeBranch = AppCatalogRegistry.EscapeSingleQuotes(app.Branch);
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
            await StreamStepAsync(gitCmd, "Git fetch/clone");

            try
            {
                var commit = await ssh.RunCommandAsync(server, $"git -C '{appPath}' log -1 --format=\"%h|%s\"", ct);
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

            await SaveProgressAsync("Building image and starting container (docker compose up -d --build)...");
            await StreamStepAsync($"{prefix}docker compose --progress plain -f '{composePath}' up -d --build", "Docker build");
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
