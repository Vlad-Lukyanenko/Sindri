using System.ComponentModel.DataAnnotations;
using DevOpsTools.Api.Data;

namespace DevOpsTools.Api.Features.Alerts;

public record AlertSettingsDto(
    bool IsEnabled,
    bool HasTelegramBotToken,
    string? TelegramBotTokenMasked,
    string? TelegramChatId,
    string? DeadManSwitchUrl,
    int CheckIntervalSeconds,
    int DiskThresholdPercent,
    int CpuThresholdPercent,
    int RamThresholdPercent,
    int SustainedMinutes);

public record UpdateAlertSettingsRequest(
    bool IsEnabled,
    [MaxLength(500)] string? TelegramBotToken,
    bool ClearTelegramBotToken,
    [MaxLength(120)] string? TelegramChatId,
    [MaxLength(500)] string? DeadManSwitchUrl,
    [Range(15, 3600)] int CheckIntervalSeconds = 60,
    [Range(10, 99)] int DiskThresholdPercent = 85,
    [Range(10, 100)] int CpuThresholdPercent = 90,
    [Range(10, 100)] int RamThresholdPercent = 90,
    [Range(1, 120)] int SustainedMinutes = 5);

public record SendTestAlertRequest(
    [MaxLength(500)] string? TelegramBotToken,
    [MaxLength(120)] string? TelegramChatId);

public record SendTestAlertResponse(
    bool Success,
    string Message);

public record ActiveIncidentDto(
    Guid Id,
    Guid ServerId,
    string ServerName,
    string IncidentKey,
    string Summary,
    DateTime FiredAtUtc,
    DateTime? ResolvedAtUtc,
    bool IsActive)
{
    public static ActiveIncidentDto FromEntity(ActiveIncident entity, string? serverName = null) => new(
        entity.Id,
        entity.ServerId,
        serverName ?? entity.Server?.Name ?? "Unknown Server",
        entity.IncidentKey,
        entity.Summary,
        DateTime.SpecifyKind(entity.FiredAtUtc, DateTimeKind.Utc),
        entity.ResolvedAtUtc.HasValue
            ? DateTime.SpecifyKind(entity.ResolvedAtUtc.Value, DateTimeKind.Utc)
            : null,
        entity.ResolvedAtUtc is null);
}
