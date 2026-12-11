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
    ISecretProtector secretProtector,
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

        var previousEnv = secretProtector.UnprotectOptional(app.EncryptedEnvVars);
        AppValidationHelper.ApplyUpdateToEntity(app, request, branch, dockerfile, domain, hostPort, isCatalog, secretProtector);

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
}
