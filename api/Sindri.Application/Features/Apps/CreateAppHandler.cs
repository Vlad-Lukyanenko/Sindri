using Microsoft.EntityFrameworkCore;
using Sindri.Application.Common;
using Sindri.Application.Features.Audit;

namespace Sindri.Application.Features.Apps;

/// <summary>
/// Registers a new custom application (Dockerfile, GitCompose, or InlineCompose) on an owned server.
/// </summary>
public sealed class CreateAppHandler(
    AppDbContext db,
    ISecretProtector secretProtector,
    IAuditService audit)
{
    public async Task<WebAppSummaryDto> ExecuteAsync(
        Guid userId,
        Guid serverId,
        CreateWebAppRequest request,
        CancellationToken ct)
    {
        await AppValidationHelper.RequireOwnedServerAsync(db, serverId, userId, ct);

        var name = request.Name.Trim().ToLowerInvariant();
        var branch = string.IsNullOrWhiteSpace(request.Branch) ? "main" : request.Branch.Trim();
        var dockerfile = string.IsNullOrWhiteSpace(request.DockerfilePath) ? "Dockerfile" : request.DockerfilePath.Trim();
        var domain = string.IsNullOrWhiteSpace(request.Domain) ? null : request.Domain.Trim().ToLowerInvariant();
        var hostPort = string.IsNullOrEmpty(domain) ? request.HostPort : null;

        if (request.DeploymentMode is not (null or nameof(AppDeploymentMode.Dockerfile)
            or nameof(AppDeploymentMode.GitCompose) or nameof(AppDeploymentMode.InlineCompose)))
        {
            throw new BadRequestException("Choose Dockerfile, GitCompose, or InlineCompose.");
        }

        var deploymentMode = request.DeploymentMode is null
            ? AppDeploymentMode.Dockerfile
            : Enum.Parse<AppDeploymentMode>(request.DeploymentMode);
        var composePath = CustomAppCompose.NormalizePath(request.ComposeFilePath);
        var target = CustomAppCompose.NormalizeTarget(request.TargetServiceName);
        if (deploymentMode != AppDeploymentMode.Dockerfile)
        {
            hostPort = null;
        }

        var validationError = AppValidationHelper.ValidateFields(
            name,
            request.RepoUrl,
            branch,
            dockerfile,
            domain,
            request.ContainerPort ?? request.InternalPort,
            hostPort,
            deploymentMode,
            composePath,
            request.ComposeContent,
            target);
        if (validationError is not null)
        {
            throw new BadRequestException(validationError);
        }

        var exists = await db.WebApps.AnyAsync(a => a.ServerId == serverId && a.Name == name, ct);
        if (exists)
        {
            throw new ConflictException($"An application named '{name}' already exists on this server.");
        }

        var portConflict = await AppValidationHelper.FindConflictingHostPortAppAsync(db, serverId, hostPort, null, ct);
        if (portConflict is not null)
        {
            throw new ConflictException($"Host port {hostPort} is already assigned to application '{portConflict}' on this server.");
        }

        var app = new WebApp
        {
            Id = Guid.NewGuid(),
            ServerId = serverId,
            Name = name,
            RepoUrl = deploymentMode == AppDeploymentMode.InlineCompose ? string.Empty : request.RepoUrl!.Trim(),
            Branch = branch,
            EncryptedGitToken = deploymentMode == AppDeploymentMode.InlineCompose
                ? null
                : secretProtector.ProtectOptional(request.GitToken?.Trim()),
            DockerfilePath = deploymentMode == AppDeploymentMode.Dockerfile ? dockerfile : "Dockerfile",
            DeploymentMode = deploymentMode,
            ComposeFilePath = deploymentMode == AppDeploymentMode.GitCompose ? composePath : null,
            ComposeContent = deploymentMode == AppDeploymentMode.InlineCompose ? request.ComposeContent : null,
            TargetServiceName = deploymentMode == AppDeploymentMode.Dockerfile ? null : target,
            ContainerPort = request.ContainerPort,
            InternalPort = ContainerPortResolver.Resolve(request.ContainerPort, null),
            Domain = domain,
            HostPort = hostPort,
            EncryptedEnvVars = secretProtector.ProtectOptional(request.EnvVars),
            LastDeployStatus = "Pending",
            CreatedAt = DateTime.UtcNow
        };

        db.WebApps.Add(app);
        await db.SaveChangesAsync(ct);

        await audit.LogAsync(new AuditEvent(
            AuditCategories.App,
            AuditActions.AppCreate,
            AuditTargetTypes.Application,
            app.Id.ToString(),
            app.Name,
            app.DeploymentMode.ToString()));

        return WebAppSummaryDto.FromEntity(app);
    }
}
