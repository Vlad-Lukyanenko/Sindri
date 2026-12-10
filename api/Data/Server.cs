using System.ComponentModel.DataAnnotations;

namespace DevOpsTools.Api.Data;

public class Server
{
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required]
    [MaxLength(120)]
    public string Name { get; set; } = string.Empty;

    [Required]
    [MaxLength(255)]
    public string Host { get; set; } = string.Empty;

    public int Port { get; set; } = 22;

    [Required]
    [MaxLength(120)]
    public string Username { get; set; } = string.Empty;

    [Required]
    public string EncryptedPrivateKey { get; set; } = string.Empty;

    public string? EncryptedPassphrase { get; set; }

    public bool DockerInstalled { get; set; } = false;

    public bool CaddyEnabled { get; set; } = false;

    public bool IsMonitoringEnabled { get; set; } = false;

    [MaxLength(255)]
    public string? OsInfo { get; set; }

    public string? Architecture { get; set; }

    /// <summary>Supported | Untested | Unsupported; null until the OS has been detected.</summary>
    [MaxLength(20)]
    public string? OsCompatibility { get; set; }

    [MaxLength(255)]
    public string? PanelDomain { get; set; }

    [MaxLength(500)]
    public string? PanelRepoUrl { get; set; }

    [MaxLength(120)]
    public string? PanelBranch { get; set; }

    public int SortOrder { get; set; } = 0;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
