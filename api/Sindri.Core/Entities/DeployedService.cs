using System.ComponentModel.DataAnnotations;

namespace Sindri.Core.Entities;

public class DeployedService
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ServerId { get; set; }
    public Server Server { get; set; } = null!;

    [Required]
    [MaxLength(64)]
    public string ServiceType { get; set; } = string.Empty;

    [Required]
    [MaxLength(64)]
    public string InstanceName { get; set; } = string.Empty;

    [Required]
    [MaxLength(255)]
    public string InstallPath { get; set; } = string.Empty;

    [Required]
    public string EncryptedConnectionInfo { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
