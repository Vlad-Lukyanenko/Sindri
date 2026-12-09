using System.Collections.Concurrent;
using System.Text.Json;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Audit;
using DevOpsTools.Api.Features.Overview;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace DevOpsTools.Api.Features.Servers;

[Authorize]
[ApiController]
[Route("api/servers/{id:guid}/init")]
public class ServerProvisioningController(
    AppDbContext db, ServerProvisioningService provisioning, IMemoryCache cache, IAuditService audit) : ControllerBase
{
    private static readonly JsonSerializerOptions StreamJson = new(JsonSerializerDefaults.Web);
    private static readonly ConcurrentDictionary<Guid, byte> ActiveServers = new();

    [HttpPost]
    public async Task<IActionResult> Init(Guid id, CancellationToken ct)
    {
        if (!ActiveServers.TryAdd(id, 0))
            return Conflict(new { error = "Server setup is already in progress." });

        try
        {
            var server = await db.Servers.FindAsync([id], ct);
            if (server is null)
                return NotFound(new { error = "Server not found." });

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
            cache.Remove(OverviewController.CacheKey);
            ActiveServers.TryRemove(id, out _);
        }
    }
}
