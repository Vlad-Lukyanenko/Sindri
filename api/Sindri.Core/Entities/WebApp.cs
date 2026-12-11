using System.ComponentModel.DataAnnotations;
using Sindri.Core.Enums;

namespace Sindri.Core.Entities;

public class WebApp
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ServerId { get; set; }
    public Server Server { get; set; } = null!;

    [Required]
    [MaxLength(64)]
    public string Name { get; set; } = string.Empty;

    [Required]
    [MaxLength(16)]
    public string SourceType { get; set; } = "Git"; // "Git" | "Catalog"

    [MaxLength(64)]
    public string? TemplateId { get; set; }

    [MaxLength(255)]
    public string? DockerImage { get; set; }

    public string? ExtraPortsJson { get; set; }

    [Required]
    [MaxLength(500)]
    public string RepoUrl { get; set; } = string.Empty;

    [Required]
    [MaxLength(120)]
    public string Branch { get; set; } = "main";

    public string? EncryptedGitToken { get; set; }

    [Required]
    [MaxLength(255)]
    public string DockerfilePath { get; set; } = "Dockerfile";

    public AppDeploymentMode DeploymentMode { get; set; } = AppDeploymentMode.Dockerfile;

    [MaxLength(255)]
    public string? ComposeFilePath { get; set; }

    public string? ComposeContent { get; set; }

    [MaxLength(128)]
    public string? TargetServiceName { get; set; }

    /// <summary>Effective (resolved) container port used for Caddy routing.</summary>
    public int InternalPort { get; set; } = 8080;

    /// <summary>User-selected container port; null = auto-detect from the image (fallback 8080).</summary>
    public int? ContainerPort { get; set; }

    [MaxLength(255)]
    public string? Domain { get; set; }

    public int? HostPort { get; set; }

    public string? EncryptedEnvVars { get; set; }

    [Required]
    [MaxLength(32)]
    public string LastDeployStatus { get; set; } = "Pending";

    /// <summary>
    /// Last observed live Docker state ("Running", "Stopped", "Partial", "Unknown"),
    /// cached so the app list can render instantly without an SSH round-trip.
    /// </summary>
    [MaxLength(32)]
    public string? LastKnownStatus { get; set; }

    /// <summary>
    /// JSON snapshot of the last observed per-container state (the "Stack (X/Y)" data)
    /// plus an AdGuard configured flag, serialized from the cached app status produced
    /// by the app status service.
    /// </summary>
    public string? CachedContainersJson { get; set; }

    public DateTime? StatusUpdatedAt { get; set; }

    [MaxLength(64)]
    public string? CurrentCommitHash { get; set; }

    [MaxLength(64)]
    public string? PreviousCommitHash { get; set; }

    public DateTime? LastDeployedAt { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}