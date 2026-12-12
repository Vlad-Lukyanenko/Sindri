namespace Sindri.Application.Features.Auth;

public sealed record AuthConfigDto(
    bool GoogleEnabled,
    string? GoogleClientId);

public sealed record AuthStatusDto(
    bool IsAuthenticated,
    string? Email,
    bool RegistrationAllowed,
    bool HasUsers,
    string? Theme,
    string? Role = null,
    string? AvatarUrl = null,
    string RegistrationMode = "Public",
    bool IsTwoFactorEnabled = false,
    bool EnforceTwoFactor = false);

public sealed record AuthMeDto(
    Guid Id,
    string Email,
    string Role,
    string? AvatarUrl,
    string Theme,
    bool HasPassword,
    bool GoogleLinked,
    bool IsTwoFactorEnabled = false,
    int RemainingRecoveryCodes = 0,
    bool EnforceTwoFactor = false);

public sealed record AuthSessionDto(
    string Email,
    string Role,
    string? AvatarUrl,
    string Theme);

public sealed record GoogleLoginRequest(
    string? IdToken,
    string? Credential = null,
    string? InviteToken = null);

public sealed record UpdatePreferencesRequest(string Theme);

public sealed record UserPreferencesDto(string Theme);

public sealed record RegisterRequest(string Email, string Password, string? InviteToken = null);

public sealed record InitialSetupRequest(
    string Email,
    string Password,
    bool AllowRegistration = false,
    string? GoogleClientId = null,
    string? Theme = null);

public sealed record VerifyEmailRequest(string Token);

public sealed record EmailOnlyRequest(string Email);

public sealed record LoginRequest(string Email, string Password);

public sealed record ResetPasswordRequest(string Token, string NewPassword);

public sealed record TwoFactorSetupDto(string Secret, string OtpauthUri);

public sealed record TwoFactorConfirmRequest(string Code);

public sealed record TwoFactorRecoveryCodesDto(IReadOnlyList<string> RecoveryCodes);

public sealed record TwoFactorDisableRequest(string? Password, string Code, bool IsRecoveryCode = false);

public sealed record TwoFactorRegenerateRequest(string Code);

public sealed record TwoFactorChallengeDto(bool RequiresTwoFactor, string ChallengeToken);

public sealed record TwoFactorVerifyLoginRequest(string ChallengeToken, string Code, bool IsRecoveryCode = false);

public sealed record TwoFactorLoginSessionDto(
    string Email,
    string Role,
    string? AvatarUrl,
    string Theme,
    int RemainingRecoveryCodes,
    bool LowRecoveryCodesWarning);
