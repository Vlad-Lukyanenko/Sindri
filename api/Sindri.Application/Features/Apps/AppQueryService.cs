using Microsoft.EntityFrameworkCore;
using Sindri.Application.Common;

namespace Sindri.Application.Features.Apps;

/// <summary>
/// Read-side queries, credential extraction, and live/cached summary assembly for server applications.
/// </summary>
public sealed class AppQueryService(
    AppDbContext db,
    ISecretProtector secretProtector,
    ISshRunner ssh,
    SyncAppStatusHandler appStatus)
{
    public async Task<List<WebAppSummaryDto>> ListAsync(
        Guid userId,
        Guid serverId,
        CancellationToken ct)
    {
        await AppValidationHelper.RequireOwnedServerAsync(db, serverId, userId, ct);

        // Fast path: never open an SSH connection. Everything is served from the
        // database (entity fields + cached live state + encrypted env vars).
        var apps = await db.WebApps
            .AsNoTracking()
            .Where(a => a.ServerId == serverId)
            .OrderByDescending(a => a.CreatedAt)
            .ToListAsync(ct);

        return BuildSummaries(apps);
    }

    public async Task<List<WebAppSummaryDto>> GetLiveStatusAsync(
        Guid userId,
        Guid serverId,
        CancellationToken ct)
    {
        var server = await AppValidationHelper.RequireOwnedServerAsync(db, serverId, userId, ct);

        try
        {
            var apps = await appStatus.RefreshServerAsync(server, ct);
            return BuildSummaries(apps);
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

    public async Task<WebAppDetailDto> GetByIdAsync(
        Guid userId,
        Guid serverId,
        Guid appId,
        CancellationToken ct)
    {
        var app = await db.WebApps
            .Include(a => a.Server)
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId, ct);

        if (app is null)
        {
            throw new NotFoundException("Application not found.");
        }
        if (!WebAppValidators.IsValidName(app.Name))
        {
            throw new BadRequestException("Application name is invalid.");
        }

        var appPath = $"/opt/devopstools/apps/{app.Name}";
        string composePath;
        if (AppValidationHelper.IsCatalogApp(app) || app.DeploymentMode == AppDeploymentMode.InlineCompose)
        {
            composePath = $"{appPath}/docker-compose.yml";
        }
        else if (app.DeploymentMode == AppDeploymentMode.GitCompose)
        {
            var relativePath = CustomAppCompose.NormalizePath(app.ComposeFilePath);
            if (CustomAppCompose.Validate(AppDeploymentMode.GitCompose, relativePath, null, null, null) is not null)
            {
                throw new BadRequestException("Compose file path must point to a Compose file inside the repository.");
            }
            composePath = $"{appPath}/repo/{relativePath}";
        }
        else
        {
            composePath = $"{appPath}/docker-compose.devopstools.yml";
        }

        var envVars = secretProtector.UnprotectOptional(app.EncryptedEnvVars) ?? string.Empty;
        var composeContent = app.ComposeContent;
        try
        {
            envVars = await ssh.ReadFileAsync(app.Server, $"{appPath}/.env", ct) ?? envVars;
            composeContent = await ssh.ReadFileAsync(app.Server, composePath, ct) ?? composeContent;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new UpstreamException($"Could not read application configuration from the VM: {ex.Message}");
        }

        return new WebAppDetailDto(
            app.Id,
            app.ServerId,
            app.Name,
            string.IsNullOrWhiteSpace(app.SourceType) ? "Git" : app.SourceType,
            app.TemplateId,
            app.DockerImage,
            AppCatalogRegistry.ParseExtraPorts(app.ExtraPortsJson),
            app.RepoUrl,
            app.Branch,
            !string.IsNullOrEmpty(app.EncryptedGitToken),
            app.DockerfilePath,
            app.InternalPort,
            app.Domain,
            app.HostPort,
            envVars,
            app.LastDeployStatus,
            app.CurrentCommitHash,
            app.PreviousCommitHash,
            app.LastDeployedAt,
            app.CreatedAt,
            app.DeploymentMode.ToString(),
            app.ComposeFilePath,
            composeContent,
            app.TargetServiceName,
            app.ContainerPort);
    }

    public async Task<string> GetOpenClawTokenAsync(
        Guid userId,
        Guid serverId,
        Guid appId,
        CancellationToken ct)
    {
        var app = await db.WebApps.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId, ct);
        if (app is null || !OpenClawCatalog.Matches(app))
        {
            throw new NotFoundException("OpenClaw application not found.");
        }

        var token = AppCatalogRegistry.GetEnvVar(secretProtector.UnprotectOptional(app.EncryptedEnvVars), OpenClawCatalog.GatewayToken);
        if (string.IsNullOrEmpty(token))
        {
            throw new NotFoundException("No OpenClaw gateway token is stored for this application.");
        }

        return token;
    }

    public async Task<string> GetPicoSharePassphraseAsync(
        Guid userId,
        Guid serverId,
        Guid appId,
        CancellationToken ct)
    {
        var app = await db.WebApps.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId, ct);
        if (app is null || !AppValidationHelper.IsCatalogApp(app) || app.TemplateId != AppCatalogRegistry.PicoShareTemplateId)
        {
            throw new NotFoundException("PicoShare application not found.");
        }

        var passphrase = AppCatalogRegistry.GetEnvVar(secretProtector.UnprotectOptional(app.EncryptedEnvVars), "PS_SHARED_SECRET");
        if (string.IsNullOrEmpty(passphrase))
        {
            throw new NotFoundException("No PicoShare passphrase is stored for this application.");
        }

        return passphrase;
    }

    public async Task<string> GetForgejoAdminPasswordAsync(
        Guid userId,
        Guid serverId,
        Guid appId,
        CancellationToken ct)
    {
        var app = await db.WebApps.AsNoTracking().Include(a => a.Server)
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId, ct);
        if (app is null || !AppValidationHelper.IsCatalogApp(app) || app.TemplateId != DeveloperToolsCatalog.ForgejoId ||
            !WebAppValidators.IsValidName(app.Name))
        {
            throw new NotFoundException("Forgejo application not found.");
        }

        var env = await ssh.RunCommandAsync(app.Server, $"cat '/opt/devopstools/apps/{app.Name}/.env'", ct);
        if (env.ExitCode != 0)
        {
            throw new UpstreamException("Could not read the Forgejo environment file on the VM.");
        }

        var password = AppCatalogRegistry.GetEnvVar(env.StdOut, DeveloperToolsCatalog.ForgejoAdminPassword);
        if (string.IsNullOrEmpty(password))
        {
            throw new NotFoundException("The Forgejo bootstrap password is missing from the environment file.");
        }

        return password;
    }

    public List<WebAppSummaryDto> BuildSummaries(IReadOnlyList<WebApp> apps)
    {
        var wgEasyApps = apps.Where(AppValidationHelper.IsWgEasyApp).ToList();
        var results = new List<WebAppSummaryDto>(apps.Count);

        foreach (var app in apps)
        {
            AdGuardMetadataDto? adGuardMeta = AppValidationHelper.IsAdGuardHomeApp(app) ? BuildAdGuardSummary(app, wgEasyApps) : null;
            NextcloudMetadataDto? nextcloudMeta = AppValidationHelper.IsNextcloudApp(app) ? BuildNextcloudSummary(app) : null;
            MattermostMetadataDto? mattermostMeta = AppValidationHelper.IsMattermostApp(app) ? BuildMattermostSummary(app) : null;
            MatrixMetadataDto? matrixMeta = AppValidationHelper.IsMatrixApp(app) ? BuildMatrixSummary(app) : null;
            var stack = appStatus.BuildStackSummary(app);

            results.Add(WebAppSummaryDto.FromEntity(app, adGuardMeta, nextcloudMeta, mattermostMeta, matrixMeta,
                OpenClawCatalog.Matches(app) ? OpenClawCatalog.GetUrl(app, secretProtector.UnprotectOptional(app.EncryptedEnvVars)) : null,
                app.TemplateId == DeveloperToolsCatalog.ForgejoId
                    ? AppCatalogRegistry.GetEnvVar(secretProtector.UnprotectOptional(app.EncryptedEnvVars), DeveloperToolsCatalog.ForgejoAdminUsername)
                    : null,
                stack));
        }

        return results;
    }

    public async Task RefreshServerCacheBestEffortAsync(Server server, CancellationToken ct)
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
            // A failed cache refresh must never turn an already-successful Docker action into a failure.
        }
    }

    public static string DeriveHealth(AppStackSummaryDto? stack)
    {
        if (stack is null)
        {
            return "Unknown";
        }

        var hasUnhealthy = stack.Containers.Any(c => c.Status?.Contains("unhealthy", StringComparison.OrdinalIgnoreCase) == true);
        if (stack.RunningContainers == stack.TotalContainers && !hasUnhealthy)
        {
            return "Healthy";
        }
        if (stack.RunningContainers > 0)
        {
            return "Degraded";
        }
        return "Stopped";
    }

    private NextcloudMetadataDto BuildNextcloudSummary(WebApp app)
    {
        var adminUser = AppCatalogRegistry.GetEnvVar(secretProtector.UnprotectOptional(app.EncryptedEnvVars), "NEXTCLOUD_ADMIN_USER");
        if (string.IsNullOrWhiteSpace(adminUser))
        {
            adminUser = "admin";
        }

        var stack = appStatus.BuildStackSummary(app);
        return new NextcloudMetadataDto(
            AdminUsername: adminUser,
            HealthStatus: DeriveHealth(stack),
            RunningContainers: stack?.RunningContainers ?? 0,
            TotalContainers: stack?.TotalContainers ?? 4,
            Containers: stack?.Containers ?? []);
    }

    private MattermostMetadataDto BuildMattermostSummary(WebApp app)
    {
        var env = secretProtector.UnprotectOptional(app.EncryptedEnvVars);
        var siteName = AppCatalogRegistry.GetEnvVar(env, "MM_TEAMSETTINGS_SITENAME");
        if (string.IsNullOrWhiteSpace(siteName))
        {
            siteName = AppCatalogRegistry.MattermostDefaultSiteName;
        }

        var openServer = AppCatalogRegistry.GetEnvVar(env, "MM_TEAMSETTINGS_ENABLEOPENSERVER");
        var inviteOnly = !string.Equals(openServer, "true", StringComparison.OrdinalIgnoreCase);

        var stack = appStatus.BuildStackSummary(app);
        return new MattermostMetadataDto(
            SiteName: siteName,
            InviteOnly: inviteOnly,
            HealthStatus: DeriveHealth(stack),
            RunningContainers: stack?.RunningContainers ?? 0,
            TotalContainers: stack?.TotalContainers ?? 2,
            Containers: stack?.Containers ?? []);
    }

    private MatrixMetadataDto BuildMatrixSummary(WebApp app)
    {
        var env = secretProtector.UnprotectOptional(app.EncryptedEnvVars);
        var adminUser = AppCatalogRegistry.GetEnvVar(env, "MATRIX_ADMIN_USER");
        if (string.IsNullOrWhiteSpace(adminUser))
        {
            adminUser = AppCatalogRegistry.MatrixDefaultAdminUsername;
        }

        var domain = app.Domain?.Trim();
        var adminMatrixId = !string.IsNullOrEmpty(domain)
            ? $"@{adminUser}:{domain}"
            : $"@{adminUser}";

        var stack = appStatus.BuildStackSummary(app);
        return new MatrixMetadataDto(
            AdminUsername: adminUser,
            AdminMatrixId: adminMatrixId,
            PrivateMode: true,
            HealthStatus: DeriveHealth(stack),
            RunningContainers: stack?.RunningContainers ?? 0,
            TotalContainers: stack?.TotalContainers ?? 1,
            Containers: stack?.Containers ?? []);
    }

    private AdGuardMetadataDto BuildAdGuardSummary(WebApp adGuardApp, IReadOnlyList<WebApp> wgEasyApps)
    {
        var cache = appStatus.ReadCache(adGuardApp);
        var isConfigured = cache?.AdGuardConfigured == true;

        string? linkedWgAppName = null;
        foreach (var wgApp in wgEasyApps)
        {
            var dns = AppCatalogRegistry.GetEnvVar(secretProtector.UnprotectOptional(wgApp.EncryptedEnvVars), "WG_DEFAULT_DNS");
            if (string.Equals(dns, AppComposeGenerator.AdGuardVpnStaticIp, StringComparison.Ordinal))
            {
                linkedWgAppName = wgApp.Name;
                break;
            }
        }

        return new AdGuardMetadataDto(
            SetupUrl: $"http://{AppComposeGenerator.AdGuardVpnStaticIp}:3000",
            AdminUrl: $"http://{AppComposeGenerator.AdGuardVpnStaticIp}",
            VpnDnsIp: AppComposeGenerator.AdGuardVpnStaticIp,
            IsConfigured: isConfigured,
            IsWgEasyLinked: linkedWgAppName is not null,
            LinkedWgEasyAppName: linkedWgAppName);
    }
}
