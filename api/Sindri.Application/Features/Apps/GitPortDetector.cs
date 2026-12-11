namespace Sindri.Application.Features.Apps;

internal static class GitPortDetector
{
    /// <summary>
    /// Resolves the effective container port: explicit ContainerPort, else the first exposed TCP port of the
    /// built image, else the EXPOSE directive of the Dockerfile, else 8080. Sets <see cref="WebApp.InternalPort"/>.
    /// </summary>
    public static async Task<int> ResolveAsync(
        ISshRunner ssh,
        Server server,
        WebApp app,
        string dockerPrefix,
        string image,
        string? dockerfileFullPath,
        CancellationToken ct)
    {
        int? detected = null;
        if (app.ContainerPort is not > 0)
        {
            try
            {
                var inspect = await ssh.RunCommandAsync(server, ContainerPortResolver.BuildInspectCommand(dockerPrefix, image), ct);
                if (inspect.ExitCode == 0)
                    detected = ContainerPortResolver.ParseExposedPorts(inspect.StdOut.Trim());

                if (detected is null && dockerfileFullPath is not null)
                {
                    var text = await ssh.ReadFileAsync(server, dockerfileFullPath, ct);
                    detected = ContainerPortResolver.ParseDockerfileExpose(text);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Detection is best-effort; fall back to the default port.
            }
        }

        app.InternalPort = ContainerPortResolver.Resolve(app.ContainerPort, detected);
        return app.InternalPort;
    }
}
