using DevOpsTools.Api.Features.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DevOpsTools.Api.Features.Admin;

[Authorize]
[ApiController]
[Route("api/admin/invites")]
public class AdminInvitesController(InviteHandler invites) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct) =>
        User.IsAdmin() ? Ok(await invites.ListAsync(ct)) : Forbidden();

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateInviteRequest request, CancellationToken ct)
    {
        if (!User.IsAdmin()) return Forbidden();
        if (!User.TryGetUserId(out var userId)) return Unauthorized(new { error = "Invalid session." });
        if (request.MaxUses is < 1 or > 100000)
            return BadRequest(new { error = "maxUses must be a positive number or null for unlimited." });
        if (request.ExpiresInHours is < 1 or > 24 * 365)
            return BadRequest(new { error = "expiresInHours must be between 1 and 8760, or null for no expiry." });

        return Ok(await invites.CreateAsync(request, userId, ct));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken ct)
    {
        if (!User.IsAdmin()) return Forbidden();
        return await invites.RevokeAsync(id, ct) ? NoContent() : NotFound(new { error = "Invite not found." });
    }

    private ObjectResult Forbidden() =>
        StatusCode(StatusCodes.Status403Forbidden, new { error = "This action requires the Admin role." });
}
