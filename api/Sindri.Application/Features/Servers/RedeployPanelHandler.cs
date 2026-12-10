using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Sindri.Application.Features.Audit;

namespace Sindri.Application.Features.Servers;

public sealed partial class RedeployPanelHandler(
    AppDbContext db,
    HostGuardService hostGuard,
    SshClientService ssh,
    PanelSourceSettings settings,
    PanelDeployment deployment,
    PanelProxySetup proxy,
    IAuditService audit)
{
    internal const string PendingRestart = "Restarting";
    internal const string PanelName = "SindriLab Panel";

    public async Task<SelfHostPanelResponse?> ExecuteAsync(
        Guid userId, bool isAdmin, Guid serverId, string requestHost, SelfHostPanelRequest request, CancellationToken ct)
    {
        var server = await db.Servers.FirstOrDefaultAsync(s => s.Id == serverId && s.OwnerUserId == userId, ct);
        if (server is null)
            return null;

        var domain = request.Domain.Trim();
        if (domain.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            domain = domain["https://".Length..];
        else if (domain.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            domain = domain["http://".Length..];
        domain = domain.TrimEnd('/').ToLowerInvariant();

        if (!ValidDomainRegex().IsMatch(domain))
            throw new ArgumentException("Enter a valid panel domain (e.g. panel.sindrilab.com).");
        if (!server.DockerInstalled)
            throw new ArgumentException("Docker must be installed before deploying SindriLab.");

        var (repoUrl, customBranch) = settings.Normalize(server.PanelRepoUrl, server.PanelBranch);
        var branch = customBranch ?? settings.OfficialBranch;
        await hostGuard.EnsureAllowedHostAsync(server.Host, isAdmin, ct);
        await hostGuard.EnsureRemoteMachineAllowedAsync(ssh, server, isAdmin, ct);

        var activity = new DeploymentRecord
        {
            Id = Guid.NewGuid(),
            ServerId = server.Id,
            AppName = PanelName,
            SourceType = repoUrl is null ? "PanelOfficial" : "PanelCustom",
            Branch = branch,
            StartedAt = DateTime.UtcNow
        };
        var logs = new StringBuilder();
        var handedOff = false;
        PanelDeployment.Stage? stage = null;
        try
        {
            stage = await deployment.BuildAsync(server, activity.Id, repoUrl ?? settings.OfficialRepoUrl, branch, domain, logs, ct);
            activity.CommitHash = stage.CommitHash;
            await proxy.EnsureAsync(server, domain, logs, ct);
            var publicUrl = $"https://{domain}";
            var updated = stage.ContainerId.Length > 0;
            var selfRestart = stage.Running &&
                (MatchesLocalContainer(stage.ContainerId) || requestHost.Equals(domain, StringComparison.OrdinalIgnoreCase));
            activity.CommitMessage = selfRestart
                ? $"Panel restart scheduled at {publicUrl}"
                : $"Panel {(updated ? "updated" : "deployed")} at {publicUrl}";

            // The replacement instance can reconcile this record even if it starts before
            // the request finishes. A queued restart cannot report a new current commit yet.
            var previousCommit = selfRestart ? await PanelSourceSettings.GetCurrentCommitAsync(db, server.Id, ct) : null;
            if (selfRestart)
                await SaveActivityAsync(PendingRestart, ct);

            await deployment.ActivateAsync(server, stage, domain, selfRestart, logs, selfRestart ? CancellationToken.None : ct);
            handedOff = selfRestart;
            server.PanelDomain = domain;
            server.CaddyEnabled = true;
            if (selfRestart)
                await db.SaveChangesAsync(CancellationToken.None);
            else
            {
                await SaveActivityAsync("Success", CancellationToken.None);
                await LogAuditAsync(audit, activity, server, "Panel started with the new image.", AuditStatuses.Success);
            }

            var message = selfRestart
                ? $"SindriLab panel image built. Restart scheduled at {publicUrl}."
                : $"SindriLab panel is running at {publicUrl}.";
            return new(true, updated ? "updated" : "deployed", domain, publicUrl, repoUrl is null, settings.OfficialRepoUrl,
                repoUrl, branch, selfRestart ? previousCommit : stage.CommitHash, message, logs.ToString(), true, selfRestart);
        }
        catch (Exception ex) when (!handedOff)
        {
            activity.CommitHash ??= (ex as PanelDeploymentException)?.CommitHash;
            activity.CommitMessage = "Panel deployment failed.";
            logs.AppendLine(ex.Message);
            await SaveActivityAsync("Failed", CancellationToken.None);
            await LogAuditAsync(audit, activity, server, "Panel deployment failed. See deployment activity for details.", AuditStatuses.Failed);
            throw new PanelRedeployFailedException(ex.Message, logs.ToString(), ex is PanelDeploymentException { InvalidSource: true });
        }
        finally
        {
            if (stage is not null && !handedOff)
                await deployment.CleanupAsync(server, stage.Id);
        }

        async Task SaveActivityAsync(string status, CancellationToken token)
        {
            activity.Status = status;
            activity.Logs = logs.ToString();
            activity.FinishedAt = status == PendingRestart ? null : DateTime.UtcNow;
            if (db.Entry(activity).State == EntityState.Detached)
                db.DeploymentRecords.Add(activity);
            await db.SaveChangesAsync(token);
        }
    }

    internal static Task LogAuditAsync(IAuditService audit, DeploymentRecord activity, Server server, string details, string status) =>
        audit.LogAsync(new AuditEvent(AuditCategories.Server, AuditActions.PanelRedeploy, AuditTargetTypes.Server,
            server.Id.ToString(), server.Name, $"{details} {(activity.SourceType == "PanelOfficial" ? "Official" : "Custom")} · {activity.Branch}", status,
            UserId: server.OwnerUserId));

    private static bool MatchesLocalContainer(string containerId) =>
        File.Exists("/.dockerenv") && Environment.MachineName.Length > 0
        && containerId.StartsWith(Environment.MachineName, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"\A[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?(\.[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?)+\z")]
    private static partial Regex ValidDomainRegex();
}

public sealed class PanelRedeployFailedException(string message, string logs, bool invalidSource) : Exception(message)
{
    public string Logs { get; } = logs;
    public bool InvalidSource { get; } = invalidSource;
}
