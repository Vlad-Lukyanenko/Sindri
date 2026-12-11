using System.Globalization;
using System.Security.Cryptography;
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
            await ssh.WritePrivateFileAsync(server, $"{stage.StatePath}/new.env",
                BuildSelfHostEnvContent(domain, publicUrl, smtpOptions.Value), ct);

            var command = $$$"""
                set -eu
                export LC_ALL=C GIT_TERMINAL_PROMPT=0
                stage={{{stage.Path}}}
                state={{{stage.StatePath}}}
                work={{{InstallPath}}}
                keep_stage=false
                trap 'if [ "$keep_stage" = false ]; then rm -rf -- "$stage" "$state"; fi' EXIT
                trap 'exit 1' HUP INT TERM

                if ! command -v git >/dev/null 2>&1 || ! command -v rsync >/dev/null 2>&1; then
                  {{{sudo}}}env DEBIAN_FRONTEND=noninteractive apt-get update -qq
                  {{{sudo}}}env DEBIAN_FRONTEND=noninteractive apt-get install -y -qq git rsync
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
                if [ -f "$work/.env" ]; then
                  {{{sudo}}}cat -- "$work/.env" > "$state/panel.env"
                else
                  cp -- "$state/new.env" "$state/panel.env"
                fi
                if ! grep -qE '^ConnectionStrings__DefaultConnection=' "$state/panel.env"; then
                  grep -E '^(POSTGRES_DB|POSTGRES_USER|POSTGRES_PASSWORD|ConnectionStrings__DefaultConnection)=' "$state/new.env" >> "$state/panel.env"
                fi
                chmod 600 "$state/panel.env"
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

    private static string BuildSelfHostEnvContent(
        string domain,
        string publicUrl,
        SmtpOptions smtp)
    {
        var dbName = "sindri";
        var dbUser = "sindri";
        var dbPassword = Convert.ToBase64String(RandomNumberGenerator.GetBytes(18))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

        var updates = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["SINDRI_DOMAIN"] = domain,
            ["SINDRI_PUBLIC_URL"] = publicUrl,
            ["POSTGRES_DB"] = dbName,
            ["POSTGRES_USER"] = dbUser,
            ["POSTGRES_PASSWORD"] = dbPassword,
            ["ConnectionStrings__DefaultConnection"] =
                $"Host=postgres;Port=5432;Database={dbName};Username={dbUser};Password={dbPassword}",
        };

        if (!string.IsNullOrWhiteSpace(smtp.FromEmail) || !string.IsNullOrWhiteSpace(smtp.Username))
        {
            if (!string.IsNullOrWhiteSpace(smtp.Host))
            {
                updates["SMTP_HOST"] = smtp.Host.Trim();
            }
            if (smtp.Port > 0)
            {
                updates["SMTP_PORT"] = smtp.Port.ToString(CultureInfo.InvariantCulture);
            }
            updates["SMTP_USE_SSL"] = smtp.UseSsl ? "true" : "false";
            if (!string.IsNullOrWhiteSpace(smtp.Username))
            {
                updates["SMTP_USERNAME"] = smtp.Username.Trim();
            }
            if (!string.IsNullOrWhiteSpace(smtp.Password))
            {
                updates["SMTP_PASSWORD"] = smtp.Password;
            }
            if (!string.IsNullOrWhiteSpace(smtp.FromEmail))
            {
                updates["SMTP_FROM_EMAIL"] = smtp.FromEmail.Trim();
            }
            if (!string.IsNullOrWhiteSpace(smtp.FromName))
            {
                updates["SMTP_FROM_NAME"] = smtp.FromName.Trim();
            }
        }

        return string.Join('\n', updates.Select(update =>
            $"{update.Key}={update.Value.Replace("\r", "").Replace("\n", "")}")) + "\n";
    }

}

public sealed class PanelDeploymentException(string message, bool invalidSource = false, string? commitHash = null) : Exception(message)
{
    public bool InvalidSource { get; } = invalidSource;
    public string? CommitHash { get; } = commitHash;
}
