using Microsoft.EntityFrameworkCore;
using Sindri.Application.Common;
using Sindri.Application.Features.Audit;

namespace Sindri.Application.Features.Apps;

/// <summary>
/// Edits and persists an application's configuration (repo/branch, ports, domain,
/// encrypted env vars and custom docker-compose.yml content).
/// </summary>
public sealed class AppConfigHandler(
    AppDbContext db,
    SecretProtector secretProtector,
    AppDeploymentLock deploymentLock,
    IAuditService audit)
{
    public async Task<WebAppSummaryDto> UpdateAsync(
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
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId, ct);
        if (app is null)
        {
            throw new NotFoundException("Application not found.");
        }

        var isCatalog = IsCatalogApp(app);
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
            ? ValidateCatalogUpdateFields(catalogTemplate, domain, request.InternalPort, hostPort)
            : ValidateFields(app.Name, request.RepoUrl ?? app.RepoUrl, branch, dockerfile, domain, request.InternalPort,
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

        var portConflict = await FindConflictingHostPortAppAsync(serverId, hostPort, appId, ct);
        if (portConflict is not null)
        {
            throw new ConflictException($"Host port {hostPort} is already assigned to application '{portConflict}' on this server.");
        }

        var previousEnv = secretProtector.UnprotectOptional(app.EncryptedEnvVars);
        ApplyUpdateToEntity(app, request, branch, dockerfile, domain, hostPort, isCatalog);

        await db.SaveChangesAsync(ct);

        await audit.LogAsync(new AuditEvent(
            AuditCategories.Config,
            AuditActions.AppConfigSave,
            AuditTargetTypes.Application,
            app.Id.ToString(),
            app.Name,
            AuditDetails.Combine(
                AuditDetails.DescribeEnvChanges(previousEnv, request.EnvVars),
                request.ComposeContent is not null ? "Compose updated" : null)));

        return WebAppSummaryDto.FromEntity(app);
    }

    private async Task<string?> FindConflictingHostPortAppAsync(
        Guid serverId,
        int? hostPort,
        Guid? excludeAppId,
        CancellationToken ct)
    {
        if (!hostPort.HasValue)
        {
            return null;
        }

        return await db.WebApps
            .AsNoTracking()
            .Where(a => a.ServerId == serverId
                && a.HostPort == hostPort.Value
                && (a.Domain == null || a.Domain == "")
                && (!excludeAppId.HasValue || a.Id != excludeAppId.Value))
            .Select(a => a.Name)
            .FirstOrDefaultAsync(ct);
    }

    private static bool IsCatalogApp(WebApp app) =>
        string.Equals(app.SourceType, "Catalog", StringComparison.OrdinalIgnoreCase);

    private void ApplyUpdateToEntity(
        WebApp app,
        UpdateWebAppRequest request,
        string branch,
        string dockerfile,
        string? domain,
        int? hostPort,
        bool isCatalog)
    {
        if (!isCatalog)
        {
            if (app.DeploymentMode != AppDeploymentMode.InlineCompose)
            {
                app.RepoUrl = (request.RepoUrl ?? app.RepoUrl).Trim();
                app.Branch = branch;
                if (request.ClearGitToken)
                    app.EncryptedGitToken = null;
                else if (!string.IsNullOrWhiteSpace(request.GitToken))
                    app.EncryptedGitToken = secretProtector.Protect(request.GitToken.Trim());
            }

            if (app.DeploymentMode == AppDeploymentMode.Dockerfile)
                app.DockerfilePath = dockerfile;
            else
                app.TargetServiceName = CustomAppCompose.NormalizeTarget(request.TargetServiceName ?? app.TargetServiceName);

            if (app.DeploymentMode == AppDeploymentMode.GitCompose)
                app.ComposeFilePath = CustomAppCompose.NormalizePath(request.ComposeFilePath ?? app.ComposeFilePath);
            if (app.DeploymentMode == AppDeploymentMode.InlineCompose)
                app.ComposeContent = request.ComposeContent ?? app.ComposeContent;
        }

        if (request.ComposeContent is not null && (isCatalog || app.DeploymentMode == AppDeploymentMode.Dockerfile))
            app.ComposeContent = request.ComposeContent;

        app.InternalPort = request.InternalPort;
        app.Domain = domain;
        app.HostPort = hostPort;

        if (request.EnvVars is not null)
        {
            app.EncryptedEnvVars = string.IsNullOrEmpty(request.EnvVars)
                ? null
                : secretProtector.Protect(request.EnvVars);
        }
    }

    private static string? ValidateCatalogUpdateFields(
        CatalogAppTemplate? template,
        string? domain,
        int internalPort,
        int? hostPort)
    {
        if (!WebAppValidators.IsValidDomain(domain))
            return "Domain must be a valid hostname (e.g. app.example.com).";
        if (internalPort is < 1 or > 65535)
            return "Internal port must be between 1 and 65535.";
        if (template is not null && AppCatalogRegistry.IsCreativeTemplate(template.Id) && internalPort != template.InternalWebPort)
            return $"{template.Name} listens on internal port {template.InternalWebPort}.";
        if (hostPort.HasValue && hostPort.Value is < 1 or > 65535)
            return "Host port must be between 1 and 65535.";
        return null;
    }

    private static string? ValidateFields(
        string name,
        string? repoUrl,
        string branch,
        string dockerfile,
        string? domain,
        int internalPort,
        int? hostPort,
        AppDeploymentMode deploymentMode,
        string composePath,
        string? composeContent,
        string? target)
    {
        if (!WebAppValidators.IsValidName(name))
            return "App name must contain only lowercase letters, digits, and hyphens (^[a-z0-9-]+$).";
        if (deploymentMode != AppDeploymentMode.InlineCompose && !WebAppValidators.IsValidRepoUrl(repoUrl))
            return "Repository URL must be a valid HTTP/HTTPS Git URL.";
        if (deploymentMode != AppDeploymentMode.InlineCompose && !WebAppValidators.IsValidBranch(branch))
            return "Branch name contains invalid characters.";
        if (deploymentMode == AppDeploymentMode.Dockerfile && !WebAppValidators.IsValidDockerfilePath(dockerfile))
            return "Dockerfile path must be a valid relative path without '..'.";
        if (!WebAppValidators.IsValidDomain(domain))
            return "Domain must be a valid hostname (e.g. app.example.com).";
        if (internalPort is < 1 or > 65535)
            return "Internal port must be between 1 and 65535.";
        if (hostPort.HasValue && hostPort.Value is < 1 or > 65535)
            return "Host port must be between 1 and 65535.";
        return CustomAppCompose.Validate(deploymentMode, composePath, composeContent, target, domain);
    }
}