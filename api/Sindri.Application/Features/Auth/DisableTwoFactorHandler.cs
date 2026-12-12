using Microsoft.EntityFrameworkCore;
using Sindri.Application.Common;
using Sindri.Application.Features.Audit;

namespace Sindri.Application.Features.Auth;

/// <summary>
/// Disables TOTP 2FA after verifying the user's current password (if any) and a valid TOTP or recovery code.
/// </summary>
public sealed class DisableTwoFactorHandler(
    AppDbContext db,
    ITotpService totp,
    ISecretProtector protector,
    IAuditService audit)
{
    public async Task ExecuteAsync(
        Guid userId,
        TwoFactorDisableRequest request,
        Func<AppUser, string, bool> verifyPassword,
        CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw new NotFoundException("User not found.");

        if (!user.IsTwoFactorEnabled || string.IsNullOrWhiteSpace(user.TwoFactorSecretEncrypted))
        {
            throw new BadRequestException("Two-factor authentication is not enabled on this account.");
        }

        if (!string.IsNullOrEmpty(user.PasswordHash))
        {
            if (string.IsNullOrEmpty(request.Password) || !verifyPassword(user, request.Password))
            {
                throw new BadRequestException("Current password is incorrect.");
            }
        }

        if (request.IsRecoveryCode)
        {
            var hashes = TwoFactorRecoveryCodeStore.ParseHashes(user.RecoveryCodesHashesJson);
            var matchedIndex = totp.FindMatchingRecoveryCodeIndex(request.Code, hashes);
            if (matchedIndex < 0)
            {
                throw new BadRequestException("Invalid recovery code.");
            }
        }
        else
        {
            var secret = protector.Unprotect(user.TwoFactorSecretEncrypted);
            if (!totp.ValidateCode(secret, request.Code, out var matchedTimeStep)
                || matchedTimeStep <= (user.LastUsedTotpTimeStep ?? 0))
            {
                throw new BadRequestException("Invalid or already used verification code.");
            }
        }

        user.IsTwoFactorEnabled = false;
        user.TwoFactorSecretEncrypted = null;
        user.TwoFactorPendingSecretEncrypted = null;
        user.RecoveryCodesHashesJson = null;
        user.LastUsedTotpTimeStep = null;

        await db.SaveChangesAsync(ct);

        await audit.LogAsync(new AuditEvent(
            AuditCategories.Auth,
            AuditActions.AuthTwoFactorDisabled,
            AuditTargetTypes.User,
            user.Id.ToString(),
            user.Email,
            "Disabled TOTP two-factor authentication",
            UserId: user.Id,
            UserEmail: user.Email));
    }
}
