using System.Text;

namespace Sindri.Infrastructure.Docker;

public sealed partial class PanelDeployment
{
    private const string ResultFile = ".sindri-redeploy-result";

    public async Task ActivateAsync(Server server, Stage stage, string domain, bool detached, StringBuilder logs, CancellationToken ct)
    {
        var sudo = server.Username == "root" ? "" : "sudo -n ";
        var docker = DockerCommandService.DockerPrefix(server) + "docker";
        var setup = server.Username == "root" ? "" : $"{sudo}chown -- {Quote(server.Username)} {InstallPath}";
        var secondaryPort = server.Port == 22 ? "" :
            $"{sudo}ufw allow from 172.16.0.0/12 to any port {server.Port} comment 'SindriLab Docker SSH'";
        var composeFiles = "-f docker-compose.yml" + (stage.Production ? " -f docker-compose.production.yml" : "");
        var command = $$$"""
            set -eu
            stage={{{stage.Path}}}
            state={{{stage.StatePath}}}
            work={{{InstallPath}}}
            finish() {
              code=$?
              trap - EXIT
              set +e
              if [ -f "$state/activate.log" ] && [ -w "$work" ]; then
                install -m 600 -- "$state/activate.log" "$state/redeploy.log"
                mv -fT -- "$state/redeploy.log" "$work/redeploy.log"
              fi
              rm -rf -- "$stage" "$state"
              if [ "{{{(detached ? "true" : "false")}}}" = true ] && [ -w "$work" ]; then
                printf '%s %s\n' '{{{stage.Id:N}}}' "$code" > "$work/{{{ResultFile}}}.{{{stage.Id:N}}}.tmp"
                mv -fT -- "$work/{{{ResultFile}}}.{{{stage.Id:N}}}.tmp" "$work/{{{ResultFile}}}.{{{stage.Id:N}}}"
              fi
              exit "$code"
            }
            trap finish EXIT
            trap 'exit 1' HUP INT TERM
            {{{sudo}}}mkdir -p -- "$work"
            {{{setup}}}
            cd "$work"
            exec 9<.
            flock -x 9
            current=$({{{docker}}} inspect -f '{{.Id}}' sindrilab-panel 2>/dev/null || true)
            if [ "$current" != {{{Quote(stage.ContainerId)}}} ]; then
              echo 'The running panel changed during the build. Start the update again.' >&2
              exit 1
            fi

            if command -v ufw >/dev/null 2>&1 && {{{sudo}}}ufw status 2>/dev/null | grep -qi 'Status: active'; then
              {{{sudo}}}ufw allow from 172.16.0.0/12 to any port 22 comment 'SindriLab Docker SSH'
              {{{secondaryPort}}}
            fi

            if [ -f .env ] && ! {{{sudo}}}cmp -s .env "$state/original.env"; then
              echo 'The panel .env changed during the build. Start the update again.' >&2
              exit 1
            fi
            echo 'Synchronizing the built checkout...'
            {{{sudo}}}rsync -a --checksum --safe-links --no-owner --no-group --delay-updates \
              --exclude='/.env' --exclude='/.env.*' --exclude='/.sindri-*' --exclude='/redeploy.log' \
              --exclude='[Dd]ata' --exclude='[Cc]addy*' --exclude='[Ss][Ss][Ll]' --exclude='[Tt][Ll][Ss]' \
              --exclude='[Cc]erts' --exclude='[Cc]ertificates' --exclude='letsencrypt' --exclude='*.crt' --exclude='*.pem' \
              --exclude='*.key' --exclude='*.cer' --exclude='*.p12' --exclude='*.pfx' --exclude='*.conf' --exclude='*.caddy' \
              -- "$stage/" "$work/"
            if [ ! -e .env ] && [ ! -L .env ]; then
              install -m 600 -- "$state/panel.env" .env
            elif [ -s "$state/additions.env" ]; then
              # Append only the keys newly generated at build time; existing values and
              # line order are preserved, so a concurrent manual edit of an unrelated key
              # before the flock is not clobbered.
              {{{sudo}}}cat -- "$state/additions.env" >> .env
            fi
            install -m 600 -- "$state/image.yml" "$work/.sindri-image.{{{stage.Id:N}}}.tmp"
            mv -fT -- "$work/.sindri-image.{{{stage.Id:N}}}.tmp" "$work/.sindri-image.yml"
            mkdir -p -- data

            echo 'Starting the already built panel image...'
            {{{sudo}}}env SINDRI_DOMAIN={{{Quote(domain)}}} SINDRI_PUBLIC_URL={{{Quote($"https://{domain}")}}} docker compose --progress plain --env-file .env -p {{{Quote(stage.Project)}}} {{{composeFiles}}} -f .sindri-image.yml up -d --no-build --pull never --remove-orphans --wait --wait-timeout 60
            """;

        SshCommandResult result;
        if (detached)
        {
            var script = $"{stage.StatePath}/activate.sh";
            await ssh.WritePrivateFileAsync(server, script, command, ct);
            var launch = Quote($"umask 077; sleep 3; exec /bin/bash {script} >{stage.StatePath}/activate.log 2>&1");
            result = await ssh.RunCommandAsync(server, $$"""
                if [ -d /run/systemd/system ] && command -v systemd-run >/dev/null 2>&1 &&
                    {{sudo}}systemd-run --quiet --collect --unit=sindrilab-redeploy-{{stage.Id:N}} --uid="$(id -u)" /bin/sh -c {{launch}}; then
                  exit 0
                fi
                command -v setsid >/dev/null 2>&1 || exit 1
                nohup setsid /bin/sh -c {{launch}} </dev/null >/dev/null 2>&1 &
                """, ct);
        }
        else
        {
            result = await ssh.RunCommandAsync(server, $"/bin/bash -c {Quote(command)}", ct);
        }

        AppendOutput(logs, result);
        EnsureSucceeded(result, detached ? "Could not schedule the panel restart." : "Could not start the built panel image.");
    }

    public async Task<bool?> ReadResultAsync(Server server, Guid id, CancellationToken ct)
    {
        var path = $"{InstallPath}/{ResultFile}.{id:N}";
        var result = await ssh.ReadFileAsync(server, path, ct);
        return result?.Trim() switch
        {
            var value when value == $"{id:N} 0" => true,
            var value when value?.StartsWith($"{id:N} ", StringComparison.Ordinal) == true => false,
            _ => null
        };
    }
}
