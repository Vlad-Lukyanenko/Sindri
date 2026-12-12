namespace Sindri.Core.Abstractions;

public sealed record TwoFactorChallengePayload(Guid UserId, string Jti, DateTimeOffset ExpiresAt);

/// <summary>
/// Issues and validates short-lived JWT challenge tokens for the second step of 2FA login.
/// </summary>
public interface ITwoFactorChallengeTokenService
{
    string CreateChallengeToken(Guid userId);
    TwoFactorChallengePayload? ValidateChallengeToken(string token);
}
