using DevOpsTools.Api.Features.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Sindri.Infrastructure.Security;

namespace DevOpsTools.Api.Features.Alerts;

[Authorize]
[ApiController]
[Route("api/alerts")]
public class AlertsController(
    AppDbContext db,
    TelegramNotificationService telegram,
    MonitoringControlService monitoringControl,
    HostGuardService hostGuard) : ControllerBase
{
    [HttpGet("settings")]
    public async Task<ActionResult<AlertSettingsDto>> GetSettings(CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var settings = await ServerMonitoringBackgroundService.EnsureSettingsInitializedAsync(db, userId, ct);
        return Ok(ToDto(settings));
    }

    [HttpPut("settings")]
    public async Task<ActionResult<AlertSettingsDto>> UpdateSettings(
        [FromBody] UpdateAlertSettingsRequest request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        string? normalizedDeadManUrl = null;
        if (!string.IsNullOrWhiteSpace(request.DeadManSwitchUrl))
        {
            var candidate = request.DeadManSwitchUrl.Trim();
            if (!Uri.TryCreate(candidate, UriKind.Absolute, out var parsedUri)
                || (parsedUri.Scheme != Uri.UriSchemeHttp && parsedUri.Scheme != Uri.UriSchemeHttps))
            {
                return BadRequest(new { error = "Dead Man's Switch URL must be a valid http:// or https:// URL." });
            }

            normalizedDeadManUrl = candidate;

            // Block URLs that resolve to loopback, link-local, metadata (169.254.x.x),
            // Docker bridge/gateway, host.docker.internal, or the panel's own public IP.
            try
            {
                await hostGuard.EnsureAllowedHostAsync(parsedUri.Host, isAdmin: false, ct);
            }
            catch (HostGuardException)
            {
                return BadRequest(new { error = "Dead Man's Switch URL must not point at local or private addresses." });
            }
            catch (HostResolutionException)
            {
                return BadRequest(new { error = "Dead Man's Switch URL hostname could not be resolved." });
            }
        }

        var settings = await ServerMonitoringBackgroundService.EnsureSettingsInitializedAsync(db, userId, ct);

        if (request.ClearTelegramBotToken)
        {
            settings.TelegramBotToken = null;
        }
        else if (!string.IsNullOrWhiteSpace(request.TelegramBotToken))
        {
            var rawToken = request.TelegramBotToken.Trim();
            if (rawToken.Any(char.IsWhiteSpace) || rawToken.Contains('/'))
            {
                return BadRequest(new { error = "Invalid Telegram Bot Token format." });
            }

            settings.TelegramBotToken = telegram.ProtectToken(rawToken);
        }

        settings.TelegramChatId = string.IsNullOrWhiteSpace(request.TelegramChatId)
            ? null
            : request.TelegramChatId.Trim();
        settings.DeadManSwitchUrl = normalizedDeadManUrl;
        settings.IsEnabled = request.IsEnabled;
        settings.CheckIntervalSeconds = Math.Clamp(request.CheckIntervalSeconds, 15, 3600);
        settings.DiskThresholdPercent = Math.Clamp(request.DiskThresholdPercent, 10, 99);
        settings.CpuThresholdPercent = Math.Clamp(request.CpuThresholdPercent, 10, 100);
        settings.RamThresholdPercent = Math.Clamp(request.RamThresholdPercent, 10, 100);
        settings.SustainedMinutes = Math.Clamp(request.SustainedMinutes, 1, 120);

        await db.SaveChangesAsync(ct);

        if (!settings.IsEnabled)
        {
            var ownedServerIds = await db.Servers
                .AsNoTracking()
                .Where(s => s.OwnerUserId == userId)
                .Select(s => s.Id)
                .ToListAsync(ct);
            foreach (var srvId in ownedServerIds)
            {
                monitoringControl.ClearServerState(srvId);
            }
        }

        monitoringControl.WakeUp();

        return Ok(ToDto(settings));
    }

    [HttpPost("test")]
    public async Task<ActionResult<SendTestAlertResponse>> SendTestAlert(
        [FromBody] SendTestAlertRequest? request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var settings = await ServerMonitoringBackgroundService.EnsureSettingsInitializedAsync(db, userId, ct);

        var botToken = !string.IsNullOrWhiteSpace(request?.TelegramBotToken)
            ? request.TelegramBotToken.Trim()
            : telegram.UnprotectTokenSafe(settings.TelegramBotToken);

        var chatId = !string.IsNullOrWhiteSpace(request?.TelegramChatId)
            ? request.TelegramChatId.Trim()
            : settings.TelegramChatId;

        if (string.IsNullOrWhiteSpace(botToken) || string.IsNullOrWhiteSpace(chatId))
        {
            return BadRequest(new
            {
                error = "Telegram Bot Token and Chat ID are required to send a test alert."
            });
        }

        var result = await telegram.SendMessageAsync(
            botToken,
            chatId,
            TelegramNotificationService.BuildTestMessage(),
            ct);

        if (!result.Success)
        {
            return StatusCode(
                StatusCodes.Status502BadGateway,
                new { error = result.ErrorMessage ?? "Failed to send test alert to Telegram." });
        }

        return Ok(new SendTestAlertResponse(true, "Test alert sent to Telegram successfully."));
    }

    [HttpGet("incidents")]
    public async Task<ActionResult<List<ActiveIncidentDto>>> GetIncidents(
        [FromQuery] bool activeOnly = false,
        [FromQuery] Guid? serverId = null,
        [FromQuery] int limit = 50,
        CancellationToken ct = default)
    {
        var userId = User.GetRequiredUserId();
        var safeLimit = Math.Clamp(limit, 1, 200);

        var query = db.ActiveIncidents
            .AsNoTracking()
            .Include(i => i.Server)
            .Where(i => i.Server.OwnerUserId == userId);

        if (activeOnly)
        {
            query = query.Where(i => i.ResolvedAtUtc == null);
        }

        if (serverId.HasValue)
        {
            query = query.Where(i => i.ServerId == serverId.Value);
        }

        var incidents = await query
            .OrderBy(i => i.ResolvedAtUtc != null)
            .ThenByDescending(i => i.FiredAtUtc)
            .Take(safeLimit)
            .ToListAsync(ct);

        return Ok(incidents.Select(i => ActiveIncidentDto.FromEntity(i)).ToList());
    }

    private AlertSettingsDto ToDto(AlertSettings settings)
    {
        var rawToken = telegram.UnprotectTokenSafe(settings.TelegramBotToken);
        var hasToken = !string.IsNullOrWhiteSpace(rawToken);
        return new AlertSettingsDto(
            settings.IsEnabled,
            hasToken,
            hasToken ? TelegramNotificationService.MaskToken(rawToken) : null,
            settings.TelegramChatId,
            settings.DeadManSwitchUrl,
            settings.CheckIntervalSeconds,
            settings.DiskThresholdPercent,
            settings.CpuThresholdPercent,
            settings.RamThresholdPercent,
            settings.SustainedMinutes);
    }
}
