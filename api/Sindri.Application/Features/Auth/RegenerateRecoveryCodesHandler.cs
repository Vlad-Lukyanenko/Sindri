using Microsoft.EntityFrameworkCore;
using Sindri.Application.Common;
using Sindri.Application.Features.Audit;

namespace Sindri.Application.Features.Auth;

/// <summary>
/// Replaces all unused recovery codes with 8 newly generated ones after verifying a current TOTP code.
/// </summary>
public sealed class RegenerateRecoveryCodesHandler(
    AppDbContext db,
    ITotpService totp,
    ISecretProtector protector,
    IAuditService audit)
{
    public async Task<TwoFactorRecoveryCodesDto> ExecuteAsync(Guid userId, string code, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw new NotFoundException("User not found.");

        if (!user.IsTwoFactorEnabled || string.IsNullOrWhiteSpace(user.TwoFactorSecretEncrypted))
        {
            throw new BadRequestException("Two-factor authentication is not enabled on this account.");
        }

        var secret = protector.Unprotect(user.TwoFactorSecretEncrypted);
        if (!totp.ValidateCode(secret, code, out var matchedTimeStep)
            || matchedTimeStep <= (user.LastUsedTotpTimeStep ?? 0))
        {
            throw new BadRequestException("Invalid or already used verification code.");
        }

        var recoveryCodes = totp.GenerateRecoveryCodes();
        var hashedCodes = recoveryCodes.Select(totp.HashRecoveryCode).ToList();

        user.LastUsedTotpTimeStep = matchedTimeStep;
        user.RecoveryCodesHashesJson = TwoFactorRecoveryCodeStore.SerializeHashes(hashedCodes);

        await db.SaveChangesAsync(ct);

        await audit.LogAsync(new AuditEvent(
            AuditCategories.Auth,
            AuditActions.AuthTwoFactorRecoveryRegenerated,
            AuditTargetTypes.User,
            user.Id.ToString(),
            user.Email,
            "Regenerated 2FA recovery codes",
            UserId: user.Id,
            UserEmail: user.Email));

        return new TwoFactorRecoveryCodesDto(recoveryCodes);
    }
}
