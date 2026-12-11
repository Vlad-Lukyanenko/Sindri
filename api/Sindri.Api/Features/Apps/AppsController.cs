using DevOpsTools.Api.Features.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DevOpsTools.Api.Features.Apps;

[Authorize]
[ApiController]
[Route("api/servers/{serverId:guid}/apps")]
public class AppsController(
    AppQueryService appQueries,
    CreateAppHandler createAppHandler,
    AppConfigHandler appConfigHandler,
    ApplyAppConfigHandler applyAppConfigHandler,
    InstallCatalogAppHandler installCatalogHandler,
    AdGuardWireGuardService adGuardWireGuard,
    DeleteAppHandler deleteAppHandler,
    MatrixManagementService matrix) : ControllerBase
{
    private Guid CurrentUserId => User.GetRequiredUserId();

    private ActionResult MapError(AppException ex) => ex switch
    {
        NotFoundException => NotFound(new { error = ex.Message }),
        BadRequestException => BadRequest(new { error = ex.Message }),
        ConflictException => Conflict(new { error = ex.Message }),
        ForbiddenException => StatusCode(StatusCodes.Status403Forbidden, new { error = ex.Message }),
        UpstreamException => StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message }),
        _ => StatusCode(StatusCodes.Status500InternalServerError, new { error = ex.Message })
    };

    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<List<WebAppSummaryDto>>> List(Guid serverId, CancellationToken ct)
    {
        try
        {
            return Ok(await appQueries.ListAsync(CurrentUserId, serverId, ct));
        }
        catch (AppException ex)
        {
            return MapError(ex);
        }
    }

    [HttpGet("live-status")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<List<WebAppSummaryDto>>> LiveStatus(Guid serverId, CancellationToken ct)
    {
        try
        {
            return Ok(await appQueries.GetLiveStatusAsync(CurrentUserId, serverId, ct));
        }
        catch (AppException ex)
        {
            return MapError(ex);
        }
    }

    [HttpGet("{appId:guid}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<WebAppDetailDto>> GetById(Guid serverId, Guid appId, CancellationToken ct)
    {
        try
        {
            return Ok(await appQueries.GetByIdAsync(CurrentUserId, serverId, appId, ct));
        }
        catch (AppException ex)
        {
            return MapError(ex);
        }
    }

    [HttpGet("{appId:guid}/openclaw-token")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetOpenClawToken(Guid serverId, Guid appId, CancellationToken ct)
    {
        try
        {
            var token = await appQueries.GetOpenClawTokenAsync(CurrentUserId, serverId, appId, ct);
            return Ok(new { token });
        }
        catch (AppException ex)
        {
            return MapError(ex);
        }
    }

    [HttpGet("{appId:guid}/picoshare-passphrase")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetPicoSharePassphrase(Guid serverId, Guid appId, CancellationToken ct)
    {
        try
        {
            var passphrase = await appQueries.GetPicoSharePassphraseAsync(CurrentUserId, serverId, appId, ct);
            return Ok(new { passphrase });
        }
        catch (AppException ex)
        {
            return MapError(ex);
        }
    }

    [HttpGet("{appId:guid}/forgejo-admin-password")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetForgejoAdminPassword(Guid serverId, Guid appId, CancellationToken ct)
    {
        try
        {
            var password = await appQueries.GetForgejoAdminPasswordAsync(CurrentUserId, serverId, appId, ct);
            return Ok(new { password });
        }
        catch (AppException ex)
        {
            return MapError(ex);
        }
    }

    [HttpPost]
    public async Task<ActionResult<WebAppSummaryDto>> Create(
        Guid serverId,
        [FromBody] CreateWebAppRequest request,
        CancellationToken ct)
    {
        try
        {
            var dto = await createAppHandler.ExecuteAsync(CurrentUserId, serverId, request, ct);
            return CreatedAtAction(nameof(GetById), new { serverId, appId = dto.Id }, dto);
        }
        catch (AppException ex)
        {
            return MapError(ex);
        }
    }

    [HttpPost("install-catalog")]
    public async Task<ActionResult<WebAppSummaryDto>> InstallFromCatalog(
        Guid serverId,
        [FromBody] InstallCatalogAppRequest request,
        CancellationToken ct)
    {
        try
        {
            var dto = await installCatalogHandler.ExecuteAsync(CurrentUserId, serverId, request, ct);
            return CreatedAtAction(nameof(GetById), new { serverId, appId = dto.Id }, dto);
        }
        catch (AppException ex)
        {
            return MapError(ex);
        }
    }

    [HttpPut("{appId:guid}")]
    public async Task<ActionResult<WebAppSummaryDto>> Update(
        Guid serverId,
        Guid appId,
        [FromBody] UpdateWebAppRequest request,
        CancellationToken ct)
    {
        try
        {
            return Ok(await appConfigHandler.UpdateAsync(CurrentUserId, serverId, appId, request, ct));
        }
        catch (AppException ex)
        {
            return MapError(ex);
        }
    }

    [HttpPost("{appId:guid}/apply-config")]
    public async Task<ActionResult<WebAppSummaryDto>> ApplyConfig(
        Guid serverId,
        Guid appId,
        [FromBody] UpdateWebAppRequest request,
        CancellationToken ct)
    {
        try
        {
            var result = await applyAppConfigHandler.ExecuteAsync(CurrentUserId, serverId, appId, request, ct);
            if (result.QueuedDeploymentId is { } deploymentId)
            {
                return AcceptedAtAction(nameof(DeploymentsController.GetById), "Deployments",
                    new { id = deploymentId }, result.App);
            }

            return Ok(result.App);
        }
        catch (AppException ex)
        {
            return MapError(ex);
        }
    }

    [HttpPost("{appId:guid}/adguard/link-wireguard")]
    public async Task<ActionResult<AdGuardWireGuardLinkResponseDto>> LinkAdGuardToWireGuard(
        Guid serverId,
        Guid appId,
        CancellationToken ct)
    {
        try
        {
            return Ok(await adGuardWireGuard.LinkAsync(CurrentUserId, serverId, appId, ct));
        }
        catch (AppException ex)
        {
            return MapError(ex);
        }
    }

    [HttpPost("{appId:guid}/adguard/unlink-wireguard")]
    public async Task<ActionResult<AdGuardWireGuardLinkResponseDto>> UnlinkAdGuardFromWireGuard(
        Guid serverId,
        Guid appId,
        CancellationToken ct)
    {
        try
        {
            return Ok(await adGuardWireGuard.UnlinkAsync(CurrentUserId, serverId, appId, ct));
        }
        catch (AppException ex)
        {
            return MapError(ex);
        }
    }

    [HttpDelete("{appId:guid}")]
    public async Task<IActionResult> Delete(
        Guid serverId,
        Guid appId,
        [FromQuery] bool removeVolumes = true,
        CancellationToken ct = default)
    {
        try
        {
            await deleteAppHandler.ExecuteAsync(CurrentUserId, serverId, appId, removeVolumes, ct);
            return NoContent();
        }
        catch (AppException ex)
        {
            return MapError(ex);
        }
    }

    [HttpGet("matrix/users")]
    public async Task<ActionResult<MatrixUsersResponseDto>> ListMatrixUsers(
        Guid serverId,
        [FromQuery] Guid? appId = null,
        CancellationToken ct = default)
    {
        try
        {
            return Ok(await matrix.ListUsersAsync(CurrentUserId, serverId, appId, ct));
        }
        catch (AppException ex)
        {
            return MapError(ex);
        }
    }

    [HttpPost("matrix/config")]
    public async Task<ActionResult<MatrixConfigDto>> UpdateMatrixConfig(
        Guid serverId,
        [FromBody] UpdateMatrixConfigRequest request,
        [FromQuery] Guid? appId = null,
        CancellationToken ct = default)
    {
        try
        {
            return Ok(await matrix.UpdateConfigAsync(CurrentUserId, serverId, appId, request, ct));
        }
        catch (AppException ex)
        {
            return MapError(ex);
        }
    }

    [HttpPost("matrix/calls")]
    public async Task<ActionResult<MatrixCallsStatusDto>> UpdateMatrixCalls(
        Guid serverId,
        [FromBody] UpdateMatrixCallsRequest request,
        [FromQuery] Guid? appId = null,
        CancellationToken ct = default)
    {
        try
        {
            return Ok(await matrix.UpdateCallsAsync(CurrentUserId, serverId, appId, request, ct));
        }
        catch (AppException ex)
        {
            return MapError(ex);
        }
    }

    [HttpPost("matrix/users")]
    public async Task<ActionResult<CreateMatrixUserResponseDto>> CreateMatrixUser(
        Guid serverId,
        [FromBody] CreateMatrixUserRequest request,
        [FromQuery] Guid? appId = null,
        CancellationToken ct = default)
    {
        try
        {
            var dto = await matrix.CreateUserAsync(CurrentUserId, serverId, appId, request, ct);
            return StatusCode(StatusCodes.Status201Created, dto);
        }
        catch (AppException ex)
        {
            return MapError(ex);
        }
    }
}
