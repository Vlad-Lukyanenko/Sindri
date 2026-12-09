using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Apps;
using DevOpsTools.Api.Features.Containers;
using DevOpsTools.Api.Infrastructure.Ssh;
using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Features.Servers;

public record SwapSetupResult(bool Skipped, string Message, string Output);

public class ServerSetupService(AppDbContext db, SshClientService ssh)
{
    public async Task<SwapSetupResult> ConfigureSwapAsync(Server server, int sizeGb, bool automatic, CancellationToken ct)
    {
        var sudo = DockerCommandService.DockerPrefix(server);
        // Keep the manual action and initialization from creating swap at the same time.
        var command = $$"""
            {{sudo}}flock /run/lock/sindri-swap.lock sh -s -- {{sizeGb}} {{(automatic ? 1 : 0)}} <<'SINDRI_SWAP'
            set -eu
            export LC_ALL=C
            size_gb=$1
            automatic=$2
            swapfile=/swapfile
            active=$(swapon --show --noheadings --raw --output NAME)
            configured=$(awk '$1 !~ /^#/ && $3 == "swap" {print $1}' /etc/fstab)
            managed=false
            if [ -f "$swapfile" ] && [ ! -L "$swapfile" ] &&
               [ "$(blkid -p -s LABEL -o value "$swapfile" 2>/dev/null)" = sindri-swap ]; then
              managed=true
            fi

            active_file=false
            if printf '%s\n' "$active" | grep -Fxq "$swapfile"; then
              active_file=true
            fi
            persisted=false
            if printf '%s\n' "$configured" | grep -Fxq "$swapfile"; then
              persisted=true
            fi

            if [ "$automatic" = 1 ]; then
              ram=$(free -m | awk '/^Mem:/ {print $2}')
              case "$ram" in
                ''|*[!0-9]*) echo "Could not read total RAM from free -m." >&2; exit 1 ;;
              esac

              # A previous run may have enabled our swap but stopped before updating fstab.
              if ! { "$managed" && "$active_file" && ! "$persisted"; }; then
                if [ -n "$active" ]; then
                  echo "Swap is already active."; exit 42
                fi
                if [ -n "$configured" ]; then
                  echo "Swap is already configured in /etc/fstab."; exit 42
                fi
                if [ "$ram" -ge 4096 ]; then
                  echo "RAM is at least 4 GB (${ram} MB detected)."; exit 42
                fi
              fi
            elif [ -n "$active" ]; then
              echo "Swap is already active."; exit 42
            fi

            created=false
            if ! { [ "$automatic" = 1 ] && "$managed"; }; then
              if [ -e "$swapfile" ] || [ -L "$swapfile" ]; then
                echo "/swapfile already exists on this server."
                if [ "$automatic" = 1 ]; then exit 1; fi
                exit 42
              fi

              available=$(df -P -B1 / | awk 'NR==2 {print $(NF-2)}')
              if [ "$available" -lt "$(( (size_gb + 1) * 1024 * 1024 * 1024 ))" ]; then
                echo "Not enough free disk space on / (need at least $((size_gb + 1)) GB)."
                if [ "$automatic" = 1 ]; then exit 1; fi
                exit 42
              fi

              # Publish the file only after allocation and formatting succeed.
              tmp=$(mktemp /swapfile.sindri.XXXXXX)
              trap 'rm -f -- "$tmp"' EXIT
              trap 'exit 1' HUP INT TERM
              dd if=/dev/zero of="$tmp" bs=1M count="$((size_gb * 1024))" status=none
              mkswap -L sindri-swap "$tmp" >&2
              mv -Tn -- "$tmp" "$swapfile"
              if [ -e "$tmp" ]; then
                echo "/swapfile was created by another process." >&2; exit 1
              fi
              created=true
            fi

            if ! "$active_file"; then
              swapon "$swapfile"
            fi
            printf 'vm.swappiness=10\n' > /etc/sysctl.d/99-sindri-swap.conf
            sysctl -p /etc/sysctl.d/99-sindri-swap.conf >&2
            if ! "$persisted"; then
              printf '\n/swapfile none swap sw 0 0\n' >> /etc/fstab
            fi
            if "$created"; then
              echo "$size_gb GB swap file created, enabled, and persisted."
            else
              echo "Existing SindriLab swap file enabled and persisted."
            fi
            SINDRI_SWAP
            """;

        var result = await ssh.RunCommandAsync(server, command, ct);
        if (result.ExitCode is not (0 or 42))
            throw new InvalidOperationException(FormatCommandError("Failed to configure swap", result));

        return new SwapSetupResult(result.ExitCode == 42, result.StdOut.Trim(), result.StdErr.Trim());
    }

    public async Task<SshCommandResult> EnableUfwAsync(Server server, CancellationToken ct)
    {
        if (server.Port is < 1 or > 65535)
            throw new InvalidOperationException($"Invalid SSH port ({server.Port}).");

        var sudo = DockerCommandService.DockerPrefix(server);
        var ufwCmd = $"""
            export LC_ALL=C
            set -e
            if ! command -v ufw >/dev/null 2>&1; then
              {sudo}apt-get update
              {sudo}env DEBIAN_FRONTEND=noninteractive apt-get install -y ufw
            fi
            {sudo}ufw allow {server.Port}/tcp
            {sudo}ufw allow 80/tcp
            {sudo}ufw allow 443/tcp
            {sudo}ufw default deny incoming
            {sudo}ufw default allow outgoing
            status=$({sudo}ufw status)
            if ! printf '%s\n' "$status" | grep -q '^Status: active$'; then
              {sudo}ufw --force enable
            fi
            """;

        var result = await ssh.RunCommandAsync(server, ufwCmd, ct);
        if (result.ExitCode != 0)
            throw new InvalidOperationException(FormatCommandError("Failed to enable UFW", result));

        return result;
    }

    public async Task EnableCaddyAsync(Server server, CancellationToken ct)
    {
        var prefix = DockerCommandService.DockerPrefix(server);
        var netResult = await ssh.RunCommandAsync(server, AppComposeGenerator.BuildEnsureNetworkCommand(prefix), ct);
        if (netResult.ExitCode != 0)
        {
            throw new InvalidOperationException(FormatCommandError("Failed to ensure Docker network", netResult));
        }

        var installPath = AppComposeGenerator.CaddyInstallPath;
        var composePath = $"{installPath}/docker-compose.yml";
        var isRoot = string.Equals(server.Username, "root", StringComparison.Ordinal);
        var safeUser = server.Username.Replace("'", "'\\''");
        var mkdirCmd = isRoot
            ? $"mkdir -p '{installPath}'"
            : $"sudo -n mkdir -p '{installPath}' && sudo -n chown -R '{safeUser}':'{safeUser}' '{installPath}'";

        var mkdirResult = await ssh.RunCommandAsync(server, mkdirCmd, ct);
        if (mkdirResult.ExitCode != 0)
        {
            throw new InvalidOperationException(FormatCommandError($"Failed to create {installPath}", mkdirResult));
        }

        await ssh.WriteFileAsync(server, composePath, AppComposeGenerator.GenerateCaddyCompose(), ct);

        var upCmd = $"{prefix}docker compose --progress plain -f '{composePath}' up -d";
        var upResult = await ssh.RunCommandAsync(server, upCmd, ct);
        if (upResult.ExitCode != 0)
        {
            throw new InvalidOperationException(FormatCommandError("Caddy startup failed", upResult));
        }

        // If sindri-vpn-net already exists, attach Caddy so optional custom domains for VPN-private apps (e.g. AdGuard Home) can route cleanly
        await ssh.RunCommandAsync(
            server,
            $"if {prefix}docker network inspect {AppComposeGenerator.VpnNetworkName} >/dev/null 2>&1; then {AppComposeGenerator.BuildConnectCaddyToVpnNetworkCommand(prefix)}; fi",
            ct);

        var openClawApps = await db.WebApps.AsNoTracking()
            .Where(a => a.ServerId == server.Id && a.SourceType == "Catalog" && a.TemplateId == OpenClawCatalog.Id && a.Domain != null)
            .Select(a => a.Name)
            .ToListAsync(ct);
        foreach (var name in openClawApps.Where(WebAppValidators.IsValidName))
        {
            var attach = await ssh.RunCommandAsync(server, OpenClawCatalog.ConnectCaddyCommand(prefix, name), ct);
            if (attach.ExitCode != 0)
                throw new InvalidOperationException(FormatCommandError($"Could not reconnect Caddy to the isolated network for {name}", attach));
        }

        var running = await ssh.RunCommandAsync(server,
            $"{prefix}docker inspect -f '{{{{.State.Running}}}}' {AppComposeGenerator.CaddyContainerName}", ct);
        if (running.ExitCode != 0 || running.StdOut.Trim() != "true")
            throw new InvalidOperationException("The Caddy container did not stay running. Check its Docker logs.");

        server.CaddyEnabled = true;
        await db.SaveChangesAsync(ct);
    }

    private static string FormatCommandError(string message, SshCommandResult result)
    {
        var detail = string.IsNullOrWhiteSpace(result.StdErr) ? result.StdOut.Trim() : result.StdErr.Trim();
        return string.IsNullOrWhiteSpace(detail) ? $"{message} (exit {result.ExitCode})." : $"{message}: {detail}";
    }
}
