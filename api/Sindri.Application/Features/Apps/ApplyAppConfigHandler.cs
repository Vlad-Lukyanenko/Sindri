using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sindri.Application.Common;
using Sindri.Application.Features.Audit;

namespace Sindri.Application.Features.Apps;

/// <summary>
/// Persists updated application settings and immediately applies them on the target VM
/// (or queues a background deployment for GitCompose/InlineCompose when Compose YAML was not edited).
/// </summary>
public sealed class ApplyAppConfigHandler(
    AppDbContext db,
    ISecretProtector secretProtector,
    ISshRunner ssh,
    IAppHostOperations hostOps,
    AppDeploymentLock deploymentLock,
    IMemoryCache cache,
    IAuditService audit,
    AppQueryService appQueries)
{
    public async Task<ApplyAppConfigResult> ExecuteAsync(
        Guid userId,
        Guid serverId,
        Guid appId,
        UpdateWebAppRequest request,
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

        var isCatalog = AppValidationHelper.IsCatalogApp(app);
        var catalogTemplate = isCatalog ? AppCatalogRegistry.GetById(app.TemplateId) : null;
        var branch = string.IsNullOrWhiteSpace(request.Branch)
            ? (app.DeploymentMode == AppDeploymentMode.GitCompose ? app.Branch : "main")
            : request.Branch.Trim();
        var dockerfile = string.IsNullOrWhiteSpace(request.DockerfilePath) ? "Dockerfile" : request.DockerfilePath.Trim();
        var domain = string.IsNullOrWhiteSpace(request.Domain) ? null : request.Domain.Trim().ToLowerInvariant();
        if (catalogTemplate?.RequireDomain == true && string.IsNullOrEmpty(domain))
        {
            throw new BadRequestException($"A custom domain is required for {catalogTemplate.Name}.");
        }

        var allowHostPort = app.DeploymentMode == AppDeploymentMode.Dockerfile
            && (catalogTemplate is null || catalogTemplate.ExposeHostWebPort);
        var hostPort = allowHostPort && string.IsNullOrEmpty(domain) ? request.HostPort : null;

        var targetService = CustomAppCompose.NormalizeTarget(request.TargetServiceName ?? app.TargetServiceName);
        var validationError = isCatalog
            ? AppValidationHelper.ValidateCatalogUpdateFields(catalogTemplate, domain, request.InternalPort, hostPort)
            : AppValidationHelper.ValidateFields(app.Name, request.RepoUrl ?? app.RepoUrl, branch, dockerfile, domain, request.ContainerPort ?? request.InternalPort,
                hostPort, app.DeploymentMode, CustomAppCompose.NormalizePath(request.ComposeFilePath ?? app.ComposeFilePath),
                request.ComposeContent ?? app.ComposeContent,
                targetService);
        if (validationError is not null)
        {
            throw new BadRequestException(validationError);
        }

        if (request.ComposeContent is not null)
        {
            var composeError = CustomAppCompose.ValidateContent(request.ComposeContent, targetService, domain);
            if (composeError is not null)
            {
                throw new BadRequestException(composeError);
            }

            var managedCompose = isCatalog && catalogTemplate is not null
                ? AppComposeGenerator.GenerateCatalogAppCompose(app, catalogTemplate,
                    AppCatalogRegistry.ParseExtraPorts(app.ExtraPortsJson),
                    secretProtector.UnprotectOptional(app.EncryptedEnvVars))
                : !isCatalog && app.DeploymentMode == AppDeploymentMode.Dockerfile
                    ? AppComposeGenerator.GenerateAppCompose(app)
                    : null;
            if (managedCompose is not null)
            {
                var managedError = ManagedComposeEditor.Validate(managedCompose, request.ComposeContent, app.Name);
                if (managedError is not null)
                {
                    throw new BadRequestException(managedError);
                }
            }
        }

        var portConflict = await AppValidationHelper.FindConflictingHostPortAppAsync(db, serverId, hostPort, appId, ct);
        if (portConflict is not null)
        {
            throw new ConflictException($"Host port {hostPort} is already assigned to application '{portConflict}' on this server.");
        }

        if (app.DeploymentMode != AppDeploymentMode.Dockerfile && !app.Server.DockerInstalled)
        {
            throw new BadRequestException("Docker must be installed on this server before applying Compose settings.");
        }

        var routingChanged = !string.Equals(app.Domain, domain, StringComparison.OrdinalIgnoreCase)
            || (isCatalog ? app.InternalPort != request.InternalPort : app.ContainerPort != request.ContainerPort)
            || app.HostPort != hostPort;
        var composeEdited = request.ComposeContent is not null;
        var previousEnv = secretProtector.UnprotectOptional(app.EncryptedEnvVars);
        var configDetails = AuditDetails.Combine(
            AuditDetails.DescribeEnvChanges(previousEnv, request.EnvVars),
            composeEdited ? "Compose updated" : null);
        AppValidationHelper.ApplyUpdateToEntity(app, request, branch, dockerfile, domain, hostPort, isCatalog, secretProtector);

        if (app.DeploymentMode != AppDeploymentMode.Dockerfile && !composeEdited)
        {
            var deployment = DeployAppHandler.QueueDeployment(db, app, "Configuration update queued.");
            await db.SaveChangesAsync(ct);
            OverviewCache.Invalidate(cache, userId);

            await audit.LogAsync(new AuditEvent(
                AuditCategories.Config,
                AuditActions.AppConfigApply,
                AuditTargetTypes.Application,
                app.Id.ToString(),
                app.Name,
                AuditDetails.Combine("Configuration update queued", configDetails)));

            return new ApplyAppConfigResult(WebAppSummaryDto.FromEntity(app), deployment.Id);
        }

        await db.SaveChangesAsync(ct);

        try
        {
            if (isCatalog)
            {
                var summary = await ApplyCatalogConfigAsync(app, composeEdited, routingChanged, configDetails, ct);
                return new ApplyAppConfigResult(summary);
            }

            if (app.DeploymentMode != AppDeploymentMode.Dockerfile)
            {
                var summary = await ApplyCustomComposeAsync(app, request.ComposeContent!, routingChanged, configDetails, ct);
                return new ApplyAppConfigResult(summary);
            }

            var dockerfileSummary = await ApplyDockerfileConfigAsync(app, composeEdited, routingChanged, configDetails, ct);
            return new ApplyAppConfigResult(dockerfileSummary);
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

    private async Task<WebAppSummaryDto> ApplyCatalogConfigAsync(
        WebApp app,
        bool composeEdited,
        bool routingChanged,
        string? configDetails,
        CancellationToken ct)
    {
        var server = app.Server;
        var prefix = DockerCommandService.DockerPrefix(server);
        var appPath = $"/opt/devopstools/apps/{app.Name}";
        var envPath = $"{appPath}/.env";

        var template = AppCatalogRegistry.GetById(app.TemplateId);
        if (template is null)
        {
            throw new BadRequestException($"Unknown catalog template '{app.TemplateId}'.");
        }

        var mkdirRes = await ssh.RunCommandAsync(
            server,
            $"if [ ! -d '{appPath}' ]; then {prefix}mkdir -p '{appPath}' && {prefix}chown -R \"$(id -u):$(id -g)\" '{appPath}'; fi",
            ct);
        if (mkdirRes.ExitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(mkdirRes.StdErr)
                ? $"Failed to prepare app directory '{appPath}' (exit {mkdirRes.ExitCode})."
                : mkdirRes.StdErr.Trim();
            throw new UpstreamException(err);
        }

        var envVarsCatalog = AppCatalogRegistry.NormalizeEnvPasswordHash(
            secretProtector.UnprotectOptional(app.EncryptedEnvVars) ?? string.Empty);
        if (AppValidationHelper.IsWgEasyApp(app) && AppCatalogRegistry.GetEnvVar(envVarsCatalog, "INSECURE") is null)
        {
            envVarsCatalog = AppCatalogRegistry.UpsertEnvVar(envVarsCatalog, "INSECURE", "true");
        }
        if (AppValidationHelper.IsNextcloudApp(app))
        {
            var trustedDomains = !string.IsNullOrEmpty(app.Domain) ? app.Domain : server.Host;
            envVarsCatalog = AppCatalogRegistry.UpsertEnvVar(envVarsCatalog, "NEXTCLOUD_TRUSTED_DOMAINS", trustedDomains);
            if (!string.IsNullOrEmpty(app.Domain))
            {
                envVarsCatalog = AppCatalogRegistry.UpsertEnvVar(envVarsCatalog, "OVERWRITEPROTOCOL", "https");
                envVarsCatalog = AppCatalogRegistry.UpsertEnvVar(envVarsCatalog, "OVERWRITECLIURL", $"https://{app.Domain}");
            }
            else
            {
                envVarsCatalog = AppCatalogRegistry.RemoveEnvVar(envVarsCatalog, "OVERWRITEPROTOCOL");
                envVarsCatalog = AppCatalogRegistry.RemoveEnvVar(envVarsCatalog, "OVERWRITECLIURL");
            }
        }
        if (AppValidationHelper.IsMattermostApp(app))
        {
            var siteUrl = !string.IsNullOrEmpty(app.Domain)
                ? $"https://{app.Domain}"
                : $"http://{server.Host}:{app.HostPort ?? app.InternalPort}";
            envVarsCatalog = AppCatalogRegistry.UpsertEnvVar(envVarsCatalog, "MM_SERVICESETTINGS_SITEURL", siteUrl);
            var mmPermCmd =
                $"{prefix}mkdir -p '{appPath}/mattermost/config' '{appPath}/mattermost/data' '{appPath}/mattermost/logs' '{appPath}/mattermost/plugins' '{appPath}/mattermost/client/plugins' '{appPath}/mattermost/bleve-indexes' '{appPath}/postgres' && {prefix}chown -R 2000:2000 '{appPath}/mattermost'";
            var mmPermRes = await ssh.RunCommandAsync(server, mmPermCmd, ct);
            if (mmPermRes.ExitCode != 0)
            {
                var err = string.IsNullOrWhiteSpace(mmPermRes.StdErr)
                    ? $"Failed to set Mattermost directory permissions under '{appPath}/mattermost' (exit {mmPermRes.ExitCode})."
                    : mmPermRes.StdErr.Trim();
                throw new UpstreamException(err);
            }
        }
        if (AppValidationHelper.IsMatrixApp(app))
        {
            if (!string.IsNullOrEmpty(app.Domain))
            {
                envVarsCatalog = AppCatalogRegistry.UpsertEnvVar(envVarsCatalog, "SYNAPSE_SERVER_NAME", app.Domain);
            }
            var matrixPermCmd = $"{prefix}mkdir -p '{appPath}/data' && {prefix}chown -R 991:991 '{appPath}/data'";
            var matrixPermRes = await ssh.RunCommandAsync(server, matrixPermCmd, ct);
            if (matrixPermRes.ExitCode != 0)
            {
                var err = string.IsNullOrWhiteSpace(matrixPermRes.StdErr)
                    ? $"Failed to set Matrix directory permissions under '{appPath}/data' (exit {matrixPermRes.ExitCode})."
                    : matrixPermRes.StdErr.Trim();
                throw new UpstreamException(err);
            }
        }
        if (OpenClawCatalog.Matches(app))
        {
            envVarsCatalog = await OpenClawCatalog.ReconfigureAsync(ssh, server, app, envVarsCatalog, ct);
        }
        app.EncryptedEnvVars = secretProtector.ProtectOptional(envVarsCatalog);
        await hostOps.WriteCatalogEnvAsync(server, template.Id, envPath, envVarsCatalog, ct);

        var needsSharedNetwork = template.AttachSharedNetwork
            && ((!AppValidationHelper.IsNextcloudApp(app) && !AppValidationHelper.IsMattermostApp(app)) || !string.IsNullOrEmpty(app.Domain));
        if (needsSharedNetwork)
        {
            await ssh.RunCommandAsync(server, AppComposeGenerator.BuildEnsureNetworkCommand(prefix), ct);
        }
        if (!string.IsNullOrWhiteSpace(template.VpnStaticIp))
        {
            await ssh.RunCommandAsync(server, AppComposeGenerator.BuildEnsureVpnNetworkCommand(prefix), ct);
        }

        var extraPorts = AppCatalogRegistry.ParseExtraPorts(app.ExtraPortsJson);
        var catalogComposePath = $"{appPath}/docker-compose.yml";
        var catalogComposeYaml = AppComposeGenerator.GenerateCatalogAppCompose(app, template, extraPorts, envVarsCatalog);
        if (!string.IsNullOrWhiteSpace(app.ComposeContent))
        {
            catalogComposeYaml = ManagedComposeEditor.Merge(
                catalogComposeYaml,
                app.ComposeContent,
                app.Name,
                updateManagedEnvironment: !composeEdited || routingChanged,
                routingChanged);
        }
        await ssh.WritePrivateFileAsync(server, catalogComposePath, catalogComposeYaml, ct);

        if (!template.AttachSharedNetwork && !string.IsNullOrWhiteSpace(template.VpnStaticIp) && !string.IsNullOrEmpty(app.Domain))
        {
            await ssh.RunCommandAsync(server, AppComposeGenerator.BuildConnectCaddyToVpnNetworkCommand(prefix), ct);
        }

        var catalogUpCmd = OpenClawCatalog.Matches(app)
            ? OpenClawCatalog.StartCommand(prefix, app.Name)
            : hostOps.BuildAtomicRecreateCommand(prefix, app.Name, catalogComposePath);
        if (AppValidationHelper.IsWgEasyApp(app))
        {
            using var recreateCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            recreateCts.CancelAfter(TimeSpan.FromSeconds(30));
            try
            {
                var runResult = await ssh.RunCommandAsync(server, catalogUpCmd, recreateCts.Token);
                if (runResult.ExitCode != 0)
                {
                    var err = string.IsNullOrWhiteSpace(runResult.StdErr)
                        ? (string.IsNullOrWhiteSpace(runResult.StdOut)
                            ? $"Failed to recreate container (exit {runResult.ExitCode})."
                            : runResult.StdOut.Trim())
                        : runResult.StdErr.Trim();
                    throw new BadRequestException(err);
                }
            }
            catch (BadRequestException)
            {
                throw;
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // Active VPN/SSH session may drop while the atomic recreate finishes on the server.
            }
        }
        else
        {
            var runResult = await ssh.RunCommandAsync(server, catalogUpCmd, ct);
            if (runResult.ExitCode != 0)
            {
                var err = string.IsNullOrWhiteSpace(runResult.StdErr)
                    ? (string.IsNullOrWhiteSpace(runResult.StdOut)
                        ? $"Failed to recreate container (exit {runResult.ExitCode})."
                        : runResult.StdOut.Trim())
                    : runResult.StdErr.Trim();
                throw new BadRequestException(err);
            }
        }

        app.LastDeployStatus = "Running";
        await db.SaveChangesAsync(ct);

        if (routingChanged)
        {
            var reloadError = await hostOps.ReloadCaddyAsync(server, ct);
            if (reloadError is not null)
            {
                throw new UpstreamException(reloadError);
            }
        }

        await audit.LogAsync(new AuditEvent(
            AuditCategories.Config,
            AuditActions.AppConfigApply,
            AuditTargetTypes.Application,
            app.Id.ToString(),
            app.Name,
            configDetails));

        await appQueries.RefreshServerCacheBestEffortAsync(server, ct);
        return appQueries.BuildSummaries([app]).Single();
    }

    private async Task<WebAppSummaryDto> ApplyDockerfileConfigAsync(
        WebApp app,
        bool composeEdited,
        bool routingChanged,
        string? configDetails,
        CancellationToken ct)
    {
        var server = app.Server;
        var prefix = DockerCommandService.DockerPrefix(server);
        var appPath = $"/opt/devopstools/apps/{app.Name}";
        var envPath = $"{appPath}/.env";
        var imageName = $"{AppComposeGenerator.GetAppImageName(app.Name)}:latest";
        var composePath = $"{appPath}/docker-compose.devopstools.yml";

        if (app.ComposeContent is null)
        {
            var inspectResult = await ssh.RunCommandAsync(
                server,
                $"{prefix}docker image inspect '{imageName}' >/dev/null 2>&1",
                ct);

            if (inspectResult.ExitCode != 0)
            {
                throw new BadRequestException("Local Docker image not found. Please run a full Redeploy.");
            }
        }

        var mkdirResult = await ssh.RunCommandAsync(
            server,
            $"if [ ! -d '{appPath}' ]; then {prefix}mkdir -p '{appPath}' && {prefix}chown -R \"$(id -u):$(id -g)\" '{appPath}'; fi",
            ct);
        if (mkdirResult.ExitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(mkdirResult.StdErr)
                ? $"Failed to prepare app directory '{appPath}' (exit {mkdirResult.ExitCode})."
                : mkdirResult.StdErr.Trim();
            throw new UpstreamException(err);
        }

        var envVars = secretProtector.UnprotectOptional(app.EncryptedEnvVars) ?? string.Empty;
        await ssh.WritePrivateFileAsync(server, envPath, envVars, ct);
        await ssh.RunCommandAsync(server, $"chmod 600 '{envPath}'", ct);

        await GitPortDetector.ResolveAsync(ssh, server, app, prefix, imageName,
            $"{appPath}/{app.DockerfilePath}", ct);
        var composeYaml = AppComposeGenerator.GenerateAppCompose(app);
        if (!string.IsNullOrWhiteSpace(app.ComposeContent))
        {
            composeYaml = ManagedComposeEditor.Merge(
                composeYaml,
                app.ComposeContent,
                app.Name,
                updateManagedEnvironment: !composeEdited || routingChanged,
                routingChanged);
        }
        await ssh.WritePrivateFileAsync(server, composePath, composeYaml, ct);

        await ssh.RunCommandAsync(server, AppComposeGenerator.BuildEnsureNetworkCommand(prefix), ct);

        var upCmd = $"{prefix}docker compose --progress plain --env-file '{envPath}' -f '{composePath}' up -d --no-build --remove-orphans --force-recreate";
        var upResult = await ssh.RunCommandAsync(server, upCmd, ct);
        if (upResult.ExitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(upResult.StdErr)
                ? (string.IsNullOrWhiteSpace(upResult.StdOut)
                    ? $"Failed to recreate container (exit {upResult.ExitCode})."
                    : upResult.StdOut.Trim())
                : upResult.StdErr.Trim();
            throw new BadRequestException(err);
        }

        if (routingChanged)
        {
            var reloadError = await hostOps.ReloadCaddyAsync(server, ct);
            if (reloadError is not null)
            {
                throw new UpstreamException(reloadError);
            }
        }

        app.LastDeployStatus = "Running";
        await db.SaveChangesAsync(ct);

        await audit.LogAsync(new AuditEvent(
            AuditCategories.Config,
            AuditActions.AppConfigApply,
            AuditTargetTypes.Application,
            app.Id.ToString(),
            app.Name,
            configDetails));

        await appQueries.RefreshServerCacheBestEffortAsync(server, ct);
        return WebAppSummaryDto.FromEntity(app);
    }

    private async Task<WebAppSummaryDto> ApplyCustomComposeAsync(
        WebApp app,
        string composeContent,
        bool routingChanged,
        string? configDetails,
        CancellationToken ct)
    {
        var server = app.Server;
        var prefix = DockerCommandService.DockerPrefix(server);
        var appPath = $"/opt/devopstools/apps/{app.Name}";
        var isInline = app.DeploymentMode == AppDeploymentMode.InlineCompose;
        var relativePath = isInline
            ? CustomAppCompose.DefaultFileName
            : CustomAppCompose.NormalizePath(app.ComposeFilePath);
        var repoPath = app.DeploymentMode == AppDeploymentMode.GitCompose ? $"{appPath}/repo" : appPath;
        var baseFile = $"{repoPath}/{relativePath}";
        var workingDirectory = Path.GetDirectoryName(baseFile)!;
        var envPath = $"{workingDirectory}/.env";

        await ssh.WritePrivateFileAsync(server, envPath,
            secretProtector.UnprotectOptional(app.EncryptedEnvVars) ?? string.Empty, ct);
        await ssh.RunCommandAsync(server, $"chmod 600 {CustomAppCompose.Quote(envPath)}", ct);
        await ssh.WritePrivateFileAsync(server, baseFile, composeContent, ct);

        var compose = $"cd {CustomAppCompose.Quote(workingDirectory)} && {CustomAppCompose.BuildPrefix(prefix, app)} " +
            $"--env-file .env -f {CustomAppCompose.Quote(baseFile)}";
        var modelResult = await ssh.RunCommandAsync(server,
            $"{compose} config --format json --no-env-resolution", ct);
        if (modelResult.ExitCode != 0)
        {
            throw new BadRequestException("Compose configuration is invalid. Check the YAML and required .env variables.");
        }

        JsonDocument model;
        try
        {
            model = JsonDocument.Parse(modelResult.StdOut);
        }
        catch (JsonException)
        {
            throw new BadRequestException("Docker Compose returned an invalid configuration model.");
        }

        using (model)
        {
            if (!model.RootElement.TryGetProperty("services", out var services) || !services.EnumerateObject().Any())
            {
                throw new BadRequestException("The Compose file must define at least one active service.");
            }

            if (app.Domain is not null)
            {
                if (app.TargetServiceName is null || !services.TryGetProperty(app.TargetServiceName, out var service))
                {
                    throw new BadRequestException($"The Compose project has no active service named '{app.TargetServiceName}'.");
                }

                var overridePath = $"{appPath}/{CustomAppCompose.OverrideFileName}";
                await ssh.WritePrivateFileAsync(server, overridePath,
                    CustomAppCompose.GenerateRoutingOverride(app, model.RootElement, service), ct);
                compose += $" -f {CustomAppCompose.Quote(overridePath)}";
                var network = await ssh.RunCommandAsync(server,
                    AppComposeGenerator.BuildEnsureNetworkCommand(prefix), ct);
                if (network.ExitCode != 0)
                {
                    throw new UpstreamException($"Failed to ensure network '{AppComposeGenerator.SharedNetworkName}'.");
                }
            }

            var validate = await ssh.RunCommandAsync(server, $"{compose} config --quiet", ct);
            if (validate.ExitCode != 0)
            {
                throw new BadRequestException("Compose validation failed after applying Sindri routing settings.");
            }

            var removalPath = $"{appPath}/{CustomAppCompose.RemovalFileName}";
            var removal = CustomAppCompose.GenerateRemovalFile(model.RootElement);
            var up = await ssh.RunCommandAsync(server,
                $"{compose} up -d --no-build --remove-orphans --force-recreate", ct);
            if (up.ExitCode != 0)
            {
                var error = string.IsNullOrWhiteSpace(up.StdErr) ? up.StdOut.Trim() : up.StdErr.Trim();
                throw new BadRequestException(string.IsNullOrWhiteSpace(error)
                    ? $"Failed to recreate the Compose project (exit {up.ExitCode})." : error);
            }
            await ssh.WritePrivateFileAsync(server, removalPath, removal, ct);
        }

        if (routingChanged)
        {
            var reloadError = await hostOps.ReloadCaddyAsync(server, ct);
            if (reloadError is not null)
            {
                throw new UpstreamException(reloadError);
            }
        }

        app.LastDeployStatus = "Running";
        await db.SaveChangesAsync(ct);

        await audit.LogAsync(new AuditEvent(
            AuditCategories.Config,
            AuditActions.AppConfigApply,
            AuditTargetTypes.Application,
            app.Id.ToString(),
            app.Name,
            configDetails));

        await appQueries.RefreshServerCacheBestEffortAsync(server, ct);
        return WebAppSummaryDto.FromEntity(app);
    }
}
