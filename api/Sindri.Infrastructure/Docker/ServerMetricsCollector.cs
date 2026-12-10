using System.Globalization;
using Sindri.Infrastructure.Persistence;
using Sindri.Infrastructure.Ssh;

namespace Sindri.Infrastructure.Docker;

public record CollectedServerMetrics(
    ServerMetricsDto Metrics,
    bool DockerInstalled);

public static class ServerMetricsCollector
{
    private const string MetricsCommand = """
        export LC_ALL=C
        sleep 0.2
        read -r _ u1 n1 s1 i1 w1 q1 sq1 st1 _ < /proc/stat
        sleep 0.5
        read -r _ u2 n2 s2 i2 w2 q2 sq2 st2 _ < /proc/stat
        t1=$((u1+n1+s1+i1+w1+q1+sq1+st1))
        t2=$((u2+n2+s2+i2+w2+q2+sq2+st2))
        dt=$((t2-t1))
        di=$(( (i2+w2) - (i1+w1) ))
        if [ "$dt" -gt 0 ]; then
          cpu=$(LC_ALL=C awk -v dt="$dt" -v di="$di" 'BEGIN { printf "%.1f", ((dt - di) / dt) * 100.0 }')
        else
          cpu="0.0"
        fi
        echo "CPU_PERCENT=$cpu"
        echo "CPU_CORES=$(nproc)"
        echo "LOAD_AVG=$(cut -d' ' -f1-3 /proc/loadavg)"
        free -b | awk '/^Mem:/ { avail = ($7 != "" ? $7 : $4); print "RAM_TOTAL=" $2; print "RAM_AVAIL=" avail }'
        df -P -B1 / | awk 'NR==2 { print "DISK_TOTAL=" $(NF-4); print "DISK_USED=" $(NF-3); print "DISK_AVAIL=" $(NF-2) }'
        echo "UPTIME=$(cut -d' ' -f1 /proc/uptime)"
        if docker --version >/dev/null 2>&1 || sudo -n docker --version >/dev/null 2>&1; then
          echo "DOCKER_INSTALLED=1"
        else
          echo "DOCKER_INSTALLED=0"
        fi
        """;

    public static async Task<CollectedServerMetrics> CollectAsync(
        SshClientService ssh,
        Server server,
        CancellationToken ct,
        TimeSpan? connectTimeout = null)
    {
        var result = await ssh.RunCommandAsync(server, MetricsCommand, ct, connectTimeout);
        if (result.ExitCode != 0 && string.IsNullOrWhiteSpace(result.StdOut))
        {
            var err = string.IsNullOrWhiteSpace(result.StdErr)
                ? $"Metrics command failed (exit {result.ExitCode})"
                : result.StdErr.Trim();
            throw new InvalidOperationException(err);
        }

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var reader = new StringReader(result.StdOut);
        string? line;
        while ((line = await reader.ReadLineAsync(ct)) is not null)
        {
            var idx = line.IndexOf('=');
            if (idx > 0)
            {
                values[line[..idx].Trim()] = line[(idx + 1)..].Trim();
            }
        }

        var cpuPercent = Math.Clamp(ParseDouble(values, "CPU_PERCENT"), 0, 100);
        var cpuCores = Math.Max(1, (int)ParseLong(values, "CPU_CORES"));
        var loadAvg = values.TryGetValue("LOAD_AVG", out var la) ? la : "0.00 0.00 0.00";

        var ramTotal = ParseLong(values, "RAM_TOTAL");
        var ramAvail = ParseLong(values, "RAM_AVAIL");
        var ramUsed = Math.Max(0, ramTotal - ramAvail);
        var ramPercent = ramTotal > 0 ? Math.Round(ramUsed * 100.0 / ramTotal, 1) : 0;

        var diskTotal = ParseLong(values, "DISK_TOTAL");
        var diskUsed = ParseLong(values, "DISK_USED");
        long? diskAvailable = values.TryGetValue("DISK_AVAIL", out var rawDiskAvailable)
            && long.TryParse(rawDiskAvailable, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedDiskAvailable)
            ? Math.Max(0, parsedDiskAvailable)
            : null;
        var diskPercent = diskTotal > 0 ? Math.Round(diskUsed * 100.0 / diskTotal, 1) : 0;

        var uptimeSeconds = Math.Max(0, (long)Math.Floor(ParseDouble(values, "UPTIME")));
        var dockerInstalled = values.TryGetValue("DOCKER_INSTALLED", out var dk)
            ? dk == "1"
            : server.DockerInstalled;

        var dto = new ServerMetricsDto(
            Math.Round(cpuPercent, 1),
            cpuCores,
            loadAvg,
            ramUsed,
            ramTotal,
            Math.Clamp(ramPercent, 0, 100),
            diskUsed,
            diskTotal,
            Math.Clamp(diskPercent, 0, 100),
            uptimeSeconds,
            DateTimeOffset.UtcNow,
            diskAvailable);

        return new CollectedServerMetrics(dto, dockerInstalled);
    }

    public static string FormatUptime(long totalSeconds)
    {
        var days = totalSeconds / 86400;
        var hours = (totalSeconds % 86400) / 3600;
        var minutes = (totalSeconds % 3600) / 60;

        if (days > 0) return $"{days}d {hours}h {minutes}m";
        if (hours > 0) return $"{hours}h {minutes}m";
        return $"{minutes}m";
    }

    private static double ParseDouble(Dictionary<string, string> dict, string key) =>
        dict.TryGetValue(key, out var raw) && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
            ? v
            : 0;

    private static long ParseLong(Dictionary<string, string> dict, string key) =>
        dict.TryGetValue(key, out var raw) && long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
            ? v
            : 0;
}
