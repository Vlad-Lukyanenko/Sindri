using System.ComponentModel.DataAnnotations;
using Sindri.Core.Enums;

namespace Sindri.Core.Entities;

/// <summary>
/// A single attempted backup of one application to one destination.
/// </summary>
public class BackupSnapshot
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid AppId { get; set; }

    public WebApp App { get; set; } = null!;

    public Guid DestinationId { get; set; }

    public BackupDestination Destination { get; set; } = null!;

    /// <summary>"Manual" | "Scheduled".</summary>
    [Required]
    [MaxLength(16)]
    public string TriggerType { get; set; } = BackupSnapshotTriggerTypes.Manual;

    /// <summary>"Running" | "Success" | "Failed".</summary>
    [Required]
    [MaxLength(16)]
    public string Status { get; set; } = BackupSnapshotStatuses.Running;

    /// <summary>Canonical provider path of data.tar.zst (includes base path/bucket).</summary>
    [Required]
    [MaxLength(4000)]
    public string ArtifactPath { get; set; } = string.Empty;

    public long? SizeBytes { get; set; }

    public DateTime StartedAt { get; set; } = DateTime.UtcNow;

    public DateTime? FinishedAt { get; set; }

    [MaxLength(4000)]
    public string? ErrorMessage { get; set; }
}