using DevOpsTools.Api.Features.Auth;
using DevOpsTools.Api.Features.Overview;
using Microsoft.AspNetCore.Mvc;

namespace DevOpsTools.Api.Features.Servers;

public partial class ServersController
{
    [HttpPut("{id:guid}/self-host/source")]
    public async Task<ActionResult<PanelSourceDto>> SavePanelSource(
        Guid id, [FromBody] UpdatePanelSourceRequest request, CancellationToken ct)
    {
        try
        {
            var source = await panelSources.SaveAsync(User.GetRequiredUserId(), id, request, ct);
            return source is null ? NotFound(new { error = "Server not found." }) : Ok(source);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("{id:guid}/self-host")]
    public async Task<ActionResult<SelfHostPanelResponse>> SelfHostPanel(
        Guid id, [FromBody] SelfHostPanelRequest request, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        try
        {
            var result = await redeployPanel.ExecuteAsync(userId, User.IsAdmin(), id, Request.Host.Host, request, ct);
            return result is null ? NotFound(new { error = "Server not found." }) : Ok(result);
        }
        catch (HostGuardException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = ex.Message });
        }
        catch (HostResolutionException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (PanelRedeployFailedException ex)
        {
            return StatusCode(ex.InvalidSource ? StatusCodes.Status422UnprocessableEntity : StatusCodes.Status502BadGateway,
                new { error = ex.Message, logs = ex.Logs });
        }
        finally
        {
            OverviewController.InvalidateCache(cache, userId);
        }
    }
}
