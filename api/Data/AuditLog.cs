using System.ComponentModel.DataAnnotations;

namespace DevOpsTools.Api.Data;

/// <summary>
/// Append-only record of administrative and infrastructure actions performed
/// through the SindriLab panel. Values are denormalized snapshots (names, IPs)
/// so history remains readable even after the underlying resource is deleted.
/// </summary>
public class AuditLog
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid OwnerUserId { get; set; }

    public AppUser OwnerUser { get; set; } = null!;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Authenticated user who performed the action (if known).</summary>
    public Guid? UserId { get; set; }

    [MaxLength(255)]
    public string? UserEmail { get; set; }

    /// <summary>"App" | "Config" | "Firewall" | "Server".</summary>
    [Required]
    [MaxLength(32)]
    public string Category { get; set; } = string.Empty;

    /// <summary>Stable verb, e.g. "app.start", "firewall.rule_add", "server.create".</summary>
    [Required]
    [MaxLength(64)]
    public string Action { get; set; } = string.Empty;

    /// <summary>Human-friendly type of the affected resource, e.g. "Application", "FirewallRule", "Server".</summary>
    [Required]
    [MaxLength(64)]
    public string TargetType { get; set; } = string.Empty;

    [MaxLength(128)]
    public string? TargetId { get; set; }

    [MaxLength(255)]
    public string? TargetName { get; set; }

    /// <summary>Concise context (changed .env keys, ports, actions). Never secret values.</summary>
    [MaxLength(2000)]
    public string? Details { get; set; }

    [MaxLength(64)]
    public string? IpAddress { get; set; }

    /// <summary>"Success" | "Failed".</summary>
    [Required]
    [MaxLength(16)]
    public string Status { get; set; } = "Success";
}
