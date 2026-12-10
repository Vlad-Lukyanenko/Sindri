using Sindri.Infrastructure.Persistence;

namespace Sindri.Infrastructure.Docker;

/// <summary>
/// Single source of truth for the on-disk layout of a deployed application's Compose
/// file, working directory, .env and routing override. Used by backup/restore and the
/// stack inspector, and kept in sync with the deployment flows.
/// </summary>
internal static class AppDeploymentPaths
{
    public const string AppsRoot = "/opt/devopstools/apps";

    public static string AppPath(WebApp app) => $"{AppsRoot}/{app.Name}";

    /// <summary>Directory from which <c>docker compose ...</c> is invoked.</summary>
    public static string WorkingDirectory(WebApp app)
    {
        if (app.DeploymentMode == AppDeploymentMode.GitCompose)
        {
            var relative = CustomAppCompose.NormalizePath(app.ComposeFilePath);
            var relativeDir = Path.GetDirectoryName(relative.Replace('\\', '/'))?.Replace('\\', '/');
            return string.IsNullOrEmpty(relativeDir)
                ? $"{AppPath(app)}/repo"
                : $"{AppPath(app)}/repo/{relativeDir}";
        }

        return AppPath(app);
    }

    /// <summary>Absolute path of the application's effective docker-compose file.</summary>
    public static string ComposePath(WebApp app)
    {
        if (app.DeploymentMode == AppDeploymentMode.GitCompose)
        {
            var relative = CustomAppCompose.NormalizePath(app.ComposeFilePath);
            return $"{AppPath(app)}/repo/{relative}";
        }

        if (app.SourceType == "Catalog" || app.DeploymentMode == AppDeploymentMode.InlineCompose)
        {
            return $"{AppPath(app)}/docker-compose.yml";
        }

        return $"{AppPath(app)}/docker-compose.devopstools.yml";
    }

    /// <summary>
    /// Absolute path of the application's .env. For GitCompose apps this lives next to the
    /// Compose file inside the repository, mirroring how deployment writes it.
    /// </summary>
    public static string EnvPath(WebApp app)
    {
        if (app.DeploymentMode == AppDeploymentMode.GitCompose)
        {
            var compose = ComposePath(app);
            var dir = Path.GetDirectoryName(compose.Replace('\\', '/'))?.Replace('\\', '/');
            return string.IsNullOrEmpty(dir) ? $"{AppPath(app)}/.env" : $"{dir}/.env";
        }

        return $"{AppPath(app)}/.env";
    }

    /// <summary>Absolute path of the routing override file (only meaningful for GitCompose apps).</summary>
    public static string RoutingOverridePath(WebApp app) =>
        $"{AppPath(app)}/{CustomAppCompose.OverrideFileName}";

    /// <summary>
    /// Whether Compose invocation for this app must skip env interpolation by using an
    /// empty env file (OpenClaw manages its own env via systemd).
    /// </summary>
    public static bool SkipComposeEnv(WebApp app) => OpenClawCatalog.Matches(app);

    public static bool IsComposeMode(WebApp app) =>
        app.DeploymentMode is AppDeploymentMode.GitCompose or AppDeploymentMode.InlineCompose
        || app.SourceType == "Catalog";
}