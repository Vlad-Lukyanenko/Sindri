using System.Text;
using Microsoft.EntityFrameworkCore;
using Sindri.Application.Common;
using Sindri.Application.Features.Audit;

namespace Sindri.Application.Features.Apps;

/// <summary>
/// Safely stops and removes an installed application (Catalog, Custom Compose, or Dockerfile),
/// enforces protected-container guards, cleans up UFW rules, and reverts WireGuard DNS when
/// the last AdGuard Home instance on a server is uninstalled.
/// </summary>
public sealed class DeleteAppHandler(
    AppDbContext db,
    ISecretProtector secretProtector,
    ISshRunner ssh,
    DockerCommandService docker,
    IAppHostOperations hostOps,
    AppDeploymentLock deploymentLock,
    IMemoryCache cache,
    IAuditService audit,
    AdGuardWireGuardService adGuardWireGuard)
{
    public async Task ExecuteAsync(
        Guid userId,
        Guid serverId,
        Guid appId,
        bool removeVolumes,
        CancellationToken ct)
    {
        if (!await db.WebApps.AnyAsync(a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId, ct))
        {
            throw new NotFoundException("Application not found.");
        }

        using var operation = deploymentLock.TryAcquire(appId);
        if (operation is null || await deploymentLock.HasActiveDeploymentAsync(db, appId, ct))
        {
            throw new ConflictException("Another operation is in progress for this application.");
        }

        var app = await db.WebApps
            .Include(a => a.Server)
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId, ct);

        if (app is null)
        {
            throw new NotFoundException("Application not found.");
        }

        if (!WebAppValidators.IsValidName(app.Name))
        {
            throw new BadRequestException("Invalid application name.");
        }

        var primaryContainer = DeveloperToolsCatalog.PrimaryContainerName(app.Name, app.TemplateId);
        if (await docker.IsContainerProtectedAsync(app.Server, primaryContainer, ct))
        {
            throw new ForbiddenException("Cannot uninstall or remove a protected core container (sindri.protected=true).");
        }

        var prefix = DockerCommandService.DockerPrefix(app.Server);
        var appPath = $"/opt/devopstools/apps/{app.Name}";
        var composeFile = $"{appPath}/docker-compose.devopstools.yml";

        try
        {
            if (AppValidationHelper.IsCatalogApp(app))
            {
                await UninstallCatalogAppAsync(userId, serverId, app, prefix, appPath, removeVolumes, ct);
                return;
            }

            if (app.DeploymentMode != AppDeploymentMode.Dockerfile)
            {
                await DeleteCustomComposeAppAsync(userId, app, prefix, appPath, removeVolumes, ct);
                return;
            }

            var downCmd = $"if [ -f '{composeFile}' ]; then {prefix}docker compose --progress plain -f '{composeFile}' down --rmi local; fi";
            var downResult = await ssh.RunCommandAsync(app.Server, downCmd, ct);
            if (downResult.ExitCode != 0)
            {
                var err = string.IsNullOrWhiteSpace(downResult.StdErr)
                    ? $"docker compose down failed (exit {downResult.ExitCode})"
                    : downResult.StdErr.Trim();
                throw new UpstreamException(err);
            }

            var imageName = AppComposeGenerator.GetAppImageName(app.Name);
            await ssh.RunCommandAsync(app.Server, $"{prefix}docker rmi -f '{imageName}:previous' 2>/dev/null || true", ct);

            var rmCmd = $"{prefix}rm -rf '{appPath}'";
            await ssh.RunCommandAsync(app.Server, rmCmd, ct);

            await RemoveUpdateStatusAsync(app, ct);
            db.WebApps.Remove(app);
            await db.SaveChangesAsync(ct);
            OverviewCache.Invalidate(cache, userId);

            await audit.LogAsync(new AuditEvent(
                AuditCategories.App,
                AuditActions.AppDelete,
                AuditTargetTypes.Application,
                app.Id.ToString(),
                app.Name,
                AuditDetails.Combine(app.DeploymentMode.ToString(), removeVolumes ? "volumes removed" : "volumes preserved")));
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

    private async Task UninstallCatalogAppAsync(
        Guid userId,
        Guid serverId,
        WebApp app,
        string prefix,
        string appPath,
        bool removeVolumes,
        CancellationToken ct)
    {
        var uninstallStartedAt = DateTime.UtcNow;
        var templateName = AppCatalogRegistry.GetById(app.TemplateId)?.Name ?? app.Name;
        var catalogComposePath = $"{appPath}/docker-compose.yml";
        // Retained databases still use the credentials from the original .env.
        var preserveEnv = app.TemplateId == AppCatalogRegistry.ZiplineTemplateId || DeveloperToolsCatalog.Matches(app.TemplateId);
        var removeEnv = preserveEnv ? "" : $" '{appPath}/.env'";
        var cleanupStep = removeVolumes
            ? $"  {prefix}rm -rf '{appPath}'"
            : $"  {prefix}rm -f '{catalogComposePath}'{removeEnv}";
        var removeCatalogCmd = string.Join('\n',
        [
            "trap '' HUP",
            "(",
            "  trap '' HUP",
            $"  if [ -f '{catalogComposePath}' ]; then {prefix}docker compose --progress plain -f '{catalogComposePath}' down >/dev/null 2>&1 || true; fi",
            $"  {prefix}docker rm -f '{app.Name}' >/dev/null 2>&1 || true",
            cleanupStep,
            ") </dev/null >/dev/null 2>&1"
        ]);

        if (OpenClawCatalog.Matches(app))
        {
            var uninstall = await ssh.RunCommandAsync(app.Server,
                OpenClawCatalog.StopCommand(prefix, app.Name) + "\n" +
                $"if [ -f '{catalogComposePath}' ]; then {prefix}docker compose --env-file /dev/null -f '{catalogComposePath}' down || exit 1; fi\n" +
                OpenClawCatalog.CleanupCommand(prefix, app.Name) + "\n" + cleanupStep, ct);
            if (uninstall.ExitCode != 0)
            {
                throw new UpstreamException("Could not remove the OpenClaw network or container.");
            }
        }
        else if (DeveloperToolsCatalog.Matches(app.TemplateId))
        {
            var uninstall = await ssh.RunCommandAsync(app.Server,
                $"if [ -f '{catalogComposePath}' ]; then {prefix}docker compose -f '{catalogComposePath}' down || exit 1; fi\n" +
                cleanupStep, ct);
            if (uninstall.ExitCode != 0)
            {
                throw new UpstreamException("Could not remove the application's Docker Compose stack.");
            }
        }
        else
        {
            await ssh.RunCommandAsync(app.Server, removeCatalogCmd, ct);
        }

        var extraPorts = AppCatalogRegistry.ParseExtraPorts(app.ExtraPortsJson);
        if (extraPorts.Count > 0)
        {
            var appliedRules = await hostOps.ApplyUfwRulesAsync(
                app.Server,
                extraPorts.Select(p => (p.HostPort, p.Protocol)).ToList(),
                allow: false,
                ct);
            if (appliedRules.Count > 0)
            {
                await audit.LogAsync(new AuditEvent(
                    AuditCategories.Firewall,
                    AuditActions.FirewallRuleDelete,
                    AuditTargetTypes.FirewallRule,
                    app.Server.Id.ToString(),
                    app.Server.Name,
                    string.Join(", ", appliedRules)));
            }
        }

        var isDeletingAdGuard = AppValidationHelper.IsAdGuardHomeApp(app);
        var deletedAppName = app.Name;
        var deletedAppImage = app.DockerImage;
        await RemoveUpdateStatusAsync(app, ct);
        db.WebApps.Remove(app);

        db.DeploymentRecords.Add(new DeploymentRecord
        {
            Id = Guid.NewGuid(),
            WebAppId = null,
            ServerId = serverId,
            AppName = deletedAppName,
            SourceType = "Catalog",
            CatalogImage = deletedAppImage,
            Status = "Uninstalled",
            Branch = null,
            CommitHash = null,
            CommitMessage = removeVolumes
                ? $"Uninstalled {templateName} and deleted persistent data"
                : $"Uninstalled {templateName} (persistent data preserved)",
            Logs = removeVolumes
                ? $"Uninstalled {templateName} ({deletedAppName}) and removed persistent data under {appPath}."
                : $"Uninstalled {templateName} ({deletedAppName}) while preserving persistent data under {appPath}.",
            StartedAt = uninstallStartedAt,
            FinishedAt = DateTime.UtcNow
        });

        if (isDeletingAdGuard)
        {
            var hasOtherAdGuard = await db.WebApps
                .AnyAsync(a => a.ServerId == serverId
                    && a.Id != app.Id
                    && a.SourceType == "Catalog"
                    && a.TemplateId == AppCatalogRegistry.AdGuardHomeTemplateId, ct);

            if (!hasOtherAdGuard)
            {
                var wgApps = await db.WebApps
                    .Where(a => a.ServerId == serverId
                        && a.SourceType == "Catalog"
                        && a.TemplateId == AppCatalogRegistry.WgEasyTemplateId)
                    .ToListAsync(ct);

                foreach (var wgApp in wgApps)
                {
                    var currentEnv = secretProtector.UnprotectOptional(wgApp.EncryptedEnvVars);
                    var currentDns = AppCatalogRegistry.GetEnvVar(currentEnv, "WG_DEFAULT_DNS");
                    if (string.Equals(currentDns, AppComposeGenerator.AdGuardVpnStaticIp, StringComparison.Ordinal))
                    {
                        var revertStarted = DateTime.UtcNow;
                        var revertLogs = new StringBuilder();
                        revertLogs.AppendLine($"AdGuard Home '{app.Name}' removed. Reverting WireGuard '{wgApp.Name}' WG_DEFAULT_DNS to {AppCatalogRegistry.FallbackPublicDns}...");

                        var revertResult = await adGuardWireGuard.ReconcileWgEasyDnsAsync(
                            app.Server,
                            wgApp,
                            AppCatalogRegistry.FallbackPublicDns,
                            revertLogs,
                            ct);

                        db.DeploymentRecords.Add(new DeploymentRecord
                        {
                            Id = Guid.NewGuid(),
                            WebAppId = wgApp.Id,
                            ServerId = serverId,
                            AppName = wgApp.Name,
                            SourceType = "Catalog",
                            CatalogImage = wgApp.DockerImage,
                            Status = revertResult.Success ? "Success" : "Failed",
                            Branch = null,
                            CommitHash = null,
                            CommitMessage = $"Reverted WG_DEFAULT_DNS to {AppCatalogRegistry.FallbackPublicDns} after AdGuard Home removal",
                            Logs = revertLogs.ToString().TrimEnd(),
                            StartedAt = revertStarted,
                            FinishedAt = DateTime.UtcNow
                        });
                    }
                }
            }
        }

        await db.SaveChangesAsync(ct);
        OverviewCache.Invalidate(cache, userId);

        await audit.LogAsync(new AuditEvent(
            AuditCategories.App,
            AuditActions.AppUninstall,
            AuditTargetTypes.Application,
            app.Id.ToString(),
            app.Name,
            AuditDetails.Combine(templateName, removeVolumes ? "volumes removed" : "volumes preserved")));
    }

    private async Task DeleteCustomComposeAppAsync(
        Guid userId,
        WebApp app,
        string prefix,
        string appPath,
        bool removeVolumes,
        CancellationToken ct)
    {
        var removalFile = CustomAppCompose.Quote($"{appPath}/{CustomAppCompose.RemovalFileName}");
        var protectedContainers = await ssh.RunCommandAsync(app.Server, $"""
            if [ -f {removalFile} ]; then
              {prefix}docker ps -aq --filter 'label=com.docker.compose.project={app.Name}' --filter 'label=sindri.protected=true'
            fi
            """, ct);
        if (protectedContainers.ExitCode != 0)
        {
            throw new UpstreamException("Could not check the Compose project's containers.");
        }
        if (!string.IsNullOrWhiteSpace(protectedContainers.StdOut))
        {
            throw new ForbiddenException("Cannot uninstall a project with a protected container.");
        }

        var removeData = removeVolumes ? " --volumes" : string.Empty;
        var compose = CustomAppCompose.BuildPrefix(prefix, app);
        var down = await ssh.RunCommandAsync(app.Server,
            $"if [ -f {removalFile} ]; then {compose} --env-file /dev/null -f {removalFile} down --remove-orphans{removeData}; fi", ct);
        if (down.ExitCode != 0)
        {
            throw new UpstreamException(down.StdErr.Trim());
        }

        if (removeVolumes)
        {
            var cleanup = await ssh.RunCommandAsync(app.Server, $"{prefix}rm -rf -- '{appPath}'", ct);
            if (cleanup.ExitCode != 0)
            {
                throw new UpstreamException("Could not remove the Compose project directory.");
            }
        }

        await RemoveUpdateStatusAsync(app, ct);
        db.WebApps.Remove(app);
        await db.SaveChangesAsync(ct);
        OverviewCache.Invalidate(cache, userId);

        await audit.LogAsync(new AuditEvent(
            AuditCategories.App,
            AuditActions.AppDelete,
            AuditTargetTypes.Application,
            app.Id.ToString(),
            app.Name,
            AuditDetails.Combine(app.DeploymentMode.ToString(), removeVolumes ? "volumes removed" : "volumes preserved")));
    }

    private async Task RemoveUpdateStatusAsync(WebApp app, CancellationToken ct)
    {
        var status = await db.AppUpdateStatuses.SingleOrDefaultAsync(
            item => item.ServerId == app.ServerId && item.AppName == app.Name, ct);
        if (status is not null)
        {
            db.AppUpdateStatuses.Remove(status);
        }
    }
}
