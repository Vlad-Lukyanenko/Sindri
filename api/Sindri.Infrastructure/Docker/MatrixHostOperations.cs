using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sindri.Core.Abstractions;
using Sindri.Core.Entities;
using Sindri.Core.Models;

namespace Sindri.Infrastructure.Docker;

public sealed class MatrixHostOperations(ISshRunner ssh) : IMatrixHostOperations
{
    private static readonly JsonSerializerOptions MatrixJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private sealed record UpdatedConfigJson(bool SearchAllUsers, bool DisableFederation);

    public async Task<string?> ResolveRunningSynapseContainerAsync(
        Server server,
        string? preferredAppName,
        CancellationToken ct = default)
    {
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

            if (!string.IsNullOrEmpty(preferredAppName) &&
                string.Equals(name, preferredAppName, StringComparison.OrdinalIgnoreCase))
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
        return WebAppValidators.IsValidContainerName(containerName) ? containerName : null;
    }

    public async Task<string?> ReadServerNameFromHomeserverAsync(
        Server server,
        string containerName,
        CancellationToken ct = default)
    {
        var prefix = DockerCommandService.DockerPrefix(server);
        var extractCmd =
            $"{prefix}docker exec '{containerName}' python3 -c \"import re; txt=open('/data/homeserver.yaml').read(); m=re.search(r'(?m)^[ \\t]*server_name:[ \\t]*[\\\"\\x27]?([^\\\"\\x27#\\r\\n]+)', txt); print(m.group(1).strip() if m else '')\"";
        var extractRes = await ssh.RunCommandAsync(server, extractCmd, ct);
        if (extractRes.ExitCode == 0 && !string.IsNullOrWhiteSpace(extractRes.StdOut))
        {
            return extractRes.StdOut.Trim();
        }

        return null;
    }

    public async Task<IReadOnlyList<MatrixUserRecord>> QueryUsersAsync(
        Server server,
        string containerName,
        CancellationToken ct = default)
    {
        var prefix = DockerCommandService.DockerPrefix(server);
        var queryCmd =
            $"{prefix}docker exec '{containerName}' python3 -c \"import sqlite3, json; conn=sqlite3.connect('file:/data/homeserver.db?mode=ro', uri=True); rows=conn.execute('SELECT name, admin, deactivated FROM users ORDER BY creation_ts').fetchall(); conn.close(); print(json.dumps([{{'name': r[0], 'admin': bool(r[1]), 'deactivated': bool(r[2])}} for r in rows]))\"";

        var queryRes = await ssh.RunCommandAsync(server, queryCmd, ct);
        if (queryRes.ExitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(queryRes.StdErr)
                ? $"Failed to query Matrix users database (exit {queryRes.ExitCode})."
                : queryRes.StdErr.Trim();
            throw new InvalidOperationException(err);
        }

        var jsonPayload = queryRes.StdOut
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault(line => line.StartsWith('[') && line.EndsWith(']'))
            ?? queryRes.StdOut.Trim();

        if (string.IsNullOrWhiteSpace(jsonPayload))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<MatrixUserRecord>>(jsonPayload, MatrixJsonOptions) ?? [];
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("Failed to parse Matrix user list returned by Synapse.");
        }
    }

    public async Task<MatrixStateSnapshot> ReadStateAsync(
        Server server,
        string containerName,
        CancellationToken ct = default)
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
            return new MatrixStateSnapshot(false, false, false);
        }

        return ParseJsonLine<MatrixStateSnapshot>(readRes.StdOut)
            ?? new MatrixStateSnapshot(false, false, false);
    }

    public async Task<MatrixCallsState> GetCallsStatusAsync(
        Server server,
        bool msc4140Enabled,
        CancellationToken ct = default)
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
            return new MatrixCallsState(false, "not_installed");
        }

        var bothRunning =
            string.Equals(liveKitState, "running", StringComparison.Ordinal) &&
            string.Equals(lkJwtState, "running", StringComparison.Ordinal);

        if (bothRunning)
        {
            return new MatrixCallsState(msc4140Enabled, "running");
        }

        return new MatrixCallsState(false, "stopped");
    }

    public async Task<(bool SearchAllUsers, bool DisableFederation)> UpdateHomeserverConfigAsync(
        Server server,
        string containerName,
        bool searchAllUsers,
        bool disableFederation,
        CancellationToken ct = default)
    {
        var prefix = DockerCommandService.DockerPrefix(server);
        var searchAllPy = searchAllUsers ? "True" : "False";
        var disableFedPy = disableFederation ? "True" : "False";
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

        var updateCmd = $"{prefix}docker exec '{containerName}' python3 -c '{updatePy}'";
        var updateRes = await ssh.RunCommandAsync(server, updateCmd, ct);
        if (updateRes.ExitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(updateRes.StdErr)
                ? $"Failed to update Matrix Synapse configuration (exit {updateRes.ExitCode})."
                : updateRes.StdErr.Trim();
            throw new InvalidOperationException(err);
        }

        var parsed = ParseJsonLine<UpdatedConfigJson>(updateRes.StdOut);
        return parsed is not null
            ? (parsed.SearchAllUsers, parsed.DisableFederation)
            : (searchAllUsers, disableFederation);
    }

    public async Task RestartSynapseContainerAsync(
        Server server,
        string containerName,
        string fallbackErrorMessage,
        CancellationToken ct = default)
    {
        var prefix = DockerCommandService.DockerPrefix(server);
        var restartRes = await ssh.RunCommandAsync(server, $"{prefix}docker restart '{containerName}'", ct);
        if (restartRes.ExitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(restartRes.StdErr)
                ? $"{fallbackErrorMessage} (exit {restartRes.ExitCode})."
                : restartRes.StdErr.Trim();
            throw new InvalidOperationException(err);
        }
    }

    public async Task<MatrixCaddyMode> DetectCaddyModeAsync(
        Server server,
        CancellationToken ct = default)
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

    public async Task<string> ResolveMatrixDockerNetworkAsync(
        Server server,
        string matrixContainerName,
        string? caddyContainerName,
        CancellationToken ct = default)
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

    public async Task<(bool Success, string? Error)> ConfigureSynapseCallsFlagsAsync(
        Server server,
        string containerName,
        bool enable,
        CancellationToken ct = default)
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

    public async Task<MatrixRtcProvisionResult> ProvisionMatrixRtcStackAsync(
        Server server,
        string matrixDomain,
        string dockerNetwork,
        MatrixCaddyMode caddyMode,
        CancellationToken ct = default)
    {
        var prefix = DockerCommandService.DockerPrefix(server);
        var isRoot = string.Equals(server.Username, "root", StringComparison.OrdinalIgnoreCase);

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
            return new MatrixRtcProvisionResult(false, false, err);
        }

        var envPath = $"{rtcDir}/.env";
        var existingEnvRes = await ssh.RunCommandAsync(server, $"cat '{envPath}' 2>/dev/null || true", ct);
        var existingEnv = existingEnvRes.ExitCode == 0 ? existingEnvRes.StdOut : string.Empty;
        var liveKitKey = AppCatalogRegistry.GetEnvVar(existingEnv, "LIVEKIT_KEY")?.Trim();
        var liveKitSecret = AppCatalogRegistry.GetEnvVar(existingEnv, "LIVEKIT_SECRET")?.Trim();
        var reusedCredentials = true;

        if (string.IsNullOrWhiteSpace(liveKitKey) || string.IsNullOrWhiteSpace(liveKitSecret))
        {
            reusedCredentials = false;
            liveKitKey = $"lk_sindri_{Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant()}";
            liveKitSecret = GenerateAlphanumericSecret(32);
            var envContent = $"LIVEKIT_KEY={liveKitKey}\nLIVEKIT_SECRET={liveKitSecret}\n";
            await ssh.WriteFileAsync(server, envPath, envContent, ct);
            await ssh.RunCommandAsync(server, $"chmod 600 '{envPath}'", ct);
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
            return new MatrixRtcProvisionResult(false, reusedCredentials, err);
        }

        return new MatrixRtcProvisionResult(true, reusedCredentials, null);
    }

    public async Task<bool> AllowMatrixRtcUfwPortsAsync(Server server, CancellationToken ct = default)
    {
        var isRoot = string.Equals(server.Username, "root", StringComparison.OrdinalIgnoreCase);
        var sudo = isRoot ? string.Empty : "sudo -n ";
        var ufwStatusRes = await ssh.RunCommandAsync(
            server,
            $"if {sudo}ufw status 2>/dev/null | grep -q 'Status: active'; then echo ACTIVE; else echo INACTIVE; fi",
            ct);
        if (!string.Equals(ufwStatusRes.StdOut.Trim(), "ACTIVE", StringComparison.Ordinal))
        {
            return false;
        }

        await ssh.RunCommandAsync(server, $"{sudo}ufw allow 7881/tcp >/dev/null 2>&1 || true", ct);
        await ssh.RunCommandAsync(server, $"{sudo}ufw allow 50100:50200/udp >/dev/null 2>&1 || true", ct);
        return true;
    }

    public async Task<(bool Success, string? Error)> TearDownMatrixRtcStackAsync(
        Server server,
        CancellationToken ct = default)
    {
        var prefix = DockerCommandService.DockerPrefix(server);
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
            return (false, err);
        }

        return (true, null);
    }

    public async Task<MatrixCaddyApplyResult> ApplyMatrixRtcCaddyConfigAsync(
        Server server,
        MatrixCaddyMode caddyMode,
        MatrixContainerTarget target,
        string matrixDomain,
        bool enable,
        CancellationToken ct = default)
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
                return new MatrixCaddyApplyResult(false, string.Empty, err);
            }

            var originalContent = readRes.StdOut;
            var updatedContent = MatrixCaddyfileEditor.UpdateMatrixRtcCaddyfile(originalContent, matrixDomain, enable);
            if (updatedContent is null)
            {
                return new MatrixCaddyApplyResult(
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
                return new MatrixCaddyApplyResult(false, string.Empty, err);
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
                return new MatrixCaddyApplyResult(false, string.Empty, err);
            }

            var summary = enable
                ? $"Updated /etc/caddy/Caddyfile for '{matrixDomain}' with MatrixRTC routes and reloaded Caddy."
                : $"Removed MatrixRTC block from /etc/caddy/Caddyfile and reloaded Caddy.";
            return new MatrixCaddyApplyResult(true, summary, null);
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
            return new MatrixCaddyApplyResult(true, summary, null);
        }

        return new MatrixCaddyApplyResult(true, "No Caddy instance detected on this server; skipped Caddyfile update.", null);
    }

    public async Task<MatrixRegisterUserOutcome> RegisterUserAsync(
        Server server,
        string containerName,
        string username,
        string password,
        bool isAdmin,
        string matrixId,
        CancellationToken ct = default)
    {
        var prefix = DockerCommandService.DockerPrefix(server);
        var escapedUser = AppCatalogRegistry.EscapeSingleQuotes(username);
        var escapedPass = AppCatalogRegistry.EscapeSingleQuotes(password);
        var adminFlag = isAdmin ? "--admin" : "--no-admin";
        var registerCmd =
            $"{prefix}docker exec '{containerName}' register_new_matrix_user -u '{escapedUser}' -p '{escapedPass}' {adminFlag} -c /data/homeserver.yaml http://localhost:8008";

        var registerRes = await ssh.RunCommandAsync(server, registerCmd, ct);
        if (registerRes.ExitCode == 0)
        {
            return new MatrixRegisterUserOutcome(true, false, null);
        }

        var combined = $"{registerRes.StdOut}\n{registerRes.StdErr}";
        if (combined.Contains("User ID already taken", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("already exists", StringComparison.OrdinalIgnoreCase))
        {
            return new MatrixRegisterUserOutcome(false, true, $"User '{matrixId}' already exists.");
        }

        var rawErr = string.IsNullOrWhiteSpace(registerRes.StdErr)
            ? registerRes.StdOut.Trim()
            : registerRes.StdErr.Trim();
        var safeErr = string.IsNullOrWhiteSpace(rawErr)
            ? $"Failed to create Matrix user '{matrixId}' (exit {registerRes.ExitCode})."
            : rawErr.Replace(password, "[REDACTED]", StringComparison.Ordinal);

        return new MatrixRegisterUserOutcome(false, false, safeErr);
    }

    private static T? ParseJsonLine<T>(string? stdOut) where T : class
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
            return JsonSerializer.Deserialize<T>(jsonLine, MatrixJsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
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
}
