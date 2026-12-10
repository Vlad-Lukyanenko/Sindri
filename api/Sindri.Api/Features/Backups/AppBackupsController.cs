using System.Text.Json;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Audit;
using DevOpsTools.Api.Features.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Features.Backups;

[Authorize]
[ApiController]
[Route("api/apps/{appId:guid}/backups")]
public class AppBackupsController(
    AppDbContext db,
    AppBackupService backupService,
    AppBackupRestoreService restoreService,
    IAuditService audit) : ControllerBase
{
    private Guid CurrentUserId => User.GetRequiredUserId();
    private static readonly JsonSerializerOptions StreamJson = new(JsonSerializerDefaults.Web);

    private Task<bool> OwnsAppAsync(Guid appId, CancellationToken ct) =>
        db.WebApps.AnyAsync(a => a.Id == appId && a.Server.OwnerUserId == CurrentUserId, ct);

    [HttpGet("policy")]
    public async Task<ActionResult<AppBackupPolicyDto>> GetPolicy(Guid appId, CancellationToken ct)
    {
        if (!await OwnsAppAsync(appId, ct))
        {
            return NotFound(new { error = "Application not found." });
        }

        var policy = await db.AppBackupPolicies.FirstOrDefaultAsync(p => p.AppId == appId, ct);
        return Ok(ToPolicyDto(policy));
    }

    [HttpPut("policy")]
    public async Task<ActionResult<AppBackupPolicyDto>> SavePolicy(
        Guid appId, [FromBody] UpdateAppBackupPolicyRequest request, CancellationToken ct)
    {
        var userId = CurrentUserId;
        if (!await OwnsAppAsync(appId, ct))
        {
            return NotFound(new { error = "Application not found." });
        }

        if (!CronSchedule.TryParse(request.CronExpression, out _, out var cronError))
        {
            return BadRequest(new { error = cronError });
        }

        var retention = Math.Clamp(request.RetentionCount, 1, 500);
        var ids = (request.DestinationIds ?? []).Distinct().ToList();

        if (ids.Count > 0)
        {
            var validCount = await db.BackupDestinations.CountAsync(
                d => d.OwnerUserId == userId && ids.Contains(d.Id), ct);
            if (validCount != ids.Count)
            {
                return BadRequest(new { error = "One or more selected destinations do not exist." });
            }
        }

        if (!request.IncludeDatabaseDump && !request.IncludeVolumes)
        {
            return BadRequest(new { error = "Enable at least one of database dump or volumes." });
        }

        var policy = await db.AppBackupPolicies.FirstOrDefaultAsync(p => p.AppId == appId, ct);
        if (policy is null)
        {
            policy = new AppBackupPolicy { AppId = appId };
            db.AppBackupPolicies.Add(policy);
        }

        policy.Enabled = request.Enabled;
        policy.CronExpression = request.CronExpression.Trim();
        policy.RetentionCount = retention;
        policy.IncludeDatabaseDump = request.IncludeDatabaseDump;
        policy.IncludeVolumes = request.IncludeVolumes;
        policy.DestinationIdsJson = JsonSerializer.Serialize(ids);
        await db.SaveChangesAsync(ct);

        var app = await db.WebApps.AsNoTracking().FirstOrDefaultAsync(a => a.Id == appId, ct);
        await audit.LogAsync(new AuditEvent(
            AuditCategories.App,
            AuditActions.BackupPolicySaved,
            AuditTargetTypes.Application,
            appId.ToString(),
            app?.Name,
            Details: $"Enabled={request.Enabled}; Cron={policy.CronExpression}; Retention={retention}",
            UserId: userId));

        return Ok(ToPolicyDto(policy));
    }

    [HttpGet]
    public async Task<ActionResult<List<BackupSnapshotDto>>> History(
        Guid appId, [FromQuery] int take = 100, CancellationToken ct = default)
    {
        if (!await OwnsAppAsync(appId, ct))
        {
            return NotFound(new { error = "Application not found." });
        }

        var snapshots = await db.BackupSnapshots
            .AsNoTracking()
            .Where(s => s.AppId == appId)
            .OrderByDescending(s => s.StartedAt)
            .Take(Math.Clamp(take, 1, 500))
            .Select(s => new
            {
                Snapshot = s,
                DestinationName = s.Destination.Name,
                ProviderType = s.Destination.ProviderType
            })
            .ToListAsync(ct);

        return Ok(snapshots.Select(x => new BackupSnapshotDto(
            x.Snapshot.Id,
            x.Snapshot.AppId,
            x.Snapshot.DestinationId,
            x.DestinationName,
            x.ProviderType,
            x.Snapshot.TriggerType,
            x.Snapshot.Status,
            x.Snapshot.ArtifactPath,
            x.Snapshot.SizeBytes,
            x.Snapshot.StartedAt,
            x.Snapshot.FinishedAt,
            ComputeDurationSeconds(x.Snapshot.StartedAt, x.Snapshot.FinishedAt),
            x.Snapshot.ErrorMessage)).ToList());
    }

    [HttpPost]
    public async Task<IActionResult> Run(
        Guid appId, [FromBody] StartBackupRequestDto? request, CancellationToken ct)
    {
        if (!await OwnsAppAsync(appId, ct))
        {
            return NotFound(new { error = "Application not found." });
        }

        Response.ContentType = "application/x-ndjson";
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Accel-Buffering"] = "no";
        HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

        var userId = CurrentUserId;
        var result = await backupService.RunAsync(
            appId,
            BackupSnapshotTriggerTypes.Manual,
            request?.DestinationIds,
            userId,
            User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value,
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
        if (!await OwnsAppAsync(appId, ct))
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
        if (!await OwnsAppAsync(appId, ct))
        {
            return NotFound(new { error = "Application not found." });
        }

        Response.ContentType = "application/x-ndjson";
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Accel-Buffering"] = "no";
        HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

        var completed = false;
        try
        {
            await restoreService.RestoreAsync(appId, snapshotId, userId, entry =>
            {
                if (string.Equals(entry.Step, "result", StringComparison.OrdinalIgnoreCase))
                {
                    completed = true;
                }

                return WriteEventAsync(entry, ct);
            }, ct);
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

    private static AppBackupPolicyDto ToPolicyDto(AppBackupPolicy? policy)
    {
        List<Guid> ids = [];
        if (policy?.DestinationIdsJson is not null)
        {
            try
            {
                ids = JsonSerializer.Deserialize<List<Guid>>(policy.DestinationIdsJson) ?? [];
            }
            catch
            {
                ids = [];
            }
        }

        return new AppBackupPolicyDto(
            policy?.Id,
            policy?.AppId ?? Guid.Empty,
            policy?.Enabled ?? false,
            policy?.CronExpression ?? "0 2 * * *",
            ids,
            policy?.RetentionCount ?? 7,
            policy?.IncludeDatabaseDump ?? true,
            policy?.IncludeVolumes ?? true);
    }

    private static int? ComputeDurationSeconds(DateTime startedAt, DateTime? finishedAt)
    {
        if (!finishedAt.HasValue)
        {
            return null;
        }

        return (int)Math.Max(0, Math.Round((finishedAt.Value - startedAt).TotalSeconds));
    }
}