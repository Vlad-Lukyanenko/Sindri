using Microsoft.EntityFrameworkCore;
using Sindri.Application.Common;

namespace Sindri.Application.Features.Auth;

/// <summary>
/// Generates a pending TOTP secret for the authenticated user without disturbing an already active 2FA setup.
/// </summary>
public sealed class SetupTwoFactorHandler(
    AppDbContext db,
    ITotpService totp,
    ISecretProtector protector)
{
    public async Task<TwoFactorSetupDto> ExecuteAsync(Guid userId, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw new NotFoundException("User not found.");

        var secret = totp.GenerateSecret();
        user.TwoFactorPendingSecretEncrypted = protector.Protect(secret);
        await db.SaveChangesAsync(ct);

        return new TwoFactorSetupDto(secret, totp.BuildOtpAuthUri(user.Email, secret));
    }
}
