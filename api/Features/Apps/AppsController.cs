using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Containers;
using DevOpsTools.Api.Infrastructure.Security;
using DevOpsTools.Api.Infrastructure.Ssh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Features.Apps;

[Authorize]
[ApiController]
[Route("api/servers/{serverId:guid}/apps")]
public class AppsController(
    AppDbContext db,
    SecretProtector secretProtector,
    SshClientService ssh) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<WebAppSummaryDto>>> List(Guid serverId, CancellationToken ct)
    {
        var serverExists = await db.Servers.AnyAsync(s => s.Id == serverId, ct);
        if (!serverExists)
        {
            return NotFound(new { error = "Server not found." });
        }

        var apps = await db.WebApps
            .Where(a => a.ServerId == serverId)
            .OrderByDescending(a => a.CreatedAt)
            .ToListAsync(ct);

        return Ok(apps.Select(WebAppSummaryDto.FromEntity).ToList());
    }

    [HttpGet("{appId:guid}")]
    public async Task<ActionResult<WebAppDetailDto>> GetById(Guid serverId, Guid appId, CancellationToken ct)
    {
        var app = await db.WebApps
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId, ct);

        if (app is null)
        {
            return NotFound(new { error = "Application not found." });
        }

        var envVars = secretProtector.UnprotectOptional(app.EncryptedEnvVars) ?? string.Empty;

        return Ok(new WebAppDetailDto(
            app.Id,
            app.ServerId,
            app.Name,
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
            app.CreatedAt));
    }

    [HttpPost]
    public async Task<ActionResult<WebAppSummaryDto>> Create(
        Guid serverId,
        [FromBody] CreateWebAppRequest request,
        CancellationToken ct)
    {
        var server = await db.Servers.FindAsync([serverId], ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        var name = request.Name.Trim().ToLowerInvariant();
        var branch = string.IsNullOrWhiteSpace(request.Branch) ? "main" : request.Branch.Trim();
        var dockerfile = string.IsNullOrWhiteSpace(request.DockerfilePath) ? "Dockerfile" : request.DockerfilePath.Trim();
        var domain = string.IsNullOrWhiteSpace(request.Domain) ? null : request.Domain.Trim().ToLowerInvariant();
        var hostPort = string.IsNullOrEmpty(domain) ? request.HostPort : null;

        var validationError = ValidateFields(name, request.RepoUrl, branch, dockerfile, domain, request.InternalPort, hostPort);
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
            RepoUrl = request.RepoUrl.Trim(),
            Branch = branch,
            EncryptedGitToken = secretProtector.ProtectOptional(request.GitToken?.Trim()),
            DockerfilePath = dockerfile,
            InternalPort = request.InternalPort,
            Domain = domain,
            HostPort = hostPort,
            EncryptedEnvVars = secretProtector.ProtectOptional(request.EnvVars),
            LastDeployStatus = "Pending",
            CreatedAt = DateTime.UtcNow
        };

        db.WebApps.Add(app);
        await db.SaveChangesAsync(ct);

        var dto = WebAppSummaryDto.FromEntity(app);
        return CreatedAtAction(nameof(GetById), new { serverId, appId = app.Id }, dto);
    }

    [HttpPut("{appId:guid}")]
    public async Task<ActionResult<WebAppSummaryDto>> Update(
        Guid serverId,
        Guid appId,
        [FromBody] UpdateWebAppRequest request,
        CancellationToken ct)
    {
        var app = await db.WebApps
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId, ct);

        if (app is null)
        {
            return NotFound(new { error = "Application not found." });
        }

        var branch = string.IsNullOrWhiteSpace(request.Branch) ? "main" : request.Branch.Trim();
        var dockerfile = string.IsNullOrWhiteSpace(request.DockerfilePath) ? "Dockerfile" : request.DockerfilePath.Trim();
        var domain = string.IsNullOrWhiteSpace(request.Domain) ? null : request.Domain.Trim().ToLowerInvariant();
        var hostPort = string.IsNullOrEmpty(domain) ? request.HostPort : null;

        var validationError = ValidateFields(app.Name, request.RepoUrl, branch, dockerfile, domain, request.InternalPort, hostPort);
        if (validationError is not null)
        {
            return BadRequest(new { error = validationError });
        }

        var portConflict = await FindConflictingHostPortAppAsync(serverId, hostPort, appId, ct);
        if (portConflict is not null)
        {
            return Conflict(new
            {
                error = $"Host port {hostPort} is already assigned to application '{portConflict}' on this server."
            });
        }

        ApplyUpdateToEntity(app, request, branch, dockerfile, domain, hostPort);

        await db.SaveChangesAsync(ct);
        return Ok(WebAppSummaryDto.FromEntity(app));
    }

    [HttpPost("{appId:guid}/apply-config")]
    public async Task<ActionResult<WebAppSummaryDto>> ApplyConfig(
        Guid serverId,
        Guid appId,
        [FromBody] UpdateWebAppRequest request,
        CancellationToken ct)
    {
        var app = await db.WebApps
            .Include(a => a.Server)
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId, ct);

        if (app is null)
        {
            return NotFound(new { error = "Application not found." });
        }

        var branch = string.IsNullOrWhiteSpace(request.Branch) ? "main" : request.Branch.Trim();
        var dockerfile = string.IsNullOrWhiteSpace(request.DockerfilePath) ? "Dockerfile" : request.DockerfilePath.Trim();
        var domain = string.IsNullOrWhiteSpace(request.Domain) ? null : request.Domain.Trim().ToLowerInvariant();
        var hostPort = string.IsNullOrEmpty(domain) ? request.HostPort : null;

        var validationError = ValidateFields(app.Name, request.RepoUrl, branch, dockerfile, domain, request.InternalPort, hostPort);
        if (validationError is not null)
        {
            return BadRequest(new { error = validationError });
        }

        var portConflict = await FindConflictingHostPortAppAsync(serverId, hostPort, appId, ct);
        if (portConflict is not null)
        {
            return Conflict(new
            {
                error = $"Host port {hostPort} is already assigned to application '{portConflict}' on this server."
            });
        }

        ApplyUpdateToEntity(app, request, branch, dockerfile, domain, hostPort);
        await db.SaveChangesAsync(ct);

        var server = app.Server;
        var prefix = DockerCommandService.DockerPrefix(server);
        var imageName = $"{AppComposeGenerator.GetAppImageName(app.Name)}:latest";
        var appPath = $"/opt/devopstools/apps/{app.Name}";
        var envPath = $"{appPath}/.env";
        var composePath = $"{appPath}/docker-compose.devopstools.yml";

        try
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
            await ssh.WriteFileAsync(server, envPath, envVars, ct);
            await ssh.RunCommandAsync(server, $"chmod 600 '{envPath}'", ct);

            var composeYaml = AppComposeGenerator.GenerateAppCompose(app);
            await ssh.WriteFileAsync(server, composePath, composeYaml, ct);

            await ssh.RunCommandAsync(server, AppComposeGenerator.BuildEnsureNetworkCommand(prefix), ct);

            // Recreate container from existing local image with updated ports, labels (picked up automatically by caddy-docker-proxy), and .env
            var upCmd = $"{prefix}docker compose --progress plain -f '{composePath}' up -d --no-build --force-recreate";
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

            app.LastDeployStatus = "Running";
            await db.SaveChangesAsync(ct);

            return Ok(WebAppSummaryDto.FromEntity(app));
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    [HttpDelete("{appId:guid}")]
    public async Task<IActionResult> Delete(Guid serverId, Guid appId, CancellationToken ct)
    {
        var app = await db.WebApps
            .Include(a => a.Server)
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId, ct);

        if (app is null)
        {
            return NotFound(new { error = "Application not found." });
        }

        if (!WebAppValidators.IsValidName(app.Name))
        {
            return BadRequest(new { error = "Invalid application name." });
        }

        var prefix = DockerCommandService.DockerPrefix(app.Server);
        var appPath = $"/opt/devopstools/apps/{app.Name}";
        var composeFile = $"{appPath}/docker-compose.devopstools.yml";

        try
        {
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

            db.WebApps.Remove(app);
            await db.SaveChangesAsync(ct);
            return NoContent();
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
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

    private void ApplyUpdateToEntity(
        WebApp app,
        UpdateWebAppRequest request,
        string branch,
        string dockerfile,
        string? domain,
        int? hostPort)
    {
        app.RepoUrl = request.RepoUrl.Trim();
        app.Branch = branch;
        app.DockerfilePath = dockerfile;
        app.InternalPort = request.InternalPort;
        app.Domain = domain;
        app.HostPort = hostPort;

        if (request.ClearGitToken)
        {
            app.EncryptedGitToken = null;
        }
        else if (!string.IsNullOrWhiteSpace(request.GitToken))
        {
            app.EncryptedGitToken = secretProtector.Protect(request.GitToken.Trim());
        }

        if (request.EnvVars is not null)
        {
            app.EncryptedEnvVars = string.IsNullOrEmpty(request.EnvVars)
                ? null
                : secretProtector.Protect(request.EnvVars);
        }
    }

    private static string? ValidateFields(
        string name,
        string repoUrl,
        string branch,
        string dockerfile,
        string? domain,
        int internalPort,
        int? hostPort)
    {
        if (!WebAppValidators.IsValidName(name))
            return "App name must contain only lowercase letters, digits, and hyphens (^[a-z0-9-]+$).";
        if (!WebAppValidators.IsValidRepoUrl(repoUrl))
            return "Repository URL must be a valid HTTP/HTTPS Git URL.";
        if (!WebAppValidators.IsValidBranch(branch))
            return "Branch name contains invalid characters.";
        if (!WebAppValidators.IsValidDockerfilePath(dockerfile))
            return "Dockerfile path must be a valid relative path without '..'.";
        if (!WebAppValidators.IsValidDomain(domain))
            return "Domain must be a valid hostname (e.g. app.example.com).";
        if (internalPort is < 1 or > 65535)
            return "Internal port must be between 1 and 65535.";
        if (hostPort.HasValue && hostPort.Value is < 1 or > 65535)
            return "Host port must be between 1 and 65535.";
        return null;
    }
}
