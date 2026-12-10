using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Audit;
using DevOpsTools.Api.Features.Auth;
using DevOpsTools.Api.Features.Containers;
using DevOpsTools.Api.Features.Overview;
using DevOpsTools.Api.Features.Servers;
using DevOpsTools.Api.Infrastructure.Security;
using DevOpsTools.Api.Infrastructure.Ssh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace DevOpsTools.Api.Features.Apps;

[Authorize]
[ApiController]
[Route("api/servers/{serverId:guid}/apps")]
public class AppsController(
    AppDbContext db,
    SecretProtector secretProtector,
    SshClientService ssh,
    DockerCommandService docker,
    IMemoryCache cache,
    AppDeploymentLock deploymentLock,
    IAuditService audit) : ControllerBase
{
    private Guid CurrentUserId => User.GetRequiredUserId();

    private Task<Server?> FindOwnedServerAsync(Guid serverId, CancellationToken ct) =>
        db.Servers.FirstOrDefaultAsync(s => s.Id == serverId && s.OwnerUserId == CurrentUserId, ct);

    [HttpGet]
    public async Task<ActionResult<List<WebAppSummaryDto>>> List(Guid serverId, CancellationToken ct)
    {
        var server = await FindOwnedServerAsync(serverId, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        var apps = await db.WebApps
            .Where(a => a.ServerId == serverId)
            .OrderByDescending(a => a.CreatedAt)
            .ToListAsync(ct);

        var wgEasyApps = apps.Where(IsWgEasyApp).ToList();
        var results = new List<WebAppSummaryDto>(apps.Count);

        foreach (var app in apps)
        {
            AdGuardMetadataDto? adGuardMeta = null;
            if (IsAdGuardHomeApp(app))
            {
                adGuardMeta = await BuildAdGuardMetadataAsync(server, app, wgEasyApps, ct);
            }

            NextcloudMetadataDto? nextcloudMeta = null;
            if (IsNextcloudApp(app))
            {
                nextcloudMeta = await BuildNextcloudMetadataAsync(server, app, ct);
            }

            MattermostMetadataDto? mattermostMeta = null;
            if (IsMattermostApp(app))
            {
                mattermostMeta = await BuildMattermostMetadataAsync(server, app, ct);
            }

            MatrixMetadataDto? matrixMeta = null;
            if (IsMatrixApp(app))
            {
                matrixMeta = await BuildMatrixMetadataAsync(server, app, ct);
            }

            results.Add(WebAppSummaryDto.FromEntity(app, adGuardMeta, nextcloudMeta, mattermostMeta, matrixMeta,
                OpenClawCatalog.Matches(app) ? OpenClawCatalog.GetUrl(app, secretProtector.UnprotectOptional(app.EncryptedEnvVars)) : null,
                app.TemplateId == DeveloperToolsCatalog.ForgejoId
                    ? AppCatalogRegistry.GetEnvVar(secretProtector.UnprotectOptional(app.EncryptedEnvVars), DeveloperToolsCatalog.ForgejoAdminUsername)
                    : null));
        }

        return Ok(results);
    }

    [HttpGet("{appId:guid}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<WebAppDetailDto>> GetById(Guid serverId, Guid appId, CancellationToken ct)
    {
        var userId = CurrentUserId;
        var app = await db.WebApps
            .Include(a => a.Server)
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId, ct);

        if (app is null)
        {
            return NotFound(new { error = "Application not found." });
        }
        if (!WebAppValidators.IsValidName(app.Name))
        {
            return BadRequest(new { error = "Application name is invalid." });
        }

        var appPath = $"/opt/devopstools/apps/{app.Name}";
        string composePath;
        if (IsCatalogApp(app) || app.DeploymentMode == AppDeploymentMode.InlineCompose)
        {
            composePath = $"{appPath}/docker-compose.yml";
        }
        else if (app.DeploymentMode == AppDeploymentMode.GitCompose)
        {
            var relativePath = CustomAppCompose.NormalizePath(app.ComposeFilePath);
            if (CustomAppCompose.Validate(AppDeploymentMode.GitCompose, relativePath, null, null, null) is not null)
            {
                return BadRequest(new { error = "Compose file path must point to a Compose file inside the repository." });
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
            return StatusCode(StatusCodes.Status502BadGateway,
                new { error = $"Could not read application configuration from the VM: {ex.Message}" });
        }

        return Ok(new WebAppDetailDto(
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
            app.TargetServiceName));
    }

    [HttpGet("{appId:guid}/openclaw-token")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetOpenClawToken(Guid serverId, Guid appId, CancellationToken ct)
    {
        var userId = CurrentUserId;
        var app = await db.WebApps.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId, ct);
        if (app is null || !OpenClawCatalog.Matches(app))
            return NotFound(new { error = "OpenClaw application not found." });

        var token = AppCatalogRegistry.GetEnvVar(secretProtector.UnprotectOptional(app.EncryptedEnvVars), OpenClawCatalog.GatewayToken);
        return string.IsNullOrEmpty(token)
            ? NotFound(new { error = "No OpenClaw gateway token is stored for this application." })
            : Ok(new { token });
    }

    [HttpGet("{appId:guid}/picoshare-passphrase")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetPicoSharePassphrase(Guid serverId, Guid appId, CancellationToken ct)
    {
        var userId = CurrentUserId;
        var app = await db.WebApps.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId, ct);
        if (app is null || !IsCatalogApp(app) || app.TemplateId != AppCatalogRegistry.PicoShareTemplateId)
            return NotFound(new { error = "PicoShare application not found." });

        var passphrase = AppCatalogRegistry.GetEnvVar(secretProtector.UnprotectOptional(app.EncryptedEnvVars), "PS_SHARED_SECRET");
        return string.IsNullOrEmpty(passphrase)
            ? NotFound(new { error = "No PicoShare passphrase is stored for this application." })
            : Ok(new { passphrase });
    }

    [HttpGet("{appId:guid}/forgejo-admin-password")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetForgejoAdminPassword(Guid serverId, Guid appId, CancellationToken ct)
    {
        var userId = CurrentUserId;
        var app = await db.WebApps.AsNoTracking().Include(a => a.Server)
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId, ct);
        if (app is null || !IsCatalogApp(app) || app.TemplateId != DeveloperToolsCatalog.ForgejoId ||
            !WebAppValidators.IsValidName(app.Name))
        {
            return NotFound(new { error = "Forgejo application not found." });
        }

        var env = await ssh.RunCommandAsync(app.Server, $"cat '/opt/devopstools/apps/{app.Name}/.env'", ct);
        if (env.ExitCode != 0)
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "Could not read the Forgejo environment file on the VM." });

        var password = AppCatalogRegistry.GetEnvVar(env.StdOut, DeveloperToolsCatalog.ForgejoAdminPassword);
        if (string.IsNullOrEmpty(password))
            return NotFound(new { error = "The Forgejo bootstrap password is missing from the environment file." });

        return Ok(new { password });
    }

    [HttpPost]
    public async Task<ActionResult<WebAppSummaryDto>> Create(
        Guid serverId,
        [FromBody] CreateWebAppRequest request,
        CancellationToken ct)
    {
        var server = await FindOwnedServerAsync(serverId, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        var name = request.Name.Trim().ToLowerInvariant();
        var branch = string.IsNullOrWhiteSpace(request.Branch) ? "main" : request.Branch.Trim();
        var dockerfile = string.IsNullOrWhiteSpace(request.DockerfilePath) ? "Dockerfile" : request.DockerfilePath.Trim();
        var domain = string.IsNullOrWhiteSpace(request.Domain) ? null : request.Domain.Trim().ToLowerInvariant();
        var hostPort = string.IsNullOrEmpty(domain) ? request.HostPort : null;

        if (request.DeploymentMode is not (null or nameof(AppDeploymentMode.Dockerfile)
            or nameof(AppDeploymentMode.GitCompose) or nameof(AppDeploymentMode.InlineCompose)))
        {
            return BadRequest(new { error = "Choose Dockerfile, GitCompose, or InlineCompose." });
        }

        var deploymentMode = request.DeploymentMode is null ? AppDeploymentMode.Dockerfile
            : Enum.Parse<AppDeploymentMode>(request.DeploymentMode);
        var composePath = CustomAppCompose.NormalizePath(request.ComposeFilePath);
        var target = CustomAppCompose.NormalizeTarget(request.TargetServiceName);
        if (deploymentMode != AppDeploymentMode.Dockerfile)
            hostPort = null;
        var validationError = ValidateFields(name, request.RepoUrl, branch, dockerfile, domain, request.InternalPort,
            hostPort, deploymentMode, composePath, request.ComposeContent, target);
        if (validationError is not null)
        {
            return BadRequest(new { error = validationError });
        }

        var exists = await db.WebApps.AnyAsync(a => a.ServerId == serverId && a.Name == name, ct);
        if (exists)
        {
            return Conflict(new { error = $"An application named '{name}' already exists on this server." });
        }

        var portConflict = await FindConflictingHostPortAppAsync(serverId, hostPort, null, ct);
        if (portConflict is not null)
        {
            return Conflict(new
            {
                error = $"Host port {hostPort} is already assigned to application '{portConflict}' on this server."
            });
        }

        var app = new WebApp
        {
            Id = Guid.NewGuid(),
            ServerId = serverId,
            Name = name,
            RepoUrl = deploymentMode == AppDeploymentMode.InlineCompose ? string.Empty : request.RepoUrl!.Trim(),
            Branch = branch,
            EncryptedGitToken = deploymentMode == AppDeploymentMode.InlineCompose
                ? null : secretProtector.ProtectOptional(request.GitToken?.Trim()),
            DockerfilePath = deploymentMode == AppDeploymentMode.Dockerfile ? dockerfile : "Dockerfile",
            DeploymentMode = deploymentMode,
            ComposeFilePath = deploymentMode == AppDeploymentMode.GitCompose ? composePath : null,
            ComposeContent = deploymentMode == AppDeploymentMode.InlineCompose ? request.ComposeContent : null,
            TargetServiceName = deploymentMode == AppDeploymentMode.Dockerfile ? null : target,
            InternalPort = request.InternalPort,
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

        var dto = WebAppSummaryDto.FromEntity(app);
        return CreatedAtAction(nameof(GetById), new { serverId, appId = app.Id }, dto);
    }

    [HttpPost("install-catalog")]
    public async Task<ActionResult<WebAppSummaryDto>> InstallFromCatalog(
        Guid serverId,
        [FromBody] InstallCatalogAppRequest request,
        CancellationToken ct)
    {
        var server = await FindOwnedServerAsync(serverId, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        if (!server.DockerInstalled)
        {
            return BadRequest(new { error = "Docker must be installed on this server before installing catalog applications." });
        }

        var template = AppCatalogRegistry.GetById(request.TemplateId);
        if (template is null)
        {
            return BadRequest(new { error = $"Unknown catalog application template '{request.TemplateId}'." });
        }

        if (template.Architectures is { Length: > 0 })
        {
            if (server.Architecture is null)
            {
                try
                {
                    server.Architecture = await ServerArchitecture.DetectAsync(ssh, server, ct);
                    await db.SaveChangesAsync(ct);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    return StatusCode(StatusCodes.Status502BadGateway, new { error = $"Could not verify CPU architecture: {ex.Message}" });
                }
            }

            if (server.Architecture is null || !template.Architectures.Any(value => ServerArchitecture.Normalize(value) == server.Architecture))
            {
                var supported = string.Join(", ", template.Architectures.Select(value => ServerArchitecture.Normalize(value) ?? value));
                var detected = server.Architecture ?? "unrecognized";
                return BadRequest(new { error = $"{template.Name} supports {supported}. Server architecture is {detected}." });
            }
        }

        var name = request.Name.Trim().ToLowerInvariant();
        if (!WebAppValidators.IsValidName(name))
        {
            return BadRequest(new { error = "App name must contain only lowercase letters, digits, and hyphens (^[a-z0-9-]+$)." });
        }

        var domain = string.IsNullOrWhiteSpace(request.Domain) ? null : request.Domain.Trim().ToLowerInvariant();
        if (template.RequireDomain && string.IsNullOrEmpty(domain))
        {
            return BadRequest(new { error = $"A custom domain is required for {template.Name} (e.g. matrix.sindrilab.dev)." });
        }

        if (!WebAppValidators.IsValidDomain(domain))
        {
            return BadRequest(new { error = "Domain must be a valid hostname (e.g. vpn.example.com)." });
        }

        var hostPort = template.ExposeHostWebPort && string.IsNullOrEmpty(domain)
            ? (request.HostPort ?? template.DefaultHostPort)
            : null;
        if (hostPort.HasValue && hostPort.Value is < 1 or > 65535)
        {
            return BadRequest(new { error = "Host port must be between 1 and 65535." });
        }

        var isInstallingDeveloperTool = DeveloperToolsCatalog.Matches(template.Id);
        using var installOperation = isInstallingDeveloperTool ? deploymentLock.TryAcquire(serverId) : null;
        if (isInstallingDeveloperTool && installOperation is null)
            return Conflict(new { error = "Another developer tool is being installed on this server." });

        var exists = await db.WebApps.AnyAsync(a => a.ServerId == serverId && a.Name == name, ct);
        if (exists)
        {
            return Conflict(new { error = $"An application named '{name}' already exists on this server." });
        }

        var portConflict = await FindConflictingHostPortAppAsync(serverId, hostPort, null, ct);
        if (portConflict is not null)
        {
            return Conflict(new
            {
                error = $"Host port {hostPort} is already assigned to application '{portConflict}' on this server."
            });
        }

        var isInstallingWgEasy = string.Equals(template.Id, AppCatalogRegistry.WgEasyTemplateId, StringComparison.OrdinalIgnoreCase);
        var isInstallingAdGuard = string.Equals(template.Id, AppCatalogRegistry.AdGuardHomeTemplateId, StringComparison.OrdinalIgnoreCase);
        var isInstallingNextcloud = string.Equals(template.Id, AppCatalogRegistry.NextcloudTemplateId, StringComparison.OrdinalIgnoreCase);
        var isInstallingMattermost = string.Equals(template.Id, AppCatalogRegistry.MattermostTemplateId, StringComparison.OrdinalIgnoreCase);
        var isInstallingMatrix = string.Equals(template.Id, AppCatalogRegistry.MatrixTemplateId, StringComparison.OrdinalIgnoreCase);
        var isInstallingOpenClaw = template.Id == OpenClawCatalog.Id;
        var isInstallingZipline = template.Id == AppCatalogRegistry.ZiplineTemplateId;
        var isInstallingShotShare = template.Id == AppCatalogRegistry.ShotShareTemplateId;
        var isInstallingSharing = AppCatalogRegistry.IsSharingTemplate(template.Id);
        var isInstallingForgejo = template.Id == DeveloperToolsCatalog.ForgejoId;
        if ((isInstallingDeveloperTool || isInstallingOpenClaw || isInstallingSharing || AppCatalogRegistry.IsCreativeTemplate(template.Id)) && domain is not null &&
            await db.WebApps.AnyAsync(a => a.ServerId == serverId && a.Domain == domain, ct))
        {
            return Conflict(new { error = "This domain is already assigned to an application on this server." });
        }
        var hasConfiguredAdGuardOnServer = false;
        if (isInstallingWgEasy)
        {
            var serverAdGuardApps = await db.WebApps
                .AsNoTracking()
                .Where(a => a.ServerId == serverId
                    && a.SourceType == "Catalog"
                    && a.TemplateId == AppCatalogRegistry.AdGuardHomeTemplateId)
                .ToListAsync(ct);

            foreach (var agApp in serverAdGuardApps)
            {
                if (await IsAdGuardConfiguredAsync(server, agApp, ct))
                {
                    hasConfiguredAdGuardOnServer = true;
                    break;
                }
            }
        }

        var configValues = request.ConfigValues ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var normalizedConfig = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var field in template.ConfigFields)
        {
            configValues.TryGetValue(field.Name, out var rawVal);
            var val = (rawVal ?? string.Empty).Trim();

            if (string.IsNullOrEmpty(val))
            {
                if (field.PrefillServerHost)
                {
                    val = server.Host;
                }
                else if (isInstallingWgEasy
                    && string.Equals(field.EnvVar, "WG_DEFAULT_DNS", StringComparison.OrdinalIgnoreCase))
                {
                    val = hasConfiguredAdGuardOnServer
                        ? AppComposeGenerator.AdGuardVpnStaticIp
                        : AppCatalogRegistry.FallbackPublicDns;
                }
                else if (!string.IsNullOrEmpty(field.DefaultValue))
                {
                    val = field.DefaultValue;
                }
            }

            if (field.Required && string.IsNullOrEmpty(val))
            {
                return BadRequest(new { error = $"{field.Label} is required." });
            }

            if (val.Contains('\n') || val.Contains('\r'))
            {
                return BadRequest(new { error = $"{field.Label} cannot contain line breaks." });
            }

            if (field.Type == "number" && !string.IsNullOrEmpty(val))
            {
                if (!int.TryParse(val, out var parsedPort) || parsedPort is < 1 or > 65535)
                {
                    return BadRequest(new { error = $"{field.Label} must be a valid port (1–65535)." });
                }
            }

            normalizedConfig[field.Name] = val;
        }

        if (isInstallingOpenClaw && OpenClawCatalog.Validate(normalizedConfig) is { } configError)
            return BadRequest(new { error = configError });

        if (isInstallingForgejo)
        {
            var username = normalizedConfig["admin_username"];
            if (!System.Text.RegularExpressions.Regex.IsMatch(username, @"\A[a-zA-Z0-9][a-zA-Z0-9_.-]{0,39}\z") ||
                string.Equals(username, "admin", StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest(new { error = "Enter a Forgejo username of up to 40 letters, digits, dots, underscores or hyphens, starting with a letter or digit. Forgejo reserves admin." });
            }

            var email = normalizedConfig["admin_email"];
            if (!MailAddress.TryCreate(email, out var address) || address.Address != email)
                return BadRequest(new { error = "Enter a valid Forgejo admin email address." });
        }

        var matrixAdminUsername = AppCatalogRegistry.MatrixDefaultAdminUsername;
        var matrixAdminPassword = string.Empty;
        if (isInstallingMatrix)
        {
            matrixAdminUsername = normalizedConfig
                .GetValueOrDefault("admin_username", AppCatalogRegistry.MatrixDefaultAdminUsername)
                .Trim()
                .ToLowerInvariant();
            if (!WebAppValidators.IsValidMatrixUsername(matrixAdminUsername))
            {
                return BadRequest(new
                {
                    error = "Admin Username must contain only lowercase letters, digits, and . _ = - characters (max 64 chars)."
                });
            }
            normalizedConfig["admin_username"] = matrixAdminUsername;

            matrixAdminPassword = normalizedConfig.GetValueOrDefault("admin_password", string.Empty);
            if (string.IsNullOrEmpty(matrixAdminPassword))
            {
                matrixAdminPassword = AppCatalogRegistry.GenerateSecurePassword(20);
            }
        }

        var extraPorts = new List<AppExtraPortDto>();
        foreach (var portDef in template.ExtraPorts)
        {
            var resolvedPort = portDef.DefaultHostPort;
            if (normalizedConfig.TryGetValue(portDef.Name, out var rawPort) && int.TryParse(rawPort, out var parsed))
            {
                resolvedPort = parsed;
            }

            if (resolvedPort is < 1 or > 65535)
            {
                return BadRequest(new { error = $"{portDef.Label} must be between 1 and 65535." });
            }

            extraPorts.Add(new AppExtraPortDto(resolvedPort, portDef.InternalPort, portDef.Protocol));
        }

        if (isInstallingForgejo && extraPorts[0].HostPort is 22 or 80 or 443)
            return BadRequest(new { error = "Choose a Git SSH port other than 22, 80 or 443." });
        if (isInstallingForgejo && extraPorts[0].HostPort == server.Port)
            return BadRequest(new { error = "The Git SSH port must differ from the server SSH port." });

        var prefix = DockerCommandService.DockerPrefix(server);
        var appPath = $"/opt/devopstools/apps/{name}";
        var envPath = $"{appPath}/.env";
        var composePath = $"{appPath}/docker-compose.yml";
        var escapedImage = AppCatalogRegistry.EscapeSingleQuotes(template.DockerImage);
        var startedAt = DateTime.UtcNow;
        var deployLogs = new StringBuilder();
        deployLogs.AppendLine($"Installing {template.Name} ({template.DockerImage}) on {server.Name}...");

        async Task RecordCatalogFailureAsync(string errorMessage)
        {
            deployLogs.AppendLine($"ERROR: {errorMessage}");
            db.DeploymentRecords.Add(new DeploymentRecord
            {
                Id = Guid.NewGuid(),
                WebAppId = null,
                ServerId = serverId,
                AppName = name,
                SourceType = "Catalog",
                CatalogImage = template.DockerImage,
                Status = "Failed",
                Branch = null,
                CommitHash = null,
                CommitMessage = $"Catalog installation failed ({template.Name})",
                Logs = deployLogs.ToString().TrimEnd(),
                StartedAt = startedAt,
                FinishedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync(CancellationToken.None);
            OverviewController.InvalidateCache(cache, CurrentUserId);
        }

        try
        {
            if (isInstallingDeveloperTool)
            {
                var caddy = await ssh.RunCommandAsync(server,
                    $"{prefix}docker inspect -f '{{{{.State.Running}}}}' {AppComposeGenerator.CaddyContainerName}", ct);
                if (caddy.ExitCode != 0 || caddy.StdOut.Trim() != "true")
                    return BadRequest(new { error = "Enable SindriLab Auto-HTTPS on this server before installing the app." });
            }

            var imagesToPull = isInstallingDeveloperTool
                ? Array.Empty<string>()
                : isInstallingNextcloud
                ? new[] { template.DockerImage, AppCatalogRegistry.NextcloudDbImage, AppCatalogRegistry.NextcloudRedisImage }
                : isInstallingMattermost
                    ? new[] { template.DockerImage, AppCatalogRegistry.MattermostPostgresImage }
                    : isInstallingZipline
                        ? new[] { template.DockerImage, AppCatalogRegistry.ZiplinePostgresImage }
                        : new[] { template.DockerImage };

            foreach (var img in imagesToPull)
            {
                deployLogs.AppendLine($"Pulling image {img}...");
                var pullResult = await ssh.RunCommandAsync(
                    server,
                    $"{prefix}docker pull '{AppCatalogRegistry.EscapeSingleQuotes(img)}'",
                    ct);
                if (pullResult.ExitCode != 0)
                {
                    var err = string.IsNullOrWhiteSpace(pullResult.StdErr)
                        ? $"Failed to pull Docker image '{img}' (exit {pullResult.ExitCode})."
                        : pullResult.StdErr.Trim();
                    await RecordCatalogFailureAsync(err);
                    return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
                }
            }

            var envBuilder = new StringBuilder();
            foreach (var field in template.ConfigFields)
            {
                if (field.EnvVar.Length == 0) continue;

                var val = normalizedConfig.GetValueOrDefault(field.Name, string.Empty);
                if (string.IsNullOrEmpty(val) && field.AutoGeneratePassword)
                {
                    val = AppCatalogRegistry.GenerateSecurePassword(20);
                }

                if (string.IsNullOrEmpty(val))
                {
                    continue;
                }

                // Do not persist the plaintext Matrix admin password in .env on disk
                if (isInstallingMatrix && string.Equals(field.EnvVar, "MATRIX_ADMIN_PASSWORD", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (string.Equals(field.HashType, "wgpw", StringComparison.OrdinalIgnoreCase))
                {
                    var escapedPassword = AppCatalogRegistry.EscapeSingleQuotes(val);
                    var hashResult = await ssh.RunCommandAsync(
                        server,
                        $"{prefix}docker run --rm '{escapedImage}' wgpw '{escapedPassword}'",
                        ct);
                    if (hashResult.ExitCode != 0)
                    {
                        var err = string.IsNullOrWhiteSpace(hashResult.StdErr)
                            ? $"Failed to generate bcrypt password hash (exit {hashResult.ExitCode})."
                            : hashResult.StdErr.Trim();
                        await RecordCatalogFailureAsync(err);
                        return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
                    }

                    var cleanHash = AppCatalogRegistry.NormalizeBcryptHash(hashResult.StdOut);
                    if (cleanHash is null)
                    {
                        const string hashErr = "Failed to parse bcrypt password hash returned by wgpw.";
                        await RecordCatalogFailureAsync(hashErr);
                        return StatusCode(StatusCodes.Status502BadGateway, new { error = hashErr });
                    }

                    val = cleanHash;
                }

                envBuilder.AppendLine($"{field.EnvVar}={val}");
            }

            if (isInstallingWgEasy)
            {
                envBuilder.AppendLine("INSECURE=true");
            }

            if (isInstallingNextcloud)
            {
                var mysqlRootPassword = AppCatalogRegistry.GenerateSecurePassword(24);
                var mysqlPassword = AppCatalogRegistry.GenerateSecurePassword(24);
                var trustedDomains = !string.IsNullOrEmpty(domain) ? domain : server.Host;

                envBuilder.AppendLine("MYSQL_HOST=db");
                envBuilder.AppendLine("MYSQL_DATABASE=nextcloud");
                envBuilder.AppendLine("MYSQL_USER=nextcloud");
                envBuilder.AppendLine($"MYSQL_PASSWORD={mysqlPassword}");
                envBuilder.AppendLine($"MYSQL_ROOT_PASSWORD={mysqlRootPassword}");
                envBuilder.AppendLine("REDIS_HOST=redis");
                envBuilder.AppendLine($"NEXTCLOUD_TRUSTED_DOMAINS={trustedDomains}");
                if (!string.IsNullOrEmpty(domain))
                {
                    envBuilder.AppendLine("OVERWRITEPROTOCOL=https");
                    envBuilder.AppendLine($"OVERWRITECLIURL=https://{domain}");
                }
                envBuilder.AppendLine("TRUSTED_PROXIES=172.16.0.0/12 10.0.0.0/8 192.168.0.0/16");
                envBuilder.AppendLine("PHP_MEMORY_LIMIT=1024M");
                envBuilder.AppendLine("PHP_UPLOAD_LIMIT=16G");
            }

            if (isInstallingMattermost)
            {
                var postgresPassword = AppCatalogRegistry.GenerateSecurePassword(24);
                var siteUrl = !string.IsNullOrEmpty(domain)
                    ? $"https://{domain}"
                    : $"http://{server.Host}:{hostPort ?? template.InternalWebPort}";
                var siteName = normalizedConfig.GetValueOrDefault("site_name", string.Empty);

                envBuilder.AppendLine("POSTGRES_USER=mmuser");
                envBuilder.AppendLine($"POSTGRES_PASSWORD={postgresPassword}");
                envBuilder.AppendLine("POSTGRES_DB=mattermost");
                envBuilder.AppendLine("TZ=UTC");
                envBuilder.AppendLine("MM_SQLSETTINGS_DRIVERNAME=postgres");
                envBuilder.AppendLine("MM_BLEVESETTINGS_INDEXDIR=/mattermost/bleve-indexes");
                envBuilder.AppendLine($"MM_SERVICESETTINGS_SITEURL={siteUrl}");
                if (string.IsNullOrWhiteSpace(siteName))
                {
                    envBuilder.AppendLine($"MM_TEAMSETTINGS_SITENAME={AppCatalogRegistry.MattermostDefaultSiteName}");
                }
                envBuilder.AppendLine("MM_TEAMSETTINGS_ENABLEOPENSERVER=false");
                envBuilder.AppendLine("MM_TEAMSETTINGS_ENABLEUSERCREATION=true");
                envBuilder.AppendLine("MM_EMAILSETTINGS_SENDEMAILNOTIFICATIONS=false");
                envBuilder.AppendLine("MM_SERVICESETTINGS_ENABLELOCALMODE=true");
            }

            if (isInstallingMatrix && !string.IsNullOrEmpty(domain))
            {
                envBuilder.AppendLine($"SYNAPSE_SERVER_NAME={domain}");
                envBuilder.AppendLine("SYNAPSE_REPORT_STATS=no");
            }

            if (isInstallingZipline)
            {
                var previousEnv = await ssh.RunCommandAsync(
                    server, $"if [ -f '{envPath}' ]; then cat '{envPath}'; fi", ct);
                if (previousEnv.ExitCode != 0)
                    throw new InvalidOperationException("Failed to read the existing Zipline environment file.");

                var coreSecret = AppCatalogRegistry.GetEnvVar(previousEnv.StdOut, "CORE_SECRET")
                    ?? Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
                var postgresPassword = AppCatalogRegistry.GetEnvVar(previousEnv.StdOut, "POSTGRES_PASSWORD")
                    ?? AppCatalogRegistry.GenerateSecurePassword(24);
                envBuilder.AppendLine($"CORE_SECRET={coreSecret}");
                envBuilder.AppendLine($"POSTGRES_PASSWORD={postgresPassword}");
            }

            if (isInstallingDeveloperTool)
            {
                var previousEnv = await ssh.RunCommandAsync(
                    server, $"if [ -f '{envPath}' ]; then cat '{envPath}'; fi", ct);
                if (previousEnv.ExitCode != 0)
                    throw new InvalidOperationException("Failed to read the existing application environment file.");

                var env = DeveloperToolsCatalog.ReuseOrGenerateSecrets(template.Id, envBuilder.ToString(), previousEnv.StdOut);
                envBuilder.Clear().Append(env);
            }

            var envContent = envBuilder.ToString().TrimEnd();

            var dirTargets = new List<string> { appPath };
            foreach (var vol in template.Volumes)
            {
                if (!string.IsNullOrWhiteSpace(vol.HostSubPath))
                {
                    dirTargets.Add($"{appPath}/{vol.HostSubPath.Trim('/')}");
                }
            }

            deployLogs.AppendLine($"Preparing persistent directories under {appPath}...");
            var mkdirDirs = string.Join(" ", dirTargets.Select(d => $"'{d}'"));
            var chownOption = isInstallingOpenClaw || isInstallingSharing || isInstallingDeveloperTool ? "-h" : "-R";
            var mkdirResult = await ssh.RunCommandAsync(
                server,
                $"{prefix}mkdir -p {mkdirDirs} && {prefix}chown {chownOption} \"$(id -u):$(id -g)\" '{appPath}'",
                ct);
            if (mkdirResult.ExitCode != 0)
            {
                var err = string.IsNullOrWhiteSpace(mkdirResult.StdErr)
                    ? $"Failed to prepare app directory '{appPath}' (exit {mkdirResult.ExitCode})."
                    : mkdirResult.StdErr.Trim();
                await RecordCatalogFailureAsync(err);
                return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
            }

            if (isInstallingForgejo)
            {
                var ownership = await ssh.RunCommandAsync(
                    server, $"{prefix}chown 1000:1000 '{appPath}/data/forgejo'", ct);
                if (ownership.ExitCode != 0)
                    throw new InvalidOperationException("Failed to set ownership on the Forgejo data directory.");
            }

            if (isInstallingMattermost)
            {
                deployLogs.AppendLine($"Setting UID/GID 2000:2000 ownership on {appPath}/mattermost directories...");
                var mmPermCmd =
                    $"{prefix}mkdir -p '{appPath}/mattermost/config' '{appPath}/mattermost/data' '{appPath}/mattermost/logs' '{appPath}/mattermost/plugins' '{appPath}/mattermost/client/plugins' '{appPath}/mattermost/bleve-indexes' '{appPath}/postgres' && {prefix}chown -R 2000:2000 '{appPath}/mattermost'";
                var mmPermResult = await ssh.RunCommandAsync(server, mmPermCmd, ct);
                if (mmPermResult.ExitCode != 0)
                {
                    var err = string.IsNullOrWhiteSpace(mmPermResult.StdErr)
                        ? $"Failed to set Mattermost directory permissions under '{appPath}/mattermost' (exit {mmPermResult.ExitCode})."
                        : mmPermResult.StdErr.Trim();
                    await RecordCatalogFailureAsync(err);
                    return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
                }
            }

            if (isInstallingShotShare)
            {
                var dataDir = $"{appPath}/data";
                var prepare = await ssh.RunCommandAsync(server,
                    $"{prefix}touch '{dataDir}/.env' '{dataDir}/database.sqlite' && " +
                    $"{prefix}chown 82:82 '{dataDir}/.env' '{dataDir}/database.sqlite' '{dataDir}/uploads' && " +
                    $"{prefix}chmod 600 '{dataDir}/.env' '{dataDir}/database.sqlite'", ct);
                if (prepare.ExitCode != 0)
                    throw new InvalidOperationException("Failed to prepare ShotShare's persistent files.");
            }

            if (isInstallingMatrix)
            {
                var dataDir = $"{appPath}/data";
                var homeserverYaml = $"{dataDir}/homeserver.yaml";
                var escapedDomain = AppCatalogRegistry.EscapeSingleQuotes(domain!);

                deployLogs.AppendLine($"Setting UID/GID 991:991 ownership on {dataDir}...");
                var prepMatrixCmd = $"{prefix}mkdir -p '{dataDir}' && {prefix}chown -R 991:991 '{dataDir}'";
                var prepMatrixRes = await ssh.RunCommandAsync(server, prepMatrixCmd, ct);
                if (prepMatrixRes.ExitCode != 0)
                {
                    var err = string.IsNullOrWhiteSpace(prepMatrixRes.StdErr)
                        ? $"Failed to prepare Matrix data directory '{dataDir}' (exit {prepMatrixRes.ExitCode})."
                        : prepMatrixRes.StdErr.Trim();
                    await RecordCatalogFailureAsync(err);
                    return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
                }

                deployLogs.AppendLine($"Ensuring Synapse configuration exists for server_name={domain} (private mode, local user directory enabled, external federation disabled)...");
                const string matrixDefaultsPy =
                    "import os, yaml\n" +
                    "p = \"/data/homeserver.yaml\"\n" +
                    "with open(p, \"r\", encoding=\"utf-8\") as f:\n" +
                    "    cfg = yaml.safe_load(f) or {}\n" +
                    "if not isinstance(cfg, dict):\n" +
                    "    cfg = {}\n" +
                    "cfg[\"enable_registration\"] = False\n" +
                    "ud = cfg.get(\"user_directory\")\n" +
                    "if not isinstance(ud, dict):\n" +
                    "    ud = {}\n" +
                    "ud.setdefault(\"enabled\", True)\n" +
                    "ud.setdefault(\"search_all_users\", True)\n" +
                    "cfg[\"user_directory\"] = ud\n" +
                    "cfg.setdefault(\"federation_domain_whitelist\", [])\n" +
                    "tmp = p + \".tmp\"\n" +
                    "with open(tmp, \"w\", encoding=\"utf-8\") as f:\n" +
                    "    yaml.safe_dump(cfg, f, sort_keys=False)\n" +
                    "os.replace(tmp, p)";

                var generateAndLockCmd = string.Join('\n',
                [
                    $"if [ ! -f '{homeserverYaml}' ]; then",
                    $"  {prefix}docker run --rm -v '{dataDir}:/data' -e SYNAPSE_SERVER_NAME='{escapedDomain}' -e SYNAPSE_REPORT_STATS=no '{escapedImage}' generate",
                    "fi",
                    $"{prefix}docker run --rm --entrypoint python3 -v '{dataDir}:/data' '{escapedImage}' -c '{matrixDefaultsPy}'",
                    $"{prefix}chown -R 991:991 '{dataDir}'"
                ]);
                var genRes = await ssh.RunCommandAsync(server, generateAndLockCmd, ct);
                if (genRes.ExitCode != 0)
                {
                    var err = string.IsNullOrWhiteSpace(genRes.StdErr)
                        ? (string.IsNullOrWhiteSpace(genRes.StdOut)
                            ? $"Failed to generate Matrix Synapse configuration (exit {genRes.ExitCode})."
                            : genRes.StdOut.Trim())
                        : genRes.StdErr.Trim();
                    await RecordCatalogFailureAsync(err);
                    return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
                }
            }

            if (!isInstallingOpenClaw)
            {
                await WriteCatalogEnvAsync(server, template, envPath, envContent, ct);
            }

            var needsSharedNetwork = template.AttachSharedNetwork
                && ((!isInstallingNextcloud && !isInstallingMattermost) || !string.IsNullOrEmpty(domain));
            if (needsSharedNetwork)
            {
                var netRes = await ssh.RunCommandAsync(server, AppComposeGenerator.BuildEnsureNetworkCommand(prefix), ct);
                if (netRes.ExitCode != 0)
                {
                    var err = string.IsNullOrWhiteSpace(netRes.StdErr)
                        ? $"Failed to ensure network '{AppComposeGenerator.SharedNetworkName}' (exit {netRes.ExitCode})."
                        : netRes.StdErr.Trim();
                    await RecordCatalogFailureAsync(err);
                    return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
                }
            }

            if (!string.IsNullOrWhiteSpace(template.VpnStaticIp))
            {
                deployLogs.AppendLine($"Ensuring private VPN network '{AppComposeGenerator.VpnNetworkName}' ({AppComposeGenerator.VpnNetworkSubnet})...");
                var vpnNetRes = await ssh.RunCommandAsync(server, AppComposeGenerator.BuildEnsureVpnNetworkCommand(prefix), ct);
                if (vpnNetRes.ExitCode != 0)
                {
                    var err = string.IsNullOrWhiteSpace(vpnNetRes.StdErr)
                        ? $"Failed to ensure VPN network '{AppComposeGenerator.VpnNetworkName}' (exit {vpnNetRes.ExitCode})."
                        : vpnNetRes.StdErr.Trim();
                    await RecordCatalogFailureAsync(err);
                    return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
                }
            }

            var app = new WebApp
            {
                Id = Guid.NewGuid(),
                ServerId = serverId,
                Name = name,
                SourceType = "Catalog",
                TemplateId = template.Id,
                DockerImage = template.DockerImage,
                ExtraPortsJson = AppCatalogRegistry.SerializeExtraPorts(extraPorts),
                RepoUrl = string.Empty,
                Branch = string.Empty,
                DockerfilePath = string.Empty,
                InternalPort = template.InternalWebPort,
                Domain = domain,
                HostPort = hostPort,
                LastDeployStatus = "Running",
                LastDeployedAt = DateTime.UtcNow,
                CreatedAt = DateTime.UtcNow
            };

            if (isInstallingOpenClaw)
            {
                deployLogs.AppendLine("Preparing the isolated OpenClaw network and initial gateway configuration.");
                envContent = await OpenClawCatalog.PrepareAsync(ssh, server, app, normalizedConfig, ct);
                await ssh.WriteFileAsync(server, envPath, envContent, ct);
            }
            app.EncryptedEnvVars = secretProtector.ProtectOptional(envContent);

            var composeYaml = AppComposeGenerator.GenerateCatalogAppCompose(app, template, extraPorts, envContent);
            await ssh.WriteFileAsync(server, composePath, composeYaml, ct);
            deployLogs.AppendLine($"Wrote {composePath}.");

            if (!template.AttachSharedNetwork && !string.IsNullOrWhiteSpace(template.VpnStaticIp) && !string.IsNullOrEmpty(domain))
            {
                deployLogs.AppendLine($"Connecting Caddy reverse proxy to '{AppComposeGenerator.VpnNetworkName}' for HTTPS routing to {template.VpnStaticIp}:{app.InternalPort}...");
                await ssh.RunCommandAsync(server, AppComposeGenerator.BuildConnectCaddyToVpnNetworkCommand(prefix), ct);
            }

            deployLogs.AppendLine($"Starting '{name}' via Docker Compose...");
            var upCmd = isInstallingOpenClaw
                ? OpenClawCatalog.StartCommand(prefix, name)
                : isInstallingDeveloperTool
                    ? $"{prefix}docker compose --progress plain --env-file '{envPath}' -f '{composePath}' up -d --wait --wait-timeout 240"
                    : BuildAtomicRecreateCommand(prefix, name, composePath);
            var runResult = await ssh.RunCommandAsync(server, upCmd, ct);
            if (runResult.ExitCode != 0)
            {
                var err = isInstallingOpenClaw
                    ? $"OpenClaw did not become healthy (exit {runResult.ExitCode}). Check its container logs on the VM."
                    : string.IsNullOrWhiteSpace(runResult.StdErr)
                    ? (string.IsNullOrWhiteSpace(runResult.StdOut)
                        ? $"Failed to start container '{name}' (exit {runResult.ExitCode})."
                        : runResult.StdOut.Trim())
                    : runResult.StdErr.Trim();
                await RecordCatalogFailureAsync(err);
                return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
            }

            if (isInstallingMatrix)
            {
                deployLogs.AppendLine($"Waiting for '{name}' to pass healthcheck...");
                var waitHealthyCmd = string.Join('\n',
                [
                    "healthy=0",
                    "for i in $(seq 1 45); do",
                    $"  status=$({prefix}docker inspect --format '{{{{.State.Health.Status}}}}' '{name}' 2>/dev/null || echo 'starting')",
                    "  if [ \"$status\" = \"healthy\" ]; then",
                    "    healthy=1",
                    "    break",
                    "  fi",
                    $"  if {prefix}docker exec '{name}' curl -fSs http://localhost:8008/health >/dev/null 2>&1; then",
                    "    healthy=1",
                    "    break",
                    "  fi",
                    "  sleep 2",
                    "done",
                    "if [ \"$healthy\" != \"1\" ]; then",
                    "  echo 'Matrix Synapse did not become healthy in time.' >&2",
                    "  exit 1",
                    "fi"
                ]);
                var healthRes = await ssh.RunCommandAsync(server, waitHealthyCmd, ct);
                if (healthRes.ExitCode != 0)
                {
                    var err = string.IsNullOrWhiteSpace(healthRes.StdErr)
                        ? "Matrix Synapse container did not become healthy within 90 seconds."
                        : healthRes.StdErr.Trim();
                    await RecordCatalogFailureAsync(err);
                    return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
                }

                deployLogs.AppendLine($"Creating initial Matrix admin user '@{matrixAdminUsername}:{domain}'...");
                var escapedAdminUser = AppCatalogRegistry.EscapeSingleQuotes(matrixAdminUsername);
                var escapedAdminPass = AppCatalogRegistry.EscapeSingleQuotes(matrixAdminPassword);
                var registerCmd =
                    $"{prefix}docker exec '{name}' register_new_matrix_user -u '{escapedAdminUser}' -p '{escapedAdminPass}' -a -c /data/homeserver.yaml http://localhost:8008";
                var registerRes = await ssh.RunCommandAsync(server, registerCmd, ct);
                if (registerRes.ExitCode != 0)
                {
                    var combinedOutput = $"{registerRes.StdOut}\n{registerRes.StdErr}";
                    if (combinedOutput.Contains("User ID already taken", StringComparison.OrdinalIgnoreCase))
                    {
                        deployLogs.AppendLine($"Admin user '@{matrixAdminUsername}:{domain}' already exists in preserved data; skipping creation.");
                    }
                    else
                    {
                        var err = string.IsNullOrWhiteSpace(registerRes.StdErr)
                            ? (string.IsNullOrWhiteSpace(registerRes.StdOut)
                                ? $"Failed to create Matrix admin user '@{matrixAdminUsername}:{domain}' (exit {registerRes.ExitCode})."
                                : registerRes.StdOut.Trim())
                            : registerRes.StdErr.Trim();
                        await RecordCatalogFailureAsync(err);
                        return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
                    }
                }
                else
                {
                    deployLogs.AppendLine($"Created Matrix admin user '@{matrixAdminUsername}:{domain}'.");
                }
            }

            if (isInstallingForgejo)
            {
                await SeedForgejoAdminAsync(server, name, composePath, envPath, envContent, normalizedConfig["admin_email"], ct);
                deployLogs.AppendLine("Forgejo administrator is ready.");
            }

            // Open required extra ports (e.g. WireGuard UDP port) in UFW if active
            var ufwPorts = extraPorts
                .Where((p, idx) => idx < template.ExtraPorts.Count && template.ExtraPorts[idx].OpenInUfw)
                .ToList();
            if (ufwPorts.Count > 0)
            {
                await ApplyUfwRulesAsync(server, ufwPorts, allow: true, ct);
            }

            // Do NOT restart or re-point wg-easy during AdGuard Home install:
            // 1) Active VPN sessions stay online so the user can open http://172.28.0.10:3000.
            // 2) AdGuard Home does not bind DNS port 53 until initial setup completes.
            List<WebApp> serverWgEasyApps = [];
            if (isInstallingAdGuard)
            {
                serverWgEasyApps = await db.WebApps
                    .AsNoTracking()
                    .Where(a => a.ServerId == serverId
                        && a.SourceType == "Catalog"
                        && a.TemplateId == AppCatalogRegistry.WgEasyTemplateId)
                    .ToListAsync(ct);

                if (serverWgEasyApps.Count > 0)
                {
                    deployLogs.AppendLine($"Left WireGuard untouched so active VPN sessions remain online. Complete AdGuard Home setup at http://{AppComposeGenerator.AdGuardVpnStaticIp}:3000, then click 'Link WireGuard DNS'.");
                }
            }

            deployLogs.AppendLine($"Installed {template.Name} ({template.DockerImage}) on {server.Name}.");

            var finishedAt = DateTime.UtcNow;
            app.LastDeployedAt = finishedAt;

            db.WebApps.Add(app);
            db.DeploymentRecords.Add(new DeploymentRecord
            {
                Id = Guid.NewGuid(),
                WebAppId = app.Id,
                ServerId = serverId,
                AppName = app.Name,
                SourceType = "Catalog",
                CatalogImage = template.DockerImage,
                Status = "Success",
                Branch = null,
                CommitHash = null,
                CommitMessage = $"Installed from App Catalog ({template.Name})",
                Logs = deployLogs.ToString().TrimEnd(),
                StartedAt = startedAt,
                FinishedAt = finishedAt
            });
            await db.SaveChangesAsync(ct);
            OverviewController.InvalidateCache(cache, CurrentUserId);

            await audit.LogAsync(new AuditEvent(
                AuditCategories.App,
                AuditActions.AppInstall,
                AuditTargetTypes.Application,
                app.Id.ToString(),
                app.Name,
                $"{template.Name} ({template.DockerImage})"));

            AdGuardMetadataDto? adGuardMeta = isInstallingAdGuard
                ? await BuildAdGuardMetadataAsync(server, app, serverWgEasyApps, ct)
                : null;
            NextcloudMetadataDto? nextcloudMeta = isInstallingNextcloud
                ? await BuildNextcloudMetadataAsync(server, app, ct)
                : null;
            MattermostMetadataDto? mattermostMeta = isInstallingMattermost
                ? await BuildMattermostMetadataAsync(server, app, ct)
                : null;
            MatrixMetadataDto? matrixMeta = isInstallingMatrix
                ? await BuildMatrixMetadataAsync(server, app, ct)
                : null;

            var dto = WebAppSummaryDto.FromEntity(app, adGuardMeta, nextcloudMeta, mattermostMeta, matrixMeta,
                isInstallingOpenClaw ? OpenClawCatalog.GetUrl(app, envContent) : null,
                isInstallingForgejo ? normalizedConfig["admin_username"] : null);
            return CreatedAtAction(nameof(GetById), new { serverId, appId = app.Id }, dto);
        }
        catch (Exception ex)
        {
            await RecordCatalogFailureAsync(ex.Message);
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    [HttpPut("{appId:guid}")]
    public async Task<ActionResult<WebAppSummaryDto>> Update(
        Guid serverId,
        Guid appId,
        [FromBody] UpdateWebAppRequest request,
        CancellationToken ct)
    {
        var userId = CurrentUserId;
        if (!await db.WebApps.AnyAsync(a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId, ct))
        {
            return NotFound(new { error = "Application not found." });
        }

        using var operation = deploymentLock.TryAcquire(appId);
        if (operation is null || await deploymentLock.HasActiveDeploymentAsync(db, appId, ct))
        {
            return Conflict(new { error = "Another operation is in progress for this application." });
        }

        var app = await db.WebApps
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId, ct);

        if (app is null)
        {
            return NotFound(new { error = "Application not found." });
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
            return BadRequest(new { error = $"A custom domain is required for {catalogTemplate.Name}." });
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
            return BadRequest(new { error = validationError });
        }

        if (request.ComposeContent is not null)
        {
            var composeError = CustomAppCompose.ValidateContent(request.ComposeContent, targetService, domain);
            if (composeError is not null)
                return BadRequest(new { error = composeError });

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
                    return BadRequest(new { error = managedError });
            }
        }

        var portConflict = await FindConflictingHostPortAppAsync(serverId, hostPort, appId, ct);
        if (portConflict is not null)
        {
            return Conflict(new
            {
                error = $"Host port {hostPort} is already assigned to application '{portConflict}' on this server."
            });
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

        return Ok(WebAppSummaryDto.FromEntity(app));
    }

    [HttpPost("{appId:guid}/apply-config")]
    public async Task<ActionResult<WebAppSummaryDto>> ApplyConfig(
        Guid serverId,
        Guid appId,
        [FromBody] UpdateWebAppRequest request,
        CancellationToken ct)
    {
        var userId = CurrentUserId;
        if (!await db.WebApps.AnyAsync(a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId, ct))
        {
            return NotFound(new { error = "Application not found." });
        }

        using var operation = deploymentLock.TryAcquire(appId);
        if (operation is null || await deploymentLock.HasActiveDeploymentAsync(db, appId, ct))
        {
            return Conflict(new { error = "Another operation is in progress for this application." });
        }

        var app = await db.WebApps
            .Include(a => a.Server)
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId, ct);

        if (app is null)
        {
            return NotFound(new { error = "Application not found." });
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
            return BadRequest(new { error = $"A custom domain is required for {catalogTemplate.Name}." });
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
            return BadRequest(new { error = validationError });
        }

        if (request.ComposeContent is not null)
        {
            var composeError = CustomAppCompose.ValidateContent(request.ComposeContent, targetService, domain);
            if (composeError is not null)
                return BadRequest(new { error = composeError });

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
                    return BadRequest(new { error = managedError });
            }
        }

        var portConflict = await FindConflictingHostPortAppAsync(serverId, hostPort, appId, ct);
        if (portConflict is not null)
        {
            return Conflict(new
            {
                error = $"Host port {hostPort} is already assigned to application '{portConflict}' on this server."
            });
        }

        if (app.DeploymentMode != AppDeploymentMode.Dockerfile && !app.Server.DockerInstalled)
        {
            return BadRequest(new { error = "Docker must be installed on this server before applying Compose settings." });
        }

        var routingChanged = !string.Equals(app.Domain, domain, StringComparison.OrdinalIgnoreCase)
            || app.InternalPort != request.InternalPort
            || app.HostPort != hostPort;
        var composeEdited = request.ComposeContent is not null;
        var previousEnv = secretProtector.UnprotectOptional(app.EncryptedEnvVars);
        var configDetails = AuditDetails.Combine(
            AuditDetails.DescribeEnvChanges(previousEnv, request.EnvVars),
            composeEdited ? "Compose updated" : null);
        ApplyUpdateToEntity(app, request, branch, dockerfile, domain, hostPort, isCatalog);
        if (app.DeploymentMode != AppDeploymentMode.Dockerfile && !composeEdited)
        {
            var deployment = DeploymentsController.QueueDeployment(db, app, "Configuration update queued.");
            await db.SaveChangesAsync(ct);
            OverviewController.InvalidateCache(cache, CurrentUserId);

            await audit.LogAsync(new AuditEvent(
                AuditCategories.Config,
                AuditActions.AppConfigApply,
                AuditTargetTypes.Application,
                app.Id.ToString(),
                app.Name,
                AuditDetails.Combine("Configuration update queued", configDetails)));

            return AcceptedAtAction(nameof(DeploymentsController.GetById), "Deployments",
                new { id = deployment.Id }, WebAppSummaryDto.FromEntity(app));
        }

        await db.SaveChangesAsync(ct);

        var server = app.Server;
        var prefix = DockerCommandService.DockerPrefix(server);
        var appPath = $"/opt/devopstools/apps/{app.Name}";
        var envPath = $"{appPath}/.env";

        try
        {
            if (isCatalog)
            {
                var template = AppCatalogRegistry.GetById(app.TemplateId);
                if (template is null)
                {
                    return BadRequest(new { error = $"Unknown catalog template '{app.TemplateId}'." });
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
                    return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
                }

                var envVarsCatalog = AppCatalogRegistry.NormalizeEnvPasswordHash(
                    secretProtector.UnprotectOptional(app.EncryptedEnvVars) ?? string.Empty);
                if (IsWgEasyApp(app) && AppCatalogRegistry.GetEnvVar(envVarsCatalog, "INSECURE") is null)
                {
                    envVarsCatalog = AppCatalogRegistry.UpsertEnvVar(envVarsCatalog, "INSECURE", "true");
                }
                if (IsNextcloudApp(app))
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
                if (IsMattermostApp(app))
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
                        return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
                    }
                }
                if (IsMatrixApp(app))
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
                        return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
                    }
                }
                if (OpenClawCatalog.Matches(app))
                {
                    envVarsCatalog = await OpenClawCatalog.ReconfigureAsync(ssh, server, app, envVarsCatalog, ct);
                }
                app.EncryptedEnvVars = secretProtector.ProtectOptional(envVarsCatalog);
                await WriteCatalogEnvAsync(server, template, envPath, envVarsCatalog, ct);

                var needsSharedNetwork = template.AttachSharedNetwork
                    && ((!IsNextcloudApp(app) && !IsMattermostApp(app)) || !string.IsNullOrEmpty(app.Domain));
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
                    : BuildAtomicRecreateCommand(prefix, app.Name, catalogComposePath);
                if (IsWgEasyApp(app))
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
                            return BadRequest(new { error = err });
                        }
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
                        return BadRequest(new { error = err });
                    }
                }

                app.LastDeployStatus = "Running";
                await db.SaveChangesAsync(ct);

                AdGuardMetadataDto? adGuardMeta = null;
                if (IsAdGuardHomeApp(app))
                {
                    var wgApps = await db.WebApps
                        .Where(a => a.ServerId == serverId
                            && a.SourceType == "Catalog"
                            && a.TemplateId == AppCatalogRegistry.WgEasyTemplateId)
                        .ToListAsync(ct);
                    adGuardMeta = await BuildAdGuardMetadataAsync(server, app, wgApps, ct);
                }

                NextcloudMetadataDto? nextcloudMeta = IsNextcloudApp(app)
                    ? await BuildNextcloudMetadataAsync(server, app, ct)
                    : null;
                MattermostMetadataDto? mattermostMeta = IsMattermostApp(app)
                    ? await BuildMattermostMetadataAsync(server, app, ct)
                    : null;
                MatrixMetadataDto? matrixMeta = IsMatrixApp(app)
                    ? await BuildMatrixMetadataAsync(server, app, ct)
                    : null;

                if (routingChanged)
                {
                    var reloadError = await ReloadCaddyAsync(server, ct);
                    if (reloadError is not null)
                        return StatusCode(StatusCodes.Status502BadGateway, new { error = reloadError });
                }

                await audit.LogAsync(new AuditEvent(
                    AuditCategories.Config,
                    AuditActions.AppConfigApply,
                    AuditTargetTypes.Application,
                    app.Id.ToString(),
                    app.Name,
                    configDetails));

                return Ok(WebAppSummaryDto.FromEntity(app, adGuardMeta, nextcloudMeta, mattermostMeta, matrixMeta));
            }

            if (app.DeploymentMode != AppDeploymentMode.Dockerfile)
            {
                return await ApplyCustomComposeAsync(app, request.ComposeContent!, routingChanged, configDetails, ct);
            }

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
                    return BadRequest(new
                    {
                        error = "Local Docker image not found. Please run a full Redeploy."
                    });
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
                return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
            }

            var envVars = secretProtector.UnprotectOptional(app.EncryptedEnvVars) ?? string.Empty;
            await ssh.WritePrivateFileAsync(server, envPath, envVars, ct);
            await ssh.RunCommandAsync(server, $"chmod 600 '{envPath}'", ct);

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

            // Recreate container from existing local image with updated ports, labels (picked up automatically by caddy-docker-proxy), and .env
            var upCmd = $"{prefix}docker compose --progress plain --env-file '{envPath}' -f '{composePath}' up -d --no-build --remove-orphans --force-recreate";
            var upResult = await ssh.RunCommandAsync(server, upCmd, ct);
            if (upResult.ExitCode != 0)
            {
                var err = string.IsNullOrWhiteSpace(upResult.StdErr)
                    ? (string.IsNullOrWhiteSpace(upResult.StdOut)
                        ? $"Failed to recreate container (exit {upResult.ExitCode})."
                        : upResult.StdOut.Trim())
                    : upResult.StdErr.Trim();
                return BadRequest(new { error = err });
            }

            if (routingChanged)
            {
                var reloadError = await ReloadCaddyAsync(server, ct);
                if (reloadError is not null)
                    return StatusCode(StatusCodes.Status502BadGateway, new { error = reloadError });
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

            return Ok(WebAppSummaryDto.FromEntity(app));
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    [HttpPost("{appId:guid}/adguard/link-wireguard")]
    public async Task<ActionResult<AdGuardWireGuardLinkResponseDto>> LinkAdGuardToWireGuard(
        Guid serverId,
        Guid appId,
        CancellationToken ct)
    {
        var userId = CurrentUserId;
        var adGuardApp = await db.WebApps
            .Include(a => a.Server)
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId, ct);

        if (adGuardApp is null)
        {
            return NotFound(new { error = "Application not found." });
        }

        if (!IsAdGuardHomeApp(adGuardApp))
        {
            return BadRequest(new { error = "This action is only supported for AdGuard Home applications." });
        }

        var server = adGuardApp.Server;
        if (!await IsAdGuardConfiguredAsync(server, adGuardApp, ct))
        {
            return BadRequest(new
            {
                error = $"Complete the AdGuard Home setup wizard (http://{AppComposeGenerator.AdGuardVpnStaticIp}:3000) first so DNS port 53 is active, then link WireGuard DNS."
            });
        }

        var wgApps = await db.WebApps
            .Where(a => a.ServerId == serverId
                && a.SourceType == "Catalog"
                && a.TemplateId == AppCatalogRegistry.WgEasyTemplateId)
            .ToListAsync(ct);

        if (wgApps.Count == 0)
        {
            return BadRequest(new { error = "No WireGuard VPN (wg-easy) application is installed on this server." });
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
                    return StatusCode(StatusCodes.Status502BadGateway, new
                    {
                        error = result.Error ?? $"Failed to update WireGuard '{wgApp.Name}'."
                    });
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
            OverviewController.InvalidateCache(cache, CurrentUserId);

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

            return Ok(new AdGuardWireGuardLinkResponseDto(
                WebAppSummaryDto.FromEntity(adGuardApp, adGuardMeta),
                message,
                VpnReconnectRecommended: true));
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    [HttpPost("{appId:guid}/adguard/unlink-wireguard")]
    public async Task<ActionResult<AdGuardWireGuardLinkResponseDto>> UnlinkAdGuardFromWireGuard(
        Guid serverId,
        Guid appId,
        CancellationToken ct)
    {
        var userId = CurrentUserId;
        var adGuardApp = await db.WebApps
            .Include(a => a.Server)
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId, ct);

        if (adGuardApp is null)
        {
            return NotFound(new { error = "Application not found." });
        }

        if (!IsAdGuardHomeApp(adGuardApp))
        {
            return BadRequest(new { error = "This action is only supported for AdGuard Home applications." });
        }

        var server = adGuardApp.Server;
        var isConfigured = await IsAdGuardConfiguredAsync(server, adGuardApp, ct);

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

            return Ok(new AdGuardWireGuardLinkResponseDto(
                WebAppSummaryDto.FromEntity(adGuardApp, alreadyMeta),
                "WireGuard is not currently linked to AdGuard Home DNS.",
                VpnReconnectRecommended: false));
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
                    return StatusCode(StatusCodes.Status502BadGateway, new
                    {
                        error = result.Error ?? $"Failed to revert WireGuard '{wgApp.Name}' DNS."
                    });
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
            OverviewController.InvalidateCache(cache, CurrentUserId);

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

            return Ok(new AdGuardWireGuardLinkResponseDto(
                WebAppSummaryDto.FromEntity(adGuardApp, adGuardMeta),
                message,
                VpnReconnectRecommended: true));
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    [HttpDelete("{appId:guid}")]
    public async Task<IActionResult> Delete(
        Guid serverId,
        Guid appId,
        [FromQuery] bool removeVolumes = true,
        CancellationToken ct = default)
    {
        var userId = CurrentUserId;
        if (!await db.WebApps.AnyAsync(a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId, ct))
        {
            return NotFound(new { error = "Application not found." });
        }

        using var operation = deploymentLock.TryAcquire(appId);
        if (operation is null || await deploymentLock.HasActiveDeploymentAsync(db, appId, ct))
        {
            return Conflict(new { error = "Another operation is in progress for this application." });
        }

        var app = await db.WebApps
            .Include(a => a.Server)
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId && a.Server.OwnerUserId == userId, ct);

        if (app is null)
        {
            return NotFound(new { error = "Application not found." });
        }

        if (!WebAppValidators.IsValidName(app.Name))
        {
            return BadRequest(new { error = "Invalid application name." });
        }

        var primaryContainer = DeveloperToolsCatalog.PrimaryContainerName(app.Name, app.TemplateId);
        if (await docker.IsContainerProtectedAsync(app.Server, primaryContainer, ct))
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new { error = "Cannot uninstall or remove a protected core container (sindri.protected=true)." });
        }

        var prefix = DockerCommandService.DockerPrefix(app.Server);
        var appPath = $"/opt/devopstools/apps/{app.Name}";
        var composeFile = $"{appPath}/docker-compose.devopstools.yml";

        try
        {
            if (IsCatalogApp(app))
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
                        return StatusCode(StatusCodes.Status502BadGateway, new { error = "Could not remove the OpenClaw network or container." });
                }
                else if (DeveloperToolsCatalog.Matches(app.TemplateId))
                {
                    var uninstall = await ssh.RunCommandAsync(app.Server,
                        $"if [ -f '{catalogComposePath}' ]; then {prefix}docker compose -f '{catalogComposePath}' down || exit 1; fi\n" +
                        cleanupStep, ct);
                    if (uninstall.ExitCode != 0)
                        return StatusCode(StatusCodes.Status502BadGateway, new { error = "Could not remove the application's Docker Compose stack." });
                }
                else
                {
                    await ssh.RunCommandAsync(app.Server, removeCatalogCmd, ct);
                }

                var extraPorts = AppCatalogRegistry.ParseExtraPorts(app.ExtraPortsJson);
                if (extraPorts.Count > 0)
                {
                    await ApplyUfwRulesAsync(app.Server, extraPorts, allow: false, ct);
                }

                var isDeletingAdGuard = IsAdGuardHomeApp(app);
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

                                var revertResult = await ReconcileWgEasyDnsAsync(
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
                OverviewController.InvalidateCache(cache, CurrentUserId);

                await audit.LogAsync(new AuditEvent(
                    AuditCategories.App,
                    AuditActions.AppUninstall,
                    AuditTargetTypes.Application,
                    app.Id.ToString(),
                    app.Name,
                    AuditDetails.Combine(templateName, removeVolumes ? "volumes removed" : "volumes preserved")));

                return NoContent();
            }

            if (app.DeploymentMode != AppDeploymentMode.Dockerfile)
            {
                var removalFile = CustomAppCompose.Quote($"{appPath}/{CustomAppCompose.RemovalFileName}");
                var protectedContainers = await ssh.RunCommandAsync(app.Server, $"""
                    if [ -f {removalFile} ]; then
                      {prefix}docker ps -aq --filter 'label=com.docker.compose.project={app.Name}' --filter 'label=sindri.protected=true'
                    fi
                    """, ct);
                if (protectedContainers.ExitCode != 0)
                    return StatusCode(StatusCodes.Status502BadGateway, new { error = "Could not check the Compose project's containers." });
                if (!string.IsNullOrWhiteSpace(protectedContainers.StdOut))
                    return StatusCode(StatusCodes.Status403Forbidden, new { error = "Cannot uninstall a project with a protected container." });

                var removeData = removeVolumes ? " --volumes" : string.Empty;
                var compose = CustomAppCompose.BuildPrefix(prefix, app);
                var down = await ssh.RunCommandAsync(app.Server,
                    $"if [ -f {removalFile} ]; then {compose} --env-file /dev/null -f {removalFile} down --remove-orphans{removeData}; fi", ct);
                if (down.ExitCode != 0)
                    return StatusCode(StatusCodes.Status502BadGateway, new { error = down.StdErr.Trim() });

                if (removeVolumes)
                {
                    var cleanup = await ssh.RunCommandAsync(app.Server, $"{prefix}rm -rf -- '{appPath}'", ct);
                    if (cleanup.ExitCode != 0)
                        return StatusCode(StatusCodes.Status502BadGateway, new { error = "Could not remove the Compose project directory." });
                }

                await RemoveUpdateStatusAsync(app, ct);
                db.WebApps.Remove(app);
                await db.SaveChangesAsync(ct);
                OverviewController.InvalidateCache(cache, CurrentUserId);

                await audit.LogAsync(new AuditEvent(
                    AuditCategories.App,
                    AuditActions.AppDelete,
                    AuditTargetTypes.Application,
                    app.Id.ToString(),
                    app.Name,
                    AuditDetails.Combine(app.DeploymentMode.ToString(), removeVolumes ? "volumes removed" : "volumes preserved")));

                return NoContent();
            }

            var downCmd = $"if [ -f '{composeFile}' ]; then {prefix}docker compose --progress plain -f '{composeFile}' down --rmi local; fi";
            var downResult = await ssh.RunCommandAsync(app.Server, downCmd, ct);
            if (downResult.ExitCode != 0)
            {
                var err = string.IsNullOrWhiteSpace(downResult.StdErr)
                    ? $"docker compose down failed (exit {downResult.ExitCode})"
                    : downResult.StdErr.Trim();
                return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
            }

            var imageName = AppComposeGenerator.GetAppImageName(app.Name);
            await ssh.RunCommandAsync(app.Server, $"{prefix}docker rmi -f '{imageName}:previous' 2>/dev/null || true", ct);

            var rmCmd = $"{prefix}rm -rf '{appPath}'";
            await ssh.RunCommandAsync(app.Server, rmCmd, ct);

            await RemoveUpdateStatusAsync(app, ct);
            db.WebApps.Remove(app);
            await db.SaveChangesAsync(ct);
            OverviewController.InvalidateCache(cache, CurrentUserId);

            await audit.LogAsync(new AuditEvent(
                AuditCategories.App,
                AuditActions.AppDelete,
                AuditTargetTypes.Application,
                app.Id.ToString(),
                app.Name,
                AuditDetails.Combine(app.DeploymentMode.ToString(), removeVolumes ? "volumes removed" : "volumes preserved")));

            return NoContent();
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    private async Task RemoveUpdateStatusAsync(WebApp app, CancellationToken ct)
    {
        var status = await db.AppUpdateStatuses.SingleOrDefaultAsync(
            item => item.ServerId == app.ServerId && item.AppName == app.Name, ct);
        if (status is not null)
            db.AppUpdateStatuses.Remove(status);
    }

    private static readonly JsonSerializerOptions MatrixJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private sealed record MatrixContainerTarget(
        WebApp? App,
        string ContainerName,
        string ServerName);

    [HttpGet("matrix/users")]
    public async Task<ActionResult<MatrixUsersResponseDto>> ListMatrixUsers(
        Guid serverId,
        [FromQuery] Guid? appId = null,
        CancellationToken ct = default)
    {
        var server = await FindOwnedServerAsync(serverId, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        if (!server.DockerInstalled)
        {
            return BadRequest(new { error = "Docker is not installed on this server." });
        }

        try
        {
            var target = await ResolveMatrixTargetAsync(server, appId, ct);
            if (target is null)
            {
                return NotFound(new { error = "No running Matrix (Synapse) container was found on this server." });
            }

            var prefix = DockerCommandService.DockerPrefix(server);
            var queryCmd =
                $"{prefix}docker exec '{target.ContainerName}' python3 -c \"import sqlite3, json; conn=sqlite3.connect('file:/data/homeserver.db?mode=ro', uri=True); rows=conn.execute('SELECT name, admin, deactivated FROM users ORDER BY creation_ts').fetchall(); conn.close(); print(json.dumps([{{'name': r[0], 'admin': bool(r[1]), 'deactivated': bool(r[2])}} for r in rows]))\"";

            var queryRes = await ssh.RunCommandAsync(server, queryCmd, ct);
            if (queryRes.ExitCode != 0)
            {
                var err = string.IsNullOrWhiteSpace(queryRes.StdErr)
                    ? $"Failed to query Matrix users database (exit {queryRes.ExitCode})."
                    : queryRes.StdErr.Trim();
                return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
            }

            var jsonPayload = queryRes.StdOut
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .LastOrDefault(line => line.StartsWith('[') && line.EndsWith(']'))
                ?? queryRes.StdOut.Trim();

            var users = string.IsNullOrWhiteSpace(jsonPayload)
                ? new List<MatrixUserDto>()
                : JsonSerializer.Deserialize<List<MatrixUserDto>>(jsonPayload, MatrixJsonOptions) ?? [];

            var serverName = target.ServerName;
            if (string.IsNullOrWhiteSpace(serverName))
            {
                var firstWithDomain = users.FirstOrDefault(u => u.Name.Contains(':'));
                if (firstWithDomain is not null)
                {
                    var colonIdx = firstWithDomain.Name.IndexOf(':');
                    if (colonIdx > 0 && colonIdx + 1 < firstWithDomain.Name.Length)
                    {
                        serverName = firstWithDomain.Name[(colonIdx + 1)..].Trim();
                    }
                }
            }

            var (config, msc4140Enabled) = await ReadMatrixStateAsync(server, target.ContainerName, ct);
            var (callsEnabled, callsStatus) = await GetMatrixCallsStatusAsync(server, msc4140Enabled, ct);

            return Ok(new MatrixUsersResponseDto(serverName, target.ContainerName, users, config, callsEnabled, callsStatus));
        }
        catch (JsonException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "Failed to parse Matrix user list returned by Synapse." });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    [HttpPost("matrix/config")]
    public async Task<ActionResult<MatrixConfigDto>> UpdateMatrixConfig(
        Guid serverId,
        [FromBody] UpdateMatrixConfigRequest request,
        [FromQuery] Guid? appId = null,
        CancellationToken ct = default)
    {
        var server = await FindOwnedServerAsync(serverId, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        if (!server.DockerInstalled)
        {
            return BadRequest(new { error = "Docker is not installed on this server." });
        }

        try
        {
            var target = await ResolveMatrixTargetAsync(server, appId, ct);
            if (target is null)
            {
                return NotFound(new { error = "No running Matrix (Synapse) container was found on this server." });
            }

            var prefix = DockerCommandService.DockerPrefix(server);
            var searchAllPy = request.SearchAllUsers ? "True" : "False";
            var disableFedPy = request.DisableFederation ? "True" : "False";
            var updatePy =
                "import json, os, yaml\n" +
                "p = \"/data/homeserver.yaml\"\n" +
                "st = os.stat(p)\n" +
                "with open(p, \"r\", encoding=\"utf-8\") as f:\n" +
                "    cfg = yaml.safe_load(f) or {}\n" +
                "if not isinstance(cfg, dict):\n" +
                "    cfg = {}\n" +
                "ud = cfg.get(\"user_directory\")\n" +
                "if not isinstance(ud, dict):\n" +
                "    ud = {}\n" +
                "    cfg[\"user_directory\"] = ud\n" +
                "ud[\"enabled\"] = True\n" +
                $"ud[\"search_all_users\"] = {searchAllPy}\n" +
                $"if {disableFedPy}:\n" +
                "    cfg[\"federation_domain_whitelist\"] = []\n" +
                "else:\n" +
                "    cfg.pop(\"federation_domain_whitelist\", None)\n" +
                "tmp = p + \".tmp\"\n" +
                "with open(tmp, \"w\", encoding=\"utf-8\") as f:\n" +
                "    yaml.safe_dump(cfg, f, sort_keys=False)\n" +
                "try:\n" +
                "    os.chown(tmp, st.st_uid, st.st_gid)\n" +
                "    os.chmod(tmp, st.st_mode)\n" +
                "except PermissionError:\n" +
                "    pass\n" +
                "os.replace(tmp, p)\n" +
                "wl = cfg.get(\"federation_domain_whitelist\", None)\n" +
                "print(json.dumps({\"searchAllUsers\": bool(ud.get(\"search_all_users\", False)), \"disableFederation\": isinstance(wl, list) and len(wl) == 0}))";

            var startedAt = DateTime.UtcNow;
            var updateCmd = $"{prefix}docker exec '{target.ContainerName}' python3 -c '{updatePy}'";
            var updateRes = await ssh.RunCommandAsync(server, updateCmd, ct);
            if (updateRes.ExitCode != 0)
            {
                var err = string.IsNullOrWhiteSpace(updateRes.StdErr)
                    ? $"Failed to update Matrix Synapse configuration (exit {updateRes.ExitCode})."
                    : updateRes.StdErr.Trim();
                return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
            }

            var updatedConfig = ParseMatrixConfigJson(updateRes.StdOut)
                ?? new MatrixConfigDto(request.SearchAllUsers, request.DisableFederation);

            var restartCmd = $"{prefix}docker restart '{target.ContainerName}'";
            var restartRes = await ssh.RunCommandAsync(server, restartCmd, ct);
            if (restartRes.ExitCode != 0)
            {
                var err = string.IsNullOrWhiteSpace(restartRes.StdErr)
                    ? $"Updated homeserver.yaml, but failed to restart container '{target.ContainerName}' (exit {restartRes.ExitCode})."
                    : restartRes.StdErr.Trim();
                return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
            }

            var finishedAt = DateTime.UtcNow;
            var dirLabel = updatedConfig.SearchAllUsers ? "ON" : "OFF";
            var privLabel = updatedConfig.DisableFederation ? "ON" : "OFF";

            db.DeploymentRecords.Add(new DeploymentRecord
            {
                Id = Guid.NewGuid(),
                WebAppId = target.App?.Id,
                ServerId = serverId,
                AppName = target.App?.Name ?? target.ContainerName,
                SourceType = "MatrixConfig",
                CatalogImage = target.App?.DockerImage ?? "matrixdotorg/synapse:latest",
                Status = "Success",
                Branch = null,
                CommitHash = null,
                CommitMessage = $"Matrix config: Directory Search {dirLabel}, Private Mode {privLabel}",
                Logs = $"Updated /data/homeserver.yaml in '{target.ContainerName}' (search_all_users={updatedConfig.SearchAllUsers}, disable_federation={updatedConfig.DisableFederation}) and restarted Synapse.",
                StartedAt = startedAt,
                FinishedAt = finishedAt
            });
            await db.SaveChangesAsync(ct);
            OverviewController.InvalidateCache(cache, CurrentUserId);

            return Ok(updatedConfig);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    private sealed record MatrixStateSnapshot(
        bool SearchAllUsers,
        bool DisableFederation,
        bool Msc4140Enabled);

    private async Task<(MatrixConfigDto Config, bool Msc4140Enabled)> ReadMatrixStateAsync(
        Server server,
        string containerName,
        CancellationToken ct)
    {
        var prefix = DockerCommandService.DockerPrefix(server);
        const string readPy =
            "import json, yaml\n" +
            "with open(\"/data/homeserver.yaml\", \"r\", encoding=\"utf-8\") as f:\n" +
            "    cfg = yaml.safe_load(f) or {}\n" +
            "if not isinstance(cfg, dict):\n" +
            "    cfg = {}\n" +
            "ud = cfg.get(\"user_directory\")\n" +
            "search_all = bool(ud.get(\"search_all_users\", False)) if isinstance(ud, dict) else False\n" +
            "wl = cfg.get(\"federation_domain_whitelist\", None)\n" +
            "disable_fed = isinstance(wl, list) and len(wl) == 0\n" +
            "ef = cfg.get(\"experimental_features\")\n" +
            "msc4140 = bool(ef.get(\"msc4140_enabled\", False)) if isinstance(ef, dict) else False\n" +
            "print(json.dumps({\"searchAllUsers\": search_all, \"disableFederation\": disable_fed, \"msc4140Enabled\": msc4140}))";

        var readCmd = $"{prefix}docker exec '{containerName}' python3 -c '{readPy}'";
        var readRes = await ssh.RunCommandAsync(server, readCmd, ct);
        if (readRes.ExitCode != 0)
        {
            return (new MatrixConfigDto(false, false), false);
        }

        var snapshot = ParseMatrixStateJson(readRes.StdOut);
        if (snapshot is null)
        {
            return (new MatrixConfigDto(false, false), false);
        }

        return (new MatrixConfigDto(snapshot.SearchAllUsers, snapshot.DisableFederation), snapshot.Msc4140Enabled);
    }

    private async Task<(bool CallsEnabled, string CallsStatus)> GetMatrixCallsStatusAsync(
        Server server,
        bool msc4140Enabled,
        CancellationToken ct)
    {
        var prefix = DockerCommandService.DockerPrefix(server);
        var inspectCmd =
            $"{prefix}docker inspect -f '{{{{.Name}}}}|{{{{.State.Status}}}}' {AppComposeGenerator.MatrixLiveKitContainerName} {AppComposeGenerator.MatrixLkJwtContainerName} 2>/dev/null || true";
        var res = await ssh.RunCommandAsync(server, inspectCmd, ct);

        string? liveKitState = null;
        string? lkJwtState = null;

        if (!string.IsNullOrWhiteSpace(res.StdOut))
        {
            foreach (var rawLine in res.StdOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var parts = rawLine.Split('|', 2);
                if (parts.Length < 2)
                {
                    continue;
                }

                var name = parts[0].Trim().TrimStart('/');
                var state = parts[1].Trim().ToLowerInvariant();
                if (string.Equals(name, AppComposeGenerator.MatrixLiveKitContainerName, StringComparison.OrdinalIgnoreCase))
                {
                    liveKitState = state;
                }
                else if (string.Equals(name, AppComposeGenerator.MatrixLkJwtContainerName, StringComparison.OrdinalIgnoreCase))
                {
                    lkJwtState = state;
                }
            }
        }

        if (liveKitState is null && lkJwtState is null)
        {
            return (false, "not_installed");
        }

        var bothRunning =
            string.Equals(liveKitState, "running", StringComparison.Ordinal) &&
            string.Equals(lkJwtState, "running", StringComparison.Ordinal);

        if (bothRunning)
        {
            return (msc4140Enabled, "running");
        }

        return (false, "stopped");
    }

    private static MatrixStateSnapshot? ParseMatrixStateJson(string? stdOut)
    {
        if (string.IsNullOrWhiteSpace(stdOut))
        {
            return null;
        }

        var jsonLine = stdOut
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault(line => line.StartsWith('{') && line.EndsWith('}'));

        if (string.IsNullOrWhiteSpace(jsonLine))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<MatrixStateSnapshot>(jsonLine, MatrixJsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    [HttpPost("matrix/calls")]
    public async Task<ActionResult<MatrixCallsStatusDto>> UpdateMatrixCalls(
        Guid serverId,
        [FromBody] UpdateMatrixCallsRequest request,
        [FromQuery] Guid? appId = null,
        CancellationToken ct = default)
    {
        var server = await FindOwnedServerAsync(serverId, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        if (!server.DockerInstalled)
        {
            return BadRequest(new { error = "Docker is not installed on this server." });
        }

        try
        {
            var target = await ResolveMatrixTargetAsync(server, appId, ct);
            if (target is null)
            {
                return NotFound(new { error = "No running Matrix (Synapse) container was found on this server." });
            }

            var matrixDomain = target.ServerName.Trim();
            if (string.IsNullOrWhiteSpace(matrixDomain) || !WebAppValidators.IsValidDomain(matrixDomain))
            {
                return BadRequest(new { error = "Could not determine a valid Matrix domain (server_name) for this Synapse instance." });
            }

            var prefix = DockerCommandService.DockerPrefix(server);
            var isRoot = string.Equals(server.Username, "root", StringComparison.OrdinalIgnoreCase);
            var sudo = isRoot ? string.Empty : "sudo -n ";
            var startedAt = DateTime.UtcNow;
            var logs = new StringBuilder();
            var caddyMode = await DetectCaddyModeAsync(server, ct);

            if (request.Enabled)
            {
                var dockerNetwork = await ResolveMatrixDockerNetworkAsync(server, target.ContainerName, caddyMode.ContainerName, ct);
                logs.AppendLine($"Resolved Matrix container '{target.ContainerName}', domain '{matrixDomain}', network '{dockerNetwork}'.");

                // 1. Configure Synapse homeserver.yaml with MatrixRTC MSC flags
                var synapseRes = await ConfigureSynapseCallsFlagsAsync(server, target.ContainerName, enable: true, ct);
                if (!synapseRes.Success)
                {
                    return StatusCode(StatusCodes.Status502BadGateway, new { error = synapseRes.Error });
                }
                logs.AppendLine("Updated Synapse /data/homeserver.yaml with MSC3266, MSC4222, MSC4140, and max_event_delay_duration=24h.");

                // 2. Provision /opt/matrix-rtc (.env, livekit.yaml, docker-compose.yml)
                var rtcDir = AppComposeGenerator.MatrixRtcInstallPath;
                var safeUser = AppCatalogRegistry.EscapeSingleQuotes(server.Username);
                var mkdirCmd = isRoot
                    ? $"mkdir -p '{rtcDir}'"
                    : $"sudo -n mkdir -p '{rtcDir}' && sudo -n chown -R '{safeUser}':'{safeUser}' '{rtcDir}'";
                var mkdirRes = await ssh.RunCommandAsync(server, mkdirCmd, ct);
                if (mkdirRes.ExitCode != 0)
                {
                    var err = string.IsNullOrWhiteSpace(mkdirRes.StdErr)
                        ? $"Failed to create '{rtcDir}' (exit {mkdirRes.ExitCode})."
                        : mkdirRes.StdErr.Trim();
                    return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
                }

                var envPath = $"{rtcDir}/.env";
                var existingEnvRes = await ssh.RunCommandAsync(server, $"cat '{envPath}' 2>/dev/null || true", ct);
                var existingEnv = existingEnvRes.ExitCode == 0 ? existingEnvRes.StdOut : string.Empty;
                var liveKitKey = AppCatalogRegistry.GetEnvVar(existingEnv, "LIVEKIT_KEY")?.Trim();
                var liveKitSecret = AppCatalogRegistry.GetEnvVar(existingEnv, "LIVEKIT_SECRET")?.Trim();

                if (string.IsNullOrWhiteSpace(liveKitKey) || string.IsNullOrWhiteSpace(liveKitSecret))
                {
                    liveKitKey = $"lk_sindri_{Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant()}";
                    liveKitSecret = GenerateAlphanumericSecret(32);
                    var envContent = $"LIVEKIT_KEY={liveKitKey}\nLIVEKIT_SECRET={liveKitSecret}\n";
                    await ssh.WriteFileAsync(server, envPath, envContent, ct);
                    await ssh.RunCommandAsync(server, $"chmod 600 '{envPath}'", ct);
                    logs.AppendLine("Generated and persisted LiveKit credentials in /opt/matrix-rtc/.env.");
                }
                else
                {
                    logs.AppendLine("Reusing existing LiveKit credentials from /opt/matrix-rtc/.env.");
                }

                var liveKitYaml = AppComposeGenerator.GenerateMatrixLiveKitConfig(liveKitKey, liveKitSecret);
                await ssh.WriteFileAsync(server, $"{rtcDir}/livekit.yaml", liveKitYaml, ct);

                var useDockerProxyLabels = caddyMode.Kind == MatrixCaddyModeKind.DockerProxy;
                var rtcComposeYaml = AppComposeGenerator.GenerateMatrixRtcCompose(
                    matrixDomain,
                    dockerNetwork,
                    liveKitKey,
                    liveKitSecret,
                    includeCaddyDockerProxyLabels: useDockerProxyLabels);
                await ssh.WriteFileAsync(server, $"{rtcDir}/docker-compose.yml", rtcComposeYaml, ct);

                if (!string.IsNullOrWhiteSpace(caddyMode.ContainerName))
                {
                    await ssh.RunCommandAsync(
                        server,
                        $"{prefix}docker network connect '{dockerNetwork}' '{caddyMode.ContainerName}' 2>/dev/null || true",
                        ct);
                }

                var upRes = await ssh.RunCommandAsync(
                    server,
                    $"{prefix}docker compose -f '{rtcDir}/docker-compose.yml' up -d",
                    ct);
                if (upRes.ExitCode != 0)
                {
                    var err = string.IsNullOrWhiteSpace(upRes.StdErr)
                        ? $"Failed to start LiveKit / MatrixRTC stack (exit {upRes.ExitCode})."
                        : upRes.StdErr.Trim();
                    return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
                }
                logs.AppendLine("Started matrix-livekit and matrix-lk-jwt via /opt/matrix-rtc/docker-compose.yml.");

                // 3. Firewall rules (UFW)
                var ufwStatusRes = await ssh.RunCommandAsync(
                    server,
                    $"if {sudo}ufw status 2>/dev/null | grep -q 'Status: active'; then echo ACTIVE; else echo INACTIVE; fi",
                    ct);
                if (string.Equals(ufwStatusRes.StdOut.Trim(), "ACTIVE", StringComparison.Ordinal))
                {
                    await ssh.RunCommandAsync(server, $"{sudo}ufw allow 7881/tcp >/dev/null 2>&1 || true", ct);
                    await ssh.RunCommandAsync(server, $"{sudo}ufw allow 50100:50200/udp >/dev/null 2>&1 || true", ct);
                    logs.AppendLine("Allowed UFW ports 7881/tcp and 50100:50200/udp.");
                }

                // 4. Caddy reverse proxy & .well-known configuration
                var caddyRes = await ApplyMatrixRtcCaddyConfigAsync(server, caddyMode, target, matrixDomain, enable: true, ct);
                if (!caddyRes.Success)
                {
                    return StatusCode(StatusCodes.Status502BadGateway, new { error = caddyRes.Error });
                }
                logs.AppendLine(caddyRes.Summary);

                // 5. Restart Synapse
                var restartRes = await ssh.RunCommandAsync(server, $"{prefix}docker restart '{target.ContainerName}'", ct);
                if (restartRes.ExitCode != 0)
                {
                    var err = string.IsNullOrWhiteSpace(restartRes.StdErr)
                        ? $"Failed to restart Matrix container '{target.ContainerName}' (exit {restartRes.ExitCode})."
                        : restartRes.StdErr.Trim();
                    return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
                }
                logs.AppendLine($"Restarted Matrix container '{target.ContainerName}'.");

                var finishedAt = DateTime.UtcNow;
                db.DeploymentRecords.Add(new DeploymentRecord
                {
                    Id = Guid.NewGuid(),
                    WebAppId = target.App?.Id,
                    ServerId = serverId,
                    AppName = target.App?.Name ?? target.ContainerName,
                    SourceType = "MatrixCalls",
                    CatalogImage = target.App?.DockerImage ?? "matrixdotorg/synapse:latest",
                    Status = "Success",
                    Branch = null,
                    CommitHash = null,
                    CommitMessage = "Enabled Matrix voice & video calls (LiveKit / MatrixRTC)",
                    Logs = logs.ToString().TrimEnd(),
                    StartedAt = startedAt,
                    FinishedAt = finishedAt
                });
                await db.SaveChangesAsync(ct);
                OverviewController.InvalidateCache(cache, CurrentUserId);

                return Ok(new MatrixCallsStatusDto(
                    true,
                    "running",
                    "Voice & video calls enabled (LiveKit & MatrixRTC active)."));
            }
            else
            {
                // 1. Stop and remove /opt/matrix-rtc compose stack
                var rtcComposePath = $"{AppComposeGenerator.MatrixRtcInstallPath}/docker-compose.yml";
                var downCmd =
                    $"if [ -f '{rtcComposePath}' ]; then {prefix}docker compose -f '{rtcComposePath}' down; fi && " +
                    $"{prefix}docker rm -f {AppComposeGenerator.MatrixLiveKitContainerName} {AppComposeGenerator.MatrixLkJwtContainerName} 2>/dev/null || true";
                var downRes = await ssh.RunCommandAsync(server, downCmd, ct);
                if (downRes.ExitCode != 0)
                {
                    var err = string.IsNullOrWhiteSpace(downRes.StdErr)
                        ? $"Failed to stop LiveKit / MatrixRTC stack (exit {downRes.ExitCode})."
                        : downRes.StdErr.Trim();
                    return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
                }
                logs.AppendLine("Stopped and removed matrix-livekit and matrix-lk-jwt stack.");

                // 2. Remove Caddy MatrixRTC configuration & reload Caddy
                var caddyRes = await ApplyMatrixRtcCaddyConfigAsync(server, caddyMode, target, matrixDomain, enable: false, ct);
                if (!caddyRes.Success)
                {
                    return StatusCode(StatusCodes.Status502BadGateway, new { error = caddyRes.Error });
                }
                logs.AppendLine(caddyRes.Summary);

                // 3. Remove MSC flags from Synapse homeserver.yaml
                var synapseRes = await ConfigureSynapseCallsFlagsAsync(server, target.ContainerName, enable: false, ct);
                if (!synapseRes.Success)
                {
                    return StatusCode(StatusCodes.Status502BadGateway, new { error = synapseRes.Error });
                }
                logs.AppendLine("Removed MatrixRTC MSC flags from Synapse /data/homeserver.yaml.");

                // 4. Restart Synapse
                var restartRes = await ssh.RunCommandAsync(server, $"{prefix}docker restart '{target.ContainerName}'", ct);
                if (restartRes.ExitCode != 0)
                {
                    var err = string.IsNullOrWhiteSpace(restartRes.StdErr)
                        ? $"Failed to restart Matrix container '{target.ContainerName}' (exit {restartRes.ExitCode})."
                        : restartRes.StdErr.Trim();
                    return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
                }
                logs.AppendLine($"Restarted Matrix container '{target.ContainerName}'.");

                var finishedAt = DateTime.UtcNow;
                db.DeploymentRecords.Add(new DeploymentRecord
                {
                    Id = Guid.NewGuid(),
                    WebAppId = target.App?.Id,
                    ServerId = serverId,
                    AppName = target.App?.Name ?? target.ContainerName,
                    SourceType = "MatrixCalls",
                    CatalogImage = target.App?.DockerImage ?? "matrixdotorg/synapse:latest",
                    Status = "Success",
                    Branch = null,
                    CommitHash = null,
                    CommitMessage = "Disabled Matrix voice & video calls (LiveKit / MatrixRTC)",
                    Logs = logs.ToString().TrimEnd(),
                    StartedAt = startedAt,
                    FinishedAt = finishedAt
                });
                await db.SaveChangesAsync(ct);
                OverviewController.InvalidateCache(cache, CurrentUserId);

                return Ok(new MatrixCallsStatusDto(
                    false,
                    "not_installed",
                    "Voice & video calls disabled and LiveKit stack removed."));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    private enum MatrixCaddyModeKind
    {
        None,
        DockerCaddyfile,
        HostCaddyfile,
        DockerProxy
    }

    private sealed record MatrixCaddyMode(
        MatrixCaddyModeKind Kind,
        string? ContainerName,
        string? HostCaddyfilePath);

    private async Task<MatrixCaddyMode> DetectCaddyModeAsync(Server server, CancellationToken ct)
    {
        var prefix = DockerCommandService.DockerPrefix(server);
        var psRes = await ssh.RunCommandAsync(
            server,
            $"{prefix}docker ps --filter status=running --format '{{{{.Names}}}}|{{{{.Image}}}}' 2>/dev/null || true",
            ct);

        string? proxyContainer = null;
        string? standaloneContainer = null;

        if (!string.IsNullOrWhiteSpace(psRes.StdOut))
        {
            foreach (var rawLine in psRes.StdOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var parts = rawLine.Split('|', 2);
                if (parts.Length < 2)
                {
                    continue;
                }

                var name = parts[0].Trim();
                var image = parts[1].Trim();
                if (!WebAppValidators.IsValidContainerName(name))
                {
                    continue;
                }

                if (image.Contains("caddy-docker-proxy", StringComparison.OrdinalIgnoreCase))
                {
                    proxyContainer ??= name;
                }
                else if (image.Contains("caddy", StringComparison.OrdinalIgnoreCase) ||
                         name.Contains("caddy", StringComparison.OrdinalIgnoreCase))
                {
                    standaloneContainer ??= name;
                }
            }
        }

        if (standaloneContainer is not null)
        {
            var mountCmd =
                $"{prefix}docker inspect -f '{{{{range .Mounts}}}}{{{{if eq .Destination \"/etc/caddy/Caddyfile\"}}}}{{{{.Source}}}}{{{{end}}}}{{{{end}}}}' '{standaloneContainer}' 2>/dev/null || true";
            var mountRes = await ssh.RunCommandAsync(server, mountCmd, ct);
            var hostPath = mountRes.StdOut.Trim();
            return new MatrixCaddyMode(
                MatrixCaddyModeKind.DockerCaddyfile,
                standaloneContainer,
                string.IsNullOrWhiteSpace(hostPath) ? null : hostPath);
        }

        var hostFileRes = await ssh.RunCommandAsync(
            server,
            "if [ -f /etc/caddy/Caddyfile ]; then echo YES; else echo NO; fi",
            ct);
        if (string.Equals(hostFileRes.StdOut.Trim(), "YES", StringComparison.Ordinal))
        {
            return new MatrixCaddyMode(MatrixCaddyModeKind.HostCaddyfile, null, "/etc/caddy/Caddyfile");
        }

        if (proxyContainer is not null)
        {
            return new MatrixCaddyMode(MatrixCaddyModeKind.DockerProxy, proxyContainer, null);
        }

        return new MatrixCaddyMode(MatrixCaddyModeKind.None, null, null);
    }

    private async Task<string> ResolveMatrixDockerNetworkAsync(
        Server server,
        string matrixContainerName,
        string? caddyContainerName,
        CancellationToken ct)
    {
        var prefix = DockerCommandService.DockerPrefix(server);
        var inspectSynapse = await ssh.RunCommandAsync(
            server,
            $"{prefix}docker inspect -f '{{{{range $k, $v := .NetworkSettings.Networks}}}}{{{{$k}}}}{{{{\"\\n\"}}}}{{{{end}}}}' '{matrixContainerName}' 2>/dev/null || true",
            ct);

        var synapseNetworks = inspectSynapse.StdOut
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(n => !string.Equals(n, "none", StringComparison.OrdinalIgnoreCase)
                     && !string.Equals(n, "host", StringComparison.OrdinalIgnoreCase)
                     && WebAppValidators.IsValidContainerName(n))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (!string.IsNullOrWhiteSpace(caddyContainerName))
        {
            var inspectCaddy = await ssh.RunCommandAsync(
                server,
                $"{prefix}docker inspect -f '{{{{range $k, $v := .NetworkSettings.Networks}}}}{{{{$k}}}}{{{{\"\\n\"}}}}{{{{end}}}}' '{caddyContainerName}' 2>/dev/null || true",
                ct);

            var caddyNetworks = inspectCaddy.StdOut
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.Ordinal);

            var shared = synapseNetworks.FirstOrDefault(n =>
                caddyNetworks.Contains(n) && !string.Equals(n, "bridge", StringComparison.OrdinalIgnoreCase));
            if (shared is not null)
            {
                return shared;
            }
        }

        if (synapseNetworks.Contains(AppComposeGenerator.SharedNetworkName, StringComparer.Ordinal))
        {
            return AppComposeGenerator.SharedNetworkName;
        }

        var nonDefault = synapseNetworks.FirstOrDefault(n => !string.Equals(n, "bridge", StringComparison.OrdinalIgnoreCase));
        if (nonDefault is not null)
        {
            return nonDefault;
        }

        if (synapseNetworks.Count > 0)
        {
            return synapseNetworks[0];
        }

        await ssh.RunCommandAsync(server, AppComposeGenerator.BuildEnsureNetworkCommand(prefix), ct);
        return AppComposeGenerator.SharedNetworkName;
    }

    private async Task<(bool Success, string? Error)> ConfigureSynapseCallsFlagsAsync(
        Server server,
        string containerName,
        bool enable,
        CancellationToken ct)
    {
        var prefix = DockerCommandService.DockerPrefix(server);
        var script = enable
            ? "import os, yaml\n" +
              "p = \"/data/homeserver.yaml\"\n" +
              "st = os.stat(p)\n" +
              "with open(p, \"r\", encoding=\"utf-8\") as f:\n" +
              "    cfg = yaml.safe_load(f) or {}\n" +
              "if not isinstance(cfg, dict):\n" +
              "    cfg = {}\n" +
              "ef = cfg.get(\"experimental_features\")\n" +
              "if not isinstance(ef, dict):\n" +
              "    ef = {}\n" +
              "    cfg[\"experimental_features\"] = ef\n" +
              "ef[\"msc3266_enabled\"] = True\n" +
              "ef[\"msc4222_enabled\"] = True\n" +
              "ef[\"msc4140_enabled\"] = True\n" +
              "cfg[\"max_event_delay_duration\"] = \"24h\"\n" +
              "tmp = p + \".tmp\"\n" +
              "with open(tmp, \"w\", encoding=\"utf-8\") as f:\n" +
              "    yaml.safe_dump(cfg, f, sort_keys=False)\n" +
              "try:\n" +
              "    os.chown(tmp, st.st_uid, st.st_gid)\n" +
              "    os.chmod(tmp, st.st_mode)\n" +
              "except PermissionError:\n" +
              "    pass\n" +
              "os.replace(tmp, p)\n"
            : "import os, yaml\n" +
              "p = \"/data/homeserver.yaml\"\n" +
              "st = os.stat(p)\n" +
              "with open(p, \"r\", encoding=\"utf-8\") as f:\n" +
              "    cfg = yaml.safe_load(f) or {}\n" +
              "if not isinstance(cfg, dict):\n" +
              "    cfg = {}\n" +
              "ef = cfg.get(\"experimental_features\")\n" +
              "if isinstance(ef, dict):\n" +
              "    ef.pop(\"msc3266_enabled\", None)\n" +
              "    ef.pop(\"msc4222_enabled\", None)\n" +
              "    ef.pop(\"msc4140_enabled\", None)\n" +
              "    if len(ef) == 0:\n" +
              "        cfg.pop(\"experimental_features\", None)\n" +
              "cfg.pop(\"max_event_delay_duration\", None)\n" +
              "tmp = p + \".tmp\"\n" +
              "with open(tmp, \"w\", encoding=\"utf-8\") as f:\n" +
              "    yaml.safe_dump(cfg, f, sort_keys=False)\n" +
              "try:\n" +
              "    os.chown(tmp, st.st_uid, st.st_gid)\n" +
              "    os.chmod(tmp, st.st_mode)\n" +
              "except PermissionError:\n" +
              "    pass\n" +
              "os.replace(tmp, p)\n";

        var res = await ssh.RunCommandAsync(server, $"{prefix}docker exec '{containerName}' python3 -c '{script}'", ct);
        if (res.ExitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(res.StdErr)
                ? $"Failed to update Matrix Synapse homeserver.yaml (exit {res.ExitCode})."
                : res.StdErr.Trim();
            return (false, err);
        }

        return (true, null);
    }

    private async Task<(bool Success, string Summary, string? Error)> ApplyMatrixRtcCaddyConfigAsync(
        Server server,
        MatrixCaddyMode caddyMode,
        MatrixContainerTarget target,
        string matrixDomain,
        bool enable,
        CancellationToken ct)
    {
        var prefix = DockerCommandService.DockerPrefix(server);
        var isRoot = string.Equals(server.Username, "root", StringComparison.OrdinalIgnoreCase);
        var sudo = isRoot ? string.Empty : "sudo -n ";

        if (caddyMode.Kind is MatrixCaddyModeKind.DockerCaddyfile or MatrixCaddyModeKind.HostCaddyfile)
        {
            var readCmd = caddyMode.Kind == MatrixCaddyModeKind.DockerCaddyfile && string.IsNullOrWhiteSpace(caddyMode.HostCaddyfilePath)
                ? $"{prefix}docker exec '{caddyMode.ContainerName}' cat /etc/caddy/Caddyfile"
                : $"{sudo}cat '{AppCatalogRegistry.EscapeSingleQuotes(caddyMode.HostCaddyfilePath!)}'";

            var readRes = await ssh.RunCommandAsync(server, readCmd, ct);
            if (readRes.ExitCode != 0)
            {
                var err = string.IsNullOrWhiteSpace(readRes.StdErr)
                    ? $"Failed to read Caddyfile (exit {readRes.ExitCode})."
                    : readRes.StdErr.Trim();
                return (false, string.Empty, err);
            }

            var originalContent = readRes.StdOut;
            var updatedContent = UpdateMatrixRtcCaddyfile(originalContent, matrixDomain, enable);
            if (updatedContent is null)
            {
                return (
                    false,
                    string.Empty,
                    $"Could not find a '{matrixDomain}' site block in /etc/caddy/Caddyfile.");
            }

            async Task<SshCommandResult> WriteCaddyfileAsync(string content)
            {
                var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(content));
                if (caddyMode.Kind == MatrixCaddyModeKind.DockerCaddyfile && string.IsNullOrWhiteSpace(caddyMode.HostCaddyfilePath))
                {
                    return await ssh.RunCommandAsync(
                        server,
                        $"printf '%s' '{b64}' | base64 -d | {prefix}docker exec -i '{caddyMode.ContainerName}' sh -c 'cat > /etc/caddy/Caddyfile'",
                        ct);
                }

                var escapedPath = AppCatalogRegistry.EscapeSingleQuotes(caddyMode.HostCaddyfilePath!);
                return await ssh.RunCommandAsync(
                    server,
                    $"printf '%s' '{b64}' | base64 -d | {sudo}tee '{escapedPath}' >/dev/null",
                    ct);
            }

            var writeRes = await WriteCaddyfileAsync(updatedContent);
            if (writeRes.ExitCode != 0)
            {
                var err = string.IsNullOrWhiteSpace(writeRes.StdErr)
                    ? $"Failed to write updated Caddyfile (exit {writeRes.ExitCode})."
                    : writeRes.StdErr.Trim();
                return (false, string.Empty, err);
            }

            var validateAndReloadCmd = caddyMode.Kind == MatrixCaddyModeKind.DockerCaddyfile
                ? $"{prefix}docker exec '{caddyMode.ContainerName}' caddy validate --config /etc/caddy/Caddyfile && " +
                  $"{prefix}docker exec '{caddyMode.ContainerName}' caddy reload --config /etc/caddy/Caddyfile"
                : $"({sudo}caddy validate --config /etc/caddy/Caddyfile || true) && " +
                  $"({sudo}systemctl reload caddy 2>/dev/null || {sudo}caddy reload --config /etc/caddy/Caddyfile)";

            var reloadRes = await ssh.RunCommandAsync(server, validateAndReloadCmd, ct);
            if (reloadRes.ExitCode != 0)
            {
                // Roll back Caddyfile so we never leave Caddy broken
                await WriteCaddyfileAsync(originalContent);
                var err = string.IsNullOrWhiteSpace(reloadRes.StdErr)
                    ? $"Caddy validation/reload failed (exit {reloadRes.ExitCode}). Original Caddyfile restored."
                    : $"Caddy validation/reload failed: {reloadRes.StdErr.Trim()}";
                return (false, string.Empty, err);
            }

            var summary = enable
                ? $"Updated /etc/caddy/Caddyfile for '{matrixDomain}' with MatrixRTC routes and reloaded Caddy."
                : $"Removed MatrixRTC block from /etc/caddy/Caddyfile and reloaded Caddy.";
            return (true, summary, null);
        }

        if (caddyMode.Kind == MatrixCaddyModeKind.DockerProxy)
        {
            var appName = target.App?.Name ?? target.ContainerName;
            var appComposePath = $"/opt/devopstools/apps/{appName}/docker-compose.yml";
            var composeRead = await ssh.RunCommandAsync(server, $"cat '{AppCatalogRegistry.EscapeSingleQuotes(appComposePath)}' 2>/dev/null || true", ct);
            if (composeRead.ExitCode == 0 && !string.IsNullOrWhiteSpace(composeRead.StdOut))
            {
                var baseClientJson =
                    $"{{\"m.homeserver\":{{\"base_url\":\"https://{matrixDomain}\"}},\"org.matrix.msc3575.proxy\":{{\"url\":\"https://{matrixDomain}\"}}}}";
                var rtcClientJson =
                    $"{{\"m.homeserver\":{{\"base_url\":\"https://{matrixDomain}\"}},\"org.matrix.msc3575.proxy\":{{\"url\":\"https://{matrixDomain}\"}},\"org.matrix.msc4143.rtc_foci\":[{{\"type\":\"livekit\",\"livekit_service_url\":\"https://{matrixDomain}/livekit/jwt\"}}]}}";

                var updatedCompose = enable
                    ? composeRead.StdOut.Replace(baseClientJson, rtcClientJson, StringComparison.Ordinal)
                    : composeRead.StdOut.Replace(rtcClientJson, baseClientJson, StringComparison.Ordinal);

                if (!string.Equals(updatedCompose, composeRead.StdOut, StringComparison.Ordinal))
                {
                    await ssh.WriteFileAsync(server, appComposePath, updatedCompose, ct);
                    await ssh.RunCommandAsync(server, $"{prefix}docker compose -f '{AppCatalogRegistry.EscapeSingleQuotes(appComposePath)}' up -d", ct);
                }
            }

            var summary = enable
                ? $"Configured caddy-docker-proxy labels on LiveKit/JWT containers and updated '{matrixDomain}' .well-known metadata."
                : $"Removed LiveKit/JWT caddy-docker-proxy containers and restored '{matrixDomain}' .well-known metadata.";
            return (true, summary, null);
        }

        return (true, "No Caddy instance detected on this server; skipped Caddyfile update.", null);
    }

    private static string? UpdateMatrixRtcCaddyfile(string content, string matrixDomain, bool enable)
    {
        const string beginMarker = "# BEGIN SINDRI MATRIX-RTC";
        const string endMarker = "# END SINDRI MATRIX-RTC";

        var normalized = content.Replace("\r\n", "\n", StringComparison.Ordinal);
        var rawLines = normalized.Split('\n').ToList();

        // 1. Strip any existing managed MatrixRTC marker block idempotently
        var cleaned = new List<string>(rawLines.Count);
        var insideManagedBlock = false;
        foreach (var line in rawLines)
        {
            var trimmed = line.Trim();
            if (!insideManagedBlock && string.Equals(trimmed, beginMarker, StringComparison.Ordinal))
            {
                insideManagedBlock = true;
                continue;
            }

            if (insideManagedBlock)
            {
                if (string.Equals(trimmed, endMarker, StringComparison.Ordinal))
                {
                    insideManagedBlock = false;
                }
                continue;
            }

            cleaned.Add(line);
        }

        if (!enable)
        {
            return string.Join('\n', cleaned);
        }

        // 2. Locate the <matrixDomain> site block at brace depth 0
        var depth = 0;
        var siteStart = -1;
        var siteEnd = -1;

        for (var i = 0; i < cleaned.Count; i++)
        {
            var line = cleaned[i];
            var (opens, closes) = InspectCaddyBraces(line);

            if (depth == 0 && opens > 0 && CaddySiteHeaderMatchesDomain(line, matrixDomain))
            {
                siteStart = i;
            }

            depth = Math.Max(0, depth + opens - closes);

            if (siteStart >= 0 && depth == 0)
            {
                siteEnd = i;
                break;
            }
        }

        if (siteStart < 0 || siteEnd < 0)
        {
            return null;
        }

        // 3. Find the catch-all reverse_proxy (or bare handle {) at depth == 1 inside the site block
        var insertIndex = siteEnd;
        var indent = "    ";
        var innerDepth = 1;

        for (var i = siteStart + 1; i < siteEnd; i++)
        {
            var line = cleaned[i];
            var trimmed = line.Trim();
            if (innerDepth == 1 && !string.IsNullOrEmpty(trimmed) && !trimmed.StartsWith('#'))
            {
                var leadingLen = line.Length - line.TrimStart().Length;
                if (leadingLen > 0)
                {
                    indent = line[..leadingLen];
                }

                if (trimmed.StartsWith("reverse_proxy ", StringComparison.Ordinal)
                    || trimmed.StartsWith("reverse_proxy\t", StringComparison.Ordinal)
                    || string.Equals(trimmed, "handle {", StringComparison.Ordinal))
                {
                    insertIndex = i;
                    break;
                }
            }

            var (opens, closes) = InspectCaddyBraces(line);
            innerDepth = Math.Max(0, innerDepth + opens - closes);
        }

        var wellKnownJson =
            $"{{\"m.homeserver\":{{\"base_url\":\"https://{matrixDomain}\"}},\"org.matrix.msc4143.rtc_foci\":[{{\"type\":\"livekit\",\"livekit_service_url\":\"https://{matrixDomain}/livekit/jwt\"}}]}}";

        var blockLines = new[]
        {
            $"{indent}{beginMarker}",
            $"{indent}handle /.well-known/matrix/client {{",
            $"{indent}    header Content-Type application/json",
            $"{indent}    header Access-Control-Allow-Origin *",
            $"{indent}    respond `{wellKnownJson}` 200",
            $"{indent}}}",
            $"{indent}handle_path /livekit/jwt/* {{",
            $"{indent}    reverse_proxy {AppComposeGenerator.MatrixLkJwtContainerName}:8080",
            $"{indent}}}",
            $"{indent}handle_path /livekit/sfu/* {{",
            $"{indent}    reverse_proxy {AppComposeGenerator.MatrixLiveKitContainerName}:7880",
            $"{indent}}}",
            $"{indent}{endMarker}"
        };

        cleaned.InsertRange(insertIndex, blockLines);
        return string.Join('\n', cleaned);
    }

    private static (int Opens, int Closes) InspectCaddyBraces(string line)
    {
        var sb = new StringBuilder(line.Length);
        var inBacktick = false;
        var inDoubleQuote = false;
        var escaped = false;

        foreach (var ch in line)
        {
            if (inBacktick)
            {
                if (ch == '`') inBacktick = false;
                continue;
            }

            if (inDoubleQuote)
            {
                if (escaped)
                {
                    escaped = false;
                    continue;
                }
                if (ch == '\\')
                {
                    escaped = true;
                    continue;
                }
                if (ch == '"') inDoubleQuote = false;
                continue;
            }

            if (ch == '#')
            {
                break;
            }

            if (ch == '`')
            {
                inBacktick = true;
                continue;
            }

            if (ch == '"')
            {
                inDoubleQuote = true;
                continue;
            }

            sb.Append(ch);
        }

        var stripped = sb.ToString().Trim();
        var opens = stripped.EndsWith('{') && (stripped.Length == 1 || char.IsWhiteSpace(stripped[^2])) ? 1 : 0;
        var closes = stripped.StartsWith('}') && (stripped.Length == 1 || char.IsWhiteSpace(stripped[1])) ? 1 : 0;
        return (opens, closes);
    }

    private static bool CaddySiteHeaderMatchesDomain(string line, string matrixDomain)
    {
        var braceIdx = line.IndexOf('{');
        var header = (braceIdx >= 0 ? line[..braceIdx] : line).Trim();
        if (string.IsNullOrWhiteSpace(header) || header.StartsWith('#'))
        {
            return false;
        }

        var tokens = header.Split([' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var rawToken in tokens)
        {
            var token = rawToken;
            if (token.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                token = token["https://".Length..];
            }
            else if (token.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            {
                token = token["http://".Length..];
            }

            var colonIdx = token.IndexOf(':');
            if (colonIdx > 0)
            {
                token = token[..colonIdx];
            }

            if (string.Equals(token, matrixDomain, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string GenerateAlphanumericSecret(int length)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
        var bytes = RandomNumberGenerator.GetBytes(length);
        var chars = new char[length];
        for (var i = 0; i < length; i++)
        {
            chars[i] = alphabet[bytes[i] % alphabet.Length];
        }
        return new string(chars);
    }

    private static MatrixConfigDto? ParseMatrixConfigJson(string? stdOut)
    {
        if (string.IsNullOrWhiteSpace(stdOut))
        {
            return null;
        }

        var jsonLine = stdOut
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault(line => line.StartsWith('{') && line.EndsWith('}'));

        if (string.IsNullOrWhiteSpace(jsonLine))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<MatrixConfigDto>(jsonLine, MatrixJsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    [HttpPost("matrix/users")]
    public async Task<ActionResult<CreateMatrixUserResponseDto>> CreateMatrixUser(
        Guid serverId,
        [FromBody] CreateMatrixUserRequest request,
        [FromQuery] Guid? appId = null,
        CancellationToken ct = default)
    {
        var server = await FindOwnedServerAsync(serverId, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        if (!server.DockerInstalled)
        {
            return BadRequest(new { error = "Docker is not installed on this server." });
        }

        var username = (request.Username ?? string.Empty).Trim().ToLowerInvariant();
        if (!WebAppValidators.IsValidMatrixUsername(username))
        {
            return BadRequest(new
            {
                error = "Username must be 1–64 characters and contain only lowercase letters, digits, and . _ = - characters."
            });
        }

        if (!WebAppValidators.IsValidMatrixPassword(request.Password))
        {
            return BadRequest(new
            {
                error = "Password must be between 8 and 256 characters and cannot contain line breaks."
            });
        }

        try
        {
            var target = await ResolveMatrixTargetAsync(server, appId, ct);
            if (target is null)
            {
                return NotFound(new { error = "No running Matrix (Synapse) container was found on this server." });
            }

            var prefix = DockerCommandService.DockerPrefix(server);
            var escapedUser = AppCatalogRegistry.EscapeSingleQuotes(username);
            var escapedPass = AppCatalogRegistry.EscapeSingleQuotes(request.Password);
            var adminFlag = request.IsAdmin ? "--admin" : "--no-admin";
            var registerCmd =
                $"{prefix}docker exec '{target.ContainerName}' register_new_matrix_user -u '{escapedUser}' -p '{escapedPass}' {adminFlag} -c /data/homeserver.yaml http://localhost:8008";

            var startedAt = DateTime.UtcNow;
            var registerRes = await ssh.RunCommandAsync(server, registerCmd, ct);
            var serverName = target.ServerName;
            var matrixId = string.IsNullOrWhiteSpace(serverName)
                ? $"@{username}"
                : $"@{username}:{serverName}";

            if (registerRes.ExitCode != 0)
            {
                var combined = $"{registerRes.StdOut}\n{registerRes.StdErr}";
                if (combined.Contains("User ID already taken", StringComparison.OrdinalIgnoreCase) ||
                    combined.Contains("already exists", StringComparison.OrdinalIgnoreCase))
                {
                    return Conflict(new { error = $"User '{matrixId}' already exists." });
                }

                var rawErr = string.IsNullOrWhiteSpace(registerRes.StdErr)
                    ? registerRes.StdOut.Trim()
                    : registerRes.StdErr.Trim();
                var safeErr = string.IsNullOrWhiteSpace(rawErr)
                    ? $"Failed to create Matrix user '{matrixId}' (exit {registerRes.ExitCode})."
                    : rawErr.Replace(request.Password, "[REDACTED]", StringComparison.Ordinal);

                return StatusCode(StatusCodes.Status502BadGateway, new { error = safeErr });
            }

            var finishedAt = DateTime.UtcNow;
            db.DeploymentRecords.Add(new DeploymentRecord
            {
                Id = Guid.NewGuid(),
                WebAppId = target.App?.Id,
                ServerId = serverId,
                AppName = target.App?.Name ?? target.ContainerName,
                SourceType = "MatrixUser",
                CatalogImage = target.App?.DockerImage ?? "matrixdotorg/synapse:latest",
                Status = "Success",
                Branch = null,
                CommitHash = null,
                CommitMessage = $"Created Matrix user {matrixId}{(request.IsAdmin ? " (Admin)" : string.Empty)}",
                Logs = $"Created Matrix user '{matrixId}' (admin: {request.IsAdmin}) in container '{target.ContainerName}'.",
                StartedAt = startedAt,
                FinishedAt = finishedAt
            });
            await db.SaveChangesAsync(ct);
            OverviewController.InvalidateCache(cache, CurrentUserId);

            return StatusCode(
                StatusCodes.Status201Created,
                new CreateMatrixUserResponseDto(matrixId, username, serverName, request.IsAdmin));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var safeMessage = ex.Message.Replace(request.Password, "[REDACTED]", StringComparison.Ordinal);
            return StatusCode(StatusCodes.Status502BadGateway, new { error = safeMessage });
        }
    }

    private async Task<MatrixContainerTarget?> ResolveMatrixTargetAsync(
        Server server,
        Guid? appId,
        CancellationToken ct)
    {
        WebApp? matrixApp;
        if (appId.HasValue)
        {
            matrixApp = await db.WebApps
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == appId.Value && a.ServerId == server.Id, ct);
        }
        else
        {
            matrixApp = await db.WebApps
                .AsNoTracking()
                .Where(a => a.ServerId == server.Id &&
                    ((a.SourceType == "Catalog" && a.TemplateId == AppCatalogRegistry.MatrixTemplateId) ||
                     (a.DockerImage != null && a.DockerImage.Contains("synapse"))))
                .OrderByDescending(a => a.CreatedAt)
                .FirstOrDefaultAsync(ct);
        }

        var prefix = DockerCommandService.DockerPrefix(server);
        var psCmd = $"{prefix}docker ps --filter \"status=running\" --format '{{{{.Names}}}}|{{{{.Image}}}}'";
        var psRes = await ssh.RunCommandAsync(server, psCmd, ct);
        if (psRes.ExitCode != 0 || string.IsNullOrWhiteSpace(psRes.StdOut))
        {
            return null;
        }

        string? containerName = null;
        string? imageFallbackName = null;

        foreach (var rawLine in psRes.StdOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = rawLine.Split('|', 2);
            if (parts.Length < 2)
            {
                continue;
            }

            var name = parts[0].Trim();
            var image = parts[1].Trim();

            if (matrixApp is not null && string.Equals(name, matrixApp.Name, StringComparison.OrdinalIgnoreCase))
            {
                containerName = name;
                break;
            }

            if (imageFallbackName is null && image.Contains("matrixdotorg/synapse", StringComparison.OrdinalIgnoreCase))
            {
                imageFallbackName = name;
            }
        }

        containerName ??= imageFallbackName;
        if (!WebAppValidators.IsValidContainerName(containerName))
        {
            return null;
        }

        var serverName = matrixApp?.Domain?.Trim();
        if (string.IsNullOrWhiteSpace(serverName) && matrixApp is not null)
        {
            var env = secretProtector.UnprotectOptional(matrixApp.EncryptedEnvVars);
            serverName = AppCatalogRegistry.GetEnvVar(env, "SYNAPSE_SERVER_NAME")?.Trim();
        }

        if (string.IsNullOrWhiteSpace(serverName))
        {
            var extractCmd =
                $"{prefix}docker exec '{containerName}' python3 -c \"import re; txt=open('/data/homeserver.yaml').read(); m=re.search(r'(?m)^[ \\t]*server_name:[ \\t]*[\\\"\\x27]?([^\\\"\\x27#\\r\\n]+)', txt); print(m.group(1).strip() if m else '')\"";
            var extractRes = await ssh.RunCommandAsync(server, extractCmd, ct);
            if (extractRes.ExitCode == 0 && !string.IsNullOrWhiteSpace(extractRes.StdOut))
            {
                serverName = extractRes.StdOut.Trim();
            }
        }

        return new MatrixContainerTarget(matrixApp, containerName!, serverName ?? string.Empty);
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

    private static bool IsAdGuardHomeApp(WebApp app) =>
        IsCatalogApp(app)
        && string.Equals(app.TemplateId, AppCatalogRegistry.AdGuardHomeTemplateId, StringComparison.OrdinalIgnoreCase);

    private static bool IsWgEasyApp(WebApp app) =>
        IsCatalogApp(app)
        && string.Equals(app.TemplateId, AppCatalogRegistry.WgEasyTemplateId, StringComparison.OrdinalIgnoreCase);

    private static bool IsNextcloudApp(WebApp app) =>
        IsCatalogApp(app)
        && string.Equals(app.TemplateId, AppCatalogRegistry.NextcloudTemplateId, StringComparison.OrdinalIgnoreCase);

    private static bool IsMattermostApp(WebApp app) =>
        IsCatalogApp(app)
        && string.Equals(app.TemplateId, AppCatalogRegistry.MattermostTemplateId, StringComparison.OrdinalIgnoreCase);

    private static bool IsMatrixApp(WebApp app) =>
        IsCatalogApp(app)
        && string.Equals(app.TemplateId, AppCatalogRegistry.MatrixTemplateId, StringComparison.OrdinalIgnoreCase);

    private async Task<MatrixMetadataDto> BuildMatrixMetadataAsync(
        Server server,
        WebApp app,
        CancellationToken ct)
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

        var expectedRoles = new (string Role, string ContainerName)[]
        {
            ("synapse", app.Name)
        };

        if (!server.DockerInstalled || !WebAppValidators.IsValidName(app.Name))
        {
            return new MatrixMetadataDto(
                AdminUsername: adminUser,
                AdminMatrixId: adminMatrixId,
                PrivateMode: true,
                HealthStatus: "Unknown",
                RunningContainers: 0,
                TotalContainers: expectedRoles.Length,
                Containers: expectedRoles.Select(r => new StackContainerStatusDto(r.Role, r.ContainerName, "unknown", "Unknown")).ToList());
        }

        try
        {
            var prefix = DockerCommandService.DockerPrefix(server);
            var cmd = $"{prefix}docker ps -a --filter \"label=sindri.app={app.Name}\" --format '{{{{.Names}}}}|{{{{.State}}}}|{{{{.Status}}}}'";
            var res = await ssh.RunCommandAsync(server, cmd, ct);

            var found = new Dictionary<string, (string State, string Status)>(StringComparer.OrdinalIgnoreCase);
            if (res.ExitCode == 0 && !string.IsNullOrWhiteSpace(res.StdOut))
            {
                foreach (var rawLine in res.StdOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var parts = rawLine.Split('|', 3);
                    if (parts.Length >= 3)
                    {
                        found[parts[0].Trim()] = (parts[1].Trim(), parts[2].Trim());
                    }
                }
            }

            var containers = new List<StackContainerStatusDto>(expectedRoles.Length);
            var runningCount = 0;
            var hasUnhealthy = false;
            foreach (var (role, containerName) in expectedRoles)
            {
                if (found.TryGetValue(containerName, out var info))
                {
                    if (string.Equals(info.State, "running", StringComparison.OrdinalIgnoreCase))
                    {
                        runningCount++;
                        if (info.Status.Contains("unhealthy", StringComparison.OrdinalIgnoreCase))
                        {
                            hasUnhealthy = true;
                        }
                    }
                    containers.Add(new StackContainerStatusDto(role, containerName, info.State, info.Status));
                }
                else
                {
                    containers.Add(new StackContainerStatusDto(role, containerName, "missing", "Not created"));
                }
            }

            var healthStatus = runningCount == expectedRoles.Length
                ? (hasUnhealthy ? "Degraded" : "Healthy")
                : runningCount > 0
                    ? "Degraded"
                    : "Stopped";

            return new MatrixMetadataDto(
                AdminUsername: adminUser,
                AdminMatrixId: adminMatrixId,
                PrivateMode: true,
                HealthStatus: healthStatus,
                RunningContainers: runningCount,
                TotalContainers: expectedRoles.Length,
                Containers: containers);
        }
        catch
        {
            return new MatrixMetadataDto(
                AdminUsername: adminUser,
                AdminMatrixId: adminMatrixId,
                PrivateMode: true,
                HealthStatus: "Unknown",
                RunningContainers: 0,
                TotalContainers: expectedRoles.Length,
                Containers: expectedRoles.Select(r => new StackContainerStatusDto(r.Role, r.ContainerName, "unknown", "Unreachable")).ToList());
        }
    }

    private async Task<MattermostMetadataDto> BuildMattermostMetadataAsync(
        Server server,
        WebApp app,
        CancellationToken ct)
    {
        var env = secretProtector.UnprotectOptional(app.EncryptedEnvVars);
        var siteName = AppCatalogRegistry.GetEnvVar(env, "MM_TEAMSETTINGS_SITENAME");
        if (string.IsNullOrWhiteSpace(siteName))
        {
            siteName = AppCatalogRegistry.MattermostDefaultSiteName;
        }

        var openServer = AppCatalogRegistry.GetEnvVar(env, "MM_TEAMSETTINGS_ENABLEOPENSERVER");
        var inviteOnly = !string.Equals(openServer, "true", StringComparison.OrdinalIgnoreCase);

        var expectedRoles = new (string Role, string ContainerName)[]
        {
            ("mattermost", app.Name),
            ("postgres", $"{app.Name}-postgres")
        };

        if (!server.DockerInstalled || !WebAppValidators.IsValidName(app.Name))
        {
            return new MattermostMetadataDto(
                SiteName: siteName,
                InviteOnly: inviteOnly,
                HealthStatus: "Unknown",
                RunningContainers: 0,
                TotalContainers: expectedRoles.Length,
                Containers: expectedRoles.Select(r => new StackContainerStatusDto(r.Role, r.ContainerName, "unknown", "Unknown")).ToList());
        }

        try
        {
            var prefix = DockerCommandService.DockerPrefix(server);
            var cmd = $"{prefix}docker ps -a --filter \"label=sindri.app={app.Name}\" --format '{{{{.Names}}}}|{{{{.State}}}}|{{{{.Status}}}}'";
            var res = await ssh.RunCommandAsync(server, cmd, ct);

            var found = new Dictionary<string, (string State, string Status)>(StringComparer.OrdinalIgnoreCase);
            if (res.ExitCode == 0 && !string.IsNullOrWhiteSpace(res.StdOut))
            {
                foreach (var rawLine in res.StdOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var parts = rawLine.Split('|', 3);
                    if (parts.Length >= 3)
                    {
                        found[parts[0].Trim()] = (parts[1].Trim(), parts[2].Trim());
                    }
                }
            }

            var containers = new List<StackContainerStatusDto>(expectedRoles.Length);
            var runningCount = 0;
            foreach (var (role, containerName) in expectedRoles)
            {
                if (found.TryGetValue(containerName, out var info))
                {
                    if (string.Equals(info.State, "running", StringComparison.OrdinalIgnoreCase))
                    {
                        runningCount++;
                    }
                    containers.Add(new StackContainerStatusDto(role, containerName, info.State, info.Status));
                }
                else
                {
                    containers.Add(new StackContainerStatusDto(role, containerName, "missing", "Not created"));
                }
            }

            var healthStatus = runningCount == expectedRoles.Length
                ? "Healthy"
                : runningCount > 0
                    ? "Degraded"
                    : "Stopped";

            return new MattermostMetadataDto(
                SiteName: siteName,
                InviteOnly: inviteOnly,
                HealthStatus: healthStatus,
                RunningContainers: runningCount,
                TotalContainers: expectedRoles.Length,
                Containers: containers);
        }
        catch
        {
            return new MattermostMetadataDto(
                SiteName: siteName,
                InviteOnly: inviteOnly,
                HealthStatus: "Unknown",
                RunningContainers: 0,
                TotalContainers: expectedRoles.Length,
                Containers: expectedRoles.Select(r => new StackContainerStatusDto(r.Role, r.ContainerName, "unknown", "Unreachable")).ToList());
        }
    }

    private async Task<NextcloudMetadataDto> BuildNextcloudMetadataAsync(
        Server server,
        WebApp app,
        CancellationToken ct)
    {
        var env = secretProtector.UnprotectOptional(app.EncryptedEnvVars);
        var adminUser = AppCatalogRegistry.GetEnvVar(env, "NEXTCLOUD_ADMIN_USER");
        if (string.IsNullOrWhiteSpace(adminUser))
        {
            adminUser = "admin";
        }

        var expectedRoles = new (string Role, string ContainerName)[]
        {
            ("app", app.Name),
            ("db", $"{app.Name}-db"),
            ("redis", $"{app.Name}-redis"),
            ("cron", $"{app.Name}-cron")
        };

        if (!server.DockerInstalled || !WebAppValidators.IsValidName(app.Name))
        {
            return new NextcloudMetadataDto(
                AdminUsername: adminUser,
                HealthStatus: "Unknown",
                RunningContainers: 0,
                TotalContainers: expectedRoles.Length,
                Containers: expectedRoles.Select(r => new StackContainerStatusDto(r.Role, r.ContainerName, "unknown", "Unknown")).ToList());
        }

        try
        {
            var prefix = DockerCommandService.DockerPrefix(server);
            var cmd = $"{prefix}docker ps -a --filter \"label=sindri.app={app.Name}\" --format '{{{{.Names}}}}|{{{{.State}}}}|{{{{.Status}}}}'";
            var res = await ssh.RunCommandAsync(server, cmd, ct);

            var found = new Dictionary<string, (string State, string Status)>(StringComparer.OrdinalIgnoreCase);
            if (res.ExitCode == 0 && !string.IsNullOrWhiteSpace(res.StdOut))
            {
                foreach (var rawLine in res.StdOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var parts = rawLine.Split('|', 3);
                    if (parts.Length >= 3)
                    {
                        found[parts[0].Trim()] = (parts[1].Trim(), parts[2].Trim());
                    }
                }
            }

            var containers = new List<StackContainerStatusDto>(expectedRoles.Length);
            var runningCount = 0;
            foreach (var (role, containerName) in expectedRoles)
            {
                if (found.TryGetValue(containerName, out var info))
                {
                    if (string.Equals(info.State, "running", StringComparison.OrdinalIgnoreCase))
                    {
                        runningCount++;
                    }
                    containers.Add(new StackContainerStatusDto(role, containerName, info.State, info.Status));
                }
                else
                {
                    containers.Add(new StackContainerStatusDto(role, containerName, "missing", "Not created"));
                }
            }

            var healthStatus = runningCount == expectedRoles.Length
                ? "Healthy"
                : runningCount > 0
                    ? "Degraded"
                    : "Stopped";

            return new NextcloudMetadataDto(
                AdminUsername: adminUser,
                HealthStatus: healthStatus,
                RunningContainers: runningCount,
                TotalContainers: expectedRoles.Length,
                Containers: containers);
        }
        catch
        {
            return new NextcloudMetadataDto(
                AdminUsername: adminUser,
                HealthStatus: "Unknown",
                RunningContainers: 0,
                TotalContainers: expectedRoles.Length,
                Containers: expectedRoles.Select(r => new StackContainerStatusDto(r.Role, r.ContainerName, "unknown", "Unreachable")).ToList());
        }
    }

    private async Task<bool> IsAdGuardConfiguredAsync(Server server, WebApp adGuardApp, CancellationToken ct)
    {
        if (!server.DockerInstalled || !WebAppValidators.IsValidName(adGuardApp.Name))
        {
            return false;
        }

        try
        {
            var configFile = $"/opt/devopstools/apps/{adGuardApp.Name}/conf/AdGuardHome.yaml";
            var check = await ssh.RunCommandAsync(
                server,
                $"if [ -f '{configFile}' ]; then echo YES; else echo NO; fi",
                ct);
            return string.Equals(check.StdOut.Trim(), "YES", StringComparison.Ordinal);
        }
        catch
        {
            // Leave unconfigured when host is temporarily unreachable
            return false;
        }
    }

    private async Task<AdGuardMetadataDto> BuildAdGuardMetadataAsync(
        Server server,
        WebApp adGuardApp,
        IReadOnlyList<WebApp> wgEasyApps,
        CancellationToken ct)
    {
        var isConfigured = await IsAdGuardConfiguredAsync(server, adGuardApp, ct);

        string? linkedWgAppName = null;
        foreach (var wgApp in wgEasyApps)
        {
            var env = secretProtector.UnprotectOptional(wgApp.EncryptedEnvVars);
            var dns = AppCatalogRegistry.GetEnvVar(env, "WG_DEFAULT_DNS");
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

    private sealed record ReconcileWgEasyResult(bool Success, bool SshInterrupted, string? Error);

    private async Task SeedForgejoAdminAsync(
        Server server, string name, string composePath, string envPath, string envContent, string email, CancellationToken ct)
    {
        var prefix = DockerCommandService.DockerPrefix(server);
        var cli = $"{prefix}docker compose --env-file '{envPath}' -f '{composePath}' exec -T -u git '{name}' forgejo admin user";
        var username = AppCatalogRegistry.GetEnvVar(envContent, DeveloperToolsCatalog.ForgejoAdminUsername)!;
        var password = AppCatalogRegistry.GetEnvVar(envContent, DeveloperToolsCatalog.ForgejoAdminPassword)!;
        var create = await ssh.RunCommandAsync(server,
            $"{cli} create --username '{username}' --password '{AppCatalogRegistry.EscapeSingleQuotes(password)}' " +
            $"--email '{AppCatalogRegistry.EscapeSingleQuotes(email)}' --admin --must-change-password=false", ct);
        if (create.ExitCode == 0)
            return;

        var admins = await ssh.RunCommandAsync(server, $"{cli} list --admin", ct);
        if (admins.ExitCode == 0 && admins.StdOut.Split('\n').Any(line =>
        {
            var columns = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            return columns.Length > 1 && int.TryParse(columns[0], out _) &&
                string.Equals(columns[1], username, StringComparison.OrdinalIgnoreCase);
        }))
            return;

        // Avoid including CLI output in deployment history because it could contain credentials.
        throw new InvalidOperationException("Could not create the Forgejo administrator. Check the username and email and retry the installation.");
    }

    private async Task<ActionResult<WebAppSummaryDto>> ApplyCustomComposeAsync(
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
            return BadRequest(new { error = "Compose configuration is invalid. Check the YAML and required .env variables." });
        }

        JsonDocument model;
        try
        {
            model = JsonDocument.Parse(modelResult.StdOut);
        }
        catch (JsonException)
        {
            return BadRequest(new { error = "Docker Compose returned an invalid configuration model." });
        }

        using (model)
        {
            if (!model.RootElement.TryGetProperty("services", out var services) || !services.EnumerateObject().Any())
                return BadRequest(new { error = "The Compose file must define at least one active service." });

            if (app.Domain is not null)
            {
                if (app.TargetServiceName is null || !services.TryGetProperty(app.TargetServiceName, out var service))
                    return BadRequest(new { error = $"The Compose project has no active service named '{app.TargetServiceName}'." });

                var overridePath = $"{appPath}/{CustomAppCompose.OverrideFileName}";
                await ssh.WritePrivateFileAsync(server, overridePath,
                    CustomAppCompose.GenerateRoutingOverride(app, model.RootElement, service), ct);
                compose += $" -f {CustomAppCompose.Quote(overridePath)}";
                var network = await ssh.RunCommandAsync(server,
                    AppComposeGenerator.BuildEnsureNetworkCommand(prefix), ct);
                if (network.ExitCode != 0)
                    return StatusCode(StatusCodes.Status502BadGateway,
                        new { error = $"Failed to ensure network '{AppComposeGenerator.SharedNetworkName}'." });
            }

            var validate = await ssh.RunCommandAsync(server, $"{compose} config --quiet", ct);
            if (validate.ExitCode != 0)
                return BadRequest(new { error = "Compose validation failed after applying Sindri routing settings." });

            var removalPath = $"{appPath}/{CustomAppCompose.RemovalFileName}";
            var removal = CustomAppCompose.GenerateRemovalFile(model.RootElement);
            var up = await ssh.RunCommandAsync(server,
                $"{compose} up -d --no-build --remove-orphans --force-recreate", ct);
            if (up.ExitCode != 0)
            {
                var error = string.IsNullOrWhiteSpace(up.StdErr) ? up.StdOut.Trim() : up.StdErr.Trim();
                return BadRequest(new { error = string.IsNullOrWhiteSpace(error)
                    ? $"Failed to recreate the Compose project (exit {up.ExitCode})." : error });
            }
            await ssh.WritePrivateFileAsync(server, removalPath, removal, ct);
        }

        if (routingChanged)
        {
            var reloadError = await ReloadCaddyAsync(server, ct);
            if (reloadError is not null)
                return StatusCode(StatusCodes.Status502BadGateway, new { error = reloadError });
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

        return Ok(WebAppSummaryDto.FromEntity(app));
    }

    private async Task<string?> ReloadCaddyAsync(Server server, CancellationToken ct)
    {
        var prefix = DockerCommandService.DockerPrefix(server);
        var caddy = AppComposeGenerator.CaddyContainerName;
        var result = await ssh.RunCommandAsync(server,
            $"if {prefix}docker inspect -f '{{{{.State.Running}}}}' '{caddy}' 2>/dev/null | grep -qx true && " +
            $"{prefix}docker exec '{caddy}' test -f /etc/caddy/Caddyfile; then " +
            $"{prefix}docker exec '{caddy}' caddy reload --config /etc/caddy/Caddyfile; fi", ct);
        return result.ExitCode == 0
            ? null
            : $"Configuration was applied, but Caddy could not be reloaded: {result.StdErr.Trim()}";
    }

    private async Task WriteCatalogEnvAsync(
        Server server, CatalogAppTemplate template, string path, string content, CancellationToken ct)
    {
        if (DeveloperToolsCatalog.Matches(template.Id))
        {
            var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(content));
            var write = await ssh.RunCommandAsync(server,
                $"umask 077; tmp=$(mktemp '{path}.XXXXXX') || exit 1; " +
                $"""trap 'rm -f "$tmp"' EXIT; printf '%s' '{encoded}' | base64 -d > "$tmp" && mv -f "$tmp" '{path}'""", ct);
            if (write.ExitCode != 0)
                throw new InvalidOperationException("Failed to write the application environment file.");
            return;
        }

        if (template.Id == AppCatalogRegistry.PicoShareTemplateId)
        {
            // Compose loads .env for interpolation. Quote literal passphrases including $, # and quotes.
            content = string.Join('\n', AppCatalogRegistry.ParseEnvVars(content).Select(entry =>
                $"{entry.Key}=\"{entry.Value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("$", "$$")}\""));
        }

        if (AppCatalogRegistry.IsSharingTemplate(template.Id))
        {
            var permissions = await ssh.RunCommandAsync(server, $"umask 077; touch '{path}' && chmod 600 '{path}'", ct);
            if (permissions.ExitCode != 0)
                throw new InvalidOperationException("Failed to prepare the application environment file.");
        }

        await ssh.WriteFileAsync(server, path, content, ct);
        if (!AppCatalogRegistry.IsSharingTemplate(template.Id))
            await ssh.RunCommandAsync(server, $"chmod 600 '{path}'", ct);
    }

    private static string BuildAtomicRecreateCommand(string prefix, string containerName, string composePath) =>
        string.Join('\n',
        [
            "trap '' HUP",
            "tmp_log=$(mktemp)",
            "(",
            "  trap '' HUP",
            $"  {prefix}docker rm -f '{containerName}' >/dev/null 2>&1 || true",
            $"  {prefix}docker compose --progress plain -f '{composePath}' up -d --no-build --remove-orphans --force-recreate",
            ") </dev/null >\"$tmp_log\" 2>&1",
            "rc=$?",
            "cat \"$tmp_log\" 2>/dev/null || true",
            "rm -f \"$tmp_log\" 2>/dev/null || true",
            "exit $rc"
        ]);

    private async Task<ReconcileWgEasyResult> ReconcileWgEasyDnsAsync(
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
        var recreateCmd = BuildAtomicRecreateCommand(prefix, wgApp.Name, wgComposePath);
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

    private async Task ApplyUfwRulesAsync(
        Server server,
        IReadOnlyList<AppExtraPortDto> ports,
        bool allow,
        CancellationToken ct)
    {
        var sudo = DockerCommandService.DockerPrefix(server);
        var statusResult = await ssh.RunCommandAsync(
            server,
            $"if {sudo}ufw status 2>/dev/null | grep -q 'Status: active'; then echo ACTIVE; else echo INACTIVE; fi",
            ct);

        if (!string.Equals(statusResult.StdOut.Trim(), "ACTIVE", StringComparison.Ordinal))
        {
            return;
        }

        var applied = new List<string>(ports.Count);
        foreach (var port in ports)
        {
            var proto = string.Equals(port.Protocol, "udp", StringComparison.OrdinalIgnoreCase) ? "udp" : "tcp";
            var ruleCmd = allow
                ? $"{sudo}ufw allow {port.HostPort}/{proto} >/dev/null 2>&1 || true"
                : $"{sudo}ufw delete allow {port.HostPort}/{proto} >/dev/null 2>&1 || true";
            await ssh.RunCommandAsync(server, ruleCmd, ct);
            applied.Add($"{port.HostPort}/{proto}");
        }

        if (applied.Count > 0)
        {
            await audit.LogAsync(new AuditEvent(
                AuditCategories.Firewall,
                allow ? AuditActions.FirewallRuleAdd : AuditActions.FirewallRuleDelete,
                AuditTargetTypes.FirewallRule,
                server.Id.ToString(),
                server.Name,
                string.Join(", ", applied)));
        }
    }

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
