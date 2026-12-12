using Sindri.Core.Models;
using Sindri.Infrastructure.Persistence;

namespace Sindri.Infrastructure.Docker;

/// <summary>
/// Single source of truth for the on-disk layout of a deployed application's Compose
/// file, working directory, .env and routing override. Used by backup/restore and the
/// stack inspector, and kept in sync with the deployment flows.
/// </summary>
public static class AppDeploymentPaths
{
    public const string BaseRoot = "/opt/devopstools";
    public const string AppsRoot = $"{BaseRoot}/apps";

    public static void ValidateAppName(WebApp app)
    {
        if (!WebAppValidators.IsValidName(app.Name))
        {
            throw new InvalidDataException($"Invalid application name '{app.Name}'.");
        }
    }

    public static string AppPath(WebApp app)
    {
        ValidateAppName(app);
        return $"{AppsRoot}/{app.Name}";
    }

    /// <summary>
    /// Ensures <paramref name="candidatePath"/> normalizes strictly inside <see cref="AppPath"/>
    /// (preventing path traversal via <c>..</c>, backslashes, or arbitrary rooted paths).
    /// </summary>
    public static string EnsurePathInsideApp(WebApp app, string? candidatePath)
    {
        if (string.IsNullOrWhiteSpace(candidatePath) || candidatePath.Contains('\0', StringComparison.Ordinal) || candidatePath.Any(char.IsControl))
        {
            throw new InvalidDataException("Manifest path is invalid.");
        }

        var appRoot = Path.GetFullPath(AppPath(app)).TrimEnd(Path.DirectorySeparatorChar);
        var normalizedCandidate = candidatePath.Replace('\\', '/');
        var full = Path.GetFullPath(normalizedCandidate);
        if (!full.StartsWith(appRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Path escapes the application directory.");
        }

        return full.Replace('\\', '/');
    }

    /// <summary>Directory from which <c>docker compose ...</c> is invoked.</summary>
    public static string WorkingDirectory(WebApp app)
    {
        if (app.DeploymentMode == AppDeploymentMode.GitCompose)
        {
            var compose = ComposePath(app);
            return Path.GetDirectoryName(compose.Replace('\\', '/'))?.Replace('\\', '/') ?? $"{AppPath(app)}/repo";
        }

        return AppPath(app);
    }

    /// <summary>Absolute path of the application's effective docker-compose file.</summary>
    public static string ComposePath(WebApp app)
    {
        if (app.DeploymentMode == AppDeploymentMode.GitCompose)
        {
            var relative = CustomAppCompose.NormalizePath(app.ComposeFilePath);
            var error = CustomAppCompose.Validate(AppDeploymentMode.GitCompose, relative, null, null, null);
            if (error is not null)
            {
                throw new InvalidDataException(error);
            }

            return EnsurePathInsideApp(app, $"{AppPath(app)}/repo/{relative}");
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