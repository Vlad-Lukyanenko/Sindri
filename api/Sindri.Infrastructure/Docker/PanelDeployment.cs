using System.Text;
using System.Text.Json;
using Sindri.Infrastructure.Email;
using Sindri.Infrastructure.Ssh;

namespace Sindri.Infrastructure.Docker;

public sealed partial class PanelDeployment(SshClientService ssh, IOptions<SmtpOptions> smtpOptions, ILogger<PanelDeployment> logger)
{
    private const string InstallPath = "/opt/sindrilab";

    public sealed record Stage(Guid Id, string? CommitHash, string ContainerId, bool Running, string Project, bool Production)
    {
        public string Path => $"/tmp/sindri-redeploy-{Id:N}";
        public string StatePath => $"{Path}.state";
        public string Image => $"sindrilab-panel:redeploy-{Id:N}";
    }

    public async Task<Stage> BuildAsync(
        Server server, Guid operationId, string repoUrl, string branch, string domain, StringBuilder logs, CancellationToken ct)
    {
        var stage = new Stage(operationId, null, "", false, "sindrilab", false);
        var sudo = server.Username == "root" ? "" : "sudo -n ";
        var docker = DockerCommandService.DockerPrefix(server) + "docker";
        var publicUrl = $"https://{domain}";
        try
        {
            var createStage = await ssh.RunCommandAsync(server, $"umask 077 && mkdir -- {stage.Path} {stage.StatePath}", ct);
            EnsureSucceeded(createStage, "Could not create the panel staging directory.");

            // new.env holds the template (no generated secrets yet); original.env is a
            // byte-for-byte snapshot of the live .env used for the concurrency check, and
            // panel.env is the *merged* content handed to `docker compose build/config`.
            var template = BuildTemplateEnvContent(domain, publicUrl, smtpOptions.Value);
            await ssh.WritePrivateFileAsync(server, $"{stage.StatePath}/new.env", template, ct);

            var command = $$$"""
                set -eu
                export LC_ALL=C GIT_TERMINAL_PROMPT=0
                stage={{{stage.Path}}}
                state={{{stage.StatePath}}}
                work={{{InstallPath}}}
                keep_stage=false
                trap 'if [ "$keep_stage" = false ]; then rm -rf -- "$stage" "$state"; fi' EXIT
                trap 'exit 1' HUP INT TERM

                if ! command -v git >/dev/null 2>&1 || ! command -v rsync >/dev/null 2>&1 || ! command -v openssl >/dev/null 2>&1; then
                  {{{sudo}}}env DEBIAN_FRONTEND=noninteractive apt-get update -qq
                  {{{sudo}}}env DEBIAN_FRONTEND=noninteractive apt-get install -y -qq git rsync openssl
                fi

                echo "Cloning the selected branch into staging..."
                git clone --depth 1 --branch {{{Quote(branch)}}} -- {{{Quote(repoUrl)}}} "$stage"
                cd "$stage"
                if [ ! -f Dockerfile ] || [ -L Dockerfile ] || [ ! -f docker-compose.yml ] || [ -L docker-compose.yml ]; then
                  echo "The repository must contain a Dockerfile and docker-compose.yml at its root." >&2
                  exit 42
                fi

                commit=$(git rev-parse HEAD)
                printf '===SINDRI_COMMIT===%s\n' "$commit"

                # Reconcile the live .env *before* snapshotting the reference, under the
                # same flock activation uses, so the deploy's own additive change (missing
                # keys + a generated POSTGRES_PASSWORD) can never trip the "changed during
                # the build" check. Existing values — especially POSTGRES_PASSWORD — are
                # never overwritten; only missing keys are appended.
                exec 8<"$work" 2>/dev/null || exec 8</dev/null
                flock -x 8
                : > "$state/additions.env"
                if [ -f "$work/.env" ]; then
                  base_env="$work/.env"
                else
                  # First deploy: no live .env yet, so seed a fresh one from the template.
                  base_env="$state/panel.env"
                  : > "$state/panel.env"
                fi

                # Collect the keys that are still missing (template keys plus, when absent,
                # a generated POSTGRES_PASSWORD).
                while IFS= read -r line; do
                  key=${line%%=*}
                  case "$key" in
                    ''|'#'*) continue ;;
                    POSTGRES_PASSWORD) continue ;;
                  esac
                  if [ -n "$key" ] && [ -n "${line#*=}" ] && ! {{{sudo}}}grep -qE "^${key}=.+$" "$base_env"; then
                    printf '%s\n' "$line" >> "$state/additions.env"
                  fi
                done < "$state/new.env"

                # Guarantee a connection-ready PostgreSQL password for the build, without
                # ever replacing an already-present one. Equivalent to `openssl rand -hex 24`
                # (URL/connection-string safe: no ; = $ or quotes).
                pg_pass=$({{{sudo}}}grep -E '^POSTGRES_PASSWORD=.+$' "$base_env" | tail -n 1 | cut -d= -f2-)
                if [ -z "$pg_pass" ]; then
                  newpg=$(openssl rand -hex 24 2>/dev/null || head -c 24 /dev/urandom | od -An -tx1 | tr -d ' \n')
                  printf 'POSTGRES_PASSWORD=%s\n' "$newpg" >> "$state/additions.env"
                fi

                if [ "$base_env" = "$work/.env" ]; then
                  # Apply the additions to the live env right now, before the snapshot.
                  {{{sudo}}}tee -a -- "$work/.env" < "$state/additions.env" >/dev/null
                  # original.env -> byte-for-byte snapshot of the reconciled live .env
                  #                (the concurrency check); panel.env -> the same content
                  #                handed to `docker compose build/config`.
                  {{{sudo}}}cat -- "$work/.env" > "$state/original.env"
                  cp -- "$state/original.env" "$state/panel.env"
                else
                  # panel.env is the full seed (template + generated password); activation
                  # installs it into /opt/sindrilab/.env on first deploy.
                  cp -- "$state/additions.env" "$state/panel.env"
                  : > "$state/original.env"
                fi
                flock -u 8

                chmod 600 "$state/panel.env" "$state/original.env" "$state/additions.env"
                if {{{docker}}} inspect sindrilab-panel > /dev/null 2>"$state/inspect.err"; then
                  container=$({{{docker}}} inspect -f '{{.Id}}' sindrilab-panel)
                  running=$({{{docker}}} inspect -f '{{.State.Running}}' sindrilab-panel)
                  project=$({{{docker}}} inspect -f '{{index .Config.Labels "com.docker.compose.project"}}' sindrilab-panel)
                  printf '===SINDRI_CONTAINER===%s\n===SINDRI_RUNNING===%s\n===SINDRI_PROJECT===%s\n' "$container" "$running" "$project"
                  {{{docker}}} inspect -f '{{if index .NetworkSettings.Networks "{{{AppComposeGenerator.SharedNetworkName}}}"}}===SINDRI_PROXY_NETWORK===true{{end}}{{if index .Config.Labels "caddy"}}{{println}}===SINDRI_PROXY_LABEL===true{{end}}' sindrilab-panel
                elif ! grep -qi 'no such' "$state/inspect.err"; then
                  cat "$state/inspect.err" >&2
                  exit 1
                fi
                project=${project:-sindrilab}

                set -- -f docker-compose.yml
                if [ -f docker-compose.production.yml ]; then
                  set -- "$@" -f docker-compose.production.yml
                  echo '===SINDRI_PRODUCTION===true'
                fi
                SINDRI_DOMAIN={{{Quote(domain)}}}
                SINDRI_PUBLIC_URL={{{Quote(publicUrl)}}}
                export SINDRI_DOMAIN SINDRI_PUBLIC_URL
                printf 'services:\n  sindrilab:\n    image: {{{stage.Image}}}\n    labels:\n      sindri.panel.commit: "%s"\n' "$commit" > "$state/image.yml"

                echo "Building the panel image while the running container stays online..."
                {{{sudo}}}env SINDRI_DOMAIN="$SINDRI_DOMAIN" SINDRI_PUBLIC_URL="$SINDRI_PUBLIC_URL" docker compose --progress plain --env-file "$state/panel.env" -p "$project" "$@" -f "$state/image.yml" build
                if ! {{{docker}}} image inspect {{{stage.Image}}} >/dev/null 2>&1; then
                  echo 'The Compose configuration must build the sindrilab service.' >&2
                  exit 42
                fi

                echo "Pre-pulling the PostgreSQL image so the swap needs no network..."
                {{{sudo}}}env SINDRI_DOMAIN="$SINDRI_DOMAIN" SINDRI_PUBLIC_URL="$SINDRI_PUBLIC_URL" docker compose --progress plain --env-file "$state/panel.env" -p "$project" "$@" -f "$state/image.yml" pull postgres >/dev/null 2>&1 || true

                keep_stage=true
                """;

            var result = await ssh.RunCommandAsync(server, $"/bin/bash -c {Quote(command)}", ct);
            AppendOutput(logs, result);
            if (result.ExitCode == 42)
                throw new PanelDeploymentException("The selected repository must contain a Dockerfile and docker-compose.yml and build the sindrilab service.", true);
            if (result.ExitCode != 0)
                throw new PanelDeploymentException("Panel preparation or build failed. The running panel was left online.",
                    commitHash: ReadMarker(result.StdOut, "COMMIT"));

            var project = ReadMarker(result.StdOut, "PROJECT");
            stage = stage with
            {
                CommitHash = ReadMarker(result.StdOut, "COMMIT"),
                ContainerId = ReadMarker(result.StdOut, "CONTAINER") ?? "",
                Running = ReadMarker(result.StdOut, "RUNNING") == "true",
                Project = string.IsNullOrEmpty(project) ? "sindrilab" : project,
                Production = ReadMarker(result.StdOut, "PRODUCTION") == "true"
            };
            await VerifyRoutingAsync(server, stage, domain,
                ReadMarker(result.StdOut, "PROXY_NETWORK") == "true",
                ReadMarker(result.StdOut, "PROXY_LABEL") == "true", ct);
            return stage;
        }
        catch
        {
            await CleanupAsync(server, operationId);
            throw;
        }
    }

    private async Task VerifyRoutingAsync(Server server, Stage stage, string domain,
        bool preserveNetwork, bool preserveLabel, CancellationToken ct)
    {
        if (!preserveNetwork && !preserveLabel)
            return;

        var files = "-f docker-compose.yml" + (stage.Production ? " -f docker-compose.production.yml" : "");
        var dockerPrefix = DockerCommandService.DockerPrefix(server);
        var result = await ssh.RunCommandAsync(server,
            $"cd {stage.Path} && {dockerPrefix}env SINDRI_DOMAIN={Quote(domain)} SINDRI_PUBLIC_URL={Quote($"https://{domain}")} " +
            $"docker compose --env-file {stage.StatePath}/panel.env -p {Quote(stage.Project)} " +
            $"{files} -f {stage.StatePath}/image.yml config --format json", ct);
        // The resolved configuration can contain credentials. Only the routing checks belong in the logs.
        EnsureSucceeded(result, "Could not verify the new panel's Compose routing. The running panel was left online.");
        ValidateRouting(result.StdOut, domain, preserveNetwork, preserveLabel);
    }

    internal static void ValidateRouting(string composeJson, string domain, bool preserveNetwork, bool preserveLabel)
    {
        using var config = JsonDocument.Parse(composeJson);
        var panel = config.RootElement.GetProperty("services").GetProperty("sindrilab");
        if (preserveNetwork &&
            (!panel.TryGetProperty("networks", out var attachedNetworks) ||
             !config.RootElement.TryGetProperty("networks", out var networks) ||
             !attachedNetworks.EnumerateObject().Any(network =>
                 networks.TryGetProperty(network.Name, out var definition) &&
                 definition.TryGetProperty("name", out var name) &&
                 name.GetString() == AppComposeGenerator.SharedNetworkName)))
        {
            throw new PanelDeploymentException("The selected Compose configuration would disconnect the panel from the Caddy network. The running panel was left online.", true);
        }

        if (preserveLabel &&
            (!panel.TryGetProperty("labels", out var labels) ||
             !labels.TryGetProperty("caddy", out var label) ||
             !string.Equals(label.GetString(), domain, StringComparison.OrdinalIgnoreCase) ||
             !labels.TryGetProperty("caddy.reverse_proxy", out var upstream) ||
             string.IsNullOrWhiteSpace(upstream.GetString())))
        {
            throw new PanelDeploymentException("The selected Compose configuration would remove the panel's Caddy route. The running panel was left online.", true);
        }
    }

    public async Task CleanupAsync(Server server, Guid id)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            await ssh.RunCommandAsync(server, $"rm -rf -- /tmp/sindri-redeploy-{id:N} /tmp/sindri-redeploy-{id:N}.state", timeout.Token);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not clean panel staging for operation {OperationId}.", id);
        }
    }

    internal static string Quote(string value) => "'" + value.Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    private static string? ReadMarker(string output, string name) =>
        output.Split('\n').LastOrDefault(line => line.StartsWith($"===SINDRI_{name}===", StringComparison.Ordinal))
            ?.Split("===", 3)[2].Trim();

    internal static void AppendOutput(StringBuilder logs, SshCommandResult result)
    {
        foreach (var line in result.StdOut.Split('\n'))
        {
            if (line.Length > 0 && !line.StartsWith("===SINDRI_", StringComparison.Ordinal))
                logs.AppendLine(line.TrimEnd('\r'));
        }
        if (!string.IsNullOrWhiteSpace(result.StdErr))
            logs.AppendLine(result.StdErr.Trim());
    }

    private static void EnsureSucceeded(SshCommandResult result, string message)
    {
        if (result.ExitCode != 0)
            throw new PanelDeploymentException(message);
    }

}

public sealed class PanelDeploymentException(string message, bool invalidSource = false, string? commitHash = null) : Exception(message)
{
    public bool InvalidSource { get; } = invalidSource;
    public string? CommitHash { get; } = commitHash;
}
