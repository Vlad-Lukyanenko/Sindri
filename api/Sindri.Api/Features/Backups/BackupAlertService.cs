using System.Net;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Alerts;
using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Features.Backups;

/// <summary>
/// Sends per-owner Telegram notifications when a scheduled (or manual) backup fails.
/// </summary>
public sealed class BackupAlertService(
    AppDbContext db,
    TelegramNotificationService telegram,
    ILogger<BackupAlertService> logger)
{
    public async Task NotifyBackupFailedAsync(
        WebApp app,
        BackupDestination destination,
        BackupSnapshot snapshot,
        string triggerType,
        CancellationToken ct)
    {
        try
        {
            var settings = await db.AlertSettings
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.OwnerUserId == app.Server.OwnerUserId, ct);

            if (settings is not { IsEnabled: true })
            {
                return;
            }

            var botToken = telegram.UnprotectTokenSafe(settings.TelegramBotToken);
            if (string.IsNullOrWhiteSpace(botToken) || string.IsNullOrWhiteSpace(settings.TelegramChatId))
            {
                return;
            }

            var message = $"""
                ❌ <b>Backup failed</b> — {WebUtility.HtmlEncode(app.Name)}
                <b>Server:</b> {WebUtility.HtmlEncode(app.Server.Name)}
                <b>Destination:</b> {WebUtility.HtmlEncode(destination.Name)} ({WebUtility.HtmlEncode(destination.ProviderType)})
                <b>Trigger:</b> {WebUtility.HtmlEncode(triggerType)}
                <b>Time:</b> {snapshot.StartedAt:yyyy-MM-dd HH:mm:ss} UTC
                <b>Error:</b> {WebUtility.HtmlEncode(Truncate(snapshot.ErrorMessage ?? "Unknown error", 300))}
                """;

            var result = await telegram.SendMessageAsync(botToken, settings.TelegramChatId, message, ct);
            if (!result.Success)
            {
                logger.LogWarning("Failed to send backup failure alert: {Error}", result.ErrorMessage);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to dispatch backup failure notification.");
        }
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..(max - 3)] + "...";
}