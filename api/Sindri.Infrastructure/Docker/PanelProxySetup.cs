using System.Text;
using Sindri.Infrastructure.Ssh;

namespace Sindri.Infrastructure.Docker;

public sealed class PanelProxySetup(SshClientService ssh)
{
    public async Task EnsureAsync(Server server, string domain, StringBuilder logs, CancellationToken ct)
    {
        var isRoot = server.Username == "root";
        var sudo = isRoot ? "" : "sudo -n ";
        var dockerPrefix = DockerCommandService.DockerPrefix(server);
        var safeDomain = PanelDeployment.Quote(domain);
        var safeUser = PanelDeployment.Quote(server.Username);
        var publicUrl = $"https://{domain}";
        var network = await ssh.RunCommandAsync(server, AppComposeGenerator.BuildEnsureNetworkCommand(dockerPrefix), ct);
        if (network.ExitCode != 0)
            throw new InvalidOperationException("Could not prepare the Caddy network.");

        var caddyCheck = await ssh.RunCommandAsync(
            server,
            $"{dockerPrefix}docker inspect -f '{{{{.State.Running}}}}' {AppComposeGenerator.CaddyContainerName} 2>/dev/null || echo false",
            ct);
        var hasManagedCaddy = string.Equals(caddyCheck.StdOut.Trim(), "true", StringComparison.OrdinalIgnoreCase);

        if (hasManagedCaddy)
        {
            await ssh.RunCommandAsync(
                server,
                $"{dockerPrefix}docker network connect {AppComposeGenerator.SharedNetworkName} {AppComposeGenerator.CaddyContainerName} 2>/dev/null || true",
                ct);
            logs.AppendLine($"Managed Caddy proxy ({AppComposeGenerator.CaddyContainerName}) is active; container labels route {publicUrl} -> sindrilab-panel:8080 with flush_interval -1 (WebSocket/SSE enabled).");
        }
        else
        {
            var standaloneCaddyCheck = await ssh.RunCommandAsync(
                server,
                $"{dockerPrefix}docker ps --filter status=running --format '{{{{.Names}}}}|{{{{.Image}}}}' | grep -i 'caddy' | head -n 1 || true",
                ct);

            var standaloneLine = standaloneCaddyCheck.StdOut.Trim();
            if (!string.IsNullOrWhiteSpace(standaloneLine))
            {
                var parts = standaloneLine.Split('|', 2);
                var caddyContainer = parts[0].Trim();
                var caddyImage = parts.Length > 1 ? parts[1].Trim() : string.Empty;

                if (!ContainerIdValidator.IsValid(caddyContainer))
                {
                    var err = $"Detected Caddy container name '{caddyContainer}' is invalid.";
                    throw new InvalidOperationException(err);
                }

                await ssh.RunCommandAsync(
                    server,
                    $"{dockerPrefix}docker network connect {AppComposeGenerator.SharedNetworkName} {caddyContainer} 2>/dev/null || true",
                    ct);

                if (caddyImage.Contains("caddy-docker-proxy", StringComparison.OrdinalIgnoreCase))
                {
                    logs.AppendLine($"Detected caddy-docker-proxy container '{caddyContainer}'; connected to {AppComposeGenerator.SharedNetworkName} for automatic label discovery.");
                }
                else
                {
                    var caddyBlock = $$"""

                        {{domain}} {
                            reverse_proxy sindrilab-panel:8080 {
                                flush_interval -1
                                header_up Host {host}
                                header_up X-Real-IP {remote_host}
                                header_up X-Forwarded-For {remote_host}
                                header_up X-Forwarded-Proto {scheme}
                            }
                        }
                        """;
                    var caddyBlockB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(caddyBlock + "\n"));

                    var updateCaddyCmd = $$$"""
                        set -e
                        CADDYFILE_SRC=$({{{dockerPrefix}}}docker inspect -f '{{range .Mounts}}{{if eq .Destination "/etc/caddy/Caddyfile"}}{{.Source}}{{end}}{{end}}' {{{caddyContainer}}} 2>/dev/null || true)
                        if [ -n "$CADDYFILE_SRC" ] && [ -f "$CADDYFILE_SRC" ]; then
                          if ! grep -qF {{{safeDomain}}} "$CADDYFILE_SRC"; then
                            printf '%s' '{{{caddyBlockB64}}}' | base64 -d | {{{sudo}}}tee -a "$CADDYFILE_SRC" >/dev/null
                          fi
                        else
                          if ! {{{dockerPrefix}}}docker exec {{{caddyContainer}}} grep -qF {{{safeDomain}}} /etc/caddy/Caddyfile 2>/dev/null; then
                            printf '%s' '{{{caddyBlockB64}}}' | base64 -d | {{{dockerPrefix}}}docker exec -i {{{caddyContainer}}} sh -c 'cat >> /etc/caddy/Caddyfile'
                          fi
                        fi
                        {{{dockerPrefix}}}docker exec {{{caddyContainer}}} caddy reload --config /etc/caddy/Caddyfile
                        """;

                    var caddyReload = await ssh.RunCommandAsync(server, updateCaddyCmd, ct);
                    PanelDeployment.AppendOutput(logs, caddyReload);
                    if (caddyReload.ExitCode != 0)
                    {
                        var err = !string.IsNullOrWhiteSpace(caddyReload.StdErr)
                            ? $"Caddy reload failed: {caddyReload.StdErr.Trim()}"
                            : $"Caddy reload failed (exit {caddyReload.ExitCode}).";

                        throw new InvalidOperationException(err);
                    }
                }
            }
            else
            {
                // No Caddy running yet — deploy SindriLab's managed Caddy Auto-HTTPS container
                var installPath = AppComposeGenerator.CaddyInstallPath;
                var composePath = $"{installPath}/docker-compose.yml";
                var mkdirCmd = isRoot
                    ? $"mkdir -p '{installPath}'"
                    : $"sudo -n mkdir -p '{installPath}' && sudo -n chown -R {safeUser}:{safeUser} '{installPath}'";

                var mkdirRes = await ssh.RunCommandAsync(server, mkdirCmd, ct);
                if (mkdirRes.ExitCode != 0)
                {
                    var err = $"Failed to create {installPath}: {mkdirRes.StdErr.Trim()}";
                    throw new InvalidOperationException(err);
                }

                await ssh.WriteFileAsync(server, composePath, AppComposeGenerator.GenerateCaddyCompose(), ct);
                var caddyUp = await ssh.RunCommandAsync(
                    server,
                    $"{dockerPrefix}docker compose --progress plain -f '{composePath}' up -d",
                    ct);
                PanelDeployment.AppendOutput(logs, caddyUp);
                if (caddyUp.ExitCode != 0)
                {
                    var err = !string.IsNullOrWhiteSpace(caddyUp.StdErr)
                        ? $"Failed to start Caddy Auto-HTTPS: {caddyUp.StdErr.Trim()}"
                        : $"Failed to start Caddy Auto-HTTPS (exit {caddyUp.ExitCode}).";
                    throw new InvalidOperationException(err);
                }
            }
        }
    }
}
