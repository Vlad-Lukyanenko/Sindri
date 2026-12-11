using System.ComponentModel.DataAnnotations;

namespace Sindri.Core.Entities;

public class Server
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid OwnerUserId { get; set; }

    public AppUser OwnerUser { get; set; } = null!;

    [Required]
    [MaxLength(120)]
    public string Name { get; set; } = string.Empty;

    [Required]
    [MaxLength(255)]
    public string Host { get; set; } = string.Empty;

    public int Port { get; set; } = 22;

    [MaxLength(128)]
    public string? MachineId { get; set; }

    [Required]
    [MaxLength(120)]
    public string Username { get; set; } = string.Empty;

    [Required]
    public string EncryptedPrivateKey { get; set; } = string.Empty;

    public string? EncryptedPassphrase { get; set; }

    public bool DockerInstalled { get; set; } = false;

    public bool CaddyEnabled { get; set; } = false;

    public bool IsMonitoringEnabled { get; set; } = false;

    /// <summary>Auto-collect metrics (SSH) when the server page is opened and polled.</summary>
    public bool AutoMetricsEnabled { get; set; } = true;

    /// <summary>Last metrics snapshot (JSON of ServerMetricsDto), served from cache when auto metrics are off.</summary>
    public string? MetricsSnapshotJson { get; set; }

    public DateTime? MetricsUpdatedAt { get; set; }

    [MaxLength(255)]
    public string? OsInfo { get; set; }

    public string? Architecture { get; set; }

    /// <summary>Supported | Untested | Unsupported; null until the OS has been detected.</summary>
    [MaxLength(20)]
    public string? OsCompatibility { get; set; }

    /// <summary>True when this VM runs the SindriLab panel itself (auto-detected on connection test).</summary>
    public bool IsPanelHost { get; set; }

    [MaxLength(255)]
    public string? PanelDomain { get; set; }

    [MaxLength(500)]
    public string? PanelRepoUrl { get; set; }

    [MaxLength(120)]
    public string? PanelBranch { get; set; }

    public int SortOrder { get; set; } = 0;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
