using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sindri.Infrastructure.Persistence;

namespace Sindri.Infrastructure.Docker;

public record CatalogAppPort(
    string Name,
    string Label,
    int InternalPort,
    int DefaultHostPort,
    string Protocol, // "tcp" or "udp"
    string? EnvVarName = null,
    bool OpenInUfw = true);

public record CatalogAppVolume(
    string HostSubPath,
    string ContainerPath);

public record CatalogAppConfigField(
    string Name,
    string EnvVar,
    string Label,
    string Type, // "text" | "email" | "number" | "password" | "select"
    string DefaultValue,
    bool Required = true,
    string? Placeholder = null,
    string? HelpText = null,
    bool PrefillServerHost = false,
    string HashType = "none", // "none" | "wgpw"
    bool AutoGeneratePassword = false,
    IReadOnlyList<string>? Options = null);

public record CatalogAppTemplate(
    string Id,
    string Name,
    string Category,
    string Description,
    string Icon,
    string DockerImage,
    string DefaultAppName,
    int InternalWebPort,
    int? DefaultHostPort,
    IReadOnlyList<CatalogAppPort> ExtraPorts,
    IReadOnlyList<string> Capabilities,
    IReadOnlyList<string> Sysctls,
    IReadOnlyList<CatalogAppVolume> Volumes,
    IReadOnlyList<CatalogAppConfigField> ConfigFields,
    double MinCpuCores,
    int MinRamMb,
    int MinDiskGb,
    int ContainerCount = 1,
    bool ExposeHostWebPort = true,
    bool AttachSharedNetwork = true,
    string? VpnStaticIp = null,
    bool RequireDomain = false,
    string? WebsiteUrl = null)
{
    public string[] Architectures { get; init; } = ["amd64"];
}

public record AppExtraPortDto(
    int HostPort,
    int InternalPort,
    string Protocol);

public static class AppCatalogRegistry
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private static readonly List<CatalogAppTemplate> Templates =
    [
        new(
            Id: "wg-easy",
            Name: "WireGuard VPN",
            WebsiteUrl: "https://wg-easy.github.io/wg-easy/latest/",
            MinCpuCores: 0.5,
            MinRamMb: 128,
            MinDiskGb: 1,
            Category: "Networking & Privacy",
            Description: "Fast, modern WireGuard VPN server with a clean web UI for managing clients, QR codes, and traffic stats.",
            Icon: "shield",
            DockerImage: "ghcr.io/wg-easy/wg-easy:14",
            DefaultAppName: "wireguard",
            InternalWebPort: 51821,
            DefaultHostPort: 51821,
            ExtraPorts:
            [
                new(
                    Name: "wg_port",
                    Label: "VPN UDP Port",
                    InternalPort: 51820,
                    DefaultHostPort: 51820,
                    Protocol: "udp",
                    EnvVarName: "WG_PORT",
                    OpenInUfw: true)
            ],
            Capabilities: ["NET_ADMIN", "SYS_MODULE"],
            Sysctls:
            [
                "net.ipv4.conf.all.src_valid_mark=1",
                "net.ipv4.ip_forward=1"
            ],
            Volumes:
            [
                new("data", "/etc/wireguard")
            ],
            ConfigFields:
            [
                new(
                    Name: "wg_host",
                    EnvVar: "WG_HOST",
                    Label: "Public Host / IP",
                    Type: "text",
                    DefaultValue: "",
                    Required: true,
                    Placeholder: "vpn.example.com or server IP",
                    HelpText: "Public IP or domain that WireGuard clients connect to.",
                    PrefillServerHost: true),
                new(
                    Name: "password",
                    EnvVar: "PASSWORD_HASH",
                    Label: "Admin Password",
                    Type: "password",
                    DefaultValue: "",
                    Required: true,
                    Placeholder: "Enter a strong admin password",
                    HelpText: "Hashed with bcrypt (wgpw) and stored as PASSWORD_HASH in .env.",
                    HashType: "wgpw"),
                new(
                    Name: "wg_port",
                    EnvVar: "WG_PORT",
                    Label: "VPN UDP Port",
                    Type: "number",
                    DefaultValue: "51820",
                    Required: true,
                    Placeholder: "51820",
                    HelpText: "Public UDP port for WireGuard tunnels (auto-opened in UFW if active)."),
                new(
                    Name: "wg_default_dns",
                    EnvVar: "WG_DEFAULT_DNS",
                    Label: "Default DNS",
                    Type: "text",
                    DefaultValue: "1.1.1.1",
                    Required: false,
                    Placeholder: "1.1.1.1",
                    HelpText: "DNS server pushed to VPN clients (uses 172.28.0.10 automatically when a configured AdGuard Home is installed).")
            ],
            ExposeHostWebPort: true,
            AttachSharedNetwork: false,
            VpnStaticIp: AppComposeGenerator.WgEasyVpnStaticIp) { Architectures = ["amd64", "arm64"] },
        new(
            Id: "adguard-home",
            Name: "AdGuard Home",
            WebsiteUrl: "https://adguard.com/en/adguard-home/overview.html",
            MinCpuCores: 0.5,
            MinRamMb: 128,
            MinDiskGb: 1,
            Category: "Networking & Privacy",
            Description: "Network-wide DNS ad & tracker blocker bound privately to your WireGuard VPN network",
            Icon: "shield-check",
            DockerImage: "adguard/adguardhome:latest",
            DefaultAppName: "adguardhome",
            InternalWebPort: 80,
            DefaultHostPort: null,
            ExtraPorts: [],
            Capabilities: [],
            Sysctls: [],
            Volumes:
            [
                new("work", "/opt/adguardhome/work"),
                new("conf", "/opt/adguardhome/conf")
            ],
            ConfigFields: [],
            ExposeHostWebPort: false,
            AttachSharedNetwork: false,
            VpnStaticIp: AppComposeGenerator.AdGuardVpnStaticIp) { Architectures = ["amd64", "arm64"] },
        new(
            Id: NextcloudTemplateId,
            Name: "Nextcloud",
            WebsiteUrl: "https://nextcloud.com/",
            MinCpuCores: 1,
            MinRamMb: 2048,
            MinDiskGb: 20,
            ContainerCount: 2,
            Category: "Storage & Productivity",
            Description: "Self-hosted file sync, cloud storage, photos, and calendar powered by MariaDB & Redis",
            Icon: "cloud",
            DockerImage: "nextcloud:apache",
            DefaultAppName: "nextcloud",
            InternalWebPort: 80,
            DefaultHostPort: 8080,
            ExtraPorts: [],
            Capabilities: [],
            Sysctls: [],
            Volumes:
            [
                new("html", "/var/www/html"),
                new("db", "/var/lib/mysql"),
                new("redis", "/data")
            ],
            ConfigFields:
            [
                new(
                    Name: "admin_user",
                    EnvVar: "NEXTCLOUD_ADMIN_USER",
                    Label: "Admin Username",
                    Type: "text",
                    DefaultValue: "admin",
                    Required: true,
                    Placeholder: "admin",
                    HelpText: "Initial administrator username for your Nextcloud instance."),
                new(
                    Name: "admin_password",
                    EnvVar: "NEXTCLOUD_ADMIN_PASSWORD",
                    Label: "Admin Password",
                    Type: "password",
                    DefaultValue: "",
                    Required: false,
                    Placeholder: "Leave empty to auto-generate",
                    HelpText: "Initial administrator password. Click Generate for a strong random password, or leave empty to auto-generate.",
                    AutoGeneratePassword: true)
            ],
            ExposeHostWebPort: true,
            AttachSharedNetwork: true) { Architectures = ["amd64", "arm64"] },
        new(
            Id: MattermostTemplateId,
            Name: "Mattermost",
            WebsiteUrl: "https://mattermost.com/",
            MinCpuCores: 1,
            MinRamMb: 2048,
            MinDiskGb: 10,
            ContainerCount: 2,
            Category: "Communication & Collaboration",
            Description: "Self-hosted private team & family messaging with mobile apps, file sharing, and invite-only access",
            Icon: "message-square",
            DockerImage: "mattermost/mattermost-team-edition:latest",
            DefaultAppName: "mattermost",
            InternalWebPort: 8065,
            DefaultHostPort: 8065,
            ExtraPorts: [],
            Capabilities: [],
            Sysctls: [],
            Volumes:
            [
                new("postgres", "/var/lib/postgresql/data"),
                new("mattermost/config", "/mattermost/config"),
                new("mattermost/data", "/mattermost/data"),
                new("mattermost/logs", "/mattermost/logs"),
                new("mattermost/plugins", "/mattermost/plugins"),
                new("mattermost/client/plugins", "/mattermost/client/plugins"),
                new("mattermost/bleve-indexes", "/mattermost/bleve-indexes")
            ],
            ConfigFields:
            [
                new(
                    Name: "site_name",
                    EnvVar: "MM_TEAMSETTINGS_SITENAME",
                    Label: "Workspace / Site Name",
                    Type: "text",
                    DefaultValue: "",
                    Required: false,
                    Placeholder: MattermostDefaultSiteName,
                    HelpText: "Display name for your private Mattermost workspace (defaults to Private Chat).")
            ],
            ExposeHostWebPort: true,
            AttachSharedNetwork: true),
        new(
            Id: MatrixTemplateId,
            Name: "Matrix (Synapse)",
            WebsiteUrl: "https://element-hq.github.io/synapse/latest/",
            MinCpuCores: 2,
            MinRamMb: 2048,
            MinDiskGb: 15,
            ContainerCount: 2,
            Category: "Communication & Collaboration",
            Description: "Self-hosted end-to-end encrypted Matrix homeserver with native Sliding Sync for Element X and Element clients",
            Icon: "message-circle",
            DockerImage: "matrixdotorg/synapse:latest",
            DefaultAppName: "matrix-synapse",
            InternalWebPort: 8008,
            DefaultHostPort: null,
            ExtraPorts: [],
            Capabilities: [],
            Sysctls: [],
            Volumes:
            [
                new("data", "/data")
            ],
            ConfigFields:
            [
                new(
                    Name: "admin_username",
                    EnvVar: "MATRIX_ADMIN_USER",
                    Label: "Admin Username",
                    Type: "text",
                    DefaultValue: "admin",
                    Required: true,
                    Placeholder: "admin",
                    HelpText: "Initial Matrix server administrator localpart (e.g. admin -> @admin:<domain>)."),
                new(
                    Name: "admin_password",
                    EnvVar: "MATRIX_ADMIN_PASSWORD",
                    Label: "Admin Password",
                    Type: "password",
                    DefaultValue: "",
                    Required: false,
                    Placeholder: "Leave empty to auto-generate",
                    HelpText: "Password for the initial Matrix administrator account. Click Generate for a strong random password, or leave empty to auto-generate.",
                    AutoGeneratePassword: true)
            ],
            ExposeHostWebPort: false,
            AttachSharedNetwork: true,
            RequireDomain: true) { Architectures = ["amd64", "arm64"] },
        new(
            Id: ZiplineTemplateId,
            Name: "Zipline",
            WebsiteUrl: "https://zipline.diced.sh/",
            MinCpuCores: 1,
            MinRamMb: 512,
            MinDiskGb: 10,
            ContainerCount: 2,
            Category: "Media & Sharing",
            Description: "Feature-rich screenshot and file upload server with dashboard, short URLs, expiration timers, and Flameshot / ShareX integration.",
            Icon: "image",
            DockerImage: "ghcr.io/diced/zipline:latest",
            DefaultAppName: ZiplineTemplateId,
            InternalWebPort: 3000,
            DefaultHostPort: null,
            ExtraPorts: [],
            Capabilities: [],
            Sysctls: [],
            Volumes: [new("data/uploads", "/zipline/uploads"), new("data/public", "/zipline/public")],
            ConfigFields: [],
            ExposeHostWebPort: false,
            AttachSharedNetwork: true,
            RequireDomain: true) { Architectures = ["amd64", "arm64"] },
        new(
            Id: PicoShareTemplateId,
            Name: "PicoShare",
            WebsiteUrl: "https://p.mtlynch.io/",
            MinCpuCores: 0.5,
            MinRamMb: 128,
            MinDiskGb: 5,
            Category: "Media & Sharing",
            Description: "Ultra-lightweight single-container file and screenshot sharing service with direct links and passphrase protection.",
            Icon: "image",
            DockerImage: "mtlynch/picoshare:latest",
            DefaultAppName: PicoShareTemplateId,
            InternalWebPort: 4001,
            DefaultHostPort: null,
            ExtraPorts: [],
            Capabilities: [],
            Sysctls: [],
            Volumes: [new("data", "/data")],
            ConfigFields:
            [
                new("admin_passphrase", "PS_SHARED_SECRET", "Admin Passphrase", "password", "",
                    Required: false, Placeholder: "Leave empty to auto-generate", AutoGeneratePassword: true)
            ],
            ExposeHostWebPort: false,
            AttachSharedNetwork: true,
            RequireDomain: true) { Architectures = ["amd64", "arm64"] },
        new(
            Id: ShotShareTemplateId,
            Name: "ShotShare",
            WebsiteUrl: "https://shotshare.dev/",
            MinCpuCores: 0.5,
            MinRamMb: 128,
            MinDiskGb: 5,
            Category: "Media & Sharing",
            Description: "Lightweight self-hosted screenshot gallery and instant image sharing app backed by SQLite.",
            Icon: "image",
            DockerImage: "mdshack/shotshare:latest",
            DefaultAppName: ShotShareTemplateId,
            InternalWebPort: 8080,
            DefaultHostPort: null,
            ExtraPorts: [],
            Capabilities: [],
            Sysctls: [],
            Volumes: [new("data/uploads", "/app/storage/app/uploads")],
            ConfigFields: [],
            ExposeHostWebPort: false,
            AttachSharedNetwork: true,
            RequireDomain: true),
        new(
            Id: MiniPaintTemplateId,
            Name: "miniPaint",
            WebsiteUrl: "https://viliusle.github.io/miniPaint/",
            MinCpuCores: 0.5,
            MinRamMb: 64,
            MinDiskGb: 1,
            Category: "Media & Sharing",
            Description: "Browser-based image editor with layers, filters, text tools, and clipboard paste support — runs completely client-side.",
            Icon: "image",
            DockerImage: "pfav/minipaint:latest",
            DefaultAppName: MiniPaintTemplateId,
            InternalWebPort: 80,
            DefaultHostPort: null,
            ExtraPorts: [],
            Capabilities: [],
            Sysctls: [],
            Volumes: [],
            ConfigFields: [],
            ExposeHostWebPort: false,
            RequireDomain: true),
        new(
            Id: ExcalidrawTemplateId,
            Name: "Excalidraw",
            WebsiteUrl: "https://excalidraw.com/",
            MinCpuCores: 0.5,
            MinRamMb: 64,
            MinDiskGb: 1,
            Category: "Media & Sharing",
            Description: "Virtual hand-drawn style whiteboard for architecture diagrams, wireframes, and mind maps with local browser persistence.",
            Icon: "image",
            DockerImage: "excalidraw/excalidraw:latest",
            DefaultAppName: ExcalidrawTemplateId,
            InternalWebPort: 80,
            DefaultHostPort: null,
            ExtraPorts: [],
            Capabilities: [],
            Sysctls: [],
            Volumes: [],
            ConfigFields: [],
            ExposeHostWebPort: false,
            RequireDomain: true) { Architectures = ["amd64", "arm64"] },
        new(
            Id: UptimeKumaTemplateId,
            Name: "Uptime Kuma",
            WebsiteUrl: "https://uptime.kuma.pet/",
            MinCpuCores: 0.5,
            MinRamMb: 256,
            MinDiskGb: 2,
            Category: "Monitoring",
            Description: "Self-hosted status page and HTTP/TCP/SSL uptime monitoring tool",
            Icon: "activity",
            DockerImage: "louislam/uptime-kuma:latest",
            DefaultAppName: "uptime-kuma",
            InternalWebPort: 3001,
            DefaultHostPort: 3001,
            ExtraPorts: [],
            Capabilities: [],
            Sysctls: [],
            Volumes:
            [
                new("data", "/app/data")
            ],
            ConfigFields: [],
            ExposeHostWebPort: true,
            AttachSharedNetwork: true) { Architectures = ["amd64", "arm64"] },
        DeveloperToolsCatalog.Forgejo,
        DeveloperToolsCatalog.Plane,
        new(
            Id: OpenClawCatalog.Id,
            Name: "OpenClaw",
            WebsiteUrl: "https://openclaw.ai/",
            MinCpuCores: 1,
            MinRamMb: 1024,
            MinDiskGb: 2,
            Category: "AI & Automation",
            Description: "Self-hosted autonomous AI assistant gateway for Telegram & Matrix with network sandboxing and bring-your-own LLM API key.",
            Icon: "bot",
            DockerImage: "ghcr.io/openclaw/openclaw:latest",
            DefaultAppName: OpenClawCatalog.Id,
            InternalWebPort: OpenClawCatalog.Port,
            DefaultHostPort: null,
            ExtraPorts: [],
            Capabilities: [],
            Sysctls: [],
            Volumes: [new("data", "/home/node/.openclaw")],
            ConfigFields:
            [
                new("provider", "", "AI Provider Preset", "select", OpenClawCatalog.Providers[0], Options: OpenClawCatalog.Providers),
                new("base_url", "", "API Base URL", "text", "", Required: false,
                    Placeholder: OpenClawCatalog.DefaultBaseUrl, HelpText: "HTTPS. Leave blank for the native Anthropic endpoint."),
                new("api_key", "", "API Key", "password", ""),
                new("model", "", "Model ID", "text", OpenClawCatalog.DefaultModel),
                new("telegram_token", "", "Telegram Bot Token", "password", "", Required: false),
                new("telegram_user_id", "", "Allowed Telegram User ID", "text", "", Required: false,
                    HelpText: "With a token but no ID, a Telegram user can request pairing. Groups are disabled.")
            ],
            ExposeHostWebPort: false,
            AttachSharedNetwork: false) { Architectures = ["amd64", "arm64"] }
    ];

    public const string WgEasyTemplateId = "wg-easy";
    public const string AdGuardHomeTemplateId = "adguard-home";
    public const string NextcloudTemplateId = "nextcloud";
    public const string NextcloudDbImage = "mariadb:11";
    public const string NextcloudRedisImage = "redis:7-alpine";
    public const string NextcloudInternalNetworkName = "nextcloud-net";
    public const string MattermostTemplateId = "mattermost";
    public const string MattermostPostgresImage = "postgres:16-alpine";
    public const string MattermostInternalNetworkName = "mattermost-net";
    public const string MattermostDefaultSiteName = "Private Chat";
    public const string MatrixTemplateId = "matrix";
    public const string MatrixDefaultAdminUsername = "admin";
    public const string ZiplineTemplateId = "zipline";
    public const string ZiplinePostgresImage = "postgres:16-alpine";
    public const string PicoShareTemplateId = "picoshare";
    public const string ShotShareTemplateId = "shotshare";
    public const string MiniPaintTemplateId = "minipaint";
    public const string ExcalidrawTemplateId = "excalidraw";
    public const string UptimeKumaTemplateId = "uptime-kuma";
    public const string FallbackPublicDns = "1.1.1.1";

    private const string PasswordAlphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

    public static bool IsSharingTemplate(string? id) =>
        id is ZiplineTemplateId or PicoShareTemplateId or ShotShareTemplateId;

    public static bool IsCreativeTemplate(string? id) =>
        id is MiniPaintTemplateId or ExcalidrawTemplateId;

    public static string GenerateSecurePassword(int length = 24)
    {
        var chars = new char[length];
        for (var i = 0; i < length; i++)
        {
            chars[i] = PasswordAlphabet[RandomNumberGenerator.GetInt32(PasswordAlphabet.Length)];
        }

        return new string(chars);
    }

    public static string? NormalizeBcryptHash(string? rawOutput)
    {
        if (string.IsNullOrWhiteSpace(rawOutput))
        {
            return null;
        }

        var rawLine = rawOutput
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault(l => l.Contains("$2", StringComparison.Ordinal))
            ?? rawOutput.Trim();

        if (rawLine.StartsWith("PASSWORD_HASH=", StringComparison.OrdinalIgnoreCase))
        {
            rawLine = rawLine["PASSWORD_HASH=".Length..];
        }

        var clean = rawLine.Trim();
        while (clean.Length >= 2 &&
               ((clean.StartsWith('\'') && clean.EndsWith('\'')) ||
                (clean.StartsWith('"') && clean.EndsWith('"'))))
        {
            clean = clean[1..^1].Trim();
        }

        // Collapse any Docker Compose $$ escaping back to canonical single-$ bcrypt format
        while (clean.Contains("$$", StringComparison.Ordinal))
        {
            clean = clean.Replace("$$", "$", StringComparison.Ordinal);
        }

        if (!clean.StartsWith("$2a$", StringComparison.Ordinal) &&
            !clean.StartsWith("$2b$", StringComparison.Ordinal) &&
            !clean.StartsWith("$2y$", StringComparison.Ordinal))
        {
            return null;
        }

        return clean;
    }

    public static List<KeyValuePair<string, string>> ParseEnvVars(string? envContent)
    {
        var entries = new List<KeyValuePair<string, string>>();
        if (string.IsNullOrWhiteSpace(envContent))
        {
            return entries;
        }

        foreach (var rawLine in envContent.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var eqIdx = line.IndexOf('=');
            if (eqIdx <= 0)
            {
                continue;
            }

            var key = line[..eqIdx].Trim();
            var value = line[(eqIdx + 1)..];
            entries.Add(new KeyValuePair<string, string>(key, value));
        }

        return entries;
    }

    public static string NormalizeEnvPasswordHash(string? envContent)
    {
        if (string.IsNullOrWhiteSpace(envContent))
        {
            return string.Empty;
        }

        var lines = envContent.Replace("\r\n", "\n").Split('\n').ToList();
        for (var i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            var eqIdx = trimmed.IndexOf('=');
            if (eqIdx > 0 && string.Equals(trimmed[..eqIdx].Trim(), "PASSWORD_HASH", StringComparison.OrdinalIgnoreCase))
            {
                var normalized = NormalizeBcryptHash(trimmed[(eqIdx + 1)..]);
                if (normalized is not null)
                {
                    lines[i] = $"PASSWORD_HASH={normalized}";
                }
            }
        }

        return string.Join('\n', lines.Where(l => !string.IsNullOrWhiteSpace(l)));
    }

    public static string? GetEnvVar(string? envContent, string key)
    {
        if (string.IsNullOrWhiteSpace(envContent))
        {
            return null;
        }

        foreach (var rawLine in envContent.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var eqIdx = line.IndexOf('=');
            if (eqIdx <= 0)
            {
                continue;
            }

            var k = line[..eqIdx].Trim();
            if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
            {
                return line[(eqIdx + 1)..].Trim();
            }
        }

        return null;
    }

    public static string UpsertEnvVar(string? envContent, string key, string value)
    {
        var lines = string.IsNullOrEmpty(envContent)
            ? new List<string>()
            : envContent.Replace("\r\n", "\n").Split('\n').ToList();

        var replaced = false;
        for (var i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            var eqIdx = trimmed.IndexOf('=');
            if (eqIdx > 0 && string.Equals(trimmed[..eqIdx].Trim(), key, StringComparison.OrdinalIgnoreCase))
            {
                lines[i] = $"{key}={value}";
                replaced = true;
                break;
            }
        }

        if (!replaced)
        {
            lines.Add($"{key}={value}");
        }

        return string.Join('\n', lines.Where(l => !string.IsNullOrWhiteSpace(l)));
    }

    public static string RemoveEnvVar(string? envContent, string key)
    {
        if (string.IsNullOrWhiteSpace(envContent))
        {
            return string.Empty;
        }

        var kept = new List<string>();
        foreach (var rawLine in envContent.Replace("\r\n", "\n").Split('\n'))
        {
            var trimmed = rawLine.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (!trimmed.StartsWith('#'))
            {
                var eqIdx = trimmed.IndexOf('=');
                if (eqIdx > 0 && string.Equals(trimmed[..eqIdx].Trim(), key, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
            }

            kept.Add(rawLine);
        }

        return string.Join('\n', kept);
    }

    public static IReadOnlyList<CatalogAppTemplate> GetAll() => Templates;

    public static CatalogAppTemplate? GetById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        return Templates.FirstOrDefault(t => string.Equals(t.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public static List<AppExtraPortDto> ParseExtraPorts(string? extraPortsJson)
    {
        if (string.IsNullOrWhiteSpace(extraPortsJson))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<AppExtraPortDto>>(extraPortsJson, JsonOptions) ?? [];
        }
        catch
        {
            return [];
        }
    }

    public static string? SerializeExtraPorts(IReadOnlyList<AppExtraPortDto> ports)
    {
        if (ports.Count == 0)
        {
            return null;
        }

        return JsonSerializer.Serialize(ports, JsonOptions);
    }

    public static string BuildDockerRunCommand(
        string dockerPrefix,
        WebApp app,
        CatalogAppTemplate template,
        IReadOnlyList<AppExtraPortDto> extraPorts)
    {
        var appPath = $"/opt/devopstools/apps/{app.Name}";
        var envPath = $"{appPath}/.env";
        var image = string.IsNullOrWhiteSpace(app.DockerImage) ? template.DockerImage : app.DockerImage;
        var domain = app.Domain?.Trim();

        var sb = new StringBuilder();
        sb.Append($"{dockerPrefix}docker run -d");
        sb.Append($" --name '{app.Name}'");
        sb.Append(" --restart unless-stopped");
        sb.Append($" --network '{AppComposeGenerator.SharedNetworkName}'");
        sb.Append($" --env-file '{envPath}'");

        foreach (var cap in template.Capabilities)
        {
            sb.Append($" --cap-add={cap}");
        }

        foreach (var sysctl in template.Sysctls)
        {
            sb.Append($" --sysctl {sysctl}");
        }

        foreach (var vol in template.Volumes)
        {
            var hostDir = string.IsNullOrWhiteSpace(vol.HostSubPath)
                ? appPath
                : $"{appPath}/{vol.HostSubPath.Trim('/')}";
            sb.Append($" -v '{hostDir}:{vol.ContainerPath}'");
        }

        foreach (var extraPort in extraPorts)
        {
            var proto = string.Equals(extraPort.Protocol, "udp", StringComparison.OrdinalIgnoreCase)
                ? "udp"
                : "tcp";
            sb.Append($" -p {extraPort.HostPort}:{extraPort.InternalPort}/{proto}");
        }

        if (string.IsNullOrEmpty(domain) && app.HostPort.HasValue)
        {
            sb.Append($" -p {app.HostPort.Value}:{app.InternalPort}");
        }

        sb.Append(" --label 'sindri.managed=true'");
        sb.Append($" --label 'sindri.app={app.Name}'");
        sb.Append(" --label 'sindri.source=catalog'");
        sb.Append($" --label 'sindri.template={template.Id}'");

        if (!string.IsNullOrEmpty(domain))
        {
            sb.Append($" --label 'caddy={EscapeSingleQuotes(domain)}'");
            sb.Append($" --label 'caddy.reverse_proxy={{{{upstreams {app.InternalPort}}}}}'");
        }

        sb.Append($" '{EscapeSingleQuotes(image)}'");
        return sb.ToString();
    }

    public static string EscapeSingleQuotes(string value) =>
        Sindri.Infrastructure.Ssh.ShellQuote.EscapeSingleContent(value);
}
