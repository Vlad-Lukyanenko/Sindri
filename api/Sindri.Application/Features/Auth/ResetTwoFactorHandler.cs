using Microsoft.EntityFrameworkCore;
using Sindri.Application.Features.Audit;

namespace Sindri.Application.Features.Auth;

/// <summary>
/// Emergency CLI reset for a user's two-factor authentication state.
/// </summary>
public sealed class ResetTwoFactorHandler(AppDbContext db, IAuditService audit)
{
    public async Task<bool> ExecuteAsync(string email, CancellationToken ct)
    {
        var normalized = (email ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(normalized))
        {
            return false;
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == normalized, ct);
        if (user is null)
        {
            return false;
        }

        user.IsTwoFactorEnabled = false;
        user.TwoFactorSecretEncrypted = null;
        user.TwoFactorPendingSecretEncrypted = null;
        user.RecoveryCodesHashesJson = null;
        user.LastUsedTotpTimeStep = null;

        await db.SaveChangesAsync(ct);

        await audit.LogAsync(new AuditEvent(
            AuditCategories.Auth,
            AuditActions.AuthTwoFactorCliReset,
            AuditTargetTypes.User,
            user.Id.ToString(),
            user.Email,
            "Two-factor authentication reset via emergency CLI command",
            UserId: user.Id,
            UserEmail: user.Email));

        return true;
    }
}
