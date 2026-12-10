using System.Security.Claims;
using DevOpsTools.Api.Features.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DevOpsTools.Api.Features.Backups;

[Authorize]
[ApiController]
[Route("api/backups/full")]
public sealed class FullBackupsController(FullBackupHandler handler) : ControllerBase
{
    private Guid CurrentUserId => User.GetRequiredUserId();

    [HttpPost("start")]
    public async Task<ActionResult<StartFullBackupResultDto>> Start(
        [FromBody] StartFullBackupRequestDto request,
        CancellationToken ct)
    {
        try
        {
            var result = await handler.StartAsync(
                CurrentUserId,
                User.IsAdmin(),
                User.FindFirstValue(ClaimTypes.Email),
                request,
                ct);
            return Accepted(new StartFullBackupResultDto(result.JobId));
        }
        catch (NotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (BadRequestException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (ConflictException ex)
        {
            return Conflict(new { error = ex.Message });
        }
    }

    [HttpGet("{jobId:guid}")]
    public ActionResult<FullBackupJobStatusDto> Status(Guid jobId)
    {
        var snapshot = handler.GetStatus(CurrentUserId, jobId);
        if (snapshot is null)
        {
            return NotFound(new { error = "Backup job not found." });
        }

        return Ok(snapshot);
    }
}