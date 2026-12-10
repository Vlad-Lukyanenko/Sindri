using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Containers;
using DevOpsTools.Api.Infrastructure.Ssh;

namespace DevOpsTools.Api.Features.Apps;

internal static class OpenClawCatalog
{
    internal const string Id = "openclaw";
    internal const int Port = 18789;
    internal const string GatewayToken = "OPENCLAW_GATEWAY_TOKEN";
    internal const string DefaultModel = "anthropic/claude-sonnet-4";
    internal const string DefaultBaseUrl = "https://openrouter.ai/api/v1";
    private const string ApiKey = "SINDRI_OPENCLAW_API_KEY";
    private const string TelegramToken = "TELEGRAM_BOT_TOKEN";
    private const string BindIp = "SINDRI_OPENCLAW_BIND_IP";
    private const string UiOrigin = "SINDRI_OPENCLAW_UI_ORIGIN";
    private const string Loopback = "127.0.0.1";
    private const string WireGuardIp = "10.8.0.1";
    internal static readonly string[] Providers =
        ["OpenRouter (All Models)", "OpenAI", "Anthropic (Claude)", "Google Gemini", "DeepSeek", "Custom (OpenAI-Compatible)"];

    internal static bool Matches(WebApp app) =>
        app.SourceType == "Catalog" && app.TemplateId == Id;

    internal static string? Validate(IReadOnlyDictionary<string, string> values)
    {
        if (!Providers.Contains(values["provider"]))
            return "Choose a supported AI provider preset.";

        var url = values["base_url"];
        if ((url.Length != 0 || values["provider"] != "Anthropic (Claude)") &&
            (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https"
                || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 || uri.Query.Length != 0
                || uri.IsLoopback || url.Length > 512 || url.Any(char.IsWhiteSpace)))
        {
            return "Enter an HTTPS API base URL without credentials, a query, or a fragment.";
        }

        if (!Regex.IsMatch(values["api_key"], @"\A[\x21-\x7e]{1,512}\z"))
            return "Enter a valid API key without whitespace.";
        if (!Regex.IsMatch(values["model"], @"\A[a-zA-Z0-9._:/@+\-]{1,200}\z"))
            return "Enter a valid Model ID.";

        if (values["telegram_token"] is { Length: > 0 } token &&
            !Regex.IsMatch(token, @"\A[0-9]{1,20}:[A-Za-z0-9_-]{1,128}\z"))
            return "Enter a valid Telegram bot token.";

        if (values["telegram_user_id"] is { Length: > 0 } userId &&
            (!Regex.IsMatch(userId, @"\A[1-9][0-9]{0,15}\z") || values["telegram_token"].Length == 0))
            return "Enter a positive numeric Telegram user ID and a bot token.";

        return null;
    }

    private static string GetBindIp(string? env) =>
        AppCatalogRegistry.GetEnvVar(env ?? "", BindIp) == WireGuardIp ? WireGuardIp : Loopback;

    internal static string GetUrl(WebApp app, string? env) =>
        app.Domain is { Length: > 0 } domain ? $"https://{domain}" : $"http://{GetBindIp(env)}:{Port}";

    internal static string NetworkName(string name) => $"{name}_isolated_net";
    private static string NetworkHash(string name) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(name)))[..10];
    private static string BridgeName(string name) => $"slcl-{NetworkHash(name)}";
    private static string FirewallTable(string name) => $"sindri_claw_{NetworkHash(name)}";
    private static string FirewallUnit(string name) => $"sindri-openclaw-{NetworkHash(name)}.service";
    private static string MacAddress(string name)
    {
        var hash = NetworkHash(name);
        return $"02:{hash[..2]}:{hash[2..4]}:{hash[4..6]}:{hash[6..8]}:{hash[8..]}";
    }

    internal static string GenerateCompose(WebApp app, CatalogAppTemplate template, string? env)
    {
        var name = app.Name;
        var network = NetworkName(name);
        var access = string.IsNullOrEmpty(app.Domain) ? $"""
                ports:
                  - "{GetBindIp(env)}:{Port}:{Port}"
            """ : "";
        var caddy = app.Domain is { Length: > 0 } domain ? $"""
                  caddy: "{domain}"
                  caddy.reverse_proxy: "{name}:{Port}"
            """ : "";

        return $$"""
            services:
              {{name}}:
                image: {{template.DockerImage}}
                container_name: {{name}}
                user: "1000:1000"
                restart: on-failure
                command: ["node", "dist/index.js", "gateway", "--bind", "lan", "--port", "{{Port}}"]
                environment:
                  HOME: /home/node
                  OPENCLAW_DISABLE_BONJOUR: "1"
                env_file:
                  - path: .env
                    format: raw
                volumes:
                  - ./data:/home/node/.openclaw
                read_only: true
                tmpfs:
                  - /tmp:rw,noexec,nosuid,nodev,size=128m
                security_opt: ["no-new-privileges:true"]
                cap_drop: ["ALL"]
                mem_limit: 2g
                pids_limit: 256
                healthcheck:
                  test: ["CMD", "node", "-e", "fetch('http://127.0.0.1:18789/healthz').then(r=>process.exit(r.ok?0:1)).catch(()=>process.exit(1))"]
                  interval: 5s
                  timeout: 4s
                  retries: 10
                  start_period: 15s
                networks:
                  {{network}}:
                    mac_address: "{{MacAddress(name)}}"
            {{access}}
                labels:
                  sindri.managed: "true"
                  sindri.app: "{{name}}"
                  sindri.source: "catalog"
                  sindri.template: "{{Id}}"
            {{caddy}}
            networks:
              {{network}}:
                external: true
                name: {{network}}
            """;
    }

    internal static string GenerateConfig(IReadOnlyDictionary<string, string> values)
    {
        var nativeAnthropic = values["provider"] == "Anthropic (Claude)";
        var providerId = nativeAnthropic ? "anthropic" : "byo";
        var model = values["model"];
        var apiUrl = values["base_url"];
        var userId = values["telegram_user_id"];
        var telegram = values["telegram_token"].Length == 0 ? null : new
        {
            enabled = true,
            botToken = "${TELEGRAM_BOT_TOKEN}",
            dmPolicy = userId.Length == 0 ? "pairing" : "allowlist",
            allowFrom = userId.Length == 0 ? null : new[] { userId },
            groupPolicy = "disabled"
        };

        return JsonSerializer.Serialize(new
        {
            gateway = new
            {
                mode = "local",
                bind = "lan",
                port = Port,
                auth = new
                {
                    mode = "token",
                    token = "${OPENCLAW_GATEWAY_TOKEN}",
                    rateLimit = new { maxAttempts = 10, windowMs = 60000, lockoutMs = 300000 }
                },
                controlUi = new { allowedOrigins = new[] { "${SINDRI_OPENCLAW_UI_ORIGIN}" } }
            },
            models = new
            {
                mode = "merge",
                providers = new Dictionary<string, object>
                {
                    [providerId] = new
                    {
                        baseUrl = nativeAnthropic && apiUrl.Length == 0 ? "https://api.anthropic.com" : apiUrl,
                        apiKey = "${SINDRI_OPENCLAW_API_KEY}",
                        api = nativeAnthropic ? "anthropic-messages" : "openai-completions",
                        models = new[] { new { id = model, name = model } }
                    }
                }
            },
            agents = new { defaults = new
            {
                workspace = "/home/node/.openclaw/workspace",
                model = new { primary = $"{providerId}/{model}" },
                models = new Dictionary<string, object> { [$"{providerId}/{model}"] = new { } },
                maxConcurrent = 1
            } },
            tools = new
            {
                profile = "minimal",
                elevated = new { enabled = false },
                fs = new { workspaceOnly = true },
                exec = new { security = "deny" },
                deny = new[] { "group:runtime", "group:web", "browser" }
            },
            channels = telegram is null ? null : new { telegram }
        }, new JsonSerializerOptions
        {
            WriteIndented = true,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        });
    }

    internal static async Task<string> PrepareAsync(SshClientService ssh, Server server, WebApp app,
        IReadOnlyDictionary<string, string> values, CancellationToken ct)
    {
        var prefix = DockerCommandService.DockerPrefix(server);
        var name = app.Name;
        var appPath = $"/opt/devopstools/apps/{name}";
        var bindIp = Loopback;
        if (string.IsNullOrEmpty(app.Domain))
        {
            var wg = await ssh.RunCommandAsync(server, "ip -4 -o addr show dev wg0 2>/dev/null", ct);
            if (wg.ExitCode == 0 && Regex.IsMatch(wg.StdOut, @"\binet 10\.8\.0\.1/"))
                bindIp = WireGuardIp;
        }

        var uplink = (await ssh.RunCommandAsync(server,
            "ip -4 route get 1.1.1.1 | awk '{for(i=1;i<NF;i++) if ($i==\"dev\") {print $(i+1); exit}}'", ct)).StdOut.Trim();
        if (!Regex.IsMatch(uplink, @"\A[A-Za-z0-9_.-]{1,15}\z") || uplink is "lo" or "wg0")
            throw new InvalidOperationException("OpenClaw needs an IPv4 uplink for its isolated network.");

        await RunAsync(ssh, server,
            $"test -x /usr/sbin/nft && {prefix}systemctl cat docker.service >/dev/null",
            "OpenClaw requires nftables and a systemd-managed Docker service on the VM.", ct);
        if (app.Domain is not null)
        {
            await RunAsync(ssh, server, $"{prefix}docker inspect -f '{{{{.State.Running}}}}' {AppComposeGenerator.CaddyContainerName} | grep -qx true",
                "Enable SindriLab Auto-HTTPS on this VM before installing OpenClaw with a domain.", ct);
        }

        var network = NetworkName(name);
        var bridge = BridgeName(name);
        var label = "sindri.openclaw";
        var networkOwner = $"{{{{index .Labels \"{label}\"}}}}|{{{{index .Options \"com.docker.network.bridge.name\"}}}}";
        await RunAsync(ssh, server, $"""
            set -eu
            if ! {prefix}docker network inspect '{network}' >/dev/null 2>&1; then
              {prefix}docker network create --driver bridge --label '{label}={name}' \
                --opt 'com.docker.network.bridge.name={bridge}' \
                --opt 'com.docker.network.bridge.host_binding_ipv4=127.0.0.1' '{network}' >/dev/null
            fi
            test "$({prefix}docker network inspect -f '{networkOwner}' '{network}')" = '{name}|{bridge}'
            """, "Could not create or verify OpenClaw's dedicated bridge network.", ct);

        const string peers = "{{range .Containers}}{{println .Name}}{{end}}";
        await RunAsync(ssh, server,
            $"peers=$({prefix}docker network inspect -f '{peers}' '{network}') && " +
            $"! printf '%s\\n' \"$peers\" | grep -Fxv -e '' -e '{name}'" +
            (app.Domain is null ? "" : $" -e '{AppComposeGenerator.CaddyContainerName}'"),
            "OpenClaw's dedicated network has an unexpected container attached.", ct);

        var table = FirewallTable(name);
        var rules = GenerateFirewallRules(name, uplink, app.Domain is null ? bindIp : null);
        var firewallPath = $"/etc/{table}.nft";
        var unit = FirewallUnit(name);
        var service = GenerateServiceUnit(appPath, name, firewallPath);
        await RunAsync(ssh, server,
            $"{WriteRootFile(prefix, firewallPath, rules)} && " +
            $"{prefix}nft -c -f '{firewallPath}' && " +
            $"{WriteRootFile(prefix, $"/etc/systemd/system/{unit}", service)} && {prefix}systemctl daemon-reload",
            "Could not enforce OpenClaw's network rules. The gateway has not been started.", ct);

        if (app.Domain is not null)
        {
            await RunAsync(ssh, server, ConnectCaddyCommand(prefix, name),
                "Could not attach Caddy to OpenClaw's isolated network.", ct);
        }

        // Reuse a token from a failed/retried installation or an installation whose data was retained.
        var existing = await ssh.RunCommandAsync(server,
            $"if [ -f '{appPath}/.env' ]; then sed -n 's/^{GatewayToken}=//p' '{appPath}/.env'; fi", ct);
        var previousToken = existing.StdOut.Trim();
        var token = Regex.IsMatch(previousToken, @"\A[a-f0-9]{64}\z")
            ? previousToken : Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var env = $"{GatewayToken}={token}\n{ApiKey}={values["api_key"]}\n{BindIp}={bindIp}";
        env += $"\n{UiOrigin}={GetUrl(app, env)}";
        if (values["telegram_token"].Length > 0)
            env += $"\n{TelegramToken}={values["telegram_token"]}";

        var configPath = $"{appPath}/data/openclaw.json";
        var config = GenerateConfig(values);
        await RunAsync(ssh, server,
            $"umask 077; touch '{appPath}/.env' && chmod 600 '{appPath}/.env' && " +
            $"test ! -L '{appPath}/data' && {prefix}chmod 700 '{appPath}/data' && " +
            $"printf '%s' '{ToBase64(config)}' | base64 -d | " +
            $"{prefix}sh -c 'umask 077; test ! -L \"$1\" || exit 1; " +
            "if [ -e \"$1\" ]; then test -f \"$1\"; else (set -C; cat > \"$1\") && chown 1000:1000 \"$1\"; fi' " +
            $"sh '{configPath}' && {prefix}chown -h 1000:1000 '{appPath}/data'",
            "Could not prepare OpenClaw state and credential permissions.", ct);

        return env;
    }

    internal static async Task<string> ReconfigureAsync(
        SshClientService ssh,
        Server server,
        WebApp app,
        string env,
        CancellationToken ct)
    {
        var prefix = DockerCommandService.DockerPrefix(server);
        var name = app.Name;
        var appPath = $"/opt/devopstools/apps/{name}";
        var network = NetworkName(name);
        var caddy = AppComposeGenerator.CaddyContainerName;
        var bindIp = Loopback;

        if (app.Domain is null)
        {
            var wg = await ssh.RunCommandAsync(server, "ip -4 -o addr show dev wg0 2>/dev/null", ct);
            if (wg.ExitCode == 0 && Regex.IsMatch(wg.StdOut, @"\binet 10\.8\.0\.1/"))
                bindIp = WireGuardIp;
            await RunAsync(ssh, server,
                $"{prefix}docker network disconnect '{network}' '{caddy}' 2>/dev/null || true",
                "Could not detach Caddy from OpenClaw's isolated network.", ct);
        }
        else
        {
            await RunAsync(ssh, server,
                $"{prefix}docker inspect -f '{{{{.State.Running}}}}' '{caddy}' | grep -qx true",
                "Enable SindriLab Auto-HTTPS on this VM before configuring an OpenClaw domain.", ct);
        }

        var uplink = (await ssh.RunCommandAsync(server,
            "ip -4 route get 1.1.1.1 | awk '{for(i=1;i<NF;i++) if ($i==\"dev\") {print $(i+1); exit}}'", ct)).StdOut.Trim();
        if (!Regex.IsMatch(uplink, @"\A[A-Za-z0-9_.-]{1,15}\z") || uplink is "lo" or "wg0")
            throw new InvalidOperationException("OpenClaw needs an IPv4 uplink for its isolated network.");

        const string owner = "{{index .Labels \"sindri.openclaw\"}}";
        await RunAsync(ssh, server,
            $"test \"$({prefix}docker network inspect -f '{owner}' '{network}')\" = '{name}'",
            "OpenClaw's dedicated bridge network is missing or has an invalid owner.", ct);

        var table = FirewallTable(name);
        var firewallPath = $"/etc/{table}.nft";
        var rules = GenerateFirewallRules(name, uplink, app.Domain is null ? bindIp : null);
        var unit = FirewallUnit(name);
        await RunAsync(ssh, server,
            $"{WriteRootFile(prefix, firewallPath, rules)} && {prefix}nft -c -f '{firewallPath}' && " +
            $"{WriteRootFile(prefix, $"/etc/systemd/system/{unit}", GenerateServiceUnit(appPath, name, firewallPath))} && " +
            $"{prefix}systemctl daemon-reload",
            "Could not update OpenClaw's network isolation rules.", ct);

        if (app.Domain is not null)
        {
            await RunAsync(ssh, server, ConnectCaddyCommand(prefix, name),
                "Could not attach Caddy to OpenClaw's isolated network.", ct);
        }

        env = AppCatalogRegistry.UpsertEnvVar(env, BindIp, bindIp);
        return AppCatalogRegistry.UpsertEnvVar(env, UiOrigin, GetUrl(app, env));
    }

    private static string GenerateServiceUnit(string appPath, string name, string firewallPath) => $"""
        [Unit]
        Description=SindriLab network isolation for {name}
        Requires=docker.service
        After=docker.service nftables.service wg-quick@wg0.service
        PartOf=docker.service

        [Service]
        Type=oneshot
        RemainAfterExit=yes
        TimeoutStartSec=100
        ExecStartPre=/usr/sbin/nft -f {firewallPath}
        ExecStart=/usr/bin/docker compose --env-file {appPath}/.env -f {appPath}/docker-compose.yml up -d --no-build --remove-orphans --force-recreate --wait --wait-timeout 75
        ExecStop=/usr/bin/docker compose --env-file {appPath}/.env -f {appPath}/docker-compose.yml stop

        [Install]
        WantedBy=docker.service
        """;

    internal static string StartCommand(string prefix, string name) =>
        $"{prefix}systemctl restart '{FirewallUnit(name)}' && {prefix}systemctl enable '{FirewallUnit(name)}'";

    internal static string StopCommand(string prefix, string name)
    {
        var unit = FirewallUnit(name);
        return $"if [ -f '/etc/systemd/system/{unit}' ]; then {prefix}systemctl disable --now '{unit}' || exit 1; fi";
    }

    internal static string ConnectCaddyCommand(string prefix, string name)
    {
        var network = NetworkName(name);
        var caddy = AppComposeGenerator.CaddyContainerName;
        const string owner = "{{index .Labels \"sindri.openclaw\"}}";
        const string networks = "{{range $network, $config := .NetworkSettings.Networks}}{{$network}}{{println}}{{end}}";
        return $"test \"$({prefix}docker network inspect -f '{owner}' '{network}')\" = '{name}' && " +
            $"({prefix}docker network connect '{network}' '{caddy}' 2>/dev/null || " +
            $"{prefix}docker inspect -f '{networks}' '{caddy}' | grep -Fxq '{network}')";
    }

    internal static string CleanupCommand(string prefix, string name)
    {
        var network = NetworkName(name);
        var table = FirewallTable(name);
        var unit = FirewallUnit(name);
        var caddy = AppComposeGenerator.CaddyContainerName;
        const string owner = "{{index .Labels \"sindri.openclaw\"}}";
        return $"""
            if {prefix}docker network inspect '{network}' >/dev/null 2>&1; then
              test "$({prefix}docker network inspect -f '{owner}' '{network}')" = '{name}' || exit 1
              {prefix}docker network disconnect '{network}' '{caddy}' 2>/dev/null || true
              {prefix}docker network rm '{network}' >/dev/null || exit 1
            fi
            {prefix}rm -f '/etc/{table}.nft' '/etc/systemd/system/{unit}' || exit 1
            {prefix}systemctl daemon-reload || exit 1
            {prefix}nft delete table inet '{table}' 2>/dev/null || true
            {prefix}nft delete table bridge '{table}' 2>/dev/null || true
            """;
    }

    internal static string GenerateFirewallRules(string name, string uplink, string? bindIp)
    {
        var table = FirewallTable(name);
        var bridge = BridgeName(name);
        var ingress = bindIp switch
        {
            WireGuardIp => $"ip daddr {WireGuardIp} tcp dport {Port} iifname != \"wg0\" drop",
            Loopback => $"ip daddr {Loopback} tcp dport {Port} iifname != \"lo\" drop",
            _ => ""
        };
        return $$"""
            add table inet {{table}}
            flush table inet {{table}}
            table inet {{table}} {
                chain local_ingress {
                    type filter hook prerouting priority -150; policy accept;
                    {{ingress}}
                }
                chain host_input {
                    type filter hook input priority -5; policy accept;
                    iifname "{{bridge}}" ct state established,related accept
                    iifname "{{bridge}}" drop
                }
                chain egress {
                    type filter hook forward priority -5; policy accept;
                    iifname "{{bridge}}" ct state established,related accept
                    iifname "{{bridge}}" oifname "{{bridge}}" tcp dport {{Port}} accept
                    iifname "{{bridge}}" oifname != "{{uplink}}" drop
                    iifname "{{bridge}}" meta nfproto ipv6 drop
                    iifname "{{bridge}}" ip daddr { 0.0.0.0/8, 10.0.0.0/8, 100.64.0.0/10, 127.0.0.0/8, 169.254.0.0/16, 172.16.0.0/12, 192.168.0.0/16, 198.18.0.0/15, 224.0.0.0/4, 240.0.0.0/4 } drop
                }
            }
            add table bridge {{table}}
            flush table bridge {{table}}
            table bridge {{table}} {
                chain peer_egress {
                    type filter hook forward priority 0; policy accept;
                    meta ibrname "{{bridge}}" ether saddr {{MacAddress(name)}} ct state established,related accept
                    meta ibrname "{{bridge}}" ether saddr {{MacAddress(name)}} ether type != arp drop
                }
            }
            """;
    }

    private static string ToBase64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));

    private static string WriteRootFile(string prefix, string path, string content) =>
        $"printf '%s' '{ToBase64(content)}' | base64 -d | {prefix}tee '{path}' >/dev/null";

    private static async Task RunAsync(SshClientService ssh, Server server, string command, string error, CancellationToken ct)
    {
        if ((await ssh.RunCommandAsync(server, command, ct)).ExitCode != 0)
            throw new InvalidOperationException(error);
    }
}
