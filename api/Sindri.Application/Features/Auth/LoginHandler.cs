using Microsoft.EntityFrameworkCore;

namespace Sindri.Application.Features.Auth;

public enum PasswordCheckOutcome
{
    Failed,
    Success,
    SuccessRehashNeeded
}

public enum LoginOutcome
{
    Authenticated,
    RequiresTwoFactor,
    InvalidCredentials,
    AccountSuspended,
    EmailNotConfirmed
}

public sealed record LoginResult(
    LoginOutcome Outcome,
    AppUser? User = null,
    string? ChallengeToken = null);

/// <summary>
/// Validates email/password credentials and either completes login or issues a 2FA challenge token.
/// </summary>
public sealed class LoginHandler(
    AppDbContext db,
    ITwoFactorChallengeTokenService challengeTokens)
{
    public async Task<LoginResult> ExecuteAsync(
        LoginRequest request,
        HashSet<string> adminEmails,
        Func<AppUser, string, string, PasswordCheckOutcome> verifyPassword,
        Func<AppUser, string, string> hashPassword,
        CancellationToken ct)
    {
        var normalizedEmail = (request.Email ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(normalizedEmail) || string.IsNullOrEmpty(request.Password))
        {
            return new LoginResult(LoginOutcome.InvalidCredentials);
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == normalizedEmail, ct);
        if (user is null || string.IsNullOrEmpty(user.PasswordHash))
        {
            return new LoginResult(LoginOutcome.InvalidCredentials);
        }

        var verifyResult = verifyPassword(user, user.PasswordHash, request.Password);
        if (verifyResult == PasswordCheckOutcome.Failed)
        {
            return new LoginResult(LoginOutcome.InvalidCredentials);
        }

        if (!user.IsActive)
        {
            return new LoginResult(LoginOutcome.AccountSuspended);
        }

        var userChanged = false;
        if (verifyResult == PasswordCheckOutcome.SuccessRehashNeeded)
        {
            user.PasswordHash = hashPassword(user, request.Password);
            userChanged = true;
        }

        if (!user.IsEmailConfirmed)
        {
            if (userChanged)
            {
                await db.SaveChangesAsync(ct);
            }
            return new LoginResult(LoginOutcome.EmailNotConfirmed);
        }

        if (adminEmails.Contains(user.Email.Trim().ToLowerInvariant())
            && !string.Equals(user.Role, UserRoles.Admin, StringComparison.Ordinal))
        {
            user.Role = UserRoles.Admin;
            userChanged = true;
        }

        if (userChanged)
        {
            await db.SaveChangesAsync(ct);
        }

        if (user.IsTwoFactorEnabled)
        {
            var challengeToken = challengeTokens.CreateChallengeToken(user.Id);
            return new LoginResult(LoginOutcome.RequiresTwoFactor, User: user, ChallengeToken: challengeToken);
        }

        return new LoginResult(LoginOutcome.Authenticated, User: user);
    }
}
