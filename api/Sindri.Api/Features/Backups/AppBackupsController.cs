using System.Security.Claims;
using System.Text.Json;
using DevOpsTools.Api.Features.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace DevOpsTools.Api.Features.Backups;

[Authorize]
[ApiController]
[Route("api/apps/{appId:guid}/backups")]
public class AppBackupsController(
    AppBackupHandler handler,
    AppBackupService backupService,
    RestoreAppBackupHandler restoreHandler,
    IAuditService audit) : ControllerBase
{
    private Guid CurrentUserId => User.GetRequiredUserId();
    private static readonly JsonSerializerOptions StreamJson = new(JsonSerializerDefaults.Web);

    [HttpGet("policy")]
    public async Task<ActionResult<AppBackupPolicyDto>> GetPolicy(Guid appId, CancellationToken ct)
    {
        try
        {
            return Ok(await handler.GetPolicyAsync(CurrentUserId, appId, ct));
        }
        catch (NotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
    }

    [HttpPut("policy")]
    public async Task<ActionResult<AppBackupPolicyDto>> SavePolicy(
        Guid appId, [FromBody] UpdateAppBackupPolicyRequest request, CancellationToken ct)
    {
        var userId = CurrentUserId;
        try
        {
            var dto = await handler.SavePolicyAsync(userId, appId, request, ct);
            await audit.LogAsync(new AuditEvent(
                AuditCategories.App,
                AuditActions.BackupPolicySaved,
                AuditTargetTypes.Application,
                appId.ToString(),
                null,
                Details: $"Enabled={request.Enabled}; Cron={request.CronExpression}; Retention={request.RetentionCount}",
                UserId: userId));
            return Ok(dto);
        }
        catch (NotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (BadRequestException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpGet]
    public async Task<ActionResult<List<BackupSnapshotDto>>> History(
        Guid appId, [FromQuery] int take = 100, CancellationToken ct = default)
    {
        try
        {
            return Ok(await handler.HistoryAsync(CurrentUserId, appId, take, ct));
        }
        catch (NotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
    }

    [HttpPost]
    public async Task<IActionResult> Run(
        Guid appId, [FromBody] StartBackupRequestDto? request, CancellationToken ct)
    {
        var userId = CurrentUserId;
        if (!await handler.OwnsAppAsync(appId, userId, ct))
        {
            return NotFound(new { error = "Application not found." });
        }

        Response.ContentType = "application/x-ndjson";
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Accel-Buffering"] = "no";
        HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

        var result = await backupService.RunAsync(
            appId,
            BackupSnapshotTriggerTypes.Manual,
            request?.DestinationIds,
            userId,
            User.FindFirstValue(ClaimTypes.Email),
            entry => WriteEventAsync(entry, ct),
            ct);

        if (result.Succeeded > 0)
        {
            await audit.LogAsync(new AuditEvent(
                AuditCategories.App,
                AuditActions.BackupRun,
                AuditTargetTypes.Application,
                appId.ToString(),
                Details: $"Manual backup: {result.Succeeded} succeeded, {result.Failed} failed.",
                Status: result.Failed > 0 ? AuditStatuses.Failed : AuditStatuses.Success,
                UserId: userId));
        }

        return new EmptyResult();
    }

    [HttpDelete("{snapshotId:guid}")]
    public async Task<IActionResult> Delete(Guid appId, Guid snapshotId, CancellationToken ct)
    {
        var userId = CurrentUserId;
        if (!await handler.OwnsAppAsync(appId, userId, ct))
        {
            return NotFound(new { error = "Application not found." });
        }

        try
        {
            await backupService.DeleteSnapshotAsync(appId, snapshotId, userId, ct);
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { error = "Snapshot not found." });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { error = ex.Message });
        }

        await audit.LogAsync(new AuditEvent(
            AuditCategories.App,
            AuditActions.BackupDeleted,
            AuditTargetTypes.BackupSnapshot,
            snapshotId.ToString(),
            UserId: userId));

        return NoContent();
    }

    [HttpPost("{snapshotId:guid}/restore")]
    public async Task<IActionResult> Restore(Guid appId, Guid snapshotId, CancellationToken ct)
    {
        var userId = CurrentUserId;

        Response.ContentType = "application/x-ndjson";
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Accel-Buffering"] = "no";
        HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

        var completed = false;
        try
        {
            await restoreHandler.ExecuteAsync(userId, appId, snapshotId, async entry =>
            {
                if (string.Equals(entry.Step, "result", StringComparison.OrdinalIgnoreCase))
                {
                    completed = true;
                }

                await WriteEventAsync(entry, ct);
            }, ct);
        }
        catch (NotFoundException)
        {
            return NotFound(new { error = "Application not found." });
        }
        catch (Exception ex)
        {
            await WriteEventAsync(new BackupOperationEvent("result", "failed", $"Restore failed: {ex.Message}"), ct);
            return new EmptyResult();
        }

        if (completed)
        {
            await audit.LogAsync(new AuditEvent(
                AuditCategories.App,
                AuditActions.BackupRestored,
                AuditTargetTypes.BackupSnapshot,
                snapshotId.ToString(),
                Details: "Snapshot restored.",
                UserId: userId));
        }

        return new EmptyResult();
    }

    private async Task WriteEventAsync(BackupOperationEvent entry, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
        {
            return;
        }

        try
        {
            await Response.WriteAsync(JsonSerializer.Serialize(entry, StreamJson) + "\n", ct);
            await Response.Body.FlushAsync(ct);
        }
        catch (Exception ex) when (ex is IOException || (ex is OperationCanceledException && ct.IsCancellationRequested))
        {
            // Browser disconnected; the operation continues server-side.
        }
    }
}