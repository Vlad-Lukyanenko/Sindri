using System.Text;
using DevOpsTools.Api.Data;

namespace DevOpsTools.Api.Features.Apps;

public static class AppComposeGenerator
{
    public const string SharedNetworkName = "devopstools-net";
    public const string CaddyContainerName = "devopstools-caddy";
    public const string CaddyInstallPath = "/opt/devopstools/system/caddy";

    public static string GetAppImageName(string appName) => $"sindri-app-{appName}";

    public static string BuildEnsureNetworkCommand(string dockerPrefix) =>
        $"{dockerPrefix}docker network inspect {SharedNetworkName} >/dev/null 2>&1 || {dockerPrefix}docker network create {SharedNetworkName}";

    public static string GenerateCaddyCompose() =>
        $$"""
        services:
          caddy:
            image: lucaslorentz/caddy-docker-proxy:ci-alpine
            container_name: {{CaddyContainerName}}
            restart: unless-stopped
            ports:
              - "80:80"
              - "443:443"
            volumes:
              - /var/run/docker.sock:/var/run/docker.sock
              - caddy_data:/data
            networks:
              - {{SharedNetworkName}}
            labels:
              sindri.managed: "true"
              sindri.system: "caddy"

        networks:
          {{SharedNetworkName}}:
            external: true

        volumes:
          caddy_data:
        """;

    public static string GenerateAppCompose(WebApp app)
    {
        var sb = new StringBuilder();
        sb.AppendLine("services:");
        sb.AppendLine($"  {app.Name}:");
        sb.AppendLine($"    image: {GetAppImageName(app.Name)}:latest");
        sb.AppendLine("    build:");
        sb.AppendLine("      context: .");
        sb.AppendLine($"      dockerfile: {YamlQuote(app.DockerfilePath)}");
        sb.AppendLine($"    container_name: {app.Name}");
        sb.AppendLine("    restart: unless-stopped");
        sb.AppendLine("    env_file:");
        sb.AppendLine("      - .env");
        sb.AppendLine("    networks:");
        sb.AppendLine($"      - {SharedNetworkName}");

        var domain = app.Domain?.Trim();
        if (string.IsNullOrEmpty(domain) && app.HostPort.HasValue)
        {
            sb.AppendLine("    ports:");
            sb.AppendLine($"      - \"{app.HostPort.Value}:{app.InternalPort}\"");
        }

        sb.AppendLine("    labels:");
        sb.AppendLine("      sindri.managed: \"true\"");
        sb.AppendLine($"      sindri.app: {YamlQuote(app.Name)}");
        if (!string.IsNullOrEmpty(domain))
        {
            sb.AppendLine($"      caddy: {YamlDoubleQuote(domain)}");
            sb.AppendLine($"      caddy.reverse_proxy: \"{{{{upstreams {app.InternalPort}}}}}\"");
        }

        sb.AppendLine();
        sb.AppendLine("networks:");
        sb.AppendLine($"  {SharedNetworkName}:");
        sb.AppendLine("    external: true");

        return sb.ToString();
    }

    private static string YamlQuote(string value) =>
        $"'{value.Replace("'", "''")}'";

    private static string YamlDoubleQuote(string value) =>
        $"\"{value.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";
}
