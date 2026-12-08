using System.Text;
using System.Text.Json;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Containers;
using DevOpsTools.Api.Features.Overview;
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
    IMemoryCache cache) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<WebAppSummaryDto>>> List(Guid serverId, CancellationToken ct)
    {
        var server = await db.Servers.FindAsync([serverId], ct);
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

            results.Add(WebAppSummaryDto.FromEntity(app, adGuardMeta, nextcloudMeta, mattermostMeta, matrixMeta));
        }

        return Ok(results);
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

    [HttpPost("install-catalog")]
    public async Task<ActionResult<WebAppSummaryDto>> InstallFromCatalog(
        Guid serverId,
        [FromBody] InstallCatalogAppRequest request,
        CancellationToken ct)
    {
        var server = await db.Servers.FindAsync([serverId], ct);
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
            cache.Remove(OverviewController.CacheKey);
        }

        try
        {
            var imagesToPull = isInstallingNextcloud
                ? new[] { template.DockerImage, AppCatalogRegistry.NextcloudDbImage, AppCatalogRegistry.NextcloudRedisImage }
                : isInstallingMattermost
                    ? new[] { template.DockerImage, AppCatalogRegistry.MattermostPostgresImage }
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
            var mkdirResult = await ssh.RunCommandAsync(
                server,
                $"{prefix}mkdir -p {mkdirDirs} && {prefix}chown -R \"$(id -u):$(id -g)\" '{appPath}'",
                ct);
            if (mkdirResult.ExitCode != 0)
            {
                var err = string.IsNullOrWhiteSpace(mkdirResult.StdErr)
                    ? $"Failed to prepare app directory '{appPath}' (exit {mkdirResult.ExitCode})."
                    : mkdirResult.StdErr.Trim();
                await RecordCatalogFailureAsync(err);
                return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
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

                deployLogs.AppendLine($"Ensuring Synapse configuration exists for server_name={domain} (enable_registration: false)...");
                var generateAndLockCmd = string.Join('\n',
                [
                    $"if [ ! -f '{homeserverYaml}' ]; then",
                    $"  {prefix}docker run --rm -v '{dataDir}:/data' -e SYNAPSE_SERVER_NAME='{escapedDomain}' -e SYNAPSE_REPORT_STATS=no '{escapedImage}' generate",
                    "fi",
                    $"if grep -qE '^[#[:space:]]*enable_registration:' '{homeserverYaml}'; then",
                    $"  {prefix}sed -i -E 's/^[#[:space:]]*enable_registration:.*/enable_registration: false/' '{homeserverYaml}'",
                    "else",
                    $"  printf '\\nenable_registration: false\\n' | {prefix}tee -a '{homeserverYaml}' >/dev/null",
                    "fi",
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

            await ssh.WriteFileAsync(server, envPath, envContent, ct);
            await ssh.RunCommandAsync(server, $"chmod 600 '{envPath}'", ct);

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
                EncryptedEnvVars = secretProtector.ProtectOptional(envContent),
                LastDeployStatus = "Running",
                LastDeployedAt = DateTime.UtcNow,
                CreatedAt = DateTime.UtcNow
            };

            var composeYaml = AppComposeGenerator.GenerateCatalogAppCompose(app, template, extraPorts, envContent);
            await ssh.WriteFileAsync(server, composePath, composeYaml, ct);
            deployLogs.AppendLine($"Wrote {composePath}.");

            if (!template.AttachSharedNetwork && !string.IsNullOrWhiteSpace(template.VpnStaticIp) && !string.IsNullOrEmpty(domain))
            {
                deployLogs.AppendLine($"Connecting Caddy reverse proxy to '{AppComposeGenerator.VpnNetworkName}' for HTTPS routing to {template.VpnStaticIp}:{app.InternalPort}...");
                await ssh.RunCommandAsync(server, AppComposeGenerator.BuildConnectCaddyToVpnNetworkCommand(prefix), ct);
            }

            deployLogs.AppendLine($"Starting container '{name}' via docker compose up -d...");
            var upCmd = BuildAtomicRecreateCommand(prefix, name, composePath);
            var runResult = await ssh.RunCommandAsync(server, upCmd, ct);
            if (runResult.ExitCode != 0)
            {
                var err = string.IsNullOrWhiteSpace(runResult.StdErr)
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
            cache.Remove(OverviewController.CacheKey);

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

            var dto = WebAppSummaryDto.FromEntity(app, adGuardMeta, nextcloudMeta, mattermostMeta, matrixMeta);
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
        var app = await db.WebApps
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId, ct);

        if (app is null)
        {
            return NotFound(new { error = "Application not found." });
        }

        var isCatalog = IsCatalogApp(app);
        var catalogTemplate = isCatalog ? AppCatalogRegistry.GetById(app.TemplateId) : null;
        var branch = string.IsNullOrWhiteSpace(request.Branch) ? "main" : request.Branch.Trim();
        var dockerfile = string.IsNullOrWhiteSpace(request.DockerfilePath) ? "Dockerfile" : request.DockerfilePath.Trim();
        var domain = string.IsNullOrWhiteSpace(request.Domain) ? null : request.Domain.Trim().ToLowerInvariant();
        if (catalogTemplate?.RequireDomain == true && string.IsNullOrEmpty(domain))
        {
            return BadRequest(new { error = $"A custom domain is required for {catalogTemplate.Name}." });
        }

        var allowHostPort = catalogTemplate is null || catalogTemplate.ExposeHostWebPort;
        var hostPort = allowHostPort && string.IsNullOrEmpty(domain) ? request.HostPort : null;

        var validationError = isCatalog
            ? ValidateCatalogUpdateFields(domain, request.InternalPort, hostPort)
            : ValidateFields(app.Name, request.RepoUrl ?? string.Empty, branch, dockerfile, domain, request.InternalPort, hostPort);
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

        ApplyUpdateToEntity(app, request, branch, dockerfile, domain, hostPort, isCatalog);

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

        var isCatalog = IsCatalogApp(app);
        var catalogTemplate = isCatalog ? AppCatalogRegistry.GetById(app.TemplateId) : null;
        var branch = string.IsNullOrWhiteSpace(request.Branch) ? "main" : request.Branch.Trim();
        var dockerfile = string.IsNullOrWhiteSpace(request.DockerfilePath) ? "Dockerfile" : request.DockerfilePath.Trim();
        var domain = string.IsNullOrWhiteSpace(request.Domain) ? null : request.Domain.Trim().ToLowerInvariant();
        if (catalogTemplate?.RequireDomain == true && string.IsNullOrEmpty(domain))
        {
            return BadRequest(new { error = $"A custom domain is required for {catalogTemplate.Name}." });
        }

        var allowHostPort = catalogTemplate is null || catalogTemplate.ExposeHostWebPort;
        var hostPort = allowHostPort && string.IsNullOrEmpty(domain) ? request.HostPort : null;

        var validationError = isCatalog
            ? ValidateCatalogUpdateFields(domain, request.InternalPort, hostPort)
            : ValidateFields(app.Name, request.RepoUrl ?? string.Empty, branch, dockerfile, domain, request.InternalPort, hostPort);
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

        ApplyUpdateToEntity(app, request, branch, dockerfile, domain, hostPort, isCatalog);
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
                app.EncryptedEnvVars = secretProtector.ProtectOptional(envVarsCatalog);
                await ssh.WriteFileAsync(server, envPath, envVarsCatalog, ct);
                await ssh.RunCommandAsync(server, $"chmod 600 '{envPath}'", ct);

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
                await ssh.WriteFileAsync(server, catalogComposePath, catalogComposeYaml, ct);

                if (!template.AttachSharedNetwork && !string.IsNullOrWhiteSpace(template.VpnStaticIp) && !string.IsNullOrEmpty(app.Domain))
                {
                    await ssh.RunCommandAsync(server, AppComposeGenerator.BuildConnectCaddyToVpnNetworkCommand(prefix), ct);
                }

                var catalogUpCmd = BuildAtomicRecreateCommand(prefix, app.Name, catalogComposePath);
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

                return Ok(WebAppSummaryDto.FromEntity(app, adGuardMeta, nextcloudMeta, mattermostMeta, matrixMeta));
            }

            var imageName = $"{AppComposeGenerator.GetAppImageName(app.Name)}:latest";
            var composePath = $"{appPath}/docker-compose.devopstools.yml";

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

    [HttpPost("{appId:guid}/adguard/link-wireguard")]
    public async Task<ActionResult<AdGuardWireGuardLinkResponseDto>> LinkAdGuardToWireGuard(
        Guid serverId,
        Guid appId,
        CancellationToken ct)
    {
        var adGuardApp = await db.WebApps
            .Include(a => a.Server)
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId, ct);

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
            cache.Remove(OverviewController.CacheKey);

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
        var adGuardApp = await db.WebApps
            .Include(a => a.Server)
            .FirstOrDefaultAsync(a => a.Id == appId && a.ServerId == serverId, ct);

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
            cache.Remove(OverviewController.CacheKey);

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

        if (await docker.IsContainerProtectedAsync(app.Server, app.Name, ct))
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
                var cleanupStep = removeVolumes
                    ? $"  {prefix}rm -rf '{appPath}'"
                    : $"  {prefix}rm -f '{catalogComposePath}' '{appPath}/.env'";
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
                await ssh.RunCommandAsync(app.Server, removeCatalogCmd, ct);

                var extraPorts = AppCatalogRegistry.ParseExtraPorts(app.ExtraPortsJson);
                if (extraPorts.Count > 0)
                {
                    await ApplyUfwRulesAsync(app.Server, extraPorts, allow: false, ct);
                }

                var isDeletingAdGuard = IsAdGuardHomeApp(app);
                var deletedAppName = app.Name;
                var deletedAppImage = app.DockerImage;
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
                cache.Remove(OverviewController.CacheKey);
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

            db.WebApps.Remove(app);
            await db.SaveChangesAsync(ct);
            cache.Remove(OverviewController.CacheKey);
            return NoContent();
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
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
        var server = await db.Servers.FindAsync([serverId], ct);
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

            return Ok(new MatrixUsersResponseDto(serverName, target.ContainerName, users));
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

    [HttpPost("matrix/users")]
    public async Task<ActionResult<CreateMatrixUserResponseDto>> CreateMatrixUser(
        Guid serverId,
        [FromBody] CreateMatrixUserRequest request,
        [FromQuery] Guid? appId = null,
        CancellationToken ct = default)
    {
        var server = await db.Servers.FindAsync([serverId], ct);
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
            cache.Remove(OverviewController.CacheKey);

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

    private static string BuildAtomicRecreateCommand(string prefix, string containerName, string composePath) =>
        string.Join('\n',
        [
            "trap '' HUP",
            "tmp_log=$(mktemp)",
            "(",
            "  trap '' HUP",
            $"  {prefix}docker rm -f '{containerName}' >/dev/null 2>&1 || true",
            $"  {prefix}docker compose --progress plain -f '{composePath}' up -d --force-recreate",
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

        foreach (var port in ports)
        {
            var proto = string.Equals(port.Protocol, "udp", StringComparison.OrdinalIgnoreCase) ? "udp" : "tcp";
            var ruleCmd = allow
                ? $"{sudo}ufw allow {port.HostPort}/{proto} >/dev/null 2>&1 || true"
                : $"{sudo}ufw delete allow {port.HostPort}/{proto} >/dev/null 2>&1 || true";
            await ssh.RunCommandAsync(server, ruleCmd, ct);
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
            app.RepoUrl = (request.RepoUrl ?? string.Empty).Trim();
            app.Branch = branch;
            app.DockerfilePath = dockerfile;

            if (request.ClearGitToken)
            {
                app.EncryptedGitToken = null;
            }
            else if (!string.IsNullOrWhiteSpace(request.GitToken))
            {
                app.EncryptedGitToken = secretProtector.Protect(request.GitToken.Trim());
            }
        }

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
        string? domain,
        int internalPort,
        int? hostPort)
    {
        if (!WebAppValidators.IsValidDomain(domain))
            return "Domain must be a valid hostname (e.g. app.example.com).";
        if (internalPort is < 1 or > 65535)
            return "Internal port must be between 1 and 65535.";
        if (hostPort.HasValue && hostPort.Value is < 1 or > 65535)
            return "Host port must be between 1 and 65535.";
        return null;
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
