using System.ComponentModel.DataAnnotations;

namespace DevOpsTools.Api.Data;

public class AlertSettings
{
    public int Id { get; set; }

    public Guid? OwnerUserId { get; set; }

    public AppUser? OwnerUser { get; set; }

    public bool IsEnabled { get; set; } = false;

    [MaxLength(1000)]
    public string? TelegramBotToken { get; set; }

    [MaxLength(120)]
    public string? TelegramChatId { get; set; }

    [MaxLength(500)]
    public string? DeadManSwitchUrl { get; set; }

    public int CheckIntervalSeconds { get; set; } = 60;

    public int DiskThresholdPercent { get; set; } = 85;

    public int CpuThresholdPercent { get; set; } = 90;

    public int RamThresholdPercent { get; set; } = 90;

    public int SustainedMinutes { get; set; } = 5;
}
