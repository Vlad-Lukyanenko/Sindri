namespace DevOpsTools.Api.Features.Backups;

// ---------------------------------------------------------------------------
// Versioned export document. Contains DECRYPTED secrets; never log or cache it.
// ---------------------------------------------------------------------------

public sealed record BlueprintDocument(
    int SchemaVersion,
    string ExportedAt,
    IReadOnlyList<BlueprintServer> Servers);

public sealed record BlueprintServer(
    string? SourceId,
    string Name,
    string Host,
    int Port,
    string Username,
    string? PrivateKey,
    string? Passphrase,
    bool DockerInstalled,
    bool CaddyEnabled,
    bool IsMonitoringEnabled,
    string? OsInfo,
    string? Architecture,
    int SortOrder,
    string? PanelDomain,
    string? PanelRepoUrl,
    string? PanelBranch,
    IReadOnlyList<BlueprintApp> Apps);

public sealed record BlueprintApp(
    string? SourceId,
    string Name,
    string SourceType,
    string? TemplateId,
    string? DockerImage,
    string RepoUrl,
    string Branch,
    string? GitToken,
    string DockerfilePath,
    string DeploymentMode,
    string? ComposeFilePath,
    string? ComposeContent,
    string? TargetServiceName,
    int InternalPort,
    string? Domain,
    int? HostPort,
    IReadOnlyList<BlueprintExtraPort> ExtraPorts,
    string EnvContent,
    string? RoutingOverrideContent,
    string? CurrentCommitHash,
    string? PreviousCommitHash,
    IReadOnlyList<BlueprintImage> Images,
    BlueprintBackupPolicy? BackupPolicy,
    string? DataArchivePath = null,
    string? ManifestPath = null);

public sealed record BlueprintExtraPort(int HostPort, int InternalPort, string Protocol);

public sealed record BlueprintImage(
    string? Service,
    string? Container,
    string? Reference,
    string? ImageId,
    IReadOnlyList<string> RepoDigests);

public sealed record BlueprintBackupPolicy(
    bool Enabled,
    string CronExpression,
    int RetentionCount,
    bool IncludeDatabaseDump,
    bool IncludeVolumes,
    IReadOnlyList<string> DestinationNames);

// ---------------------------------------------------------------------------
// Preview / import DTOs (never carry secret material)
// ---------------------------------------------------------------------------

public sealed record BlueprintServerPreviewDto(
    string Key,
    string Name,
    string Host,
    string Status,
    string? ExistingId,
    string? Conflict,
    IReadOnlyList<BlueprintAppPreviewDto> Apps);

public sealed record BlueprintAppPreviewDto(
    string Key,
    string ServerName,
    string Name,
    string Status,
    string? ExistingAppId,
    string? Conflict,
    bool HasAppData = false);

public sealed record BlueprintPreviewDto(
    int SchemaVersion,
    IReadOnlyList<BlueprintServerPreviewDto> Servers,
    bool HasAppData = false);

public sealed record BlueprintExportResultDto(
    bool UploadedToDestination,
    string? DestinationName,
    string? ArtifactPath,
    int ServerCount,
    int AppCount,
    IReadOnlyList<string> Warnings);

public sealed record BlueprintImportResultDto(
    int CreatedServers,
    int ExistingServers,
    int CreatedApps,
    int SkippedApps,
    int DeployedApps,
    IReadOnlyList<string> Warnings,
    int RestoredApps = 0);

public sealed record ExportBlueprintRequestDto(
    string? Passphrase = null,
    Guid? DestinationId = null);