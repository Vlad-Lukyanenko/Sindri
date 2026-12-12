using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace Sindri.Infrastructure.Security;

/// <summary>
/// Issues and validates short-lived (5-minute) HS256 JWT challenge tokens for 2FA verification.
/// </summary>
public sealed class TwoFactorChallengeTokenService(
    IConfiguration configuration,
    TimeProvider? timeProvider = null) : ITwoFactorChallengeTokenService
{
    public const string PurposeClaimValue = "2fa_challenge";
    private static readonly TimeSpan ChallengeLifetime = TimeSpan.FromMinutes(5);
    private static readonly string EncodedHeader =
        WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes("""{"alg":"HS256","typ":"JWT"}"""));

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public string CreateChallengeToken(Guid userId)
    {
        var now = _timeProvider.GetUtcNow();
        var exp = now.Add(ChallengeLifetime);
        var payloadJson = JsonSerializer.Serialize(new
        {
            sub = userId.ToString(),
            jti = Guid.NewGuid().ToString("N"),
            purpose = PurposeClaimValue,
            iat = now.ToUnixTimeSeconds(),
            exp = exp.ToUnixTimeSeconds()
        });

        var encodedPayload = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(payloadJson));
        var signingInput = $"{EncodedHeader}.{encodedPayload}";
        var sig = ComputeSignature(signingInput);
        return $"{signingInput}.{WebEncoders.Base64UrlEncode(sig)}";
    }

    public TwoFactorChallengePayload? ValidateChallengeToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        var parts = token.Trim().Split('.');
        if (parts.Length != 3)
        {
            return null;
        }

        byte[] providedSig;
        try
        {
            providedSig = WebEncoders.Base64UrlDecode(parts[2]);
        }
        catch (FormatException)
        {
            return null;
        }

        var signingInput = $"{parts[0]}.{parts[1]}";
        var expectedSig = ComputeSignature(signingInput);
        if (providedSig.Length != expectedSig.Length
            || !CryptographicOperations.FixedTimeEquals(providedSig, expectedSig))
        {
            return null;
        }

        try
        {
            using var headerDoc = JsonDocument.Parse(WebEncoders.Base64UrlDecode(parts[0]));
            if (!headerDoc.RootElement.TryGetProperty("alg", out var algProp)
                || !string.Equals(algProp.GetString(), "HS256", StringComparison.Ordinal))
            {
                return null;
            }

            using var payloadDoc = JsonDocument.Parse(WebEncoders.Base64UrlDecode(parts[1]));
            var root = payloadDoc.RootElement;

            if (!root.TryGetProperty("purpose", out var purposeProp)
                || !string.Equals(purposeProp.GetString(), PurposeClaimValue, StringComparison.Ordinal))
            {
                return null;
            }

            if (!root.TryGetProperty("sub", out var subProp)
                || !Guid.TryParse(subProp.GetString(), out var userId)
                || userId == Guid.Empty)
            {
                return null;
            }

            if (!root.TryGetProperty("jti", out var jtiProp))
            {
                return null;
            }
            var jti = jtiProp.GetString();
            if (string.IsNullOrWhiteSpace(jti))
            {
                return null;
            }

            if (!root.TryGetProperty("exp", out var expProp) || !expProp.TryGetInt64(out var expUnix))
            {
                return null;
            }

            var expiresAt = DateTimeOffset.FromUnixTimeSeconds(expUnix);
            if (expiresAt <= _timeProvider.GetUtcNow())
            {
                return null;
            }

            return new TwoFactorChallengePayload(userId, jti, expiresAt);
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            return null;
        }
    }

    private byte[] ComputeSignature(string signingInput)
    {
        var secret = configuration["JWT_SECRET"];
        if (string.IsNullOrWhiteSpace(secret))
        {
            throw new InvalidOperationException("JWT_SECRET is not configured.");
        }

        var keyBytes = Encoding.UTF8.GetBytes(secret);
        return HMACSHA256.HashData(keyBytes, Encoding.UTF8.GetBytes(signingInput));
    }
}
