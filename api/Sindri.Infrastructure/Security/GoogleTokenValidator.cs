using Google.Apis.Auth;

namespace Sindri.Infrastructure.Security;

/// <summary>Thrown when Google rejects an ID token as invalid or expired.</summary>
public sealed class InvalidGoogleTokenException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>
/// Validates Google sign-in ID tokens. Only <see cref="InvalidJwtException"/> is translated
/// into <see cref="InvalidGoogleTokenException"/>; network/transport errors propagate so the
/// caller can distinguish "invalid credential" (401) from "could not verify" (502).
/// </summary>
public sealed class GoogleTokenValidator
{
    public async Task<GoogleIdentity> ValidateAsync(string idToken, string audience, CancellationToken ct)
    {
        var settings = new GoogleJsonWebSignature.ValidationSettings
        {
            Audience = [audience]
        };

        GoogleJsonWebSignature.Payload payload;
        try
        {
            payload = await GoogleJsonWebSignature.ValidateAsync(idToken, settings);
        }
        catch (InvalidJwtException ex)
        {
            throw new InvalidGoogleTokenException("Invalid or expired Google credential.", ex);
        }

        return new GoogleIdentity(
            payload.Subject ?? string.Empty,
            payload.Email,
            payload.EmailVerified == true,
            payload.Picture,
            payload.Name);
    }
}