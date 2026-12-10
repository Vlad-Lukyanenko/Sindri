namespace DevOpsTools.Api.Features.Backups;

public sealed record BackupManifestDocument(
    int SchemaVersion,
    string AppId,
    string AppName,
    string ServerId,
    string ServerName,
    string CreatedAt,
    bool IncludeDatabaseDump,
    bool IncludeVolumes,
    string ComposePath,
    string EnvPath,
    string? RoutingOverridePath,
    string? ComposeContent,
    string? EnvContent,
    string? RoutingOverrideContent,
    IReadOnlyList<BackupManifestContainer> Containers,
    IReadOnlyList<BackupManifestMount> Mounts,
    IReadOnlyList<BackupManifestDbDump> DatabaseDumps,
    IReadOnlyList<string> Warnings);

public sealed record BackupManifestContainer(
    string Id,
    string Name,
    string? Service,
    string? Role,
    string? ImageReference,
    string? ImageId,
    IReadOnlyList<string> RepoDigests);

public sealed record BackupManifestMount(
    int Index,
    string Type,
    string? Name,
    string Source,
    string Destination,
    bool ReadOnly);

public sealed record BackupManifestDbDump(
    string Engine,
    string ArchivePath,
    string? Container,
    string? Service);

public static class BackupManifest
{
    public const int CurrentSchemaVersion = 1;
}