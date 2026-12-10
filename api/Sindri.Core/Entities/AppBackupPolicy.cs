using System.ComponentModel.DataAnnotations;

namespace Sindri.Core.Entities;

/// <summary>
/// Per-application backup policy: cron schedule, target destinations, retention and
/// which content (database dump vs. volumes) should be captured.
/// </summary>
public class AppBackupPolicy
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid AppId { get; set; }

    public WebApp App { get; set; } = null!;

    public bool Enabled { get; set; } = false;

    /// <summary>Five-field cron expression in UTC, e.g. "0 2 * * *".</summary>
    [Required]
    [MaxLength(100)]
    public string CronExpression { get; set; } = "0 2 * * *";

    /// <summary>JSON array of <see cref="BackupDestination.Id"/> values.</summary>
    [Required]
    public string DestinationIdsJson { get; set; } = "[]";

    /// <summary>Number of most-recent snapshots to keep per destination.</summary>
    public int RetentionCount { get; set; } = 7;

    public bool IncludeDatabaseDump { get; set; } = true;

    public bool IncludeVolumes { get; set; } = true;
}