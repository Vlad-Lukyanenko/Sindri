using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sindri.Infrastructure.Docker;

// Docker rounds the values shown by its CLI before formatting them as strings.
public sealed record DockerContainerStats(
    string? Id,
    string? Name,
    double? CpuPercent,
    long? MemoryUsedBytes,
    long? MemoryLimitBytes,
    double? MemoryPercent,
    long? NetworkReceivedBytes,
    long? NetworkSentBytes,
    long? BlockReadBytes,
    long? BlockWrittenBytes,
    int? PidCount);

internal static partial class DockerStatsParser
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static async Task<IReadOnlyList<DockerContainerStats>> ParseAsync(string output, CancellationToken ct)
    {
        var stats = new List<DockerContainerStats>();
        using var reader = new StringReader(output);
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var row = JsonSerializer.Deserialize<StatsLine>(line, JsonOptions);
            if (row is null || (string.IsNullOrWhiteSpace(row.Id) && string.IsNullOrWhiteSpace(row.Name)))
            {
                continue;
            }

            var (memory, limit) = ParseBytePair(row.MemUsage);
            var (received, sent) = ParseBytePair(row.NetIO);
            var (read, written) = ParseBytePair(row.BlockIO);
            stats.Add(new DockerContainerStats(
                row.Id, row.Name, ParsePercent(row.CPUPerc), memory, limit, ParsePercent(row.MemPerc),
                received, sent, read, written,
                int.TryParse(row.PIDs?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var pids)
                    ? pids
                    : null));
        }

        return stats;
    }

    private static double? ParsePercent(string? text)
    {
        var value = text?.Trim();
        return value is not null && value.EndsWith('%')
            && double.TryParse(value[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var percent)
            && double.IsFinite(percent) && percent >= 0
                ? percent
                : null;
    }

    private static (long? First, long? Second) ParseBytePair(string? text)
    {
        var parts = text?.Split('/', 2, StringSplitOptions.TrimEntries);
        return parts?.Length switch
        {
            1 => (ParseBytes(parts[0]), null),
            2 => (ParseBytes(parts[0]), ParseBytes(parts[1])),
            _ => (null, null)
        };
    }

    private static long? ParseBytes(string text)
    {
        var match = BytesPattern().Match(text);
        if (!match.Success
            || !decimal.TryParse(match.Groups[1].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount))
        {
            return null;
        }

        var multiplier = match.Groups[2].Value.ToUpperInvariant() switch
        {
            "B" => 1L,
            "KB" => 1_000L,
            "MB" => 1_000_000L,
            "GB" => 1_000_000_000L,
            "TB" => 1_000_000_000_000L,
            "PB" => 1_000_000_000_000_000L,
            "KIB" => 1L << 10,
            "MIB" => 1L << 20,
            "GIB" => 1L << 30,
            "TIB" => 1L << 40,
            "PIB" => 1L << 50,
            _ => 0L
        };

        return multiplier > 0 && amount <= (decimal)long.MaxValue / multiplier
            ? (long)decimal.Round(amount * multiplier, 0, MidpointRounding.AwayFromZero)
            : null;
    }

    [GeneratedRegex(@"\A([0-9]+(?:\.[0-9]+)?)\s*([a-zA-Z]+)\z")]
    private static partial Regex BytesPattern();

    private sealed record StatsLine(
        string? Id, string? Name, string? CPUPerc, string? MemUsage, string? MemPerc,
        string? NetIO, string? BlockIO, string? PIDs);
}
