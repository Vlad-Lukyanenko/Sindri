using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Apps;
using DevOpsTools.Api.Features.Containers;
using DevOpsTools.Api.Features.Services;
using DevOpsTools.Api.Infrastructure.Security;
using DevOpsTools.Api.Infrastructure.Ssh;
using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Features.Servers;

public record ServerSyncResult(int ImportedServicesCount, int ImportedAppsCount);

public partial class ServerSyncService(
    AppDbContext db,
    SecretProtector secretProtector,
    SshClientService ssh)
{
    public async Task<ServerSyncResult> SyncServerResourcesAsync(Guid serverId, CancellationToken ct = default)
    {
        var server = await db.Servers.FindAsync([serverId], ct);
        if (server is null)
        {
            return new ServerSyncResult(0, 0);
        }

        // Fast check: if /opt/devopstools does not exist, nothing to sync
        var rootCheck = await ssh.RunCommandAsync(server, "[ -d /opt/devopstools ] && echo EXISTS || echo MISSING", ct);
        if (!string.Equals(rootCheck.StdOut.Trim(), "EXISTS", StringComparison.Ordinal))
        {
            return new ServerSyncResult(0, 0);
        }

        var importedServices = await SyncServicesAsync(server, ct);
        var importedApps = await SyncAppsAsync(server, ct);
        var caddyUpdated = await SyncCaddyStatusAsync(server, ct);

        if (importedServices > 0 || importedApps > 0 || caddyUpdated)
        {
            await db.SaveChangesAsync(ct);
        }

        return new ServerSyncResult(importedServices, importedApps);
    }

    private async Task<bool> SyncCaddyStatusAsync(Server server, CancellationToken ct)
    {
        if (!server.DockerInstalled)
        {
            return false;
        }

        try
        {
            var prefix = DockerCommandService.DockerPrefix(server);
            var caddyCheck = await ssh.RunCommandAsync(
                server,
                $"{prefix}docker inspect -f '{{{{.State.Running}}}}' {AppComposeGenerator.CaddyContainerName} 2>/dev/null || echo false",
                ct);
            var isRunning = string.Equals(caddyCheck.StdOut.Trim(), "true", StringComparison.OrdinalIgnoreCase);
            if (isRunning && !server.CaddyEnabled)
            {
                server.CaddyEnabled = true;
                return true;
            }
        }
        catch
        {
            // Ignore Caddy check errors during sync
        }

        return false;
    }

    private async Task<int> SyncServicesAsync(Server server, CancellationToken ct)
    {
        var listResult = await ssh.RunCommandAsync(
            server,
            "if [ -d /opt/devopstools/services ]; then find /opt/devopstools/services -mindepth 1 -maxdepth 1 -type d -printf '%f\\n'; fi",
            ct);

        if (listResult.ExitCode != 0 || string.IsNullOrWhiteSpace(listResult.StdOut))
        {
            return 0;
        }

        var existingNames = (await db.DeployedServices
            .Where(s => s.ServerId == server.Id)
            .Select(s => s.InstanceName)
            .ToListAsync(ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var prefix = DockerCommandService.DockerPrefix(server);
        var imported = 0;

        foreach (var rawName in listResult.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var instanceName = rawName.Trim();
            if (!InstanceNameValidator.IsValid(instanceName) || existingNames.Contains(instanceName))
            {
                continue;
            }

            try
            {
                var installPath = $"/opt/devopstools/services/{instanceName}";
                var composeContent = await ReadRemoteFileAsync(server, $"{installPath}/docker-compose.yml", ct);
                var inspectJson = await RunDockerInspectAsync(server, prefix, instanceName, ct);

                if (string.IsNullOrWhiteSpace(composeContent) && string.IsNullOrWhiteSpace(inspectJson))
                {
                    continue;
                }

                var serviceType = DetectServiceType(composeContent, inspectJson);
                if (serviceType is null)
                {
                    continue;
                }

                var parameters = ExtractServiceParameters(serviceType, composeContent, inspectJson);
                var serviceId = Guid.NewGuid();
                var generated = ServiceCatalog.Generate(serviceId, serviceType, instanceName, server.Host, parameters);
                var connJson = JsonSerializer.Serialize(generated.ConnectionInfo);

                db.DeployedServices.Add(new DeployedService
                {
                    Id = serviceId,
                    ServerId = server.Id,
                    ServiceType = serviceType,
                    InstanceName = instanceName,
                    InstallPath = installPath,
                    EncryptedConnectionInfo = secretProtector.Protect(connJson),
                    CreatedAt = DateTime.UtcNow
                });

                existingNames.Add(instanceName);
                imported++;
            }
            catch
            {
                // Skip malformed or partial service directories without aborting sync
            }
        }

        return imported;
    }

    private async Task<int> SyncAppsAsync(Server server, CancellationToken ct)
    {
        var listResult = await ssh.RunCommandAsync(
            server,
            "if [ -d /opt/devopstools/apps ]; then find /opt/devopstools/apps -mindepth 1 -maxdepth 1 -type d -printf '%f\\n'; fi",
            ct);

        if (listResult.ExitCode != 0 || string.IsNullOrWhiteSpace(listResult.StdOut))
        {
            return 0;
        }

        var existingNames = (await db.WebApps
            .Where(a => a.ServerId == server.Id)
            .Select(a => a.Name)
            .ToListAsync(ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var prefix = DockerCommandService.DockerPrefix(server);
        var imported = 0;

        foreach (var rawName in listResult.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var appName = rawName.Trim();
            if (!WebAppValidators.IsValidName(appName) || existingNames.Contains(appName))
            {
                continue;
            }

            try
            {
                var appPath = $"/opt/devopstools/apps/{appName}";
                var catalogComposeContent = await ReadRemoteFileAsync(server, $"{appPath}/docker-compose.yml", ct);
                var gitComposeContent = await ReadRemoteFileAsync(server, $"{appPath}/docker-compose.devopstools.yml", ct);
                var envContent = await ReadRemoteFileAsync(server, $"{appPath}/.env", ct);
                var inspectJson = await RunDockerInspectAsync(server, prefix, appName, ct);

                // 1. Check if this is an App Catalog deployment (docker-compose.yml + sindri.source=catalog / sindri.template)
                var template = DetectCatalogTemplate(catalogComposeContent, inspectJson);
                if (template is not null)
                {
                    if (template.Id == DeveloperToolsCatalog.PlaneId)
                        inspectJson = await RunDockerInspectAsync(server, prefix,
                            DeveloperToolsCatalog.PrimaryContainerName(appName, template.Id), ct);

                    var (domain, _, _, isRunning) = ExtractAppRoutingAndStatus(catalogComposeContent, inspectJson);
                    var dockerImage = ExtractDockerImage(catalogComposeContent, inspectJson) ?? template.DockerImage;
                    var extraPorts = ExtractCatalogExtraPorts(template, catalogComposeContent, inspectJson);
                    var mappedPorts = ParsePortMappings(catalogComposeContent, inspectJson);
                    int? effectiveHostPort = null;
                    if (template.ExposeHostWebPort && string.IsNullOrEmpty(domain))
                    {
                        effectiveHostPort = mappedPorts.TryGetValue(template.InternalWebPort, out var webHostPort)
                            ? webHostPort
                            : template.DefaultHostPort;
                    }

                    db.WebApps.Add(new WebApp
                    {
                        Id = Guid.NewGuid(),
                        ServerId = server.Id,
                        Name = appName,
                        SourceType = "Catalog",
                        TemplateId = template.Id,
                        DockerImage = dockerImage,
                        ExtraPortsJson = extraPorts.Count > 0
                            ? AppCatalogRegistry.SerializeExtraPorts(extraPorts)
                            : null,
                        RepoUrl = string.Empty,
                        Branch = "main",
                        EncryptedGitToken = null,
                        DockerfilePath = "Dockerfile",
                        InternalPort = template.InternalWebPort,
                        Domain = domain,
                        HostPort = effectiveHostPort,
                        EncryptedEnvVars = string.IsNullOrEmpty(envContent) ? null : secretProtector.Protect(envContent),
                        LastDeployStatus = isRunning ? "Running" : "Pending",
                        LastDeployedAt = isRunning ? DateTime.UtcNow : null,
                        CreatedAt = DateTime.UtcNow
                    });

                    existingNames.Add(appName);
                    imported++;
                    continue;
                }

                // 2. Otherwise try importing as a Git-deployed WebApp
                var repoRes = await ssh.RunCommandAsync(
                    server,
                    $"git -C '{appPath}' remote get-url origin 2>/dev/null || true",
                    ct);
                var repoUrl = StripUrlCredentials(repoRes.StdOut.Trim());
                if (!WebAppValidators.IsValidRepoUrl(repoUrl))
                {
                    continue;
                }

                var branchRes = await ssh.RunCommandAsync(
                    server,
                    $"git -C '{appPath}' rev-parse --abbrev-ref HEAD 2>/dev/null || echo main",
                    ct);
                var branch = branchRes.StdOut.Trim();
                if (string.IsNullOrWhiteSpace(branch) || branch == "HEAD" || !WebAppValidators.IsValidBranch(branch))
                {
                    branch = "main";
                }

                var dockerfilePath = ExtractYamlScalar(gitComposeContent, "dockerfile") ?? "Dockerfile";
                if (!WebAppValidators.IsValidDockerfilePath(dockerfilePath))
                {
                    dockerfilePath = "Dockerfile";
                }

                var (gitDomain, gitInternalPort, gitHostPort, gitIsRunning) = ExtractAppRoutingAndStatus(gitComposeContent, inspectJson);

                db.WebApps.Add(new WebApp
                {
                    Id = Guid.NewGuid(),
                    ServerId = server.Id,
                    Name = appName,
                    SourceType = "Git",
                    RepoUrl = repoUrl,
                    Branch = branch,
                    EncryptedGitToken = null,
                    DockerfilePath = dockerfilePath,
                    InternalPort = gitInternalPort,
                    Domain = gitDomain,
                    HostPort = string.IsNullOrEmpty(gitDomain) ? gitHostPort : null,
                    EncryptedEnvVars = string.IsNullOrEmpty(envContent) ? null : secretProtector.Protect(envContent),
                    LastDeployStatus = gitIsRunning ? "Running" : "Pending",
                    LastDeployedAt = gitIsRunning ? DateTime.UtcNow : null,
                    CreatedAt = DateTime.UtcNow
                });

                existingNames.Add(appName);
                imported++;
            }
            catch
            {
                // Skip malformed app directories without aborting sync
            }
        }

        return imported;
    }

    private async Task<string?> ReadRemoteFileAsync(Server server, string path, CancellationToken ct)
    {
        var safePath = path.Replace("'", "'\\''");
        var res = await ssh.RunCommandAsync(server, $"if [ -f '{safePath}' ]; then base64 -w 0 '{safePath}'; fi", ct);
        if (res.ExitCode != 0 || string.IsNullOrWhiteSpace(res.StdOut))
        {
            return null;
        }

        try
        {
            var bytes = Convert.FromBase64String(res.StdOut.Trim());
            return Encoding.UTF8.GetString(bytes);
        }
        catch
        {
            return null;
        }
    }

    private async Task<string?> RunDockerInspectAsync(Server server, string dockerPrefix, string containerName, CancellationToken ct)
    {
        var res = await ssh.RunCommandAsync(
            server,
            $"{dockerPrefix}docker inspect '{containerName}' 2>/dev/null || true",
            ct);
        return res.ExitCode == 0 && !string.IsNullOrWhiteSpace(res.StdOut) ? res.StdOut : null;
    }

    private static CatalogAppTemplate? DetectCatalogTemplate(string? composeYaml, string? inspectJson)
    {
        // 1. Check sindri.template label in compose YAML
        var templateId = ExtractYamlScalar(composeYaml, "sindri.template");
        if (!string.IsNullOrWhiteSpace(templateId))
        {
            var matched = AppCatalogRegistry.GetById(templateId);
            if (matched is not null)
            {
                return matched;
            }
        }

        // 2. Check sindri.template label in docker inspect
        if (!string.IsNullOrWhiteSpace(inspectJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(inspectJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
                {
                    var root = doc.RootElement[0];
                    if (root.TryGetProperty("Config", out var cfg))
                    {
                        if (cfg.TryGetProperty("Labels", out var labels)
                            && labels.ValueKind == JsonValueKind.Object
                            && labels.TryGetProperty("sindri.template", out var tplProp)
                            && tplProp.GetString() is string inspectedTpl)
                        {
                            var matched = AppCatalogRegistry.GetById(inspectedTpl);
                            if (matched is not null)
                            {
                                return matched;
                            }
                        }

                        if (cfg.TryGetProperty("Image", out var imgProp) && imgProp.GetString() is string img)
                        {
                            var byImg = InferCatalogTemplateFromImage(img);
                            if (byImg is not null)
                            {
                                return byImg;
                            }
                        }
                    }
                }
            }
            catch
            {
                // ignore JSON parse issues
            }
        }

        // 3. Fallback: check image in docker-compose.yml (only when sindri.source is catalog or compose exists)
        var composeImage = ExtractYamlScalar(composeYaml, "image");
        return !string.IsNullOrWhiteSpace(composeImage)
            ? InferCatalogTemplateFromImage(composeImage)
            : null;
    }

    private static CatalogAppTemplate? InferCatalogTemplateFromImage(string image)
    {
        var lower = image.ToLowerInvariant();
        if (lower.Contains("wg-easy")) return AppCatalogRegistry.GetById(AppCatalogRegistry.WgEasyTemplateId);
        if (lower.Contains("adguard/adguardhome") || lower.Contains("adguardhome")) return AppCatalogRegistry.GetById(AppCatalogRegistry.AdGuardHomeTemplateId);
        if (lower.Contains("nextcloud")) return AppCatalogRegistry.GetById(AppCatalogRegistry.NextcloudTemplateId);
        if (lower.Contains("mattermost")) return AppCatalogRegistry.GetById(AppCatalogRegistry.MattermostTemplateId);
        if (lower.Contains("matrixdotorg/synapse") || lower.Contains("synapse")) return AppCatalogRegistry.GetById(AppCatalogRegistry.MatrixTemplateId);
        if (lower.Contains("louislam/uptime-kuma") || lower.Contains("uptime-kuma")) return AppCatalogRegistry.GetById(AppCatalogRegistry.UptimeKumaTemplateId);
        return null;
    }

    private static string? ExtractDockerImage(string? composeYaml, string? inspectJson)
    {
        if (!string.IsNullOrWhiteSpace(inspectJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(inspectJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Array
                    && doc.RootElement.GetArrayLength() > 0
                    && doc.RootElement[0].TryGetProperty("Config", out var cfg)
                    && cfg.TryGetProperty("Image", out var imgProp)
                    && !string.IsNullOrWhiteSpace(imgProp.GetString()))
                {
                    return imgProp.GetString();
                }
            }
            catch
            {
                // ignore
            }
        }

        return ExtractYamlScalar(composeYaml, "image");
    }

    private static List<AppExtraPortDto> ExtractCatalogExtraPorts(
        CatalogAppTemplate template,
        string? composeYaml,
        string? inspectJson)
    {
        if (template.ExtraPorts.Count == 0)
        {
            return [];
        }

        var mappedPorts = ParsePortMappings(composeYaml, inspectJson);
        var result = new List<AppExtraPortDto>();
        foreach (var extra in template.ExtraPorts)
        {
            var hostPort = mappedPorts.TryGetValue(extra.InternalPort, out var foundHostPort)
                ? foundHostPort
                : extra.DefaultHostPort;
            result.Add(new AppExtraPortDto(hostPort, extra.InternalPort, extra.Protocol));
        }

        return result;
    }

    private static string? DetectServiceType(string? composeYaml, string? inspectJson)
    {
        // 1. Check labels in compose YAML (supports both sindri.service and legacy devopstools.service)
        var labelType = ExtractYamlScalar(composeYaml, "sindri.service")
            ?? ExtractYamlScalar(composeYaml, "devopstools.service");
        if (!string.IsNullOrWhiteSpace(labelType) && ServiceCatalog.GetById(labelType) is not null)
        {
            return labelType.ToLowerInvariant();
        }

        // 2. Check labels & image in docker inspect
        if (!string.IsNullOrWhiteSpace(inspectJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(inspectJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
                {
                    var root = doc.RootElement[0];
                    if (root.TryGetProperty("Config", out var cfg))
                    {
                        if (cfg.TryGetProperty("Labels", out var labels) && labels.ValueKind == JsonValueKind.Object)
                        {
                            if ((labels.TryGetProperty("sindri.service", out var sl) || labels.TryGetProperty("devopstools.service", out sl))
                                && sl.GetString() is string lType
                                && ServiceCatalog.GetById(lType) is not null)
                            {
                                return lType.ToLowerInvariant();
                            }
                        }

                        if (cfg.TryGetProperty("Image", out var imgProp) && imgProp.GetString() is string img)
                        {
                            var byImg = InferServiceTypeFromImage(img);
                            if (byImg is not null) return byImg;
                        }
                    }
                }
            }
            catch
            {
                // ignore JSON parse issues
            }
        }

        // 3. Fallback: image line in docker-compose.yml
        var composeImage = ExtractYamlScalar(composeYaml, "image");
        return composeImage is not null ? InferServiceTypeFromImage(composeImage) : null;
    }

    private static string? InferServiceTypeFromImage(string image)
    {
        var lower = image.ToLowerInvariant();
        if (lower.Contains("postgres")) return "postgres";
        if (lower.Contains("rabbitmq")) return "rabbitmq";
        if (lower.Contains("redis")) return "redis";
        if (lower.Contains("minio")) return "minio";
        if (lower.Contains("datalust/seq") || lower.Contains("/seq")) return "seq";
        if (lower.Contains("mongo")) return "mongodb";
        if (lower.Contains("mysql")) return "mysql";
        if (lower.Contains("mssql/server") || lower.Contains("mssql")) return "mssql";
        return null;
    }

    private static Dictionary<string, string> ExtractServiceParameters(
        string serviceType,
        string? composeYaml,
        string? inspectJson)
    {
        var env = ParseEnvFromInspect(inspectJson);
        MergeYamlEnvironment(composeYaml, env);
        var ports = ParsePortMappings(composeYaml, inspectJson);

        var p = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        switch (serviceType)
        {
            case "postgres":
                if (ports.TryGetValue(5432, out var pgPort)) p["HostPort"] = pgPort.ToString();
                if (env.TryGetValue("POSTGRES_DB", out var dbName)) p["Database"] = dbName;
                if (env.TryGetValue("POSTGRES_USER", out var pgUser)) p["Username"] = pgUser;
                p["Password"] = env.TryGetValue("POSTGRES_PASSWORD", out var pgPass) ? pgPass : "(unknown)";
                break;

            case "rabbitmq":
                if (ports.TryGetValue(5672, out var amqpPort)) p["AmqpPort"] = amqpPort.ToString();
                if (ports.TryGetValue(15672, out var mgmtPort)) p["ManagementPort"] = mgmtPort.ToString();
                if (env.TryGetValue("RABBITMQ_DEFAULT_USER", out var rmqUser)) p["Username"] = rmqUser;
                p["Password"] = env.TryGetValue("RABBITMQ_DEFAULT_PASS", out var rmqPass) ? rmqPass : "(unknown)";
                break;

            case "redis":
                if (ports.TryGetValue(6379, out var redisPort)) p["HostPort"] = redisPort.ToString();
                p["Password"] = ExtractRedisPassword(composeYaml, inspectJson) ?? "(unknown)";
                break;

            case "minio":
                if (ports.TryGetValue(9000, out var apiPort)) p["ApiPort"] = apiPort.ToString();
                if (ports.TryGetValue(9001, out var consolePort)) p["ConsolePort"] = consolePort.ToString();
                if (env.TryGetValue("MINIO_ROOT_USER", out var mUser)) p["RootUser"] = mUser;
                p["RootPassword"] = env.TryGetValue("MINIO_ROOT_PASSWORD", out var mPass) ? mPass : "(unknown)";
                break;

            case "seq":
                if (ports.TryGetValue(80, out var seqPort)) p["HostPort"] = seqPort.ToString();
                break;

            case "mongodb":
                if (ports.TryGetValue(27017, out var mongoPort)) p["HostPort"] = mongoPort.ToString();
                if (env.TryGetValue("MONGO_INITDB_ROOT_USERNAME", out var mongoUser)) p["Username"] = mongoUser;
                p["Password"] = env.TryGetValue("MONGO_INITDB_ROOT_PASSWORD", out var mongoPass) ? mongoPass : "(unknown)";
                break;

            case "mysql":
                if (ports.TryGetValue(3306, out var mysqlPort)) p["HostPort"] = mysqlPort.ToString();
                if (env.TryGetValue("MYSQL_DATABASE", out var mysqlDb)) p["Database"] = mysqlDb;
                p["Password"] = env.TryGetValue("MYSQL_ROOT_PASSWORD", out var mysqlPass) ? mysqlPass : "(unknown)";
                break;

            case "mssql":
                if (ports.TryGetValue(1433, out var mssqlPort)) p["HostPort"] = mssqlPort.ToString();
                p["Database"] = "master";
                p["Password"] = env.TryGetValue("MSSQL_SA_PASSWORD", out var mssqlPass) ? mssqlPass : "(unknown)";
                break;
        }

        return p;
    }

    private static (string? Domain, int InternalPort, int? HostPort, bool IsRunning) ExtractAppRoutingAndStatus(
        string? composeYaml,
        string? inspectJson)
    {
        var domain = ExtractYamlScalar(composeYaml, "caddy");
        var internalPort = 8080;
        int? hostPort = null;
        var isRunning = false;

        var reverseProxy = ExtractYamlScalar(composeYaml, "caddy.reverse_proxy");
        if (!string.IsNullOrWhiteSpace(reverseProxy))
        {
            var m = UpstreamsPortRegex().Match(reverseProxy);
            if (m.Success && int.TryParse(m.Groups[1].Value, out var upPort))
            {
                internalPort = upPort;
            }
        }

        var ports = ParsePortMappings(composeYaml, inspectJson);
        if (ports.Count > 0)
        {
            var first = ports.First();
            internalPort = first.Key;
            hostPort = first.Value;
        }

        if (!string.IsNullOrWhiteSpace(inspectJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(inspectJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
                {
                    var root = doc.RootElement[0];
                    if (root.TryGetProperty("State", out var state)
                        && state.TryGetProperty("Running", out var runningProp))
                    {
                        isRunning = runningProp.GetBoolean();
                    }

                    if (root.TryGetProperty("Config", out var cfg)
                        && cfg.TryGetProperty("Labels", out var labels)
                        && labels.ValueKind == JsonValueKind.Object)
                    {
                        if (string.IsNullOrWhiteSpace(domain)
                            && labels.TryGetProperty("caddy", out var caddyLabel))
                        {
                            domain = caddyLabel.GetString();
                        }

                        if (labels.TryGetProperty("caddy.reverse_proxy", out var rpLabel)
                            && rpLabel.GetString() is string rp)
                        {
                            var m = UpstreamsPortRegex().Match(rp);
                            if (m.Success && int.TryParse(m.Groups[1].Value, out var upPort))
                            {
                                internalPort = upPort;
                            }
                        }
                    }
                }
            }
            catch
            {
                // ignore JSON parse issues
            }
        }

        if (!WebAppValidators.IsValidDomain(domain))
        {
            domain = null;
        }

        return (string.IsNullOrWhiteSpace(domain) ? null : domain.Trim().ToLowerInvariant(), internalPort, hostPort, isRunning);
    }

    private static Dictionary<string, string> ParseEnvFromInspect(string? inspectJson)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(inspectJson)) return result;

        try
        {
            using var doc = JsonDocument.Parse(inspectJson);
            if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
            {
                var root = doc.RootElement[0];
                if (root.TryGetProperty("Config", out var cfg)
                    && cfg.TryGetProperty("Env", out var envArr)
                    && envArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in envArr.EnumerateArray())
                    {
                        var str = item.GetString();
                        if (string.IsNullOrEmpty(str)) continue;
                        var eq = str.IndexOf('=');
                        if (eq > 0)
                        {
                            result[str[..eq]] = str[(eq + 1)..];
                        }
                    }
                }
            }
        }
        catch
        {
            // ignore
        }

        return result;
    }

    private static void MergeYamlEnvironment(string? composeYaml, Dictionary<string, string> target)
    {
        if (string.IsNullOrWhiteSpace(composeYaml)) return;

        foreach (var key in new[]
        {
            "POSTGRES_DB", "POSTGRES_USER", "POSTGRES_PASSWORD",
            "RABBITMQ_DEFAULT_USER", "RABBITMQ_DEFAULT_PASS",
            "MINIO_ROOT_USER", "MINIO_ROOT_PASSWORD",
            "MONGO_INITDB_ROOT_USERNAME", "MONGO_INITDB_ROOT_PASSWORD",
            "MYSQL_ROOT_PASSWORD", "MYSQL_DATABASE",
            "MSSQL_SA_PASSWORD"
        })
        {
            if (target.ContainsKey(key)) continue;
            var val = ExtractYamlScalar(composeYaml, key);
            if (val is not null)
            {
                target[key] = val;
            }
        }
    }

    private static Dictionary<int, int> ParsePortMappings(string? composeYaml, string? inspectJson)
    {
        // Map: containerPort -> hostPort
        var map = new Dictionary<int, int>();

        if (!string.IsNullOrWhiteSpace(composeYaml))
        {
            foreach (Match m in ComposePortRegex().Matches(composeYaml))
            {
                if (int.TryParse(m.Groups[1].Value, out var hostPort)
                    && int.TryParse(m.Groups[2].Value, out var containerPort))
                {
                    map[containerPort] = hostPort;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(inspectJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(inspectJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
                {
                    var root = doc.RootElement[0];
                    if (root.TryGetProperty("HostConfig", out var hc)
                        && hc.TryGetProperty("PortBindings", out var bindings)
                        && bindings.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var prop in bindings.EnumerateObject())
                        {
                            var portStr = prop.Name.Split('/')[0];
                            if (!int.TryParse(portStr, out var containerPort)) continue;
                            if (prop.Value.ValueKind == JsonValueKind.Array && prop.Value.GetArrayLength() > 0)
                            {
                                var first = prop.Value[0];
                                if (first.TryGetProperty("HostPort", out var hpProp)
                                    && int.TryParse(hpProp.GetString(), out var hostPort)
                                    && hostPort > 0)
                                {
                                    map[containerPort] = hostPort;
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
                // ignore
            }
        }

        return map;
    }

    private static string? ExtractRedisPassword(string? composeYaml, string? inspectJson)
    {
        if (!string.IsNullOrWhiteSpace(inspectJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(inspectJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
                {
                    var root = doc.RootElement[0];
                    if (root.TryGetProperty("Config", out var cfg)
                        && cfg.TryGetProperty("Cmd", out var cmdArr)
                        && cmdArr.ValueKind == JsonValueKind.Array)
                    {
                        var args = cmdArr.EnumerateArray().Select(e => e.GetString() ?? string.Empty).ToList();
                        var idx = args.FindIndex(a => a == "--requirepass");
                        if (idx >= 0 && idx + 1 < args.Count)
                        {
                            return args[idx + 1];
                        }
                    }
                }
            }
            catch
            {
                // ignore
            }
        }

        if (!string.IsNullOrWhiteSpace(composeYaml))
        {
            var m = RedisPassRegex().Match(composeYaml);
            if (m.Success)
            {
                return UnquoteYaml(m.Groups[1].Value);
            }
        }

        return null;
    }

    private static string? ExtractYamlScalar(string? yaml, string key)
    {
        if (string.IsNullOrWhiteSpace(yaml)) return null;
        var pattern = $@"^\s*{Regex.Escape(key)}\s*:\s*(.+?)\s*$";
        var m = Regex.Match(yaml, pattern, RegexOptions.Multiline);
        if (!m.Success) return null;
        return UnquoteYaml(m.Groups[1].Value);
    }

    private static string UnquoteYaml(string raw)
    {
        var s = raw.Trim();
        if (s.Length >= 2 && s.StartsWith('\'') && s.EndsWith('\''))
        {
            return s[1..^1].Replace("''", "'");
        }
        if (s.Length >= 2 && s.StartsWith('"') && s.EndsWith('"'))
        {
            return s[1..^1].Replace("\\\"", "\"").Replace("\\\\", "\\");
        }
        return s;
    }

    private static string StripUrlCredentials(string rawUrl)
    {
        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri))
        {
            return rawUrl;
        }

        if (string.IsNullOrEmpty(uri.UserInfo))
        {
            return rawUrl;
        }

        var builder = new UriBuilder(uri)
        {
            UserName = string.Empty,
            Password = string.Empty
        };
        if (builder.Port == 443 && builder.Scheme == Uri.UriSchemeHttps) builder.Port = -1;
        if (builder.Port == 80 && builder.Scheme == Uri.UriSchemeHttp) builder.Port = -1;
        return builder.Uri.AbsoluteUri;
    }

    [GeneratedRegex(@"-\s*[""']?(?:[\d.]+:)?(\d+):(\d+)(?:/\w+)?[""']?", RegexOptions.Compiled)]
    private static partial Regex ComposePortRegex();

    [GeneratedRegex(@"upstreams\s+(\d+)", RegexOptions.Compiled)]
    private static partial Regex UpstreamsPortRegex();

    [GeneratedRegex(@"--requirepass[""']?\s*,\s*([""'][^""']+[""']|\S+)", RegexOptions.Compiled)]
    private static partial Regex RedisPassRegex();
}
