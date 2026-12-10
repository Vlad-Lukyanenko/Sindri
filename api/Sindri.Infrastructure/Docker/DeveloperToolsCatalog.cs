using System.Security.Cryptography;
using Sindri.Infrastructure.Persistence;

namespace Sindri.Infrastructure.Docker;

internal static class DeveloperToolsCatalog
{
    internal const string ForgejoId = "forgejo";
    internal const string PlaneId = "plane";
    internal const string PlaneMigratorService = "migrator";
    private const string PlaneImages = "artifacts.plane.so/makeplane/plane-";
    internal const string ForgejoAdminUsername = "FORGEJO_ADMIN_USERNAME";
    internal const string ForgejoAdminPassword = "FORGEJO_ADMIN_PASSWORD";

    internal static readonly CatalogAppTemplate Forgejo = new(
        Id: ForgejoId,
        Name: "Forgejo",
        WebsiteUrl: "https://forgejo.org/",
        MinCpuCores: 1,
        MinRamMb: 512,
        MinDiskGb: 5,
        ContainerCount: 2,
        Category: "Developer Tools",
        Description: "Fast, lightweight self-hosted Git service with Pull Requests, Actions CI, and a built-in Docker Container Registry.",
        Icon: "git-branch",
        DockerImage: "codeberg.org/forgejo/forgejo:15",
        DefaultAppName: ForgejoId,
        InternalWebPort: 3000,
        DefaultHostPort: null,
        ExtraPorts: [new("ssh_port", "Git SSH Port", 22, 2222, "tcp")],
        Capabilities: [],
        Sysctls: [],
        Volumes: [new("data/postgres", "/var/lib/postgresql/data"), new("data/forgejo", "/data")],
        ConfigFields:
        [
            new("ssh_port", "", "Git SSH Port", "number", "2222", HelpText: "Public TCP port for Git over SSH."),
            new("admin_username", ForgejoAdminUsername, "Admin Username", "text", "forgejo-admin",
                HelpText: "Forgejo reserves the username admin."),
            new("admin_email", "", "Admin Email", "email", "", Placeholder: "admin@example.com")
        ],
        ExposeHostWebPort: false,
        RequireDomain: true) { Architectures = ["amd64", "arm64"] };

    internal static readonly CatalogAppTemplate Plane = new(
        Id: PlaneId,
        Name: "Plane",
        WebsiteUrl: "https://plane.so/",
        MinCpuCores: 2,
        MinRamMb: 2048,
        MinDiskGb: 10,
        ContainerCount: 12, // The one-time migrator exits after setup.
        Category: "Developer Tools",
        Description: "Modern open-source project management tool (Jira & Linear alternative) with issues, cycles, modules, and Kanban boards.",
        Icon: "kanban",
        DockerImage: PlaneImages + "proxy:stable",
        DefaultAppName: PlaneId,
        InternalWebPort: 80,
        DefaultHostPort: null,
        ExtraPorts: [],
        Capabilities: [],
        Sysctls: [],
        Volumes:
        [
            new("data/postgres", "/var/lib/postgresql/data"),
            new("data/redis", "/data"),
            new("data/rabbitmq", "/var/lib/rabbitmq"),
            new("data/minio", "/export")
        ],
        ConfigFields: [],
        ExposeHostWebPort: false,
        RequireDomain: true) { Architectures = ["amd64", "arm64"] };

    internal static bool Matches(string? templateId) => templateId is ForgejoId or PlaneId;

    internal static string PrimaryContainerName(string name, string? templateId) =>
        templateId == PlaneId ? $"{name}-proxy" : name;

    internal static string ReuseOrGenerateSecrets(string templateId, string env, string previousEnv)
    {
        string Preserve(string key, int length) =>
            $"{key}={AppCatalogRegistry.GetEnvVar(previousEnv, key) ?? AppCatalogRegistry.GenerateSecurePassword(length)}";

        var postgres = Preserve("POSTGRES_PASSWORD", 24);
        if (templateId == ForgejoId)
        {
            var key = AppCatalogRegistry.GetEnvVar(previousEnv, "FORGEJO_SECRET_KEY")
                ?? Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
            return string.Join('\n', env.TrimEnd(), postgres, $"FORGEJO_SECRET_KEY={key}",
                Preserve(ForgejoAdminPassword, 20));
        }

        return string.Join('\n', postgres, Preserve("RABBITMQ_PASSWORD", 24), Preserve("MINIO_ROOT_PASSWORD", 24),
            Preserve("SECRET_KEY", 50), Preserve("LIVE_SERVER_SECRET_KEY", 50));
    }

    internal static string GenerateForgejoCompose(WebApp app, int sshPort)
    {
        var name = app.Name;
        var domain = app.Domain;
        return $$$"""
        services:
          "{{{name}}}":
            image: {{{Forgejo.DockerImage}}}
            container_name: "{{{name}}}"
            restart: unless-stopped
            depends_on:
              {{{name}}}-db:
                condition: service_healthy
            ports:
              - "{{{sshPort}}}:22"
            volumes:
              - ./data/forgejo:/data
            environment:
              USER_UID: "1000"
              USER_GID: "1000"
              FORGEJO__database__DB_TYPE: postgres
              FORGEJO__database__HOST: {{{name}}}-db:5432
              FORGEJO__database__NAME: forgejo
              FORGEJO__database__USER: forgejo
              FORGEJO__database__PASSWD: ${POSTGRES_PASSWORD}
              FORGEJO__server__DOMAIN: "{{{domain}}}"
              FORGEJO__server__ROOT_URL: "https://{{{domain}}}/"
              FORGEJO__server__SSH_DOMAIN: "{{{domain}}}"
              FORGEJO__server__SSH_PORT: "{{{sshPort}}}"
              FORGEJO__server__SSH_LISTEN_PORT: "22"
              FORGEJO__security__INSTALL_LOCK: "true"
              FORGEJO__security__SECRET_KEY: ${FORGEJO_SECRET_KEY}
              FORGEJO__service__DISABLE_REGISTRATION: "true"
              FORGEJO__packages__ENABLED: "true"
            healthcheck:
              test: ["CMD", "wget", "-q", "-O", "/dev/null", "http://127.0.0.1:3000/api/healthz"]
              interval: 3s
              timeout: 3s
              retries: 40
            networks: [app, {{{AppComposeGenerator.SharedNetworkName}}}]
            labels:
              {{{ProxyLabels(app, Forgejo)}}}

          {{{name}}}-db:
            image: postgres:16-alpine
            container_name: {{{name}}}-db
            restart: unless-stopped
            environment:
              POSTGRES_USER: forgejo
              POSTGRES_PASSWORD: ${POSTGRES_PASSWORD}
              POSTGRES_DB: forgejo
            volumes:
              - ./data/postgres:/var/lib/postgresql/data
            healthcheck:
              test: ["CMD", "pg_isready", "-h", "127.0.0.1", "-U", "forgejo", "-d", "forgejo"]
              interval: 3s
              timeout: 3s
              retries: 30
            networks: [app]

        {{{Networks(name)}}}
        """;
    }

    internal static string GeneratePlaneCompose(WebApp app)
    {
        var name = app.Name;
        var domain = app.Domain;
        // The bundled Plane proxy resolves its upstreams by their standard Compose service names.
        return $$"""
        x-backend: &backend
          image: {{PlaneImages}}backend:stable
          restart: unless-stopped
          networks: [app]
          environment:
            WEB_URL: "https://{{domain}}"
            CORS_ALLOWED_ORIGINS: "https://{{domain}}"
            APP_DOMAIN: "{{domain}}"
            DATABASE_URL: "postgresql://plane:${POSTGRES_PASSWORD}@{{name}}-db:5432/plane"
            REDIS_URL: "redis://{{name}}-redis:6379/"
            AMQP_URL: "amqp://plane:${RABBITMQ_PASSWORD}@{{name}}-mq:5672/plane"
            AWS_S3_ENDPOINT_URL: "http://{{name}}-minio:9000"
            AWS_ACCESS_KEY_ID: plane
            AWS_SECRET_ACCESS_KEY: ${MINIO_ROOT_PASSWORD}
            AWS_S3_BUCKET_NAME: uploads
            USE_MINIO: "1"
            SECRET_KEY: ${SECRET_KEY}
            LIVE_SERVER_SECRET_KEY: ${LIVE_SERVER_SECRET_KEY}
            APP_RELEASE: stable
            GUNICORN_WORKERS: "1"
            FILE_SIZE_LIMIT: "5242880"
            MINIO_ENDPOINT_SSL: "1"

        services:
          proxy:
            image: {{Plane.DockerImage}}
            container_name: {{name}}-proxy
            restart: unless-stopped
            environment:
              APP_DOMAIN: "{{domain}}"
              SITE_ADDRESS: ":80"
              BUCKET_NAME: uploads
              FILE_SIZE_LIMIT: "5242880"
              TRUSTED_PROXIES: private_ranges
            depends_on: [web, space, admin, api, live]
            networks: [app, {{AppComposeGenerator.SharedNetworkName}}]
            labels:
              {{ProxyLabels(app, Plane)}}

          {{name}}-db:
            image: postgres:15.7-alpine
            container_name: {{name}}-db
            restart: unless-stopped
            environment:
              POSTGRES_USER: plane
              POSTGRES_PASSWORD: ${POSTGRES_PASSWORD}
              POSTGRES_DB: plane
            volumes:
              - ./data/postgres:/var/lib/postgresql/data
            healthcheck:
              test: ["CMD", "pg_isready", "-h", "127.0.0.1", "-U", "plane", "-d", "plane"]
              interval: 3s
              timeout: 3s
              retries: 30
            networks: [app]

          {{name}}-redis:
            image: valkey/valkey:7.2.5-alpine
            container_name: {{name}}-redis
            restart: unless-stopped
            volumes:
              - ./data/redis:/data
            healthcheck:
              test: ["CMD", "valkey-cli", "ping"]
              interval: 3s
              timeout: 3s
              retries: 30
            networks: [app]

          {{name}}-mq:
            image: rabbitmq:3.13-management-alpine
            container_name: {{name}}-mq
            hostname: {{name}}-mq
            restart: unless-stopped
            environment:
              RABBITMQ_DEFAULT_USER: plane
              RABBITMQ_DEFAULT_PASS: ${RABBITMQ_PASSWORD}
              RABBITMQ_DEFAULT_VHOST: plane
            volumes:
              - ./data/rabbitmq:/var/lib/rabbitmq
            healthcheck:
              test: ["CMD", "rabbitmq-diagnostics", "-q", "check_port_connectivity"]
              interval: 5s
              timeout: 5s
              retries: 30
            networks: [app]

          {{name}}-minio:
            image: minio/minio:latest
            container_name: {{name}}-minio
            restart: unless-stopped
            command: ["server", "/export", "--console-address", ":9090"]
            environment:
              MINIO_ROOT_USER: plane
              MINIO_ROOT_PASSWORD: ${MINIO_ROOT_PASSWORD}
            volumes:
              - ./data/minio:/export
            healthcheck:
              test: ["CMD", "mc", "ready", "local"]
              interval: 3s
              timeout: 3s
              retries: 30
            networks:
              app:
                aliases: [plane-minio]

          {{PlaneMigratorService}}:
            <<: *backend
            container_name: {{name}}-migrator
            command: ./bin/docker-entrypoint-migrator.sh
            restart: "no"
            depends_on:
              {{name}}-db: { condition: service_healthy }
              {{name}}-redis: { condition: service_healthy }

          api:
            <<: *backend
            container_name: {{name}}-api
            command: ./bin/docker-entrypoint-api.sh
            depends_on:
              {{PlaneMigratorService}}: { condition: service_completed_successfully }
              {{name}}-mq: { condition: service_healthy }
              {{name}}-minio: { condition: service_healthy }
            healthcheck:
              test: ["CMD", "python", "-c", "import urllib.request; urllib.request.urlopen('http://127.0.0.1:8000/', timeout=3)"]
              interval: 5s
              timeout: 5s
              retries: 30

          worker:
            <<: *backend
            container_name: {{name}}-worker
            command: ./bin/docker-entrypoint-worker.sh
            depends_on:
              api: { condition: service_healthy }

          beat-worker:
            <<: *backend
            container_name: {{name}}-beat-worker
            command: ./bin/docker-entrypoint-beat.sh
            depends_on:
              api: { condition: service_healthy }

          web:
            image: {{PlaneImages}}frontend:stable
            container_name: {{name}}-web
            restart: unless-stopped
            depends_on: [api]
            networks: [app]

          space:
            image: {{PlaneImages}}space:stable
            container_name: {{name}}-space
            restart: unless-stopped
            depends_on: [api]
            networks: [app]

          admin:
            image: {{PlaneImages}}admin:stable
            container_name: {{name}}-admin
            restart: unless-stopped
            depends_on: [api]
            networks: [app]

          live:
            image: {{PlaneImages}}live:stable
            container_name: {{name}}-live
            restart: unless-stopped
            depends_on: [api]
            environment:
              API_BASE_URL: http://api:8000
              REDIS_URL: "redis://{{name}}-redis:6379/"
              LIVE_SERVER_SECRET_KEY: ${LIVE_SERVER_SECRET_KEY}
            networks: [app]

        {{Networks(name)}}
        """;
    }

    private static string ProxyLabels(WebApp app, CatalogAppTemplate template) =>
        $$$"""
        sindri.managed: "true"
              sindri.source: "catalog"
              sindri.template: "{{{template.Id}}}"
              sindri.app: "{{{app.Name}}}"
              caddy: "{{{app.Domain}}}"
              caddy_ingress_network: "{{{AppComposeGenerator.SharedNetworkName}}}"
              caddy.reverse_proxy: "{{upstreams {{{template.InternalWebPort}}}}}"
        """;

    private static string Networks(string name) =>
        $"""
        networks:
          app:
            name: {name}_net
            driver: bridge
          {AppComposeGenerator.SharedNetworkName}:
            external: true
        """;
}
