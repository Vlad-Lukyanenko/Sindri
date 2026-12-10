using System.Text.RegularExpressions;
using DevOpsTools.Api.Data;

namespace DevOpsTools.Api.Features.Backups;

// ---------------------------------------------------------------------------
// One-shot full-infrastructure backup: request/status DTOs and package path
// helpers. Bundle names and relative paths are validated defensively before any
// rclone remote path is constructed.
// ---------------------------------------------------------------------------

public sealed record StartFullBackupRequestDto(
    Guid DestinationId,
    bool EncryptBlueprint = false,
    string? Passphrase = null,
    bool IncludeDatabaseDumps = true,
    bool IncludeVolumes = true);

public sealed record StartFullBackupResultDto(Guid JobId);

public sealed record FullBackupStepStatusDto(
    string Status,
    string? ErrorMessage = null);

public sealed record FullBackupItemStatusDto(
    Guid ServerId,
    string ServerName,
    Guid AppId,
    string AppName,
    string Status,
    long? SizeBytes,
    string? ErrorMessage);

public sealed record FullBackupJobStatusDto(
    Guid JobId,
    string Status,
    DateTime StartedAt,
    DateTime? FinishedAt,
    string? PackagePath,
    FullBackupStepStatusDto Blueprint,
    IReadOnlyList<FullBackupItemStatusDto> Items,
    string? ErrorMessage);

public static class FullBackupStatuses
{
    public const string Pending = "Pending";
    public const string Running = "Running";
    public const string Done = "Done";
    public const string Success = "Success";
    public const string PartialSuccess = "PartialSuccess";
    public const string Failed = "Failed";
}

/// <summary>
/// Owns the on-disk/remote layout of a full-backup package folder so both the
/// orchestrator and the import restore flow derive paths from a single source of
/// truth.
/// </summary>
public static partial class FullBackupPackage
{
    public const string BlueprintFileName = "sindri-blueprint.json";

    [GeneratedRegex(@"^full-\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}$", RegexOptions.Compiled)]
    private static partial Regex BundleNameRegex();

    public static string NewBundleName(DateTime utc) => $"full-{utc:yyyy-MM-dd_HH-mm-ss}";

    public static bool IsValidBundleName(string? value) =>
        !string.IsNullOrWhiteSpace(value) && BundleNameRegex().IsMatch(value);

    public static string DataRelativePath(string serverSegment, string appName) =>
        $"{serverSegment}/{appName}/data.tar.zst";

    public static string ManifestRelativePath(string serverSegment, string appName) =>
        $"{serverSegment}/{appName}/manifest.json";

    /// <summary>
    /// Validates a package-relative path (as read from an uploaded blueprint) before
    /// it is combined into a remote path. Rejects rooted paths, backslashes, control
    /// characters and empty/`.`/`..` segments.
    /// </summary>
    public static bool IsValidRelativePath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Contains('\\') || value.Any(char.IsControl))
        {
            return false;
        }

        var segments = value.Split('/', StringSplitOptions.None);
        if (segments.Any(s => s.Length == 0 || s is "." or ".."))
        {
            return false;
        }

        return segments.Length >= 2; // must be <server>/<app>/<file>
    }

    public static string RemotePath(BackupDestination destination, string bundleName, string relativePath)
    {
        var combined = BackupStorageService.CombineRel(bundleName, relativePath);
        return BackupStorageService.CombineRel(destination.BasePath, combined);
    }
}