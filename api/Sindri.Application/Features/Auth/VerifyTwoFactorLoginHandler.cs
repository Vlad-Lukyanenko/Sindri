using Microsoft.EntityFrameworkCore;
using Sindri.Application.Features.Audit;

namespace Sindri.Application.Features.Auth;

public enum VerifyTwoFactorLoginOutcome
{
    Success,
    InvalidChallenge,
    InvalidCode,
    TooManyAttempts,
    AccountSuspended
}

public sealed record VerifyTwoFactorLoginResult(
    VerifyTwoFactorLoginOutcome Outcome,
    AppUser? User = null,
    string? Error = null,
    string? Code = null,
    int? AttemptsRemaining = null,
    int RemainingRecoveryCodes = 0,
    bool LowRecoveryCodesWarning = false);

/// <summary>
/// Completes a 2FA login challenge by verifying either a TOTP code (with replay guard) or a single-use recovery code,
/// enforcing a per-token 5-attempt brute-force lockout backed by IMemoryCache.
/// </summary>
public sealed class VerifyTwoFactorLoginHandler(
    AppDbContext db,
    ITotpService totp,
    ISecretProtector protector,
    ITwoFactorChallengeTokenService challengeTokens,
    IMemoryCache cache,
    IAuditService audit)
{
    public const int MaxFailedAttempts = 5;
    private static readonly object AttemptLock = new();

    public async Task<VerifyTwoFactorLoginResult> ExecuteAsync(
        TwoFactorVerifyLoginRequest request,
        CancellationToken ct)
    {
        var payload = challengeTokens.ValidateChallengeToken(request.ChallengeToken);
        if (payload is null)
        {
            return new VerifyTwoFactorLoginResult(
                VerifyTwoFactorLoginOutcome.InvalidChallenge,
                Error: "Two-factor challenge is invalid or has expired. Please sign in again.",
                Code: "INVALID_CHALLENGE");
        }

        var blacklistKey = BlacklistKey(payload.Jti);
        if (cache.TryGetValue<bool>(blacklistKey, out _))
        {
            return new VerifyTwoFactorLoginResult(
                VerifyTwoFactorLoginOutcome.TooManyAttempts,
                Error: "This two-factor challenge has been invalidated due to too many failed attempts. Please sign in again.",
                Code: "TOO_MANY_ATTEMPTS");
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == payload.UserId, ct);
        if (user is null
            || !user.IsEmailConfirmed
            || !user.IsTwoFactorEnabled
            || string.IsNullOrWhiteSpace(user.TwoFactorSecretEncrypted))
        {
            return new VerifyTwoFactorLoginResult(
                VerifyTwoFactorLoginOutcome.InvalidChallenge,
                Error: "Two-factor challenge is invalid. Please sign in again.",
                Code: "INVALID_CHALLENGE");
        }

        if (!user.IsActive)
        {
            return new VerifyTwoFactorLoginResult(
                VerifyTwoFactorLoginOutcome.AccountSuspended,
                Error: "This account has been suspended. Contact an administrator.",
                Code: "ACCOUNT_SUSPENDED");
        }

        var valid = false;
        long matchedTimeStep = 0;
        List<string>? remainingHashes = null;

        if (request.IsRecoveryCode)
        {
            var hashes = TwoFactorRecoveryCodeStore.ParseHashes(user.RecoveryCodesHashesJson);
            var index = totp.FindMatchingRecoveryCodeIndex(request.Code, hashes);
            if (index >= 0)
            {
                hashes.RemoveAt(index);
                remainingHashes = hashes;
                valid = true;
            }
        }
        else
        {
            var secret = protector.Unprotect(user.TwoFactorSecretEncrypted);
            if (totp.ValidateCode(secret, request.Code, out var step)
                && step > (user.LastUsedTotpTimeStep ?? 0))
            {
                matchedTimeStep = step;
                valid = true;
            }
        }

        if (!valid)
        {
            int attempts;
            lock (AttemptLock)
            {
                var attemptsKey = AttemptsKey(payload.Jti);
                attempts = cache.TryGetValue<int>(attemptsKey, out var existing) ? existing + 1 : 1;
                cache.Set(attemptsKey, attempts, payload.ExpiresAt);

                if (attempts >= MaxFailedAttempts)
                {
                    cache.Set(blacklistKey, true, payload.ExpiresAt);
                }
            }

            if (attempts >= MaxFailedAttempts)
            {
                await audit.LogAsync(new AuditEvent(
                    AuditCategories.Auth,
                    AuditActions.AuthTwoFactorFailed,
                    AuditTargetTypes.User,
                    user.Id.ToString(),
                    user.Email,
                    "Two-factor challenge locked after 5 failed verification attempts",
                    Status: AuditStatuses.Failed,
                    UserId: user.Id,
                    UserEmail: user.Email));

                return new VerifyTwoFactorLoginResult(
                    VerifyTwoFactorLoginOutcome.TooManyAttempts,
                    Error: "Too many invalid verification attempts. Please sign in again.",
                    Code: "TOO_MANY_ATTEMPTS",
                    AttemptsRemaining: 0);
            }

            return new VerifyTwoFactorLoginResult(
                VerifyTwoFactorLoginOutcome.InvalidCode,
                Error: request.IsRecoveryCode
                    ? "Invalid recovery code."
                    : "Invalid or already used verification code.",
                Code: "INVALID_CODE",
                AttemptsRemaining: MaxFailedAttempts - attempts);
        }

        // Single-use challenge token: blacklist immediately upon successful verification.
        cache.Set(blacklistKey, true, payload.ExpiresAt);

        if (request.IsRecoveryCode && remainingHashes is not null)
        {
            user.RecoveryCodesHashesJson = TwoFactorRecoveryCodeStore.SerializeHashes(remainingHashes);
        }
        else
        {
            user.LastUsedTotpTimeStep = matchedTimeStep;
        }

        await db.SaveChangesAsync(ct);

        var remainingCount = TwoFactorRecoveryCodeStore.Count(user.RecoveryCodesHashesJson);
        var lowWarning = remainingCount <= 2;

        await audit.LogAsync(new AuditEvent(
            AuditCategories.Auth,
            request.IsRecoveryCode ? AuditActions.AuthTwoFactorRecoveryLogin : AuditActions.AuthTwoFactorLogin,
            AuditTargetTypes.User,
            user.Id.ToString(),
            user.Email,
            request.IsRecoveryCode
                ? $"Signed in using a 2FA recovery code ({remainingCount} remaining)"
                : "Signed in with 2FA TOTP verification",
            UserId: user.Id,
            UserEmail: user.Email));

        return new VerifyTwoFactorLoginResult(
            VerifyTwoFactorLoginOutcome.Success,
            User: user,
            RemainingRecoveryCodes: remainingCount,
            LowRecoveryCodesWarning: lowWarning);
    }

    private static string AttemptsKey(string jti) => $"2fa:attempts:{jti}";
    private static string BlacklistKey(string jti) => $"2fa:blacklist:{jti}";
}
