namespace DevOpsTools.Api.Features.Auth;

public sealed record AuthStatusDto(
    bool IsAuthenticated,
    string? Email,
    bool RegistrationAllowed,
    bool HasUsers,
    string? Theme);

public sealed record UpdatePreferencesRequest(string Theme);

public sealed record UserPreferencesDto(string Theme);

public sealed record RegisterRequest(string Email, string Password);

public sealed record VerifyEmailRequest(string Token);

public sealed record EmailOnlyRequest(string Email);

public sealed record LoginRequest(string Email, string Password);

public sealed record ResetPasswordRequest(string Token, string NewPassword);
