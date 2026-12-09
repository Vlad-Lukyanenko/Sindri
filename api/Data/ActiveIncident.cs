using System.ComponentModel.DataAnnotations;

namespace DevOpsTools.Api.Data;

public class ActiveIncident
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ServerId { get; set; }

    public Server Server { get; set; } = null!;

    [Required]
    [MaxLength(160)]
    public string IncidentKey { get; set; } = string.Empty;

    [Required]
    [MaxLength(500)]
    public string Summary { get; set; } = string.Empty;

    public DateTime FiredAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? ResolvedAtUtc { get; set; }
}
