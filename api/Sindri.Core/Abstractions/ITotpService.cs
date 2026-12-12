namespace Sindri.Core.Abstractions;

/// <summary>
/// RFC 6238 TOTP (HMAC-SHA1, 6 digits, 30s period) and single-use recovery code service.
/// </summary>
public interface ITotpService
{
    string GenerateSecret();
    string BuildOtpAuthUri(string email, string secret);
    string ComputeCode(string base32Secret, long timeStep);
    long GetTimeStep(DateTimeOffset utcNow);
    bool ValidateCode(
        string base32Secret,
        string code,
        out long matchedTimeStep,
        DateTimeOffset? utcNow = null,
        int allowedDriftSteps = 1);
    IReadOnlyList<string> GenerateRecoveryCodes(int count = 8);
    string HashRecoveryCode(string code);
    int FindMatchingRecoveryCodeIndex(string code, IReadOnlyList<string> storedHashes);
}
