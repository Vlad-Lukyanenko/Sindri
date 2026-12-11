using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Sindri.Application.Common;
using Sindri.Application.Features.Audit;

namespace Sindri.Application.Features.Apps;

/// <summary>
/// Installs an application from the catalog: validates the template configuration, prepares the
/// VM (images, directories, env, networks), starts the stack and records the deployment.
/// </summary>
public sealed class InstallCatalogAppHandler(
    AppDbContext db,
    ISecretProtector secretProtector,
    ISshRunner ssh,
    IAppHostOperations hostOps,
    AppDeploymentLock deploymentLock,
    IMemoryCache cache,
    IAuditService audit,
    AppQueryService appQueries)
{
    public async Task<WebAppSummaryDto> ExecuteAsync(
        Guid userId,
        Guid serverId,
        InstallCatalogAppRequest request,
        CancellationToken ct)
    {
        var server = await AppValidationHelper.RequireOwnedServerAsync(db, serverId, userId, ct);

        if (!server.DockerInstalled)
        {
            throw new BadRequestException("Docker must be installed on this server before installing catalog applications.");
        }

        var template = AppCatalogRegistry.GetById(request.TemplateId);
        if (template is null)
        {
            throw new BadRequestException($"Unknown catalog application template '{request.TemplateId}'.");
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
                    throw new UpstreamException($"Could not verify CPU architecture: {ex.Message}");
                }
            }

            if (server.Architecture is null || !template.Architectures.Any(value => ServerArchitecture.Normalize(value) == server.Architecture))
            {
                var supported = string.Join(", ", template.Architectures.Select(value => ServerArchitecture.Normalize(value) ?? value));
                var detected = server.Architecture ?? "unrecognized";
                throw new BadRequestException($"{template.Name} supports {supported}. Server architecture is {detected}.");
            }
        }

        var name = request.Name.Trim().ToLowerInvariant();
        if (!WebAppValidators.IsValidName(name))
        {
            throw new BadRequestException("App name must contain only lowercase letters, digits, and hyphens (^[a-z0-9-]+$).");
        }

        var domain = string.IsNullOrWhiteSpace(request.Domain) ? null : request.Domain.Trim().ToLowerInvariant();
        if (template.RequireDomain && string.IsNullOrEmpty(domain))
        {
            throw new BadRequestException($"A custom domain is required for {template.Name} (e.g. matrix.sindrilab.dev).");
        }

        if (!WebAppValidators.IsValidDomain(domain))
        {
            throw new BadRequestException("Domain must be a valid hostname (e.g. vpn.example.com).");
        }

        var hostPort = template.ExposeHostWebPort && string.IsNullOrEmpty(domain)
            ? (request.HostPort ?? template.DefaultHostPort)
            : null;
        if (hostPort.HasValue && hostPort.Value is < 1 or > 65535)
        {
            throw new BadRequestException("Host port must be between 1 and 65535.");
        }

        var isInstallingDeveloperTool = DeveloperToolsCatalog.Matches(template.Id);
        using var installOperation = isInstallingDeveloperTool ? deploymentLock.TryAcquire(serverId) : null;
        if (isInstallingDeveloperTool && installOperation is null)
            throw new ConflictException("Another developer tool is being installed on this server.");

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
            throw new ConflictException("This domain is already assigned to an application on this server.");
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
                if (await hostOps.IsAdGuardConfiguredAsync(server, agApp, ct))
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
                throw new BadRequestException($"{field.Label} is required.");
            }

            if (val.Contains('\n') || val.Contains('\r'))
            {
                throw new BadRequestException($"{field.Label} cannot contain line breaks.");
            }

            if (field.Type == "number" && !string.IsNullOrEmpty(val))
            {
                if (!int.TryParse(val, out var parsedPort) || parsedPort is < 1 or > 65535)
                {
                    throw new BadRequestException($"{field.Label} must be a valid port (1–65535).");
                }
            }

            normalizedConfig[field.Name] = val;
        }

        if (isInstallingOpenClaw && OpenClawCatalog.Validate(normalizedConfig) is { } configError)
            throw new BadRequestException(configError);

        if (isInstallingForgejo)
        {
            var username = normalizedConfig["admin_username"];
            if (!System.Text.RegularExpressions.Regex.IsMatch(username, @"\A[a-zA-Z0-9][a-zA-Z0-9_.-]{0,39}\z") ||
                string.Equals(username, "admin", StringComparison.OrdinalIgnoreCase))
            {
                throw new BadRequestException("Enter a Forgejo username of up to 40 letters, digits, dots, underscores or hyphens, starting with a letter or digit. Forgejo reserves admin.");
            }

            var email = normalizedConfig["admin_email"];
            if (!MailAddress.TryCreate(email, out var address) || address.Address != email)
                throw new BadRequestException("Enter a valid Forgejo admin email address.");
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
                throw new BadRequestException("Admin Username must contain only lowercase letters, digits, and . _ = - characters (max 64 chars).");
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
                throw new BadRequestException($"{portDef.Label} must be between 1 and 65535.");
            }

            extraPorts.Add(new AppExtraPortDto(resolvedPort, portDef.InternalPort, portDef.Protocol));
        }

        if (isInstallingForgejo && extraPorts[0].HostPort is 22 or 80 or 443)
            throw new BadRequestException("Choose a Git SSH port other than 22, 80 or 443.");
        if (isInstallingForgejo && extraPorts[0].HostPort == server.Port)
            throw new BadRequestException("The Git SSH port must differ from the server SSH port.");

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
            OverviewCache.Invalidate(cache, userId);
        }

        try
        {
            if (isInstallingDeveloperTool)
            {
                var caddy = await ssh.RunCommandAsync(server,
                    $"{prefix}docker inspect -f '{{{{.State.Running}}}}' {AppComposeGenerator.CaddyContainerName}", ct);
                if (caddy.ExitCode != 0 || caddy.StdOut.Trim() != "true")
                    throw new BadRequestException("Enable SindriLab Auto-HTTPS on this server before installing the app.");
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
                    throw new UpstreamException(err);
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
                        throw new UpstreamException(err);
                    }

                    var cleanHash = AppCatalogRegistry.NormalizeBcryptHash(hashResult.StdOut);
                    if (cleanHash is null)
                    {
                        const string hashErr = "Failed to parse bcrypt password hash returned by wgpw.";
                        await RecordCatalogFailureAsync(hashErr);
                        throw new UpstreamException(hashErr);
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
                throw new UpstreamException(err);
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
                    throw new UpstreamException(err);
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
                    throw new UpstreamException(err);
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
                    throw new UpstreamException(err);
                }
            }

            if (!isInstallingOpenClaw)
            {
                await hostOps.WriteCatalogEnvAsync(server, template.Id, envPath, envContent, ct);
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
                    throw new UpstreamException(err);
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
                    throw new UpstreamException(err);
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
                    : hostOps.BuildAtomicRecreateCommand(prefix, name, composePath);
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
                throw new UpstreamException(err);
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
                    throw new UpstreamException(err);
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
                        throw new UpstreamException(err);
                    }
                }
                else
                {
                    deployLogs.AppendLine($"Created Matrix admin user '@{matrixAdminUsername}:{domain}'.");
                }
            }

            if (isInstallingForgejo)
            {
                await hostOps.SeedForgejoAdminAsync(server, name, composePath, envPath, envContent, normalizedConfig["admin_email"], ct);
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
            OverviewCache.Invalidate(cache, userId);

            await audit.LogAsync(new AuditEvent(
                AuditCategories.App,
                AuditActions.AppInstall,
                AuditTargetTypes.Application,
                app.Id.ToString(),
                app.Name,
                $"{template.Name} ({template.DockerImage})"));

            // Populate the live-status cache immediately so the list can be served without SSH,
            // then build the response from that same cached data (failures are non-fatal).
            await appQueries.RefreshServerCacheBestEffortAsync(server, ct);

            return appQueries.BuildSummaries([app]).Single();
        }
        catch (AppException)
        {
            throw;
        }
        catch (Exception ex)
        {
            await RecordCatalogFailureAsync(ex.Message);
            throw new UpstreamException(ex.Message);
        }
    }

    private async Task ApplyUfwRulesAsync(
        Server server,
        IReadOnlyList<AppExtraPortDto> ports,
        bool allow,
        CancellationToken ct)
    {
        var applied = await hostOps.ApplyUfwRulesAsync(
            server, ports.Select(p => (p.HostPort, p.Protocol)).ToList(), allow, ct);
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
}
