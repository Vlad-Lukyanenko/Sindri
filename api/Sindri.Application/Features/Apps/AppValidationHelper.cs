using Microsoft.EntityFrameworkCore;
using Sindri.Application.Common;

namespace Sindri.Application.Features.Apps;

public static class AppValidationHelper
{
    public static async Task<Server> RequireOwnedServerAsync(
        AppDbContext db,
        Guid serverId,
        Guid userId,
        CancellationToken ct)
    {
        var server = await db.Servers
            .FirstOrDefaultAsync(s => s.Id == serverId && s.OwnerUserId == userId, ct);
        return server ?? throw new NotFoundException("Server not found.");
    }

    public static async Task<string?> FindConflictingHostPortAppAsync(
        AppDbContext db,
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

    public static bool IsCatalogApp(WebApp app) =>
        string.Equals(app.SourceType, "Catalog", StringComparison.OrdinalIgnoreCase);

    public static bool IsAdGuardHomeApp(WebApp app) =>
        IsCatalogApp(app)
        && string.Equals(app.TemplateId, AppCatalogRegistry.AdGuardHomeTemplateId, StringComparison.OrdinalIgnoreCase);

    public static bool IsWgEasyApp(WebApp app) =>
        IsCatalogApp(app)
        && string.Equals(app.TemplateId, AppCatalogRegistry.WgEasyTemplateId, StringComparison.OrdinalIgnoreCase);

    public static bool IsNextcloudApp(WebApp app) =>
        IsCatalogApp(app)
        && string.Equals(app.TemplateId, AppCatalogRegistry.NextcloudTemplateId, StringComparison.OrdinalIgnoreCase);

    public static bool IsMattermostApp(WebApp app) =>
        IsCatalogApp(app)
        && string.Equals(app.TemplateId, AppCatalogRegistry.MattermostTemplateId, StringComparison.OrdinalIgnoreCase);

    public static bool IsMatrixApp(WebApp app) =>
        IsCatalogApp(app)
        && string.Equals(app.TemplateId, AppCatalogRegistry.MatrixTemplateId, StringComparison.OrdinalIgnoreCase);

    public static void ApplyUpdateToEntity(
        WebApp app,
        UpdateWebAppRequest request,
        string branch,
        string dockerfile,
        string? domain,
        int? hostPort,
        bool isCatalog,
        ISecretProtector secretProtector)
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

        if (isCatalog)
        {
            app.InternalPort = request.InternalPort;
        }
        else
        {
            // Git apps: ContainerPort null = Auto (re-detected on the next deploy; keep the last resolved port until then).
            app.ContainerPort = request.ContainerPort;
            app.InternalPort = request.ContainerPort ?? (app.InternalPort > 0 ? app.InternalPort : ContainerPortResolver.DefaultPort);
        }
        app.Domain = domain;
        app.HostPort = hostPort;

        if (request.EnvVars is not null)
        {
            app.EncryptedEnvVars = string.IsNullOrEmpty(request.EnvVars)
                ? null
                : secretProtector.Protect(request.EnvVars);
        }
    }

    public static string? ValidateCatalogUpdateFields(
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

    public static string? ValidateFields(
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
