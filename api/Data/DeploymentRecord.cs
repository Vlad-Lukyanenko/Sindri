using System.ComponentModel.DataAnnotations;

namespace DevOpsTools.Api.Data;

public class DeploymentRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid? WebAppId { get; set; }
    public WebApp? WebApp { get; set; }

    public Guid? ServerId { get; set; }
    public Server? Server { get; set; }

    [MaxLength(64)]
    public string? AppName { get; set; }

    [Required]
    [MaxLength(16)]
    public string SourceType { get; set; } = "Git"; // "Git" | "Catalog"

    [MaxLength(255)]
    public string? CatalogImage { get; set; }

    [Required]
    [MaxLength(32)]
    public string Status { get; set; } = "InProgress";

    [MaxLength(64)]
    public string? CommitHash { get; set; }

    [MaxLength(500)]
    public string? CommitMessage { get; set; }

    [MaxLength(120)]
    public string? Branch { get; set; }

    public string Logs { get; set; } = string.Empty;

    public DateTime StartedAt { get; set; } = DateTime.UtcNow;

    public DateTime? FinishedAt { get; set; }
}
