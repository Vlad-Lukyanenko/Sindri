using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Containers;
using DevOpsTools.Api.Infrastructure.Ssh;

namespace DevOpsTools.Api.Features.Servers;

public record ServerInitEvent(string Step, string State, string Message);

public class ServerProvisioningService(
    AppDbContext db, SshClientService ssh, DockerCommandService docker, ServerSetupService setup)
{
    public async Task RunAsync(Server server, Func<ServerInitEvent, Task> report, CancellationToken ct)
    {
        (string Name, string RunningMessage, Func<Task<ServerInitEvent>> Run)[] steps =
        [
            ("docker", "Detecting CPU architecture and checking Docker.", async () =>
            {
                server.Architecture = await ServerArchitecture.DetectAsync(ssh, server, ct);
                await db.SaveChangesAsync(ct);

                var wasRunning = await docker.EnsureRunningAsync(server, ct);
                server.DockerInstalled = true;
                await db.SaveChangesAsync(ct);
                var message = wasRunning ? "Docker is already running." : "Docker is running.";
                if (server.Architecture is null)
                    message += " CPU architecture could not be recognized.";

                return new("docker", wasRunning ? "skipped" : "completed", message);
            }),
            ("swap", "Checking total RAM and configured swap.", async () =>
            {
                var swap = await setup.ConfigureSwapAsync(server, 2, automatic: true, ct);
                return new("swap", swap.Skipped ? "skipped" : "completed", swap.Message);
            }),
            ("ufw", "Configuring firewall rules and enabling UFW.", async () =>
            {
                await setup.EnableUfwAsync(server, ct);
                return new("ufw", "completed", $"UFW enabled with TCP ports {server.Port}, 80, and 443 allowed.");
            }),
            ("caddy", "Starting the managed Caddy reverse proxy.", async () =>
            {
                await setup.EnableCaddyAsync(server, ct);
                return new("caddy", "completed", "Caddy is running on ports 80 and 443.");
            }),
        ];

        foreach (var step in steps)
            await report(new(step.Name, "pending", "Waiting to start."));

        foreach (var step in steps)
        {
            ct.ThrowIfCancellationRequested();
            await report(new(step.Name, "running", step.RunningMessage));

            ServerInitEvent result;
            try
            {
                result = await step.Run();
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                var detail = ex.Message.Trim();
                if (detail.Length > 600)
                    detail = detail[..600] + "…";

                await report(new(step.Name, "failed", detail));
                await report(new("result", "failed", "Server setup stopped. You can run Init Server again."));
                return;
            }

            await report(result);
        }

        await report(new("result", "completed", "Server setup complete."));
    }
}
