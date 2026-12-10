using System.ComponentModel.DataAnnotations;

namespace Sindri.Core.Entities;

/// <summary>
/// A user-owned remote storage target (Google Drive, S3, SFTP or WebDAV) used as a
/// backup destination. Credentials are encrypted at rest with ASP.NET Core Data
/// Protection and never returned from the API.
/// </summary>
public class BackupDestination
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid OwnerUserId { get; set; }

    public AppUser OwnerUser { get; set; } = null!;

    [Required]
    [MaxLength(120)]
    public string Name { get; set; } = string.Empty;

    /// <summary>"GoogleDrive" | "S3" | "Sftp" | "WebDav".</summary>
    [Required]
    [MaxLength(32)]
    public string ProviderType { get; set; } = "S3";

    /// <summary>Data-Protection-encrypted JSON of the provider-specific credential model.</summary>
    [Required]
    public string EncryptedCredentialsJson { get; set; } = string.Empty;

    /// <summary>Provider root path (e.g. "SindriBackups"); empty means provider root.</summary>
    [MaxLength(1000)]
    public string BasePath { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? LastTestedAt { get; set; }

    /// <summary>"NotTested" | "Success" | "Failed".</summary>
    [MaxLength(32)]
    public string LastTestStatus { get; set; } = "NotTested";
}