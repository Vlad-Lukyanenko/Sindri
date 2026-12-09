namespace DevOpsTools.Api.Data;

public class AppUpdateStatus
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ServerId { get; set; }
    public string AppName { get; set; } = string.Empty;
    public string ImageReference { get; set; } = string.Empty;
    public string? LocalDigest { get; set; }
    public string? RemoteDigest { get; set; }
    public bool HasUpdate { get; set; }
    public DateTime? LastCheckedAtUtc { get; set; }
    public string? LastError { get; set; }
}
