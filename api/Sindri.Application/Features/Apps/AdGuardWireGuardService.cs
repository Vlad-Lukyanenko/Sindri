using System.Text;
using Microsoft.EntityFrameworkCore;
using Sindri.Application.Common;

namespace Sindri.Application.Features.Apps;

public sealed record ReconcileWgEasyResult(bool Success, bool SshInterrupted, string? Error);

/// <summary>
/// Links and unlinks WireGuard VPN (wg-easy) default DNS with an AdGuard Home instance
/// running on the same server, preserving active VPN keys and peers.
/// </summary>
public sealed class AdGuardWireGuardService(
    AppDbContext db,
    ISecretProtector secretProtector,
    ISshRunner ssh,
    IAppHostOperations hostOps,
    IMemoryCache cache,
    AppQueryService appQueries)
{
    public async Task<AdGuardWireGuardLinkResponseDto> LinkAsync(
        Guid userId,
        Guid serverId,
        Guid appId,
        CancellationToken ct)
    {
        var adGuardApp = await db.WebApps
            .Include(a => a.Server)
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId, ct);

        if (adGuardApp is null)
        {
            throw new NotFoundException("Application not found.");
        }

        if (!AppValidationHelper.IsAdGuardHomeApp(adGuardApp))
        {
            throw new BadRequestException("This action is only supported for AdGuard Home applications.");
        }

        var server = adGuardApp.Server;
        if (!await hostOps.IsAdGuardConfiguredAsync(server, adGuardApp, ct))
        {
            throw new BadRequestException(
                $"Complete the AdGuard Home setup wizard (http://{AppComposeGenerator.AdGuardVpnStaticIp}:3000) first so DNS port 53 is active, then link WireGuard DNS.");
        }

        var wgApps = await db.WebApps
            .Where(a => a.ServerId == serverId
                && a.SourceType == "Catalog"
                && a.TemplateId == AppCatalogRegistry.WgEasyTemplateId)
            .ToListAsync(ct);

        if (wgApps.Count == 0)
        {
            throw new BadRequestException("No WireGuard VPN (wg-easy) application is installed on this server.");
        }

        var anySshInterrupted = false;
        var updatedNames = new List<string>();

        try
        {
            foreach (var wgApp in wgApps)
            {
                var startedAt = DateTime.UtcNow;
                var logs = new StringBuilder();
                logs.AppendLine($"Linking WireGuard '{wgApp.Name}' DNS to AdGuard Home '{adGuardApp.Name}' ({AppComposeGenerator.AdGuardVpnStaticIp})...");

                var result = await ReconcileWgEasyDnsAsync(
                    server,
                    wgApp,
                    AppComposeGenerator.AdGuardVpnStaticIp,
                    logs,
                    ct);

                if (!result.Success)
                {
                    throw new UpstreamException(result.Error ?? $"Failed to update WireGuard '{wgApp.Name}'.");
                }

                if (result.SshInterrupted)
                {
                    anySshInterrupted = true;
                }

                updatedNames.Add(wgApp.Name);
                db.DeploymentRecords.Add(new DeploymentRecord
                {
                    Id = Guid.NewGuid(),
                    WebAppId = wgApp.Id,
                    ServerId = serverId,
                    AppName = wgApp.Name,
                    SourceType = "Catalog",
                    CatalogImage = wgApp.DockerImage,
                    Status = "Success",
                    Branch = null,
                    CommitHash = null,
                    CommitMessage = $"Linked WG_DEFAULT_DNS to AdGuard Home ({AppComposeGenerator.AdGuardVpnStaticIp})",
                    Logs = logs.ToString().TrimEnd(),
                    StartedAt = startedAt,
                    FinishedAt = DateTime.UtcNow
                });
            }

            await db.SaveChangesAsync(ct);
            OverviewCache.Invalidate(cache, userId);

            var adGuardMeta = new AdGuardMetadataDto(
                SetupUrl: $"http://{AppComposeGenerator.AdGuardVpnStaticIp}:3000",
                AdminUrl: $"http://{AppComposeGenerator.AdGuardVpnStaticIp}",
                VpnDnsIp: AppComposeGenerator.AdGuardVpnStaticIp,
                IsConfigured: true,
                IsWgEasyLinked: true,
                LinkedWgEasyAppName: updatedNames.FirstOrDefault());

            var namesLabel = string.Join(", ", updatedNames);
            var message = anySshInterrupted
                ? $"Linked WireGuard ({namesLabel}) to AdGuard DNS ({AppComposeGenerator.AdGuardVpnStaticIp}). WireGuard restarted in the background — reconnect your VPN tunnel if connected."
                : $"Linked WireGuard ({namesLabel}) to AdGuard DNS ({AppComposeGenerator.AdGuardVpnStaticIp}). New peers will use AdGuard DNS automatically; reconnect active VPN sessions if needed.";

            await appQueries.RefreshServerCacheBestEffortAsync(server, ct);
            return new AdGuardWireGuardLinkResponseDto(
                WebAppSummaryDto.FromEntity(adGuardApp, adGuardMeta),
                message,
                VpnReconnectRecommended: true);
        }
        catch (AppException)
        {
            throw;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new UpstreamException(ex.Message);
        }
    }

    public async Task<AdGuardWireGuardLinkResponseDto> UnlinkAsync(
        Guid userId,
        Guid serverId,
        Guid appId,
        CancellationToken ct)
    {
        var adGuardApp = await db.WebApps
            .Include(a => a.Server)
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId, ct);

        if (adGuardApp is null)
        {
            throw new NotFoundException("Application not found.");
        }

        if (!AppValidationHelper.IsAdGuardHomeApp(adGuardApp))
        {
            throw new BadRequestException("This action is only supported for AdGuard Home applications.");
        }

        var server = adGuardApp.Server;
        var isConfigured = await hostOps.IsAdGuardConfiguredAsync(server, adGuardApp, ct);

        var wgApps = await db.WebApps
            .Where(a => a.ServerId == serverId
                && a.SourceType == "Catalog"
                && a.TemplateId == AppCatalogRegistry.WgEasyTemplateId)
            .ToListAsync(ct);

        var linkedWgApps = wgApps.Where(wgApp =>
        {
            var env = secretProtector.UnprotectOptional(wgApp.EncryptedEnvVars);
            var dns = AppCatalogRegistry.GetEnvVar(env, "WG_DEFAULT_DNS");
            return string.Equals(dns, AppComposeGenerator.AdGuardVpnStaticIp, StringComparison.Ordinal);
        }).ToList();

        if (linkedWgApps.Count == 0)
        {
            var alreadyMeta = new AdGuardMetadataDto(
                SetupUrl: $"http://{AppComposeGenerator.AdGuardVpnStaticIp}:3000",
                AdminUrl: $"http://{AppComposeGenerator.AdGuardVpnStaticIp}",
                VpnDnsIp: AppComposeGenerator.AdGuardVpnStaticIp,
                IsConfigured: isConfigured,
                IsWgEasyLinked: false,
                LinkedWgEasyAppName: null);

            return new AdGuardWireGuardLinkResponseDto(
                WebAppSummaryDto.FromEntity(adGuardApp, alreadyMeta),
                "WireGuard is not currently linked to AdGuard Home DNS.",
                VpnReconnectRecommended: false);
        }

        var anySshInterrupted = false;
        var revertedNames = new List<string>();

        try
        {
            foreach (var wgApp in linkedWgApps)
            {
                var startedAt = DateTime.UtcNow;
                var logs = new StringBuilder();
                logs.AppendLine($"Unlinking WireGuard '{wgApp.Name}' from AdGuard Home and reverting WG_DEFAULT_DNS to {AppCatalogRegistry.FallbackPublicDns}...");

                var result = await ReconcileWgEasyDnsAsync(
                    server,
                    wgApp,
                    AppCatalogRegistry.FallbackPublicDns,
                    logs,
                    ct);

                if (!result.Success)
                {
                    throw new UpstreamException(result.Error ?? $"Failed to revert WireGuard '{wgApp.Name}' DNS.");
                }

                if (result.SshInterrupted)
                {
                    anySshInterrupted = true;
                }

                revertedNames.Add(wgApp.Name);
                db.DeploymentRecords.Add(new DeploymentRecord
                {
                    Id = Guid.NewGuid(),
                    WebAppId = wgApp.Id,
                    ServerId = serverId,
                    AppName = wgApp.Name,
                    SourceType = "Catalog",
                    CatalogImage = wgApp.DockerImage,
                    Status = "Success",
                    Branch = null,
                    CommitHash = null,
                    CommitMessage = $"Unlinked AdGuard Home and reverted WG_DEFAULT_DNS to {AppCatalogRegistry.FallbackPublicDns}",
                    Logs = logs.ToString().TrimEnd(),
                    StartedAt = startedAt,
                    FinishedAt = DateTime.UtcNow
                });
            }

            await db.SaveChangesAsync(ct);
            OverviewCache.Invalidate(cache, userId);

            var adGuardMeta = new AdGuardMetadataDto(
                SetupUrl: $"http://{AppComposeGenerator.AdGuardVpnStaticIp}:3000",
                AdminUrl: $"http://{AppComposeGenerator.AdGuardVpnStaticIp}",
                VpnDnsIp: AppComposeGenerator.AdGuardVpnStaticIp,
                IsConfigured: isConfigured,
                IsWgEasyLinked: false,
                LinkedWgEasyAppName: null);

            var namesLabel = string.Join(", ", revertedNames);
            var message = anySshInterrupted
                ? $"Reverted WireGuard ({namesLabel}) default DNS to {AppCatalogRegistry.FallbackPublicDns}. WireGuard restarted in the background — reconnect your VPN tunnel if connected."
                : $"Reverted WireGuard ({namesLabel}) default DNS to {AppCatalogRegistry.FallbackPublicDns}. Reconnect active VPN sessions if needed.";

            await appQueries.RefreshServerCacheBestEffortAsync(server, ct);
            return new AdGuardWireGuardLinkResponseDto(
                WebAppSummaryDto.FromEntity(adGuardApp, adGuardMeta),
                message,
                VpnReconnectRecommended: true);
        }
        catch (AppException)
        {
            throw;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new UpstreamException(ex.Message);
        }
    }

    public async Task<ReconcileWgEasyResult> ReconcileWgEasyDnsAsync(
        Server server,
        WebApp wgApp,
        string targetDns,
        StringBuilder logs,
        CancellationToken ct)
    {
        var wgTemplate = AppCatalogRegistry.GetById(AppCatalogRegistry.WgEasyTemplateId);
        if (wgTemplate is null || !WebAppValidators.IsValidName(wgApp.Name))
        {
            return new ReconcileWgEasyResult(false, false, "Invalid WireGuard app configuration.");
        }

        var prefix = DockerCommandService.DockerPrefix(server);
        var wgPath = $"/opt/devopstools/apps/{wgApp.Name}";
        var wgEnvPath = $"{wgPath}/.env";
        var wgComposePath = $"{wgPath}/docker-compose.yml";

        logs.AppendLine($"Updating WireGuard '{wgApp.Name}' configuration (WG_DEFAULT_DNS={targetDns}, network={AppComposeGenerator.VpnNetworkName} @ {AppComposeGenerator.WgEasyVpnStaticIp})...");

        var existingEnv = AppCatalogRegistry.NormalizeEnvPasswordHash(
            secretProtector.UnprotectOptional(wgApp.EncryptedEnvVars) ?? string.Empty);
        var updatedEnv = AppCatalogRegistry.UpsertEnvVar(existingEnv, "WG_DEFAULT_DNS", targetDns);
        if (AppCatalogRegistry.GetEnvVar(updatedEnv, "INSECURE") is null)
        {
            updatedEnv = AppCatalogRegistry.UpsertEnvVar(updatedEnv, "INSECURE", "true");
        }
        wgApp.EncryptedEnvVars = secretProtector.ProtectOptional(updatedEnv);

        await ssh.RunCommandAsync(
            server,
            $"if [ ! -d '{wgPath}' ]; then {prefix}mkdir -p '{wgPath}/data' && {prefix}chown -R \"$(id -u):$(id -g)\" '{wgPath}'; fi",
            ct);

        await ssh.WriteFileAsync(server, wgEnvPath, updatedEnv, ct);
        await ssh.RunCommandAsync(server, $"chmod 600 '{wgEnvPath}'", ct);

        if (wgTemplate.AttachSharedNetwork)
        {
            await ssh.RunCommandAsync(server, AppComposeGenerator.BuildEnsureNetworkCommand(prefix), ct);
        }
        await ssh.RunCommandAsync(server, AppComposeGenerator.BuildEnsureVpnNetworkCommand(prefix), ct);

        var extraPorts = AppCatalogRegistry.ParseExtraPorts(wgApp.ExtraPortsJson);
        var wgComposeYaml = AppComposeGenerator.GenerateCatalogAppCompose(wgApp, wgTemplate, extraPorts, updatedEnv);
        await ssh.WriteFileAsync(server, wgComposePath, wgComposeYaml, ct);

        if (!wgTemplate.AttachSharedNetwork && !string.IsNullOrEmpty(wgApp.Domain))
        {
            await ssh.RunCommandAsync(server, AppComposeGenerator.BuildConnectCaddyToVpnNetworkCommand(prefix), ct);
        }

        // Recreate wg-easy atomically in a single SIGHUP-safe SSH command while keeping ./data (/etc/wireguard) intact.
        // Even if the active VPN tunnel drops during docker rm -f, the remote shell completes docker compose up -d.
        var recreateCmd = hostOps.BuildAtomicRecreateCommand(prefix, wgApp.Name, wgComposePath);
        using var recreateCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        recreateCts.CancelAfter(TimeSpan.FromSeconds(30));

        try
        {
            var upRes = await ssh.RunCommandAsync(server, recreateCmd, recreateCts.Token);

            if (upRes.ExitCode != 0)
            {
                var err = string.IsNullOrWhiteSpace(upRes.StdErr) ? upRes.StdOut.Trim() : upRes.StdErr.Trim();
                logs.AppendLine($"WARNING: Failed to recreate '{wgApp.Name}': {err}");
                return new ReconcileWgEasyResult(false, false, err);
            }

            wgApp.LastDeployStatus = "Running";
            logs.AppendLine($"Recreated '{wgApp.Name}' non-destructively with WG_DEFAULT_DNS={targetDns} (existing WireGuard peers & keys preserved).");
            return new ReconcileWgEasyResult(true, false, null);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            wgApp.LastDeployStatus = "Running";
            logs.AppendLine($"NOTE: SSH connection was interrupted while recreating '{wgApp.Name}' ({ex.Message}). The atomic recreate command continues on the server; reconnect your VPN client if connected through this tunnel.");
            return new ReconcileWgEasyResult(true, true, null);
        }
    }
}
