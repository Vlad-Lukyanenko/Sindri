using System.Text;
using System.Text.Json;
using Sindri.Infrastructure.Persistence;

namespace Sindri.Infrastructure.Docker;

public static class AppComposeGenerator
{
    public const string SharedNetworkName = "devopstools-net";
    public const string VpnNetworkName = "sindri-vpn-net";
    public const string VpnNetworkSubnet = "172.28.0.0/24";
    public const string WgEasyVpnStaticIp = "172.28.0.2";
    public const string AdGuardVpnStaticIp = "172.28.0.10";
    public const string CaddyContainerName = "devopstools-caddy";
    public const string CaddyInstallPath = "/opt/devopstools/system/caddy";
    public const string MatrixRtcInstallPath = "/opt/matrix-rtc";
    public const string MatrixLiveKitContainerName = "matrix-livekit";
    public const string MatrixLkJwtContainerName = "matrix-lk-jwt";

    public static string GetAppImageName(string appName) => $"sindri-app-{appName}";

    public static string BuildEnsureNetworkCommand(string dockerPrefix) =>
        $"{dockerPrefix}docker network inspect {SharedNetworkName} >/dev/null 2>&1 || {dockerPrefix}docker network create {SharedNetworkName}";

    public static string BuildEnsureVpnNetworkCommand(string dockerPrefix) =>
        $"{dockerPrefix}docker network inspect {VpnNetworkName} >/dev/null 2>&1 || {dockerPrefix}docker network create --subnet={VpnNetworkSubnet} {VpnNetworkName}";

    public static string BuildConnectCaddyToVpnNetworkCommand(string dockerPrefix) =>
        $"{dockerPrefix}docker network connect {VpnNetworkName} {CaddyContainerName} 2>/dev/null || true";

    public static string GenerateCaddyCompose() =>
        $$"""
        services:
          caddy:
            image: lucaslorentz/caddy-docker-proxy:ci-alpine
            container_name: {{CaddyContainerName}}
            restart: unless-stopped
            ports:
              - "80:80"
              - "443:443"
            volumes:
              - /var/run/docker.sock:/var/run/docker.sock
              - caddy_data:/data
            networks:
              - {{SharedNetworkName}}
            labels:
              sindri.managed: "true"
              sindri.system: "caddy"

        networks:
          {{SharedNetworkName}}:
            external: true

        volumes:
          caddy_data:
        """;

    public static string GenerateAppCompose(WebApp app)
    {
        var sb = new StringBuilder();
        sb.AppendLine("services:");
        sb.AppendLine($"  {app.Name}:");
        sb.AppendLine($"    image: {GetAppImageName(app.Name)}:latest");
        sb.AppendLine("    build:");
        sb.AppendLine("      context: .");
        sb.AppendLine($"      dockerfile: {YamlQuote(app.DockerfilePath)}");
        sb.AppendLine($"    container_name: {app.Name}");
        sb.AppendLine("    restart: unless-stopped");
        sb.AppendLine("    env_file:");
        sb.AppendLine("      - .env");
        sb.AppendLine("    networks:");
        sb.AppendLine($"      - {SharedNetworkName}");

        var domain = app.Domain?.Trim();
        if (string.IsNullOrEmpty(domain) && app.HostPort.HasValue)
        {
            sb.AppendLine("    ports:");
            sb.AppendLine($"      - \"{app.HostPort.Value}:{app.InternalPort}\"");
        }

        sb.AppendLine("    labels:");
        sb.AppendLine("      sindri.managed: \"true\"");
        sb.AppendLine($"      sindri.app: {YamlQuote(app.Name)}");
        if (!string.IsNullOrEmpty(domain))
        {
            sb.AppendLine($"      caddy: {YamlDoubleQuote(domain)}");
            sb.AppendLine($"      caddy.reverse_proxy: \"{{{{upstreams {app.InternalPort}}}}}\"");
        }

        sb.AppendLine();
        sb.AppendLine("networks:");
        sb.AppendLine($"  {SharedNetworkName}:");
        sb.AppendLine("    external: true");

        return sb.ToString();
    }

    public static string GenerateCatalogAppCompose(
        WebApp app,
        CatalogAppTemplate template,
        IReadOnlyList<AppExtraPortDto> extraPorts,
        string? envContent = null)
    {
        if (template.Id == DeveloperToolsCatalog.ForgejoId)
            return DeveloperToolsCatalog.GenerateForgejoCompose(app, extraPorts.Single().HostPort);

        if (template.Id == DeveloperToolsCatalog.PlaneId)
            return DeveloperToolsCatalog.GeneratePlaneCompose(app);

        if (template.Id == OpenClawCatalog.Id)
        {
            return OpenClawCatalog.GenerateCompose(app, template, envContent);
        }

        if (string.Equals(template.Id, AppCatalogRegistry.NextcloudTemplateId, StringComparison.OrdinalIgnoreCase))
        {
            return GenerateNextcloudCompose(app, template, envContent);
        }

        if (string.Equals(template.Id, AppCatalogRegistry.MattermostTemplateId, StringComparison.OrdinalIgnoreCase))
        {
            return GenerateMattermostCompose(app, template, envContent);
        }

        if (string.Equals(template.Id, AppCatalogRegistry.MatrixTemplateId, StringComparison.OrdinalIgnoreCase))
        {
            return GenerateMatrixCompose(app, template, envContent);
        }

        var image = string.IsNullOrWhiteSpace(app.DockerImage) ? template.DockerImage : app.DockerImage;
        var domain = app.Domain?.Trim();
        var useVpnNetwork = !string.IsNullOrWhiteSpace(template.VpnStaticIp);
        var useSharedNetwork = template.AttachSharedNetwork;
        var isWgEasy = string.Equals(template.Id, AppCatalogRegistry.WgEasyTemplateId, StringComparison.OrdinalIgnoreCase);
        var isSharing = AppCatalogRegistry.IsSharingTemplate(template.Id);
        var usePrivateNetwork = isSharing || AppCatalogRegistry.IsCreativeTemplate(template.Id);
        var isZipline = template.Id == AppCatalogRegistry.ZiplineTemplateId;
        var isPicoShare = template.Id == AppCatalogRegistry.PicoShareTemplateId;
        var isShotShare = template.Id == AppCatalogRegistry.ShotShareTemplateId;
        var privateNetwork = $"{app.Name}_net";

        var envEntries = AppCatalogRegistry.ParseEnvVars(envContent);
        if (isWgEasy && !envEntries.Any(e => string.Equals(e.Key, "INSECURE", StringComparison.OrdinalIgnoreCase)))
        {
            envEntries.Add(new KeyValuePair<string, string>("INSECURE", "true"));
        }

        var sb = new StringBuilder();
        sb.AppendLine("services:");
        sb.AppendLine($"  {app.Name}:");
        sb.AppendLine($"    image: {image}");
        sb.AppendLine($"    container_name: {app.Name}");
        sb.AppendLine("    restart: unless-stopped");

        if (isZipline)
        {
            sb.AppendLine("    depends_on:");
            sb.AppendLine($"      {app.Name}-db:");
            sb.AppendLine("        condition: service_healthy");
            sb.AppendLine("    environment:");
            sb.AppendLine("      CORE_SECRET: ${CORE_SECRET:?CORE_SECRET is required}");
            sb.AppendLine("      CORE_RETURN_HTTPS_URLS: \"true\"");
            sb.AppendLine("      CORE_HOSTNAME: 0.0.0.0");
            sb.AppendLine($"      CORE_PORT: \"{app.InternalPort}\"");
            sb.AppendLine($"      DATABASE_URL: postgresql://zipline:${{POSTGRES_PASSWORD:?POSTGRES_PASSWORD is required}}@{app.Name}-db:5432/zipline");
            sb.AppendLine("      DATASOURCE_TYPE: local");
            sb.AppendLine("      DATASOURCE_LOCAL_DIRECTORY: /zipline/uploads");
        }
        else if (isPicoShare)
        {
            sb.AppendLine("    environment:");
            sb.AppendLine($"      PORT: \"{app.InternalPort}\"");
            sb.AppendLine("      PS_SHARED_SECRET: ${PS_SHARED_SECRET:?PS_SHARED_SECRET is required}");
        }
        else if (isShotShare)
        {
            sb.AppendLine("    environment:");
            sb.AppendLine($"      HOST: \":{app.InternalPort}\"");
            sb.AppendLine($"      APP_URL: \"https://{domain}\"");
            sb.AppendLine("      FORCE_HTTPS: \"true\"");
            sb.AppendLine("      FEATURE_UUID_ROUTES: \"true\"");
        }

        if (isSharing)
        {
            foreach (var (key, value) in envEntries)
            {
                if (key is "CORE_SECRET" or "POSTGRES_PASSWORD" or "PS_SHARED_SECRET"
                    || (isZipline && key is "CORE_RETURN_HTTPS_URLS" or "CORE_HOSTNAME" or "CORE_PORT" or "DATABASE_URL" or "DATASOURCE_TYPE" or "DATASOURCE_LOCAL_DIRECTORY")
                    || (isPicoShare && key == "PORT")
                    || (isShotShare && key is "HOST" or "APP_URL" or "FORCE_HTTPS" or "FEATURE_UUID_ROUTES"))
                    continue;

                sb.AppendLine($"      {JsonSerializer.Serialize(key)}: {JsonSerializer.Serialize(value.Replace("$", "$$"))}");
            }
        }
        else if (envEntries.Count > 0)
        {
            sb.AppendLine("    environment:");
            foreach (var (key, rawValue) in envEntries)
            {
                var value = string.Equals(key, "PASSWORD_HASH", StringComparison.OrdinalIgnoreCase)
                    ? (AppCatalogRegistry.NormalizeBcryptHash(rawValue) ?? rawValue)
                    : rawValue;

                // Escape $ as $$ for Docker Compose YAML interpolation; no literal quotes in list syntax
                var composeValue = value.Replace("$", "$$", StringComparison.Ordinal);
                sb.AppendLine($"      - {key}={composeValue}");
            }
        }

        if (template.Capabilities.Count > 0)
        {
            sb.AppendLine("    cap_add:");
            foreach (var cap in template.Capabilities)
            {
                sb.AppendLine($"      - {cap}");
            }
        }

        if (template.Sysctls.Count > 0)
        {
            sb.AppendLine("    sysctls:");
            foreach (var sysctl in template.Sysctls)
            {
                sb.AppendLine($"      - {sysctl}");
            }
        }

        if (template.Volumes.Count > 0)
        {
            sb.AppendLine("    volumes:");
            foreach (var vol in template.Volumes)
            {
                var hostRel = string.IsNullOrWhiteSpace(vol.HostSubPath)
                    ? "."
                    : $"./{vol.HostSubPath.Trim('/')}";
                sb.AppendLine($"      - {hostRel}:{vol.ContainerPath}");
            }
            if (isShotShare)
            {
                sb.AppendLine("      - ./data/database.sqlite:/app/database/database.sqlite");
                sb.AppendLine("      - ./data/.env:/app/.env");
            }
        }

        var portMappings = new List<string>();
        foreach (var extraPort in extraPorts)
        {
            var proto = string.Equals(extraPort.Protocol, "udp", StringComparison.OrdinalIgnoreCase)
                ? "udp"
                : "tcp";
            portMappings.Add($"{extraPort.HostPort}:{extraPort.InternalPort}/{proto}");
        }

        if (template.ExposeHostWebPort && string.IsNullOrEmpty(domain) && app.HostPort.HasValue)
        {
            portMappings.Add($"{app.HostPort.Value}:{app.InternalPort}");
        }

        if (portMappings.Count > 0)
        {
            sb.AppendLine("    ports:");
            foreach (var mapping in portMappings)
            {
                sb.AppendLine($"      - \"{mapping}\"");
            }
        }

        sb.AppendLine("    networks:");
        if (usePrivateNetwork)
        {
            sb.AppendLine($"      {privateNetwork}: {{}}");
        }
        if (useSharedNetwork)
        {
            sb.AppendLine($"      {SharedNetworkName}: {{}}");
        }
        if (useVpnNetwork)
        {
            sb.AppendLine($"      {VpnNetworkName}:");
            sb.AppendLine($"        ipv4_address: {template.VpnStaticIp}");
        }

        sb.AppendLine("    labels:");
        sb.AppendLine("      sindri.managed: \"true\"");
        sb.AppendLine($"      sindri.app: {YamlQuote(app.Name)}");
        sb.AppendLine("      sindri.source: \"catalog\"");
        sb.AppendLine($"      sindri.template: {YamlQuote(template.Id)}");

        if (!string.IsNullOrEmpty(domain))
        {
            sb.AppendLine($"      caddy: {YamlDoubleQuote(domain)}");
            if (usePrivateNetwork)
            {
                sb.AppendLine($"      caddy_ingress_network: {SharedNetworkName}");
            }
            if (!useSharedNetwork && useVpnNetwork)
            {
                sb.AppendLine($"      caddy.reverse_proxy: {YamlDoubleQuote($"{template.VpnStaticIp}:{app.InternalPort}")}");
            }
            else
            {
                sb.AppendLine($"      caddy.reverse_proxy: \"{{{{upstreams {app.InternalPort}}}}}\"");
            }
        }

        if (isZipline)
        {
            sb.AppendLine($$"""
                  {{app.Name}}-db:
                    image: {{AppCatalogRegistry.ZiplinePostgresImage}}
                    restart: unless-stopped
                    environment:
                      POSTGRES_USER: zipline
                      POSTGRES_PASSWORD: ${POSTGRES_PASSWORD:?POSTGRES_PASSWORD is required}
                      POSTGRES_DB: zipline
                    volumes:
                      - ./data/postgres:/var/lib/postgresql/data
                    healthcheck:
                      test: ["CMD", "pg_isready", "-U", "zipline"]
                      interval: 5s
                      timeout: 5s
                      retries: 12
                    networks:
                      - {{privateNetwork}}
                """);
        }

        sb.AppendLine();
        sb.AppendLine("networks:");
        if (usePrivateNetwork)
        {
            sb.AppendLine($"  {privateNetwork}:");
            sb.AppendLine($"    name: {privateNetwork}");
            sb.AppendLine("    driver: bridge");
            sb.AppendLine("    internal: true");
        }
        if (useSharedNetwork)
        {
            sb.AppendLine($"  {SharedNetworkName}:");
            sb.AppendLine("    external: true");
        }
        if (useVpnNetwork)
        {
            sb.AppendLine($"  {VpnNetworkName}:");
            sb.AppendLine("    external: true");
        }

        return sb.ToString();
    }

    private static string GenerateNextcloudCompose(
        WebApp app,
        CatalogAppTemplate template,
        string? envContent)
    {
        var image = string.IsNullOrWhiteSpace(app.DockerImage) ? template.DockerImage : app.DockerImage;
        var domain = app.Domain?.Trim();
        var hasDomain = !string.IsNullOrEmpty(domain);
        var envMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in AppCatalogRegistry.ParseEnvVars(envContent))
        {
            envMap[k] = v;
        }

        string GetOrDefault(string key, string fallback) =>
            envMap.TryGetValue(key, out var val) && !string.IsNullOrEmpty(val) ? val : fallback;

        static string EscapeComposeEnv(string value) =>
            value.Replace("$", "$$", StringComparison.Ordinal);

        var mysqlRootPassword = GetOrDefault("MYSQL_ROOT_PASSWORD", string.Empty);
        var mysqlDatabase = GetOrDefault("MYSQL_DATABASE", "nextcloud");
        var mysqlUser = GetOrDefault("MYSQL_USER", "nextcloud");
        var mysqlPassword = GetOrDefault("MYSQL_PASSWORD", string.Empty);
        var adminUser = GetOrDefault("NEXTCLOUD_ADMIN_USER", "admin");
        var adminPassword = GetOrDefault("NEXTCLOUD_ADMIN_PASSWORD", string.Empty);
        var trustedDomains = GetOrDefault("NEXTCLOUD_TRUSTED_DOMAINS", hasDomain ? domain! : "localhost");
        var trustedProxies = GetOrDefault("TRUSTED_PROXIES", "172.16.0.0/12 10.0.0.0/8 192.168.0.0/16");
        var phpMemoryLimit = GetOrDefault("PHP_MEMORY_LIMIT", "1024M");
        var phpUploadLimit = GetOrDefault("PHP_UPLOAD_LIMIT", "16G");

        var internalNet = AppCatalogRegistry.NextcloudInternalNetworkName;

        var sb = new StringBuilder();
        sb.AppendLine("services:");

        // 1. MariaDB database
        sb.AppendLine("  db:");
        sb.AppendLine($"    image: {AppCatalogRegistry.NextcloudDbImage}");
        sb.AppendLine($"    container_name: {app.Name}-db");
        sb.AppendLine("    restart: unless-stopped");
        sb.AppendLine("    command: --transaction-isolation=READ-COMMITTED --log-bin=binlog --binlog-format=ROW");
        sb.AppendLine("    volumes:");
        sb.AppendLine("      - ./db:/var/lib/mysql");
        sb.AppendLine("    environment:");
        sb.AppendLine($"      - MYSQL_ROOT_PASSWORD={EscapeComposeEnv(mysqlRootPassword)}");
        sb.AppendLine($"      - MYSQL_DATABASE={EscapeComposeEnv(mysqlDatabase)}");
        sb.AppendLine($"      - MYSQL_USER={EscapeComposeEnv(mysqlUser)}");
        sb.AppendLine($"      - MYSQL_PASSWORD={EscapeComposeEnv(mysqlPassword)}");
        sb.AppendLine("    networks:");
        sb.AppendLine($"      - {internalNet}");
        sb.AppendLine("    labels:");
        sb.AppendLine("      sindri.managed: \"true\"");
        sb.AppendLine($"      sindri.app: {YamlQuote(app.Name)}");
        sb.AppendLine("      sindri.source: \"catalog\"");
        sb.AppendLine($"      sindri.template: {YamlQuote(template.Id)}");
        sb.AppendLine("      sindri.role: \"db\"");
        sb.AppendLine();

        // 2. Redis cache & file locking
        sb.AppendLine("  redis:");
        sb.AppendLine($"    image: {AppCatalogRegistry.NextcloudRedisImage}");
        sb.AppendLine($"    container_name: {app.Name}-redis");
        sb.AppendLine("    restart: unless-stopped");
        sb.AppendLine("    command: redis-server --appendonly yes");
        sb.AppendLine("    volumes:");
        sb.AppendLine("      - ./redis:/data");
        sb.AppendLine("    networks:");
        sb.AppendLine($"      - {internalNet}");
        sb.AppendLine("    labels:");
        sb.AppendLine("      sindri.managed: \"true\"");
        sb.AppendLine($"      sindri.app: {YamlQuote(app.Name)}");
        sb.AppendLine("      sindri.source: \"catalog\"");
        sb.AppendLine($"      sindri.template: {YamlQuote(template.Id)}");
        sb.AppendLine("      sindri.role: \"redis\"");
        sb.AppendLine();

        // 3. Nextcloud Apache web app
        sb.AppendLine("  app:");
        sb.AppendLine($"    image: {image}");
        sb.AppendLine($"    container_name: {app.Name}");
        sb.AppendLine("    restart: unless-stopped");
        sb.AppendLine("    depends_on:");
        sb.AppendLine("      - db");
        sb.AppendLine("      - redis");
        sb.AppendLine("    volumes:");
        sb.AppendLine("      - ./html:/var/www/html");
        sb.AppendLine("    environment:");
        sb.AppendLine("      - MYSQL_HOST=db");
        sb.AppendLine($"      - MYSQL_DATABASE={EscapeComposeEnv(mysqlDatabase)}");
        sb.AppendLine($"      - MYSQL_USER={EscapeComposeEnv(mysqlUser)}");
        sb.AppendLine($"      - MYSQL_PASSWORD={EscapeComposeEnv(mysqlPassword)}");
        sb.AppendLine("      - REDIS_HOST=redis");
        sb.AppendLine($"      - NEXTCLOUD_ADMIN_USER={EscapeComposeEnv(adminUser)}");
        sb.AppendLine($"      - NEXTCLOUD_ADMIN_PASSWORD={EscapeComposeEnv(adminPassword)}");
        sb.AppendLine($"      - NEXTCLOUD_TRUSTED_DOMAINS={EscapeComposeEnv(trustedDomains)}");
        if (hasDomain)
        {
            var overwriteProtocol = GetOrDefault("OVERWRITEPROTOCOL", "https");
            var overwriteCliUrl = GetOrDefault("OVERWRITECLIURL", $"https://{domain}");
            sb.AppendLine($"      - OVERWRITEPROTOCOL={EscapeComposeEnv(overwriteProtocol)}");
            sb.AppendLine($"      - OVERWRITECLIURL={EscapeComposeEnv(overwriteCliUrl)}");
        }
        sb.AppendLine($"      - TRUSTED_PROXIES={EscapeComposeEnv(trustedProxies)}");
        sb.AppendLine($"      - PHP_MEMORY_LIMIT={EscapeComposeEnv(phpMemoryLimit)}");
        sb.AppendLine($"      - PHP_UPLOAD_LIMIT={EscapeComposeEnv(phpUploadLimit)}");

        // Preserve any extra user-supplied env vars from Settings / .env
        var handledKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "MYSQL_HOST", "MYSQL_ROOT_PASSWORD", "MYSQL_DATABASE", "MYSQL_USER", "MYSQL_PASSWORD",
            "REDIS_HOST", "NEXTCLOUD_ADMIN_USER", "NEXTCLOUD_ADMIN_PASSWORD",
            "NEXTCLOUD_TRUSTED_DOMAINS", "OVERWRITEPROTOCOL", "OVERWRITECLIURL",
            "TRUSTED_PROXIES", "PHP_MEMORY_LIMIT", "PHP_UPLOAD_LIMIT"
        };
        foreach (var (key, value) in envMap)
        {
            if (!handledKeys.Contains(key))
            {
                sb.AppendLine($"      - {key}={EscapeComposeEnv(value)}");
            }
        }

        if (!hasDomain && app.HostPort.HasValue)
        {
            sb.AppendLine("    ports:");
            sb.AppendLine($"      - \"{app.HostPort.Value}:{app.InternalPort}\"");
        }

        sb.AppendLine("    networks:");
        sb.AppendLine($"      - {internalNet}");
        if (hasDomain)
        {
            sb.AppendLine($"      - {SharedNetworkName}");
        }

        sb.AppendLine("    labels:");
        sb.AppendLine("      sindri.managed: \"true\"");
        sb.AppendLine($"      sindri.app: {YamlQuote(app.Name)}");
        sb.AppendLine("      sindri.source: \"catalog\"");
        sb.AppendLine($"      sindri.template: {YamlQuote(template.Id)}");
        sb.AppendLine("      sindri.role: \"app\"");
        if (hasDomain)
        {
            sb.AppendLine($"      caddy: {YamlDoubleQuote(domain!)}");
            sb.AppendLine($"      caddy.reverse_proxy: \"{{{{upstreams {app.InternalPort}}}}}\"");
            sb.AppendLine("      caddy.0_redir: \"/.well-known/carddav /remote.php/dav 301\"");
            sb.AppendLine("      caddy.1_redir: \"/.well-known/caldav /remote.php/dav 301\"");
        }
        sb.AppendLine();

        // 4. Nextcloud background cron worker
        sb.AppendLine("  cron:");
        sb.AppendLine($"    image: {image}");
        sb.AppendLine($"    container_name: {app.Name}-cron");
        sb.AppendLine("    restart: unless-stopped");
        sb.AppendLine("    entrypoint: /cron.sh");
        sb.AppendLine("    depends_on:");
        sb.AppendLine("      - db");
        sb.AppendLine("      - redis");
        sb.AppendLine("    volumes:");
        sb.AppendLine("      - ./html:/var/www/html");
        sb.AppendLine("    networks:");
        sb.AppendLine($"      - {internalNet}");
        sb.AppendLine("    labels:");
        sb.AppendLine("      sindri.managed: \"true\"");
        sb.AppendLine($"      sindri.app: {YamlQuote(app.Name)}");
        sb.AppendLine("      sindri.source: \"catalog\"");
        sb.AppendLine($"      sindri.template: {YamlQuote(template.Id)}");
        sb.AppendLine("      sindri.role: \"cron\"");
        sb.AppendLine();

        sb.AppendLine("networks:");
        sb.AppendLine($"  {internalNet}:");
        sb.AppendLine("    driver: bridge");
        if (hasDomain)
        {
            sb.AppendLine($"  {SharedNetworkName}:");
            sb.AppendLine("    external: true");
        }

        return sb.ToString();
    }

    private static string GenerateMattermostCompose(
        WebApp app,
        CatalogAppTemplate template,
        string? envContent)
    {
        var image = string.IsNullOrWhiteSpace(app.DockerImage) ? template.DockerImage : app.DockerImage;
        var domain = app.Domain?.Trim();
        var hasDomain = !string.IsNullOrEmpty(domain);
        var envMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in AppCatalogRegistry.ParseEnvVars(envContent))
        {
            envMap[k] = v;
        }

        string GetOrDefault(string key, string fallback) =>
            envMap.TryGetValue(key, out var val) && !string.IsNullOrEmpty(val) ? val : fallback;

        static string EscapeComposeEnv(string value) =>
            value.Replace("$", "$$", StringComparison.Ordinal);

        var postgresUser = GetOrDefault("POSTGRES_USER", "mmuser");
        var postgresDb = GetOrDefault("POSTGRES_DB", "mattermost");
        var tz = GetOrDefault("TZ", "UTC");
        var siteUrl = GetOrDefault(
            "MM_SERVICESETTINGS_SITEURL",
            hasDomain ? $"https://{domain}" : $"http://localhost:{app.HostPort ?? app.InternalPort}");
        var siteName = GetOrDefault("MM_TEAMSETTINGS_SITENAME", AppCatalogRegistry.MattermostDefaultSiteName);
        var enableOpenServer = GetOrDefault("MM_TEAMSETTINGS_ENABLEOPENSERVER", "false");
        var enableUserCreation = GetOrDefault("MM_TEAMSETTINGS_ENABLEUSERCREATION", "true");
        var sendEmailNotifications = GetOrDefault("MM_EMAILSETTINGS_SENDEMAILNOTIFICATIONS", "false");
        var enableLocalMode = GetOrDefault("MM_SERVICESETTINGS_ENABLELOCALMODE", "true");

        var internalNet = AppCatalogRegistry.MattermostInternalNetworkName;

        var sb = new StringBuilder();
        sb.AppendLine("services:");

        // 1. PostgreSQL database
        sb.AppendLine("  postgres:");
        sb.AppendLine($"    image: {AppCatalogRegistry.MattermostPostgresImage}");
        sb.AppendLine($"    container_name: {app.Name}-postgres");
        sb.AppendLine("    restart: unless-stopped");
        sb.AppendLine("    volumes:");
        sb.AppendLine("      - ./postgres:/var/lib/postgresql/data");
        sb.AppendLine("    environment:");
        sb.AppendLine($"      - POSTGRES_USER={EscapeComposeEnv(postgresUser)}");
        sb.AppendLine("      - POSTGRES_PASSWORD=${POSTGRES_PASSWORD}");
        sb.AppendLine($"      - POSTGRES_DB={EscapeComposeEnv(postgresDb)}");
        sb.AppendLine("    healthcheck:");
        sb.AppendLine($"      test: [\"CMD-SHELL\", \"pg_isready -U {postgresUser} -d {postgresDb}\"]");
        sb.AppendLine("      interval: 10s");
        sb.AppendLine("      timeout: 5s");
        sb.AppendLine("      retries: 5");
        sb.AppendLine("    networks:");
        sb.AppendLine($"      - {internalNet}");
        sb.AppendLine("    labels:");
        sb.AppendLine("      sindri.managed: \"true\"");
        sb.AppendLine($"      sindri.app: {YamlQuote(app.Name)}");
        sb.AppendLine("      sindri.source: \"catalog\"");
        sb.AppendLine($"      sindri.template: {YamlQuote(template.Id)}");
        sb.AppendLine("      sindri.role: \"postgres\"");
        sb.AppendLine();

        // 2. Mattermost Team Edition
        sb.AppendLine("  mattermost:");
        sb.AppendLine($"    image: {image}");
        sb.AppendLine($"    container_name: {app.Name}");
        sb.AppendLine("    restart: unless-stopped");
        sb.AppendLine("    depends_on:");
        sb.AppendLine("      postgres:");
        sb.AppendLine("        condition: service_healthy");
        sb.AppendLine("    volumes:");
        sb.AppendLine("      - ./mattermost/config:/mattermost/config");
        sb.AppendLine("      - ./mattermost/data:/mattermost/data");
        sb.AppendLine("      - ./mattermost/logs:/mattermost/logs");
        sb.AppendLine("      - ./mattermost/plugins:/mattermost/plugins");
        sb.AppendLine("      - ./mattermost/client/plugins:/mattermost/client/plugins");
        sb.AppendLine("      - ./mattermost/bleve-indexes:/mattermost/bleve-indexes");
        sb.AppendLine("    environment:");
        sb.AppendLine($"      - TZ={EscapeComposeEnv(tz)}");
        sb.AppendLine("      - MM_SQLSETTINGS_DRIVERNAME=postgres");
        sb.AppendLine($"      - MM_SQLSETTINGS_DATASOURCE=postgres://{EscapeComposeEnv(postgresUser)}:${{POSTGRES_PASSWORD}}@postgres:5432/{EscapeComposeEnv(postgresDb)}?sslmode=disable&connect_timeout=10");
        sb.AppendLine("      - MM_BLEVESETTINGS_INDEXDIR=/mattermost/bleve-indexes");
        sb.AppendLine($"      - MM_SERVICESETTINGS_SITEURL={EscapeComposeEnv(siteUrl)}");
        sb.AppendLine($"      - {YamlDoubleQuote($"MM_TEAMSETTINGS_SITENAME={EscapeComposeEnv(siteName)}")}");
        sb.AppendLine($"      - MM_TEAMSETTINGS_ENABLEOPENSERVER={EscapeComposeEnv(enableOpenServer)}");
        sb.AppendLine($"      - MM_TEAMSETTINGS_ENABLEUSERCREATION={EscapeComposeEnv(enableUserCreation)}");
        sb.AppendLine($"      - MM_EMAILSETTINGS_SENDEMAILNOTIFICATIONS={EscapeComposeEnv(sendEmailNotifications)}");
        sb.AppendLine($"      - MM_SERVICESETTINGS_ENABLELOCALMODE={EscapeComposeEnv(enableLocalMode)}");

        // Preserve any extra user-supplied env vars from Settings / .env
        var handledKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "POSTGRES_USER", "POSTGRES_PASSWORD", "POSTGRES_DB",
            "TZ", "MM_SQLSETTINGS_DRIVERNAME", "MM_SQLSETTINGS_DATASOURCE",
            "MM_BLEVESETTINGS_INDEXDIR", "MM_SERVICESETTINGS_SITEURL",
            "MM_TEAMSETTINGS_SITENAME", "MM_TEAMSETTINGS_ENABLEOPENSERVER",
            "MM_TEAMSETTINGS_ENABLEUSERCREATION", "MM_EMAILSETTINGS_SENDEMAILNOTIFICATIONS",
            "MM_SERVICESETTINGS_ENABLELOCALMODE"
        };
        foreach (var (key, value) in envMap)
        {
            if (!handledKeys.Contains(key))
            {
                sb.AppendLine($"      - {key}={EscapeComposeEnv(value)}");
            }
        }

        if (!hasDomain && app.HostPort.HasValue)
        {
            sb.AppendLine("    ports:");
            sb.AppendLine($"      - \"{app.HostPort.Value}:{app.InternalPort}\"");
        }

        sb.AppendLine("    networks:");
        sb.AppendLine($"      - {internalNet}");
        if (hasDomain)
        {
            sb.AppendLine($"      - {SharedNetworkName}");
        }

        sb.AppendLine("    labels:");
        sb.AppendLine("      sindri.managed: \"true\"");
        sb.AppendLine($"      sindri.app: {YamlQuote(app.Name)}");
        sb.AppendLine("      sindri.source: \"catalog\"");
        sb.AppendLine($"      sindri.template: {YamlQuote(template.Id)}");
        sb.AppendLine("      sindri.role: \"mattermost\"");
        if (hasDomain)
        {
            sb.AppendLine($"      caddy: {YamlDoubleQuote(domain!)}");
            sb.AppendLine($"      caddy.reverse_proxy: \"{{{{upstreams {app.InternalPort}}}}}\"");
        }
        sb.AppendLine();

        sb.AppendLine("networks:");
        sb.AppendLine($"  {internalNet}:");
        sb.AppendLine("    driver: bridge");
        if (hasDomain)
        {
            sb.AppendLine($"  {SharedNetworkName}:");
            sb.AppendLine("    external: true");
        }

        return sb.ToString();
    }

    private static string GenerateMatrixCompose(
        WebApp app,
        CatalogAppTemplate template,
        string? envContent)
    {
        var image = string.IsNullOrWhiteSpace(app.DockerImage) ? template.DockerImage : app.DockerImage;
        var domain = app.Domain?.Trim();
        var hasDomain = !string.IsNullOrEmpty(domain);
        var envMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in AppCatalogRegistry.ParseEnvVars(envContent))
        {
            envMap[k] = v;
        }

        static string EscapeComposeEnv(string value) =>
            value.Replace("$", "$$", StringComparison.Ordinal);

        var handledKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "MATRIX_ADMIN_USER", "MATRIX_ADMIN_PASSWORD", "SYNAPSE_SERVER_NAME", "SYNAPSE_REPORT_STATS"
        };
        var extraEnvVars = envMap
            .Where(kv => !handledKeys.Contains(kv.Key))
            .ToList();

        var sb = new StringBuilder();
        sb.AppendLine("services:");
        sb.AppendLine("  synapse:");
        sb.AppendLine($"    image: {image}");
        sb.AppendLine($"    container_name: {app.Name}");
        sb.AppendLine("    restart: unless-stopped");
        sb.AppendLine("    volumes:");
        sb.AppendLine("      - ./data:/data");

        if (extraEnvVars.Count > 0)
        {
            sb.AppendLine("    environment:");
            foreach (var (key, value) in extraEnvVars)
            {
                sb.AppendLine($"      - {key}={EscapeComposeEnv(value)}");
            }
        }

        sb.AppendLine("    healthcheck:");
        sb.AppendLine("      test: [\"CMD-SHELL\", \"curl -fSs http://localhost:8008/health || exit 1\"]");
        sb.AppendLine("      interval: 15s");
        sb.AppendLine("      timeout: 5s");
        sb.AppendLine("      retries: 10");
        sb.AppendLine("      start_period: 30s");
        sb.AppendLine("    networks:");
        sb.AppendLine($"      - {SharedNetworkName}");
        sb.AppendLine("    labels:");
        sb.AppendLine("      sindri.managed: \"true\"");
        sb.AppendLine($"      sindri.app: {YamlQuote(app.Name)}");
        sb.AppendLine("      sindri.source: \"catalog\"");
        sb.AppendLine($"      sindri.template: {YamlQuote(template.Id)}");
        sb.AppendLine("      sindri.role: \"synapse\"");

        if (hasDomain)
        {
            var clientWellKnown =
                $"{{\"m.homeserver\":{{\"base_url\":\"https://{domain}\"}},\"org.matrix.msc3575.proxy\":{{\"url\":\"https://{domain}\"}}}}";
            var serverWellKnown =
                $"{{\"m.server\":\"{domain}:443\"}}";

            sb.AppendLine($"      caddy: {YamlDoubleQuote(domain!)}");
            sb.AppendLine("      caddy.0_handle: \"/.well-known/matrix/client\"");
            sb.AppendLine("      caddy.0_handle.0_header: \"Content-Type application/json\"");
            sb.AppendLine("      caddy.0_handle.1_header: \"Access-Control-Allow-Origin *\"");
            sb.AppendLine($"      caddy.0_handle.respond: {YamlQuote($"`{clientWellKnown}` 200")}");
            sb.AppendLine("      caddy.1_handle: \"/.well-known/matrix/server\"");
            sb.AppendLine("      caddy.1_handle.header: \"Content-Type application/json\"");
            sb.AppendLine($"      caddy.1_handle.respond: {YamlQuote($"`{serverWellKnown}` 200")}");
            sb.AppendLine($"      caddy.2_handle.reverse_proxy: \"{{{{upstreams {app.InternalPort}}}}}\"");
        }

        sb.AppendLine();
        sb.AppendLine("networks:");
        sb.AppendLine($"  {SharedNetworkName}:");
        sb.AppendLine("    external: true");

        return sb.ToString();
    }

    public static string GenerateMatrixLiveKitConfig(string liveKitKey, string liveKitSecret)
    {
        var sb = new StringBuilder();
        sb.AppendLine("port: 7880");
        sb.AppendLine("rtc:");
        sb.AppendLine("  tcp_port: 7881");
        sb.AppendLine("  port_range_start: 50100");
        sb.AppendLine("  port_range_end: 50200");
        sb.AppendLine("  use_external_ip: true");
        sb.AppendLine("keys:");
        sb.AppendLine($"  {liveKitKey}: {liveKitSecret}");
        return sb.ToString();
    }

    public static string GenerateMatrixRtcCompose(
        string matrixDomain,
        string dockerNetwork,
        string liveKitKey,
        string liveKitSecret,
        bool includeCaddyDockerProxyLabels = false)
    {
        static string EscapeComposeEnv(string value) =>
            value.Replace("$", "$$", StringComparison.Ordinal);

        var sb = new StringBuilder();
        sb.AppendLine("services:");
        sb.AppendLine("  livekit:");
        sb.AppendLine("    image: livekit/livekit-server:latest");
        sb.AppendLine($"    container_name: {MatrixLiveKitContainerName}");
        sb.AppendLine("    restart: unless-stopped");
        sb.AppendLine("    command: --config /etc/livekit.yaml");
        sb.AppendLine("    volumes:");
        sb.AppendLine("      - ./livekit.yaml:/etc/livekit.yaml:ro");
        sb.AppendLine("    ports:");
        sb.AppendLine("      - \"7881:7881/tcp\"");
        sb.AppendLine("      - \"50100-50200:50100-50200/udp\"");
        sb.AppendLine("    networks:");
        sb.AppendLine($"      - {dockerNetwork}");
        if (includeCaddyDockerProxyLabels)
        {
            sb.AppendLine("    labels:");
            sb.AppendLine("      sindri.managed: \"true\"");
            sb.AppendLine("      sindri.role: \"matrix-livekit\"");
            sb.AppendLine($"      caddy: {YamlDoubleQuote(matrixDomain)}");
            sb.AppendLine("      caddy.1_handle_path: \"/livekit/sfu/*\"");
            sb.AppendLine("      caddy.1_handle_path.reverse_proxy: \"{{upstreams 7880}}\"");
        }

        sb.AppendLine();
        sb.AppendLine("  lk-jwt:");
        sb.AppendLine("    image: ghcr.io/element-hq/lk-jwt-service:latest");
        sb.AppendLine($"    container_name: {MatrixLkJwtContainerName}");
        sb.AppendLine("    restart: unless-stopped");
        sb.AppendLine("    environment:");
        sb.AppendLine("      - LK_JWT_PORT=8080");
        sb.AppendLine($"      - LIVEKIT_URL=wss://{EscapeComposeEnv(matrixDomain)}/livekit/sfu");
        sb.AppendLine($"      - LIVEKIT_KEY={EscapeComposeEnv(liveKitKey)}");
        sb.AppendLine($"      - LIVEKIT_SECRET={EscapeComposeEnv(liveKitSecret)}");
        sb.AppendLine($"      - LIVEKIT_FULL_ACCESS_HOMESERVERS={EscapeComposeEnv(matrixDomain)}");
        sb.AppendLine("    networks:");
        sb.AppendLine($"      - {dockerNetwork}");
        if (includeCaddyDockerProxyLabels)
        {
            sb.AppendLine("    labels:");
            sb.AppendLine("      sindri.managed: \"true\"");
            sb.AppendLine("      sindri.role: \"matrix-lk-jwt\"");
            sb.AppendLine($"      caddy: {YamlDoubleQuote(matrixDomain)}");
            sb.AppendLine("      caddy.0_handle_path: \"/livekit/jwt/*\"");
            sb.AppendLine("      caddy.0_handle_path.reverse_proxy: \"{{upstreams 8080}}\"");
        }

        sb.AppendLine();
        sb.AppendLine("networks:");
        sb.AppendLine($"  {dockerNetwork}:");
        sb.AppendLine("    external: true");

        return sb.ToString();
    }

    private static string YamlQuote(string value) =>
        $"'{value.Replace("'", "''")}'";

    private static string YamlDoubleQuote(string value) =>
        $"\"{value.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";
}
