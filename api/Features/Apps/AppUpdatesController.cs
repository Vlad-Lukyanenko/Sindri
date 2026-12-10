using System.Text.Json;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Audit;
using DevOpsTools.Api.Features.Auth;
using DevOpsTools.Api.Features.Overview;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace DevOpsTools.Api.Features.Apps;

[Authorize]
[ApiController]
[Route("api/servers/{serverId:guid}/apps")]
public class AppUpdatesController(
    AppDbContext db,
    AppDeploymentLock deploymentLock,
    AppUpdateService updates,
    IMemoryCache cache,
    IAuditService audit) : ControllerBase
{
    private static readonly JsonSerializerOptions StreamJson = new(JsonSerializerDefaults.Web);

    [HttpGet("updates")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<List<AppUpdateStatus>>> List(Guid serverId, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        if (!await db.Servers.AnyAsync(server => server.Id == serverId && server.OwnerUserId == userId, ct))
            return NotFound(new { error = "Server not found." });

        return Ok(await updates.ListAsync(serverId, ct));
    }

    [HttpPost("check-updates")]
    public async Task<ActionResult<List<AppUpdateStatus>>> Check(Guid serverId, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var server = await db.Servers.FirstOrDefaultAsync(s => s.Id == serverId && s.OwnerUserId == userId, ct);
        if (server is null)
            return NotFound(new { error = "Server not found." });

        return Ok(await updates.CheckAsync(server, scheduled: false, ct));
    }

    [HttpPost("{appName}/update")]
    public async Task<IActionResult> Update(Guid serverId, string appName, CancellationToken ct)
    {
        if (!WebAppValidators.IsValidName(appName))
            return BadRequest(new { error = "Invalid application name." });

        var userId = User.GetRequiredUserId();
        var app = await db.WebApps.AsNoTracking().Include(item => item.Server)
            .SingleOrDefaultAsync(item => item.ServerId == serverId && item.Name == appName && item.Server.OwnerUserId == userId, ct);
        if (app is null)
            return NotFound(new { error = "Application not found." });

        using var operation = deploymentLock.TryAcquire(app.Id);
        if (operation is null || await deploymentLock.HasActiveDeploymentAsync(db, app.Id, ct))
            return Conflict(new { error = "Another operation is in progress for this application." });
        if (!await db.WebApps.AnyAsync(item => item.Id == app.Id, ct))
            return NotFound(new { error = "Application not found." });

        var status = await db.AppUpdateStatuses.SingleOrDefaultAsync(
            item => item.ServerId == serverId && item.AppName == appName, ct);
        if (status is not { HasUpdate: true })
            return Conflict(new { error = "No image update is available. Check for updates again." });

        Response.ContentType = "application/x-ndjson";
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Accel-Buffering"] = "no";
        HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

        // Finish the bounded remote operation if the browser disconnects during recreation.
        var updateCompleted = false;
        await updates.UpdateAsync(app.Server, app, status, async entry =>
        {
            if (ct.IsCancellationRequested)
                return;
            try
            {
                if (string.Equals(entry.Step, "result", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(entry.State, "completed", StringComparison.OrdinalIgnoreCase))
                {
                    updateCompleted = true;
                }

                await Response.WriteAsync(JsonSerializer.Serialize(entry, StreamJson) + "\n", ct);
                await Response.Body.FlushAsync(ct);
            }
            catch (Exception ex) when (ex is IOException || (ex is OperationCanceledException && ct.IsCancellationRequested))
            {
                // A disconnected client can reload the cached status after the operation finishes.
            }
        });
        OverviewController.InvalidateCache(cache, userId);

        if (updateCompleted)
        {
            await audit.LogAsync(new AuditEvent(
                AuditCategories.App,
                AuditActions.AppUpdate,
                AuditTargetTypes.Application,
                app.Id.ToString(),
                app.Name,
                $"Image updated to {status.ImageReference}"));
        }

        return new EmptyResult();
    }
}
