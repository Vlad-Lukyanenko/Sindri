using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Sindri.Infrastructure.Persistence;
using Sindri.Infrastructure.Security;

namespace Sindri.Infrastructure.Alerts;

public record TelegramSendResult(bool Success, string? ErrorMessage = null);

public class TelegramNotificationService(
    IHttpClientFactory httpClientFactory,
    SecretProtector secretProtector,
    HostGuardService hostGuard,
    ILogger<TelegramNotificationService> logger)
{
    public const string DeadManSwitchClientName = "DeadManSwitch";

    private static readonly TimeSpan TelegramTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DeadManSwitchTimeout = TimeSpan.FromSeconds(10);

    public string ProtectToken(string rawToken) =>
        secretProtector.Protect(rawToken.Trim());

    public string? UnprotectTokenSafe(string? storedToken)
    {
        if (string.IsNullOrWhiteSpace(storedToken))
        {
            return null;
        }

        try
        {
            return secretProtector.Unprotect(storedToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Unable to decrypt stored Telegram bot token.");
            return null;
        }
    }

    public static string? MaskToken(string? rawToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return null;
        }

        var trimmed = rawToken.Trim();
        var colonIdx = trimmed.IndexOf(':');
        if (colonIdx > 0 && trimmed.Length > colonIdx + 5)
        {
            var botId = trimmed[..Math.Min(colonIdx, 12)];
            var suffix = trimmed[^4..];
            return $"{botId}:••••••••{suffix}";
        }

        if (trimmed.Length > 8)
        {
            return $"{trimmed[..4]}••••••••{trimmed[^4..]}";
        }

        return "••••••••";
    }

    public async Task<TelegramSendResult> SendMessageAsync(
        string botToken,
        string chatId,
        string htmlText,
        CancellationToken ct = default)
    {
        var cleanToken = botToken.Trim();
        var cleanChatId = chatId.Trim();

        if (string.IsNullOrWhiteSpace(cleanToken) || cleanToken.Any(char.IsWhiteSpace) || cleanToken.Contains('/'))
        {
            return new TelegramSendResult(false, "Invalid Telegram Bot Token format.");
        }

        if (string.IsNullOrWhiteSpace(cleanChatId))
        {
            return new TelegramSendResult(false, "Telegram Chat ID is required.");
        }

        var url = $"https://api.telegram.org/bot{cleanToken}/sendMessage";

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TelegramTimeout);

        try
        {
            var client = httpClientFactory.CreateClient();
            var payload = new
            {
                chat_id = cleanChatId,
                text = htmlText,
                parse_mode = "HTML",
                disable_web_page_preview = true
            };

            using var response = await client.PostAsJsonAsync(url, payload, cts.Token);
            if (response.IsSuccessStatusCode)
            {
                return new TelegramSendResult(true);
            }

            var errorDetail = $"Telegram API returned HTTP {(int)response.StatusCode}.";
            try
            {
                var rawBody = await response.Content.ReadAsStringAsync(cts.Token);
                using var doc = JsonDocument.Parse(rawBody);
                if (doc.RootElement.TryGetProperty("description", out var descProp)
                    && descProp.ValueKind == JsonValueKind.String)
                {
                    var desc = descProp.GetString();
                    if (!string.IsNullOrWhiteSpace(desc))
                    {
                        errorDetail = $"Telegram API error: {desc}";
                    }
                }
            }
            catch
            {
                // Keep generic status code message if JSON body cannot be parsed
            }

            return new TelegramSendResult(false, errorDetail);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new TelegramSendResult(false, "Request to Telegram API timed out.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new TelegramSendResult(false, $"Failed to reach Telegram API: {ex.Message}");
        }
    }

    public async Task PingDeadManSwitchAsync(string url, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            logger.LogWarning("Skipping Dead Man's Switch ping because URL scheme is invalid.");
            return;
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(DeadManSwitchTimeout);

        try
        {
            // Re-check the resolved host right before each GET so a hostname that was
            // public at save time cannot later be re-pointed (DNS rebinding) at a
            // private address such as 169.254.169.254 or host.docker.internal.
            await hostGuard.EnsureAllowedHostAsync(uri.Host, isAdmin: false, cts.Token);

            // Use a dedicated client with redirects disabled so a saved public URL
            // cannot be bounced to a private address (169.254.169.254, host.docker.internal, ...).
            var client = httpClientFactory.CreateClient(DeadManSwitchClientName);
            using var response = await client.GetAsync(uri, cts.Token);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "Dead Man's Switch ping returned HTTP {StatusCode}.",
                    (int)response.StatusCode);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutting down
        }
        catch (Exception ex) when (ex is HostGuardException or HostResolutionException)
        {
            logger.LogWarning(
                ex,
                "Skipping Dead Man's Switch ping because its host is restricted or cannot be resolved.");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Dead Man's Switch ping failed.");
        }
    }

    public static string BuildFiringMessage(
        Server server,
        string incidentKey,
        string summary,
        DateTime firedAtUtc)
    {
        var safeName = WebUtility.HtmlEncode(server.Name);
        var safeHost = WebUtility.HtmlEncode($"{server.Host}:{server.Port}");
        var safeSummary = WebUtility.HtmlEncode(summary);
        var safeKey = WebUtility.HtmlEncode(incidentKey);

        return $"""
            🚨 <b>FIRING</b> — <b>{safeName}</b> (<code>{safeHost}</code>)
            <b>Issue:</b> {safeSummary}
            <b>Key:</b> <code>{safeKey}</code>
            <b>Time:</b> {firedAtUtc:yyyy-MM-dd HH:mm:ss} UTC
            """;
    }

    public static string BuildResolvedMessage(
        Server server,
        string incidentKey,
        string summary,
        DateTime firedAtUtc,
        DateTime resolvedAtUtc)
    {
        var safeName = WebUtility.HtmlEncode(server.Name);
        var safeHost = WebUtility.HtmlEncode($"{server.Host}:{server.Port}");
        var safeSummary = WebUtility.HtmlEncode(summary);
        var safeKey = WebUtility.HtmlEncode(incidentKey);
        var duration = FormatDuration(resolvedAtUtc - firedAtUtc);

        return $"""
            ✅ <b>RESOLVED</b> — <b>{safeName}</b> (<code>{safeHost}</code>)
            <b>Issue:</b> {safeSummary}
            <b>Key:</b> <code>{safeKey}</code>
            <b>Duration:</b> {duration}
            <b>Time:</b> {resolvedAtUtc:yyyy-MM-dd HH:mm:ss} UTC
            """;
    }

    public static string BuildTestMessage() =>
        $"""
        🔔 <b>SindriLab Test Alert</b>
        Background monitoring notifications are configured and working.
        <b>Time:</b> {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC
        """;

    private static string FormatDuration(TimeSpan span)
    {
        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }

        if (span.TotalDays >= 1)
        {
            return $"{(int)span.TotalDays}d {span.Hours}h {span.Minutes}m";
        }

        if (span.TotalHours >= 1)
        {
            return $"{(int)span.TotalHours}h {span.Minutes}m";
        }

        if (span.TotalMinutes >= 1)
        {
            return $"{(int)span.TotalMinutes}m {span.Seconds}s";
        }

        return $"{Math.Max(1, (int)Math.Round(span.TotalSeconds))}s";
    }
}
