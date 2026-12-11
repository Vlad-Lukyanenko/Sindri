using DevOpsTools.Api.Features.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DevOpsTools.Api.Features.Admin;

[Authorize(Roles = "Admin")]
[ApiController]
[Route("api/admin/users")]
public class AdminUsersController(UsersAdminHandler users) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? search, [FromQuery] string? role, CancellationToken ct) =>
        Ok(await users.ListAsync(search, role, ct));

    [HttpPatch("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateUserRequest request, CancellationToken ct) =>
        ToResult(await users.UpdateAsync(id, request, User.GetRequiredUserId(), ct));

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await users.DeleteAsync(id, User.GetRequiredUserId(), ct);
        return result.Status == UserAdminStatus.Ok ? NoContent() : ToResult(result);
    }

    private IActionResult ToResult(UserAdminResult r) => r.Status switch
    {
        UserAdminStatus.Ok => Ok(r.User),
        UserAdminStatus.NotFound => NotFound(new { error = r.Error }),
        UserAdminStatus.Forbidden => StatusCode(StatusCodes.Status403Forbidden, new { error = r.Error }),
        _ => BadRequest(new { error = r.Error })
    };
}
