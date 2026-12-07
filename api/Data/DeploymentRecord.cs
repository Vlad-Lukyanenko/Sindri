using System.ComponentModel.DataAnnotations;

namespace DevOpsTools.Api.Data;

public class DeploymentRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid WebAppId { get; set; }
    public WebApp WebApp { get; set; } = null!;

    [Required]
    [MaxLength(32)]
    public string Status { get; set; } = "InProgress";

    [MaxLength(64)]
    public string? CommitHash { get; set; }

    [MaxLength(500)]
    public string? CommitMessage { get; set; }

    [Required]
    [MaxLength(120)]
    public string Branch { get; set; } = "main";

    public string Logs { get; set; } = string.Empty;

    public DateTime StartedAt { get; set; } = DateTime.UtcNow;

    public DateTime? FinishedAt { get; set; }
}
