using System.Text;
using Sindri.Core.Abstractions;
using Sindri.Core.Entities;
using Sindri.Core.Models;

namespace Sindri.Infrastructure.Docker;

public sealed class AppHostOperations(ISshRunner ssh) : IAppHostOperations
{
    public string BuildAtomicRecreateCommand(string prefix, string containerName, string composePath) =>
        string.Join('\n',
        [
            "trap '' HUP",
            "tmp_log=$(mktemp)",
            "(",
            "  trap '' HUP",
            $"  {prefix}docker rm -f '{containerName}' >/dev/null 2>&1 || true",
            $"  {prefix}docker compose --progress plain -f '{composePath}' up -d --no-build --remove-orphans --force-recreate",
            ") </dev/null >\"$tmp_log\" 2>&1",
            "rc=$?",
            "cat \"$tmp_log\" 2>/dev/null || true",
            "rm -f \"$tmp_log\" 2>/dev/null || true",
            "exit $rc"
        ]);

    public async Task WriteCatalogEnvAsync(
        Server server,
        string templateId,
        string path,
        string content,
        CancellationToken ct = default)
    {
        if (DeveloperToolsCatalog.Matches(templateId))
        {
            var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(content));
            var write = await ssh.RunCommandAsync(server,
                $"umask 077; tmp=$(mktemp '{path}.XXXXXX') || exit 1; " +
                $"""trap 'rm -f "$tmp"' EXIT; printf '%s' '{encoded}' | base64 -d > "$tmp" && mv -f "$tmp" '{path}'""", ct);
            if (write.ExitCode != 0)
                throw new InvalidOperationException("Failed to write the application environment file.");
            return;
        }

        if (templateId == AppCatalogRegistry.PicoShareTemplateId)
        {
            // Compose loads .env for interpolation. Quote literal passphrases including $, # and quotes.
            content = string.Join('\n', AppCatalogRegistry.ParseEnvVars(content).Select(entry =>
                $"{entry.Key}=\"{entry.Value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("$", "$$")}\""));
        }

        if (AppCatalogRegistry.IsSharingTemplate(templateId))
        {
            var permissions = await ssh.RunCommandAsync(server, $"umask 077; touch '{path}' && chmod 600 '{path}'", ct);
            if (permissions.ExitCode != 0)
                throw new InvalidOperationException("Failed to prepare the application environment file.");
        }

        await ssh.WriteFileAsync(server, path, content, ct);
        if (!AppCatalogRegistry.IsSharingTemplate(templateId))
            await ssh.RunCommandAsync(server, $"chmod 600 '{path}'", ct);
    }

    public async Task<string?> ReloadCaddyAsync(Server server, CancellationToken ct = default)
    {
        var prefix = DockerCommandService.DockerPrefix(server);
        var caddy = AppComposeGenerator.CaddyContainerName;
        var result = await ssh.RunCommandAsync(server,
            $"if {prefix}docker inspect -f '{{{{.State.Running}}}}' '{caddy}' 2>/dev/null | grep -qx true && " +
            $"{prefix}docker exec '{caddy}' test -f /etc/caddy/Caddyfile; then " +
            $"{prefix}docker exec '{caddy}' caddy reload --config /etc/caddy/Caddyfile; fi", ct);
        return result.ExitCode == 0
            ? null
            : $"Configuration was applied, but Caddy could not be reloaded: {result.StdErr.Trim()}";
    }

    public async Task<IReadOnlyList<string>> ApplyUfwRulesAsync(
        Server server,
        IReadOnlyList<(int HostPort, string Protocol)> ports,
        bool allow,
        CancellationToken ct = default)
    {
        var sudo = DockerCommandService.DockerPrefix(server);
        var statusResult = await ssh.RunCommandAsync(
            server,
            $"if {sudo}ufw status 2>/dev/null | grep -q 'Status: active'; then echo ACTIVE; else echo INACTIVE; fi",
            ct);

        if (!string.Equals(statusResult.StdOut.Trim(), "ACTIVE", StringComparison.Ordinal))
        {
            return [];
        }

        var applied = new List<string>(ports.Count);
        foreach (var port in ports)
        {
            var proto = string.Equals(port.Protocol, "udp", StringComparison.OrdinalIgnoreCase) ? "udp" : "tcp";
            var ruleCmd = allow
                ? $"{sudo}ufw allow {port.HostPort}/{proto} >/dev/null 2>&1 || true"
                : $"{sudo}ufw delete allow {port.HostPort}/{proto} >/dev/null 2>&1 || true";
            await ssh.RunCommandAsync(server, ruleCmd, ct);
            applied.Add($"{port.HostPort}/{proto}");
        }

        return applied;
    }

    public async Task<bool> IsAdGuardConfiguredAsync(Server server, WebApp adGuardApp, CancellationToken ct = default)
    {
        if (!server.DockerInstalled || !WebAppValidators.IsValidName(adGuardApp.Name))
        {
            return false;
        }

        try
        {
            var configFile = $"/opt/devopstools/apps/{adGuardApp.Name}/conf/AdGuardHome.yaml";
            var check = await ssh.RunCommandAsync(
                server,
                $"if [ -f '{configFile}' ]; then echo YES; else echo NO; fi",
                ct);
            return string.Equals(check.StdOut.Trim(), "YES", StringComparison.Ordinal);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Leave unconfigured when host is temporarily unreachable
            return false;
        }
    }

    public async Task<bool> IsCaddyRunningAsync(Server server, CancellationToken ct = default)
    {
        var prefix = DockerCommandService.DockerPrefix(server);
        var caddy = await ssh.RunCommandAsync(server,
            $"{prefix}docker inspect -f '{{{{.State.Running}}}}' {AppComposeGenerator.CaddyContainerName}", ct);
        return caddy.ExitCode == 0 && caddy.StdOut.Trim() == "true";
    }

    public async Task SeedForgejoAdminAsync(
        Server server,
        string name,
        string composePath,
        string envPath,
        string envContent,
        string email,
        CancellationToken ct = default)
    {
        var prefix = DockerCommandService.DockerPrefix(server);
        var cli = new Ssh.ShellCommandBuilder()
            .Add($"{prefix}docker compose")
            .Flag("--env-file", envPath)
            .Flag("-f", composePath)
            .Add("exec -T -u git")
            .Arg(name)
            .Add("forgejo admin user")
            .Build();
        var username = AppCatalogRegistry.GetEnvVar(envContent, DeveloperToolsCatalog.ForgejoAdminUsername)!;
        var password = AppCatalogRegistry.GetEnvVar(envContent, DeveloperToolsCatalog.ForgejoAdminPassword)!;
        var createCmd = new Ssh.ShellCommandBuilder()
            .Add(cli)
            .Add("create")
            .Flag("--username", username)
            .Flag("--password", password)
            .Flag("--email", email)
            .Add("--admin --must-change-password=false")
            .Build();
        var create = await ssh.RunCommandAsync(server, createCmd, ct);
        if (create.ExitCode == 0)
            return;

        var admins = await ssh.RunCommandAsync(server, $"{cli} list --admin", ct);
        if (admins.ExitCode == 0 && admins.StdOut.Split('\n').Any(line =>
        {
            var columns = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            return columns.Length > 1 && int.TryParse(columns[0], out _) &&
                string.Equals(columns[1], username, StringComparison.OrdinalIgnoreCase);
        }))
            return;

        // Avoid including CLI output in deployment history because it could contain credentials.
        throw new InvalidOperationException("Could not create the Forgejo administrator. Check the username and email and retry the installation.");
    }
}
