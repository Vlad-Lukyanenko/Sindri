using System.Text.Json;
using Sindri.Infrastructure.Persistence;
using Sindri.Infrastructure.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Sindri.Infrastructure.Backups;

/// <summary>
/// Handles the user-driven Google Drive OAuth2 authorization-code flow using a personal
/// OAuth refresh token with the <c>drive.file</c> scope (files created only by SindriLab).
/// </summary>
public sealed class GoogleDriveOAuthService(
    AppDbContext db,
    SecretProtector secretProtector,
    SystemSettingsService systemSettings,
    IHttpClientFactory httpClientFactory,
    IMemoryCache cache,
    IDataProtectionProvider dataProtection,
    ILogger<GoogleDriveOAuthService> logger)
{
    public const string DriveScope = "https://www.googleapis.com/auth/drive.file";
    private const string AuthEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    private const string TokenEndpoint = "https://oauth2.googleapis.com/token";
    private static readonly TimeSpan StateLifetime = TimeSpan.FromMinutes(10);

    private readonly IDataProtector _stateProtector =
        dataProtection.CreateProtector("DevOpsTools.BackupGoogleOAuth.v1");

    public async Task<GoogleAuthUrlDto> BuildAuthUrlAsync(
        Guid destinationId, Guid userId, string baseUrl, CancellationToken ct)
    {
        var (clientId, _) = await systemSettings.GetGoogleOAuthCredentialsAsync(ct);
        if (string.IsNullOrWhiteSpace(clientId))
        {
            throw new InvalidOperationException("Google OAuth Client ID is not configured on this panel.");
        }

        var redirectUri = $"{baseUrl.TrimEnd('/')}/api/backups/destinations/google/callback";
        var nonce = Guid.NewGuid().ToString("N");

        var payload = new GoogleOauthState(destinationId, userId, nonce, redirectUri);
        var state = _stateProtector.Protect(JsonSerializer.Serialize(payload));

        cache.Set(NonceKey(nonce), payload, StateLifetime);

        var query = new Dictionary<string, string?>
        {
            ["client_id"] = clientId,
            ["redirect_uri"] = redirectUri,
            ["response_type"] = "code",
            ["scope"] = DriveScope,
            ["access_type"] = "offline",
            ["prompt"] = "consent",
            ["include_granted_scopes"] = "true",
            ["state"] = state,
        };

        var authUrl = $"{AuthEndpoint}?{string.Join('&', query.Select(kv => $"{kv.Key}={Uri.EscapeDataString(kv.Value ?? string.Empty)}"))}";
        return new GoogleAuthUrlDto(authUrl, redirectUri);
    }

    public async Task<(bool Success, Guid? DestinationId, string? Error)> HandleCallbackAsync(
        string? state, string? code, string? error, Guid currentUserId, string baseUrl, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(error))
        {
            return (false, null, "Google authorization was cancelled or denied.");
        }

        if (string.IsNullOrWhiteSpace(state) || string.IsNullOrWhiteSpace(code))
        {
            return (false, null, "Invalid OAuth callback parameters.");
        }

        GoogleOauthState payload;
        try
        {
            payload = JsonSerializer.Deserialize<GoogleOauthState>(_stateProtector.Unprotect(state))
                ?? throw new InvalidOperationException();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Rejected invalid backup Google OAuth state.");
            return (false, null, "This authorization link is invalid or expired. Please try again.");
        }

        if (payload.UserId != currentUserId)
        {
            return (false, null, "Authorization state does not belong to the signed-in user.");
        }

        var nonceKey = NonceKey(payload.Nonce);
        if (cache.Get<GoogleOauthState>(nonceKey) is not { } cached
            || cached.DestinationId != payload.DestinationId)
        {
            return (false, null, "Authorization request has expired or was already used. Please try again.");
        }

        cache.Remove(nonceKey);

        var destination = await db.BackupDestinations
            .FirstOrDefaultAsync(d => d.Id == payload.DestinationId && d.OwnerUserId == currentUserId, ct);
        if (destination is null
            || !string.Equals(destination.ProviderType, BackupProviderTypes.GoogleDrive, StringComparison.Ordinal))
        {
            return (false, null, "Backup destination not found.");
        }

        var (clientId, clientSecret) = await systemSettings.GetGoogleOAuthCredentialsAsync(ct);
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
        {
            return (false, null, "Google OAuth Client ID/Secret are not configured on this panel.");
        }

        var redirectUri = $"{baseUrl.TrimEnd('/')}/api/backups/destinations/google/callback";
        var form = new Dictionary<string, string>
        {
            ["code"] = code,
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
            ["redirect_uri"] = redirectUri,
            ["grant_type"] = "authorization_code",
        };

        GoogleTokenResponse token;
        try
        {
            var client = httpClientFactory.CreateClient(HttpClientNames.GoogleOAuth);
            using var response = await client.PostAsync(
                TokenEndpoint, new FormUrlEncodedContent(form), ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                string? oauthError = null;
                try
                {
                    using var errDoc = JsonDocument.Parse(body);
                    if (errDoc.RootElement.TryGetProperty("error", out var errProp) && errProp.ValueKind == JsonValueKind.String)
                    {
                        oauthError = errProp.GetString();
                    }
                }
                catch
                {
                    // Ignore malformed error body; never log raw OAuth response bodies.
                }

                logger.LogWarning(
                    "Google token exchange failed with HTTP {StatusCode} ({ErrorCode}).",
                    (int)response.StatusCode,
                    oauthError ?? "unknown");
                return (false, null, "Google rejected the authorization code.");
            }

            token = JsonSerializer.Deserialize<GoogleTokenResponse>(body)
                ?? throw new InvalidOperationException("Empty token response.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to exchange Google Drive authorization code.");
            return (false, null, "Could not reach Google to complete authorization. Please try again.");
        }

        if (string.IsNullOrWhiteSpace(token.RefreshToken))
        {
            return (false, null, "Google did not return a refresh token. Revoke access and re-authorize with consent.");
        }

        var creds = new GoogleDriveCredentials(
            RefreshToken: token.RefreshToken,
            AccessToken: token.AccessToken,
            TokenExpiryUtc: token.ExpiresIn is > 0 ? DateTime.UtcNow.AddSeconds(token.ExpiresIn.Value) : null,
            Scope: token.Scope);

        destination.EncryptedCredentialsJson = secretProtector.Protect(JsonSerializer.Serialize(creds));
        destination.LastTestedAt = null;
        destination.LastTestStatus = "NotTested";
        await db.SaveChangesAsync(ct);

        return (true, destination.Id, null);
    }

    private static string NonceKey(string nonce) => $"backup-google-oauth:{nonce}";

    private sealed record GoogleOauthState(Guid DestinationId, Guid UserId, string Nonce, string RedirectUri);

    private sealed record GoogleTokenResponse(
        string? AccessToken,
        string? RefreshToken,
        long? ExpiresIn,
        string? Scope,
        string? TokenType);
}

public static class HttpClientNames
{
    public const string GoogleOAuth = "GoogleOAuth";
}