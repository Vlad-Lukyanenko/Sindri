using Microsoft.EntityFrameworkCore;
using Sindri.Application.Common;
using Sindri.Application.Features.Audit;

namespace Sindri.Application.Features.Auth;

/// <summary>
/// Confirms a pending TOTP setup by verifying the first 6-digit code, activating 2FA, and issuing recovery codes once.
/// </summary>
public sealed class ConfirmTwoFactorHandler(
    AppDbContext db,
    ITotpService totp,
    ISecretProtector protector,
    IAuditService audit)
{
    public async Task<TwoFactorRecoveryCodesDto> ExecuteAsync(Guid userId, string code, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw new NotFoundException("User not found.");

        if (string.IsNullOrWhiteSpace(user.TwoFactorPendingSecretEncrypted))
        {
            throw new BadRequestException("No pending two-factor setup found. Start setup first.");
        }

        string secret;
        try
        {
            secret = protector.Unprotect(user.TwoFactorPendingSecretEncrypted);
        }
        catch (Exception)
        {
            throw new BadRequestException("Pending two-factor secret could not be decrypted. Start setup again.");
        }

        if (!totp.ValidateCode(secret, code, out var matchedTimeStep))
        {
            throw new BadRequestException("Invalid verification code. Please check your authenticator app and try again.");
        }

        var recoveryCodes = totp.GenerateRecoveryCodes();
        var hashedCodes = recoveryCodes.Select(totp.HashRecoveryCode).ToList();

        user.TwoFactorSecretEncrypted = user.TwoFactorPendingSecretEncrypted;
        user.TwoFactorPendingSecretEncrypted = null;
        user.IsTwoFactorEnabled = true;
        user.LastUsedTotpTimeStep = matchedTimeStep;
        user.RecoveryCodesHashesJson = TwoFactorRecoveryCodeStore.SerializeHashes(hashedCodes);

        await db.SaveChangesAsync(ct);

        await audit.LogAsync(new AuditEvent(
            AuditCategories.Auth,
            AuditActions.AuthTwoFactorEnabled,
            AuditTargetTypes.User,
            user.Id.ToString(),
            user.Email,
            "Enabled TOTP two-factor authentication",
            UserId: user.Id,
            UserEmail: user.Email));

        return new TwoFactorRecoveryCodesDto(recoveryCodes);
    }
}
