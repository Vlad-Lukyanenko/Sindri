using System.Collections.Concurrent;
using System.Text.Json;
using DevOpsTools.Api.Features.Audit;
using DevOpsTools.Api.Features.Auth;
using DevOpsTools.Api.Features.Overview;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace DevOpsTools.Api.Features.Servers;

[Authorize]
[ApiController]
[Route("api/servers/{id:guid}/init")]
public class ServerProvisioningController(
    AppDbContext db,
    ServerProvisioningService provisioning,
    SshClientService ssh,
    ResourceAuthorizationService authz,
    IMemoryCache cache,
    IAuditService audit) : ControllerBase
{
    private static readonly JsonSerializerOptions StreamJson = new(JsonSerializerDefaults.Web);
    private static readonly ConcurrentDictionary<Guid, byte> ActiveServers = new();

    [HttpPost]
    public async Task<IActionResult> Init(Guid id, CancellationToken ct)
    {
        var actor = User.ToActorContext(HttpContext);
        var userId = actor.UserId;
        Server server;
        try
        {
            server = await authz.RequireOwnedServerAsync(actor, id, checkHost: true, checkRemoteMachine: true, ct);
        }
        catch (NotFoundException)
        {
            return NotFound(new { error = "Server not found." });
        }
        catch (HostGuardException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = ex.Message });
        }
        catch (HostResolutionException ex)
        {
            return BadRequest(new { error = ex.Message });
        }

        if (!ActiveServers.TryAdd(id, 0))
            return Conflict(new { error = "Server setup is already in progress." });

        try
        {
            // Re-check the OS live so a stale or missing value cannot bypass the gate.
            try
            {
                var os = await ServerOs.DetectAsync(ssh, server, ct);
                server.OsInfo = os.Name;
                server.OsCompatibility = os.Compatibility.ToString();
                await db.SaveChangesAsync(ct);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // SSH problems are reported by the setup steps; fall back to the stored value.
            }

            if (server.OsCompatibility == nameof(OsCompatibility.Unsupported))
                return BadRequest(new { error = ServerOs.UnsupportedMessage });

            Response.ContentType = "application/x-ndjson";
            Response.Headers.CacheControl = "no-store";
            Response.Headers["X-Accel-Buffering"] = "no";
            HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

            var setupCompleted = false;
            await provisioning.RunAsync(server, async entry =>
            {
                if (string.Equals(entry.Step, "result", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(entry.State, "completed", StringComparison.OrdinalIgnoreCase))
                {
                    setupCompleted = true;
                }

                await Response.WriteAsync(JsonSerializer.Serialize(entry, StreamJson) + "\n", ct);
                await Response.Body.FlushAsync(ct);
            }, ct);

            if (setupCompleted)
            {
                await audit.LogAsync(new AuditEvent(
                    AuditCategories.Server,
                    AuditActions.ServerInit,
                    AuditTargetTypes.Server,
                    server.Id.ToString(),
                    server.Name,
                    "Docker, UFW firewall, and Caddy were set up over SSH."));
            }

            return new EmptyResult();
        }
        finally
        {
            OverviewController.InvalidateCache(cache, userId);
            ActiveServers.TryRemove(id, out _);
        }
    }
}
