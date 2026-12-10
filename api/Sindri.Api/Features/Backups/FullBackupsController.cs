using System.Security.Claims;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Features.Backups;

[Authorize]
[ApiController]
[Route("api/backups/full")]
public sealed class FullBackupsController(
    AppDbContext db,
    FullBackupJobRegistry jobs) : ControllerBase
{
    private Guid CurrentUserId => User.GetRequiredUserId();

    [HttpPost("start")]
    public async Task<ActionResult<StartFullBackupResultDto>> Start(
        [FromBody] StartFullBackupRequestDto request,
        CancellationToken ct)
    {
        var userId = CurrentUserId;

        var destination = await db.BackupDestinations
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == request.DestinationId && d.OwnerUserId == userId, ct);
        if (destination is null)
        {
            return NotFound(new { error = "Destination not found." });
        }

        if (request.EncryptBlueprint && string.IsNullOrWhiteSpace(request.Passphrase))
        {
            return BadRequest(new { error = "A passphrase is required when encrypting the blueprint." });
        }

        if (!request.IncludeDatabaseDumps && !request.IncludeVolumes)
        {
            return BadRequest(new { error = "Enable at least one of database dumps or volumes." });
        }

        var email = User.FindFirstValue(ClaimTypes.Email);
        FullBackupJob job;
        try
        {
            job = jobs.Start(userId, email, User.IsAdmin(), request);
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { error = ex.Message });
        }

        return Accepted(new StartFullBackupResultDto(job.Id));
    }

    [HttpGet("{jobId:guid}")]
    public ActionResult<FullBackupJobStatusDto> Status(Guid jobId)
    {
        var job = jobs.Get(jobId, CurrentUserId);
        if (job is null)
        {
            return NotFound(new { error = "Backup job not found." });
        }

        return Ok(job.Snapshot());
    }
}