using DevOpsTools.Api.Features.Audit;
using DevOpsTools.Api.Features.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Features.Admin;

public sealed record SystemSettingsDto(
    bool GoogleAuthEnabled,
    string? GoogleClientId,
    string? AdminEmails,
    bool GoogleClientIdFromEnv,
    bool AdminEmailsFromEnv,
    bool HasGoogleClientSecret,
    bool GoogleClientSecretFromEnv,
    bool AllowRegistration,
    string RegistrationMode,
    bool EnforceTwoFactor = false);

public sealed record UpdateSystemSettingsRequest(
    bool GoogleAuthEnabled,
    string? GoogleClientId = null,
    string? AdminEmails = null,
    string? GoogleClientSecret = null,
    bool ClearGoogleClientSecret = false,
    bool? AllowRegistration = null,
    string? RegistrationMode = null,
    bool? EnforceTwoFactor = null);

[Authorize]
[ApiController]
[Route("api/admin")]
public class AdminSettingsController(
    AppDbContext db,
    SystemSettingsService systemSettings,
    SecretProtector secretProtector,
    IAuditService audit) : ControllerBase
{
    [HttpGet("settings")]
    public async Task<ActionResult<SystemSettingsDto>> GetSettings(CancellationToken ct)
    {
        if (!User.IsAdmin())
        {
            return Forbidden();
        }

        var snapshot = await systemSettings.GetSnapshotAsync(ct);
        return Ok(ToDto(snapshot));
    }

    [HttpPut("settings")]
    public async Task<ActionResult<SystemSettingsDto>> UpdateSettings(
        [FromBody] UpdateSystemSettingsRequest request,
        CancellationToken ct)
    {
        if (!User.IsAdmin())
        {
            return Forbidden();
        }

        if (!User.TryGetUserId(out var userId))
        {
            return Unauthorized(new { error = "Invalid session." });
        }

        var clientId = string.IsNullOrWhiteSpace(request.GoogleClientId)
            ? null
            : request.GoogleClientId.Trim();

        if (request.GoogleAuthEnabled && clientId is null)
        {
            return BadRequest(new
            {
                error = "Google OAuth Client ID is required when Google Sign-In is enabled."
            });
        }

        var adminEmails = NormalizeAdminEmails(request.AdminEmails);

        // Guard against accidental loss of access: at least one active admin must remain,
        // and the caller cannot remove themselves if they are the sole administrator.
        var currentUser = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (currentUser is null || !currentUser.IsEmailConfirmed)
        {
            return Unauthorized(new { error = "User not found." });
        }

        var adminSet = AdminEmailConfig.ParseList(adminEmails);
        var adminUsers = await db.Users.AsNoTracking()
            .Where(u => u.IsEmailConfirmed && u.Role == UserRoles.Admin)
            .Select(u => new AdminUserRef(u.Id, u.Email))
            .ToListAsync(ct);

        var remainingAdmins = adminUsers.Count(u => adminSet.Contains(u.Email));
        var soleAdminRemovingSelf = adminUsers.Count == 1
            && adminUsers[0].Id == userId
            && !adminSet.Contains(currentUser.Email);

        var currentSettings = await systemSettings.GetSnapshotAsync(ct);
        var adminEmailsChanged = !AdminEmailConfig.ParseList(currentSettings.AdminEmails).SetEquals(adminSet);
        if (adminEmailsChanged && (remainingAdmins == 0 || soleAdminRemovingSelf))
        {
            return BadRequest(new
            {
                error = "This change would leave the panel without an active administrator. " +
                        "Include at least one administrator email to continue."
            });
        }

        var row = await systemSettings.GetOrCreateAsync(ct);
        row.GoogleAuthEnabled = request.GoogleAuthEnabled;
        row.GoogleClientId = clientId;
        row.AdminEmails = adminEmails;
        string? newMode = null;
        if (!string.IsNullOrWhiteSpace(request.RegistrationMode))
        {
            newMode = request.RegistrationMode.Trim();
            if (!RegistrationModes.IsValid(newMode))
            {
                return BadRequest(new { error = "Invalid registration mode. Allowed: Disabled, InviteOnly, Public." });
            }
        }
        else if (request.AllowRegistration.HasValue)
        {
            newMode = request.AllowRegistration.Value ? RegistrationModes.Public : RegistrationModes.Disabled;
        }

        if (newMode is not null)
        {
            row.RegistrationMode = newMode;
            // Keep the legacy flag in sync for backward compatibility.
            row.AllowRegistration = newMode == RegistrationModes.Public;
        }

        var secretAuditNote = "GoogleClientSecret=unchanged";
        if (request.ClearGoogleClientSecret)
        {
            row.GoogleClientSecret = null;
            secretAuditNote = "GoogleClientSecret=cleared";
        }
        else if (!string.IsNullOrWhiteSpace(request.GoogleClientSecret))
        {
            row.GoogleClientSecret = secretProtector.Protect(request.GoogleClientSecret.Trim());
            secretAuditNote = "GoogleClientSecret=updated";
        }

        if (request.EnforceTwoFactor.HasValue)
        {
            row.EnforceTwoFactor = request.EnforceTwoFactor.Value;
        }

        await db.SaveChangesAsync(ct);

        await audit.LogAsync(new AuditEvent(
            AuditCategories.Config,
            AuditActions.SystemSettingsUpdated,
            AuditTargetTypes.Application,
            TargetId: "system",
            TargetName: "SystemSettings",
            $"GoogleAuthEnabled={request.GoogleAuthEnabled}; AdminEmails={adminEmails ?? "(none)"}; RegistrationMode={newMode ?? "unchanged"}; EnforceTwoFactor={row.EnforceTwoFactor}; {secretAuditNote}",
            UserId: userId,
            UserEmail: currentUser.Email));

        var snapshot = await systemSettings.GetSnapshotAsync(ct);
        return Ok(ToDto(snapshot));
    }

    private ObjectResult Forbidden() =>
        StatusCode(StatusCodes.Status403Forbidden, new { error = "This action requires the Admin role." });

    private SystemSettingsDto ToDto(SystemSettingsSnapshot s) =>
        new(s.GoogleAuthEnabled, s.GoogleClientId, s.AdminEmails, s.GoogleClientIdFromEnv, s.AdminEmailsFromEnv,
            s.HasGoogleClientSecret, s.GoogleClientSecretFromEnv, systemSettings.GetRegistrationMode(s) == RegistrationModes.Public,
            systemSettings.GetRegistrationMode(s), s.EnforceTwoFactor);

    private static string? NormalizeAdminEmails(string? raw)
    {
        var set = AdminEmailConfig.ParseList(raw);
        return set.Count == 0
            ? null
            : string.Join(", ", set.OrderBy(e => e, StringComparer.Ordinal));
    }

    private sealed record AdminUserRef(Guid Id, string Email);
}
