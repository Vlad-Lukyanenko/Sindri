using System.Text.Json;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Admin;
using DevOpsTools.Api.Features.Audit;
using DevOpsTools.Api.Features.Auth;
using DevOpsTools.Api.Infrastructure.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Features.Backups;

[Authorize]
[ApiController]
[Route("api/backups/destinations")]
public class BackupDestinationsController(
    AppDbContext db,
    SecretProtector secretProtector,
    BackupStorageService storage,
    GoogleDriveOAuthService googleOAuth,
    HostGuardService hostGuard,
    IConfiguration configuration,
    IAuditService audit) : ControllerBase
{
    private Guid CurrentUserId => User.GetRequiredUserId();

    [HttpGet]
    public async Task<ActionResult<List<BackupDestinationDto>>> List(CancellationToken ct)
    {
        var userId = CurrentUserId;
        var destinations = await db.BackupDestinations
            .AsNoTracking()
            .Where(d => d.OwnerUserId == userId)
            .OrderBy(d => d.Name)
            .ToListAsync(ct);

        return Ok(destinations.Select(ToDto).ToList());
    }

    [HttpGet("{id:guid}/bundles")]
    public async Task<ActionResult<IReadOnlyList<BackupBundleDto>>> Bundles(Guid id, CancellationToken ct)
    {
        var userId = CurrentUserId;
        var destination = await db.BackupDestinations
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == id && d.OwnerUserId == userId, ct);
        if (destination is null)
        {
            return NotFound(new { error = "Destination not found." });
        }

        var names = await storage.ListDirectoryAsync(destination, destination.BasePath, ct);
        var bundles = names
            .Select(n => n.TrimEnd('/'))
            .Where(n => !n.Contains('/') && FullBackupPackage.IsValidBundleName(n))
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(n => n, StringComparer.Ordinal)
            .Select(n => new BackupBundleDto(n))
            .ToList();

        return Ok(bundles);
    }

    [HttpGet("google/auth-url")]
    public async Task<ActionResult<GoogleAuthUrlDto>> GoogleAuthUrl(
        [FromQuery] Guid destinationId, CancellationToken ct)
    {
        var userId = CurrentUserId;
        var exists = await db.BackupDestinations.AnyAsync(
            d => d.Id == destinationId && d.OwnerUserId == userId
                && d.ProviderType == BackupProviderTypes.GoogleDrive, ct);
        if (!exists)
        {
            return NotFound(new { error = "Destination not found." });
        }

        try
        {
            var result = await googleOAuth.BuildAuthUrlAsync(destinationId, userId, BuildBaseUrl(), ct);
            return Ok(result);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [AllowAnonymous]
    [HttpGet("google/callback")]
    public async Task<IActionResult> GoogleCallback(
        [FromQuery] string? state, [FromQuery] string? code, [FromQuery] string? error, CancellationToken ct)
    {
        // The user is redirected here from Google; they must still hold a SindriLab session.
        if (!User.TryGetUserId(out var userId))
        {
            return Redirect(BuildBaseUrl() + "/overview?settings=backups&backupGoogle=error");
        }

        var (success, destinationId, message) =
            await googleOAuth.HandleCallbackAsync(state, code, error, userId, BuildBaseUrl(), ct);

        if (success && destinationId is { } destId)
        {
            await audit.LogAsync(new AuditEvent(
                AuditCategories.Config,
                AuditActions.BackupDestinationGoogleLinked,
                AuditTargetTypes.BackupDestination,
                destId.ToString(),
                Details: "Google Drive access authorized.",
                UserId: userId));
            return Redirect(BuildBaseUrl() + "/overview?settings=backups&backupGoogle=connected");
        }

        var safe = Uri.EscapeDataString(message ?? "Authorization failed.");
        return Redirect(BuildBaseUrl() + $"/overview?settings=backups&backupGoogle=error&err={safe}");
    }

    [HttpPost]
    public async Task<ActionResult<BackupDestinationDto>> Create(
        [FromBody] UpsertBackupDestinationRequest request, CancellationToken ct)
    {
        var userId = CurrentUserId;
        var (ok, error, providerType, name, basePath, creds) = ResolveCredentials(request, null, out var validation);
        if (!ok)
        {
            return BadRequest(new { error = validation });
        }

        var duplicate = await db.BackupDestinations.AnyAsync(
            d => d.OwnerUserId == userId && d.Name.ToLower() == name.ToLower(), ct);
        if (duplicate)
        {
            return Conflict(new { error = "A destination with this name already exists." });
        }

        await GuardHostsAsync(creds, User.IsAdmin(), ct);

        var destination = new BackupDestination
        {
            OwnerUserId = userId,
            Name = name,
            ProviderType = providerType,
            BasePath = basePath,
            EncryptedCredentialsJson = secretProtector.Protect(JsonSerializer.Serialize(creds)),
            LastTestStatus = "NotTested",
            CreatedAt = DateTime.UtcNow
        };

        db.BackupDestinations.Add(destination);
        await db.SaveChangesAsync(ct);

        await audit.LogAsync(new AuditEvent(
            AuditCategories.Config,
            AuditActions.BackupDestinationCreated,
            AuditTargetTypes.BackupDestination,
            destination.Id.ToString(),
            destination.Name,
            $"Provider={providerType}",
            UserId: userId));

        return Ok(ToDto(destination));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<BackupDestinationDto>> Update(
        Guid id, [FromBody] UpsertBackupDestinationRequest request, CancellationToken ct)
    {
        var userId = CurrentUserId;
        var destination = await db.BackupDestinations
            .FirstOrDefaultAsync(d => d.Id == id && d.OwnerUserId == userId, ct);
        if (destination is null)
        {
            return NotFound(new { error = "Destination not found." });
        }

        object existing;
        try
        {
            existing = DecryptExisting(destination);
        }
        catch
        {
            existing = new { };
        }

        var (ok, error, _, name, basePath, creds) = ResolveCredentials(request, existing, out var validation);
        if (!ok)
        {
            return BadRequest(new { error = validation });
        }

        if (basePath != destination.BasePath && await db.BackupSnapshots.AnyAsync(s => s.DestinationId == id, ct))
        {
            return BadRequest(new { error = "The base path cannot be changed for a destination that has snapshot history." });
        }

        var nameChanged = !string.Equals(destination.Name, name, StringComparison.Ordinal);
        if (nameChanged)
        {
            var duplicate = await db.BackupDestinations.AnyAsync(
                d => d.OwnerUserId == userId && d.Id != id && d.Name.ToLower() == name.ToLower(), ct);
            if (duplicate)
            {
                return Conflict(new { error = "A destination with this name already exists." });
            }
        }

        await GuardHostsAsync(creds, User.IsAdmin(), ct);

        destination.Name = name;
        destination.BasePath = basePath;
        destination.EncryptedCredentialsJson = secretProtector.Protect(JsonSerializer.Serialize(creds));
        destination.LastTestedAt = null;
        destination.LastTestStatus = "NotTested";
        await db.SaveChangesAsync(ct);

        await audit.LogAsync(new AuditEvent(
            AuditCategories.Config,
            AuditActions.BackupDestinationUpdated,
            AuditTargetTypes.BackupDestination,
            destination.Id.ToString(),
            destination.Name,
            Details: nameChanged ? "Renamed/updated." : "Updated.",
            UserId: userId));

        return Ok(ToDto(destination));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var userId = CurrentUserId;
        var destination = await db.BackupDestinations
            .FirstOrDefaultAsync(d => d.Id == id && d.OwnerUserId == userId, ct);
        if (destination is null)
        {
            return NotFound(new { error = "Destination not found." });
        }

        var references = await db.AppBackupPolicies
            .Where(p => p.DestinationIdsJson.Contains(id.ToString()))
            .ToListAsync(ct);
        var referencedByPolicy = references.Any(p => JsonSerializer.Deserialize<List<Guid>>(p.DestinationIdsJson)?.Contains(id) == true);
        var hasSnapshots = await db.BackupSnapshots.AnyAsync(s => s.DestinationId == id, ct);

        if (referencedByPolicy)
        {
            return Conflict(new { error = "This destination is used by one or more backup policies." });
        }

        if (hasSnapshots)
        {
            return Conflict(new { error = "This destination has snapshot history. Delete its snapshots first or keep the destination." });
        }

        db.BackupDestinations.Remove(destination);
        await db.SaveChangesAsync(ct);

        await audit.LogAsync(new AuditEvent(
            AuditCategories.Config,
            AuditActions.BackupDestinationDeleted,
            AuditTargetTypes.BackupDestination,
            destination.Id.ToString(),
            destination.Name,
            UserId: userId));

        return NoContent();
    }

    [HttpPost("{id:guid}/test")]
    public async Task<ActionResult<BackupDestinationTestResultDto>> Test(Guid id, CancellationToken ct)
    {
        var userId = CurrentUserId;
        var destination = await db.BackupDestinations
            .FirstOrDefaultAsync(d => d.Id == id && d.OwnerUserId == userId, ct);
        if (destination is null)
        {
            return NotFound(new { error = "Destination not found." });
        }

        var (success, message) = await storage.TestAsync(destination, ct);
        destination.LastTestedAt = DateTime.UtcNow;
        destination.LastTestStatus = success ? "Success" : "Failed";
        await db.SaveChangesAsync(ct);

        await audit.LogAsync(new AuditEvent(
            AuditCategories.Config,
            AuditActions.BackupDestinationTested,
            AuditTargetTypes.BackupDestination,
            destination.Id.ToString(),
            destination.Name,
            Details: success ? "Connection test succeeded." : "Connection test failed.",
            Status: success ? AuditStatuses.Success : AuditStatuses.Failed,
            UserId: userId));

        return Ok(new BackupDestinationTestResultDto(success, message, destination.LastTestedAt, destination.LastTestStatus));
    }

    // ------------------------------------------------------------ helpers
    private object DecryptExisting(BackupDestination d) =>
        d.ProviderType switch
        {
            BackupProviderTypes.GoogleDrive => storage.DecryptCredentials<GoogleDriveCredentials>(d),
            BackupProviderTypes.S3 => storage.DecryptCredentials<S3Credentials>(d),
            BackupProviderTypes.Sftp => storage.DecryptCredentials<SftpCredentials>(d),
            BackupProviderTypes.WebDav => storage.DecryptCredentials<WebDavCredentials>(d),
            _ => new { }
        };

    private static (bool Ok, string? Error, string ProviderType, string Name, string BasePath, object Creds)
        ResolveCredentials(UpsertBackupDestinationRequest r, object? existing, out string? error)
    {
        error = null;

        var provider = r.ProviderType?.Trim();
        if (!BackupProviderTypes.IsValid(provider))
        {
            return Fail("Choose a valid provider type (GoogleDrive, S3, Sftp, WebDav).", out error);
        }

        var name = r.Name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > 120)
        {
            return Fail("Destination name is required (max 120 characters).", out error);
        }

        if (!TryNormalizeBasePath(r.BasePath, out var basePath, out var baseErr))
        {
            return Fail(baseErr, out error);
        }

        switch (provider)
        {
            case BackupProviderTypes.GoogleDrive:
            {
                var prev = existing as GoogleDriveCredentials;
                var creds = new GoogleDriveCredentials(
                    RefreshToken: prev?.RefreshToken ?? string.Empty,
                    AccessToken: prev?.AccessToken,
                    TokenExpiryUtc: prev?.TokenExpiryUtc,
                    AccountEmail: prev?.AccountEmail,
                    Scope: prev?.Scope);
                return (true, null, provider!, name, basePath, creds);
            }

            case BackupProviderTypes.S3:
            {
                var prev = existing as S3Credentials;
                var bucket = RequiredOnCreate(r.Bucket, prev?.Bucket, "Bucket is required.");
                var region = RequiredOnCreate(r.Region, prev?.Region, "Region is required.");
                var accessKey = RequiredOnCreate(r.AccessKeyId, prev?.AccessKeyId, "Access Key ID is required.");
                var secret = r.ClearSecrets ? null : (string.IsNullOrWhiteSpace(r.SecretAccessKey) ? prev?.SecretAccessKey : r.SecretAccessKey.Trim());

                if (bucket is null || region is null || accessKey is null || string.IsNullOrEmpty(secret))
                {
                    return Fail("Bucket, region, access key and secret key are required for S3.", out error);
                }

                if (!string.IsNullOrWhiteSpace(r.Endpoint) && !IsValidUrl(r.Endpoint))
                {
                    return Fail("S3 endpoint must be a valid http(s) URL.", out error);
                }

                var endpoint = string.IsNullOrWhiteSpace(r.Endpoint) ? prev?.Endpoint : r.Endpoint.Trim();
                var creds = new S3Credentials(bucket, accessKey, secret, region, endpoint, prev?.Provider);
                return (true, null, provider!, name, basePath, creds);
            }

            case BackupProviderTypes.Sftp:
            {
                var prev = existing as SftpCredentials;
                var host = RequiredOnCreate(r.Host, prev?.Host, "SFTP host is required.");
                var username = RequiredOnCreate(r.Username, prev?.Username, "SFTP username is required.");
                var port = r.Port is > 0 ? r.Port!.Value : (prev?.Port ?? 22);

                var password = r.ClearSecrets ? null : (string.IsNullOrWhiteSpace(r.Password) ? prev?.Password : r.Password);
                var privateKey = r.ClearSecrets ? null : (string.IsNullOrWhiteSpace(r.PrivateKey) ? prev?.PrivateKey : r.PrivateKey);
                var passphrase = r.ClearSecrets ? null : (string.IsNullOrWhiteSpace(r.Passphrase) ? prev?.Passphrase : r.Passphrase);
                var knownHosts = string.IsNullOrWhiteSpace(r.KnownHosts) ? prev?.KnownHosts : r.KnownHosts.Trim();

                if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(username))
                {
                    return Fail("SFTP host and username are required.", out error);
                }

                var hasPassword = !string.IsNullOrWhiteSpace(password);
                var hasKey = !string.IsNullOrWhiteSpace(privateKey);
                if (!hasPassword && !hasKey)
                {
                    return Fail("SFTP requires either a password or a private key.", out error);
                }

                if (hasPassword && password!.Any(char.IsControl))
                {
                    return Fail("SFTP password must not contain line breaks or control characters.", out error);
                }

                if (hasKey && !privateKey!.Trim().StartsWith("-----BEGIN", StringComparison.Ordinal))
                {
                    return Fail("SFTP private key must be a PEM-encoded key (-----BEGIN ...).", out error);
                }

                var creds = new SftpCredentials(host, port, username, password, privateKey, passphrase, knownHosts);
                return (true, null, provider!, name, basePath, creds);
            }

            case BackupProviderTypes.WebDav:
            {
                var prev = existing as WebDavCredentials;
                var url = RequiredOnCreate(r.Url, prev?.Url, "WebDAV URL is required.");
                if (url is null || !IsValidUrl(url))
                {
                    return Fail("WebDAV URL must be a valid http(s) URL.", out error);
                }

                var bearerToken = r.ClearSecrets ? null : (string.IsNullOrWhiteSpace(r.BearerToken) ? prev?.BearerToken : r.BearerToken);
                var username = string.IsNullOrWhiteSpace(r.Username) ? prev?.Username : r.Username.Trim();
                var password = r.ClearSecrets ? null : (string.IsNullOrWhiteSpace(r.Password) ? prev?.Password : r.Password);

                if (string.IsNullOrWhiteSpace(bearerToken)
                    && (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password)))
                {
                    return Fail("WebDAV requires username/password or a bearer token.", out error);
                }

                var vendor = string.IsNullOrWhiteSpace(r.Vendor) ? prev?.Vendor : r.Vendor.Trim();
                var creds = new WebDavCredentials(url, username, password, bearerToken, vendor);
                return (true, null, provider!, name, basePath, creds);
            }
        }

        return Fail("Unsupported provider.", out error);
    }

    private static string? RequiredOnCreate(string? provided, string? existing, string errorWhenNull)
    {
        if (!string.IsNullOrWhiteSpace(provided))
        {
            return provided.Trim();
        }

        return string.IsNullOrWhiteSpace(existing) ? null : existing;
    }

    private static bool TryNormalizeBasePath(string? raw, out string basePath, out string? error)
    {
        error = null;
        basePath = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return true;
        }

        basePath = string.Join('/', raw.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        if (basePath.Any(char.IsControl)
            || basePath.Split('/').Any(s => s is "." or ".."))
        {
            error = "Base path must not contain control characters or '..' segments.";
            return false;
        }

        return true;
    }

    private static bool IsValidUrl(string? url) =>
        Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
        && !string.IsNullOrWhiteSpace(uri.Host);

    private static (bool, string?, string, string, string, object) Fail(string message, out string? error)
    {
        error = message;
        return (false, message, string.Empty, string.Empty, string.Empty, new { });
    }

    private async Task GuardHostsAsync(object creds, bool isAdmin, CancellationToken ct)
    {
        if (isAdmin)
        {
            return;
        }

        switch (creds)
        {
            case SftpCredentials sftp:
                await hostGuard.EnsureAllowedHostAsync(
                    sftp.Host.Contains("://", StringComparison.Ordinal) ? ExtractHost(sftp.Host) : sftp.Host, isAdmin, ct);
                break;
            case WebDavCredentials webdav:
                if (Uri.TryCreate(webdav.Url, UriKind.Absolute, out var wu))
                {
                    await hostGuard.EnsureAllowedHostAsync(wu.Host, isAdmin, ct);
                }

                break;
            case S3Credentials s3 when !string.IsNullOrWhiteSpace(s3.Endpoint):
                if (Uri.TryCreate(s3.Endpoint, UriKind.Absolute, out var su))
                {
                    await hostGuard.EnsureAllowedHostAsync(su.Host, isAdmin, ct);
                }

                break;
        }
    }

    private static string ExtractHost(string hostAndPort)
    {
        var trimmed = hostAndPort.Trim().TrimStart('[');
        if (Uri.TryCreate($"ssh://{trimmed}", UriKind.Absolute, out var uri))
        {
            return uri.Host;
        }

        return trimmed.Split(':')[0];
    }

    private BackupDestinationDto ToDto(BackupDestination d) =>
        new(
            d.Id,
            d.Name,
            d.ProviderType,
            d.BasePath,
            d.CreatedAt,
            d.LastTestedAt,
            d.LastTestStatus,
            PublicConfig(d));

    private BackupDestinationPublicConfigDto PublicConfig(BackupDestination d)
    {
        try
        {
            switch (d.ProviderType)
            {
                case BackupProviderTypes.GoogleDrive:
                    return new BackupDestinationPublicConfigDto(null, null, null, null, null, null, null, null,
                        storage.DecryptCredentials<GoogleDriveCredentials>(d).AccountEmail);
                case BackupProviderTypes.S3:
                {
                    var c = storage.DecryptCredentials<S3Credentials>(d);
                    return new BackupDestinationPublicConfigDto(c.Bucket, c.Region, c.Endpoint, null, null, null, null, null, null);
                }
                case BackupProviderTypes.Sftp:
                {
                    var c = storage.DecryptCredentials<SftpCredentials>(d);
                    return new BackupDestinationPublicConfigDto(null, null, null, c.Host, c.Port, c.Username, null, null, null);
                }
                case BackupProviderTypes.WebDav:
                {
                    var c = storage.DecryptCredentials<WebDavCredentials>(d);
                    return new BackupDestinationPublicConfigDto(null, null, null, null, null, c.Username, c.Url, c.Vendor, null);
                }
                default:
                    return new BackupDestinationPublicConfigDto(null, null, null, null, null, null, null, null, null);
            }
        }
        catch
        {
            return new BackupDestinationPublicConfigDto(null, null, null, null, null, null, null, null, null);
        }
    }

    private string BuildBaseUrl()
    {
        var configured = configuration["App:PublicBaseUrl"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.TrimEnd('/');
        }

        var request = HttpContext.Request;
        return $"{request.Scheme}://{request.Host}";
    }
}