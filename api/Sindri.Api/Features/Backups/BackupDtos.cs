using System.Text.Json.Serialization;

namespace DevOpsTools.Api.Features.Backups;

// ---------------------------------------------------------------------------
// Provider credential models (serialized into BackupDestination.EncryptedCredentialsJson)
// ---------------------------------------------------------------------------

public sealed record GoogleDriveCredentials(
    string RefreshToken,
    string? AccessToken = null,
    DateTime? TokenExpiryUtc = null,
    string? AccountEmail = null,
    string? Scope = null);

public sealed record S3Credentials(
    string Bucket,
    string AccessKeyId,
    string SecretAccessKey,
    string Region,
    string? Endpoint = null,
    string? Provider = null);

public sealed record SftpCredentials(
    string Host,
    int Port,
    string Username,
    string? Password = null,
    string? PrivateKey = null,
    string? Passphrase = null,
    string? KnownHosts = null);

public sealed record WebDavCredentials(
    string Url,
    string? Username = null,
    string? Password = null,
    string? BearerToken = null,
    string? Vendor = null);

// ---------------------------------------------------------------------------
// Destination DTOs
// ---------------------------------------------------------------------------

public sealed record BackupDestinationPublicConfigDto(
    string? Bucket,
    string? Region,
    string? Endpoint,
    string? Host,
    int? Port,
    string? Username,
    string? Url,
    string? Vendor,
    string? AccountEmail);

public sealed record BackupDestinationDto(
    Guid Id,
    string Name,
    string ProviderType,
    string BasePath,
    DateTime CreatedAt,
    DateTime? LastTestedAt,
    string LastTestStatus,
    BackupDestinationPublicConfigDto PublicConfig);

public sealed record UpsertBackupDestinationRequest(
    string Name,
    string ProviderType,
    string? BasePath = null,
    // S3
    string? Bucket = null,
    string? Region = null,
    string? AccessKeyId = null,
    string? SecretAccessKey = null,
    string? Endpoint = null,
    // SFTP / generic
    string? Host = null,
    int? Port = null,
    string? Username = null,
    string? Password = null,
    string? PrivateKey = null,
    string? Passphrase = null,
    string? KnownHosts = null,
    // WebDAV
    string? Url = null,
    string? Vendor = null,
    string? BearerToken = null,
    bool ClearSecrets = false);

public sealed record BackupDestinationTestResultDto(
    bool Success,
    string Message,
    DateTime? TestedAt,
    string LastTestStatus);

public sealed record GoogleAuthUrlDto(
    string AuthUrl,
    string RedirectUri);

// ---------------------------------------------------------------------------
// Policy DTOs
// ---------------------------------------------------------------------------

public sealed record AppBackupPolicyDto(
    Guid? Id,
    Guid AppId,
    bool Enabled,
    string CronExpression,
    IReadOnlyList<Guid> DestinationIds,
    int RetentionCount,
    bool IncludeDatabaseDump,
    bool IncludeVolumes);

public sealed record UpdateAppBackupPolicyRequest(
    bool Enabled,
    string CronExpression,
    IReadOnlyList<Guid>? DestinationIds,
    int RetentionCount,
    bool IncludeDatabaseDump,
    bool IncludeVolumes);

// ---------------------------------------------------------------------------
// Snapshot DTOs
// ---------------------------------------------------------------------------

public sealed record BackupSnapshotDto(
    Guid Id,
    Guid AppId,
    Guid DestinationId,
    string DestinationName,
    string ProviderType,
    string TriggerType,
    string Status,
    string ArtifactPath,
    long? SizeBytes,
    DateTime StartedAt,
    DateTime? FinishedAt,
    int? DurationSeconds,
    string? ErrorMessage);

public sealed record BackupBundleDto(string Name);

public sealed record StartBackupRequestDto(
    IReadOnlyList<Guid>? DestinationIds = null);

// ---------------------------------------------------------------------------
// NDJSON operation events
// ---------------------------------------------------------------------------

public sealed record BackupOperationEvent(
    [property: JsonPropertyName("step")] string Step,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("message")] string? Message = null,
    [property: JsonPropertyName("destinationId")] Guid? DestinationId = null,
    [property: JsonPropertyName("destinationName")] string? DestinationName = null,
    [property: JsonPropertyName("snapshotId")] Guid? SnapshotId = null,
    [property: JsonPropertyName("status")] string? Status = null,
    [property: JsonPropertyName("sizeBytes")] long? SizeBytes = null);