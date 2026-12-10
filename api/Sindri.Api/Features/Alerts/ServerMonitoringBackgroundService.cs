using System.Collections.Concurrent;
using System.Globalization;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Infrastructure.Ssh;
using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Features.Alerts;

public sealed class ServerMonitorRuntimeState
{
    public int ConsecutiveSshFailures { get; set; }
    public DateTime? CpuBreachStartedAtUtc { get; set; }
    public DateTime? RamBreachStartedAtUtc { get; set; }
}

public sealed class MonitoringControlService
{
    private readonly ConcurrentDictionary<Guid, ServerMonitorRuntimeState> _states = new();
    private readonly object _wakeLock = new();
    private CancellationTokenSource _sleepCts = new();

    public ServerMonitorRuntimeState GetOrAddState(Guid serverId) =>
        _states.GetOrAdd(serverId, _ => new ServerMonitorRuntimeState());

    public void ClearServerState(Guid serverId) =>
        _states.TryRemove(serverId, out _);

    public void ClearAllStates() =>
        _states.Clear();

    public void PruneStates(HashSet<Guid> activeServerIds)
    {
        foreach (var key in _states.Keys)
        {
            if (!activeServerIds.Contains(key))
            {
                _states.TryRemove(key, out _);
            }
        }
    }

    public void WakeUp()
    {
        lock (_wakeLock)
        {
            try
            {
                _sleepCts.Cancel();
            }
            catch
            {
                // Ignore if already disposed
            }
        }
    }

    public async Task DelayOrWakeAsync(TimeSpan delay, CancellationToken stoppingToken)
    {
        CancellationToken wakeToken;
        lock (_wakeLock)
        {
            if (_sleepCts.IsCancellationRequested)
            {
                _sleepCts.Dispose();
                _sleepCts = new CancellationTokenSource();
            }
            wakeToken = _sleepCts.Token;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, wakeToken);
        try
        {
            await Task.Delay(delay, linked.Token);
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
        {
            // Woken up early due to settings or server monitoring change
        }
    }
}

public sealed class ServerMonitoringBackgroundService(
    IServiceScopeFactory scopeFactory,
    SshClientService ssh,
    TelegramNotificationService telegram,
    MonitoringControlService control,
    ILogger<ServerMonitoringBackgroundService> logger) : BackgroundService
{
    private static readonly TimeSpan PerServerConnectTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan PerServerCommandTimeout = TimeSpan.FromSeconds(25);

    private const string ProbeScript = """
        export LC_ALL=C
        read -r _ u1 n1 s1 i1 w1 q1 sq1 st1 _ < /proc/stat
        sleep 0.2
        read -r _ u2 n2 s2 i2 w2 q2 sq2 st2 _ < /proc/stat
        t1=$((u1+n1+s1+i1+w1+q1+sq1+st1))
        t2=$((u2+n2+s2+i2+w2+q2+sq2+st2))
        dt=$((t2-t1))
        di=$(( (i2+w2) - (i1+w1) ))
        if [ "$dt" -gt 0 ]; then
          cpu=$(awk -v dt="$dt" -v di="$di" 'BEGIN { printf "%.1f", (dt - di) * 100 / dt }')
        else
          cpu="0.0"
        fi
        echo "CPU_PERCENT=$cpu"
        free -b | awk '/^Mem:/ { avail = ($7 != "" ? $7 : $4); print "RAM_TOTAL=" $2; print "RAM_AVAIL=" avail }'
        df -P -B1 / | awk 'NR==2 { print "DISK_TOTAL=" $(NF-4); print "DISK_USED=" $(NF-3) }'
        if docker ps -q >/dev/null 2>&1; then
          DOCKER="docker"
        elif sudo -n docker ps -q >/dev/null 2>&1; then
          DOCKER="sudo -n docker"
        else
          DOCKER=""
        fi
        if [ -n "$DOCKER" ]; then
          echo "DOCKER_AVAILABLE=1"
        else
          echo "DOCKER_AVAILABLE=0"
        fi
        echo "===CONTAINERS==="
        if [ -n "$DOCKER" ]; then
          IDS=$($DOCKER ps -aq 2>/dev/null || true)
          if [ -n "$IDS" ]; then
            $DOCKER inspect --format '{{.Name}}|{{.HostConfig.RestartPolicy.Name}}|{{.State.Status}}|{{.State.ExitCode}}|{{if .State.Health}}{{.State.Health.Status}}{{else}}none{{end}}' $IDS 2>/dev/null || true
          fi
        fi
        """;

    public static async Task<AlertSettings> EnsureSettingsInitializedAsync(
        AppDbContext db,
        Guid ownerUserId,
        CancellationToken ct = default)
    {
        var settings = await db.AlertSettings
            .FirstOrDefaultAsync(a => a.OwnerUserId == ownerUserId, ct);

        if (settings is not null)
        {
            return settings;
        }

        var legacy = await db.AlertSettings
            .OrderBy(a => a.Id)
            .FirstOrDefaultAsync(a => a.OwnerUserId == null, ct);

        if (legacy is not null && await db.Users.AnyAsync(
                u => u.Id == ownerUserId && u.Role == UserRoles.Admin,
                ct))
        {
            legacy.OwnerUserId = ownerUserId;
            await db.SaveChangesAsync(ct);
            return legacy;
        }

        settings = new AlertSettings
        {
            OwnerUserId = ownerUserId,
            IsEnabled = false,
            CheckIntervalSeconds = 60,
            DiskThresholdPercent = 85,
            CpuThresholdPercent = 90,
            RamThresholdPercent = 90,
            SustainedMinutes = 5
        };

        db.AlertSettings.Add(settings);
        await db.SaveChangesAsync(ct);
        return settings;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var intervalSeconds = 60;

            try
            {
                List<AlertSettings> enabledSettings;
                List<Server> monitoredServers;

                using (var scope = scopeFactory.CreateScope())
                {
                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                    enabledSettings = await db.AlertSettings
                        .AsNoTracking()
                        .Where(a => a.IsEnabled && a.OwnerUserId != null)
                        .ToListAsync(stoppingToken);

                    if (enabledSettings.Count == 0)
                    {
                        control.ClearAllStates();
                        await control.DelayOrWakeAsync(TimeSpan.FromSeconds(intervalSeconds), stoppingToken);
                        continue;
                    }

                    intervalSeconds = Math.Clamp(
                        enabledSettings.Min(s => s.CheckIntervalSeconds),
                        15,
                        3600);

                    var enabledOwnerIds = enabledSettings
                        .Select(s => s.OwnerUserId!.Value)
                        .ToHashSet();

                    monitoredServers = await db.Servers
                        .AsNoTracking()
                        .Where(s => s.IsMonitoringEnabled && enabledOwnerIds.Contains(s.OwnerUserId))
                        .ToListAsync(stoppingToken);
                }

                control.PruneStates(monitoredServers.Select(s => s.Id).ToHashSet());

                var settingsByOwner = enabledSettings
                    .ToDictionary(s => s.OwnerUserId!.Value);

                if (monitoredServers.Count > 0)
                {
                    await Parallel.ForEachAsync(
                        monitoredServers,
                        new ParallelOptions
                        {
                            MaxDegreeOfParallelism = 4,
                            CancellationToken = stoppingToken
                        },
                        async (server, ct) =>
                        {
                            if (!settingsByOwner.TryGetValue(server.OwnerUserId, out var userSettings))
                            {
                                return;
                            }

                            var botToken = telegram.UnprotectTokenSafe(userSettings.TelegramBotToken);
                            var chatId = userSettings.TelegramChatId;
                            await CheckServerAsync(server, userSettings, botToken, chatId, ct);
                        });
                }

                foreach (var userSettings in enabledSettings)
                {
                    if (!string.IsNullOrWhiteSpace(userSettings.DeadManSwitchUrl))
                    {
                        await telegram.PingDeadManSwitchAsync(userSettings.DeadManSwitchUrl, stoppingToken);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unexpected error during background monitoring cycle.");
            }

            await control.DelayOrWakeAsync(TimeSpan.FromSeconds(intervalSeconds), stoppingToken);
        }
    }

    private async Task CheckServerAsync(
        Server server,
        AlertSettings settings,
        string? botToken,
        string? chatId,
        CancellationToken stoppingToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var activeIncidents = await db.ActiveIncidents
            .Where(i => i.ServerId == server.Id && i.ResolvedAtUtc == null)
            .ToListAsync(stoppingToken);

        var runtimeState = control.GetOrAddState(server.Id);
        var pendingNotifications = new List<string>();

        ProbeData? probe = null;
        string? probeError = null;

        using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        probeCts.CancelAfter(PerServerCommandTimeout);

        try
        {
            var result = await ssh.RunCommandAsync(
                server,
                ProbeScript,
                probeCts.Token,
                PerServerConnectTimeout);

            probe = ParseProbeOutput(result);
            if (probe is null)
            {
                probeError = !string.IsNullOrWhiteSpace(result.StdErr)
                    ? result.StdErr.Trim()
                    : $"SSH probe returned incomplete metrics (exit {result.ExitCode}).";
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            probeError = "SSH connection or health check timed out.";
        }
        catch (Exception ex)
        {
            probeError = ex.Message;
        }

        var now = DateTime.UtcNow;

        if (probe is null)
        {
            runtimeState.ConsecutiveSshFailures++;
            if (runtimeState.ConsecutiveSshFailures >= 2)
            {
                var summary =
                    $"Server unreachable via SSH ({runtimeState.ConsecutiveSshFailures} consecutive failed checks): {TruncateText(probeError ?? "Unknown SSH error", 220)}";
                QueueFireIfMissing(
                    db,
                    activeIncidents,
                    pendingNotifications,
                    server,
                    "vm_offline",
                    summary,
                    now);
            }

            await PersistAndNotifyAsync(db, pendingNotifications, botToken, chatId, stoppingToken);
            return;
        }

        // Server is reachable
        runtimeState.ConsecutiveSshFailures = 0;

        QueueResolveIfActive(
            activeIncidents,
            pendingNotifications,
            server,
            "vm_offline",
            "Server is reachable via SSH again.",
            now);

        // 2. Disk Usage (root /) with 5% hysteresis
        var diskThreshold = Math.Clamp(settings.DiskThresholdPercent, 10, 99);
        var diskResolveThreshold = Math.Max(0, diskThreshold - 5);
        if (probe.DiskPercent >= diskThreshold)
        {
            QueueFireIfMissing(
                db,
                activeIncidents,
                pendingNotifications,
                server,
                "disk_high",
                string.Create(CultureInfo.InvariantCulture, $"Root disk (/) usage is {probe.DiskPercent:0.0}% (threshold: {diskThreshold}%)."),
                now);
        }
        else if (probe.DiskPercent < diskResolveThreshold)
        {
            QueueResolveIfActive(
                activeIncidents,
                pendingNotifications,
                server,
                "disk_high",
                string.Create(CultureInfo.InvariantCulture, $"Root disk (/) usage dropped to {probe.DiskPercent:0.0}% (below {diskResolveThreshold}%)."),
                now);
        }

        // 3. Sustained CPU & RAM with 5% hysteresis
        var sustainedMinutes = Math.Clamp(settings.SustainedMinutes, 1, 120);
        var requiredSustainedSpan = TimeSpan.FromMinutes(sustainedMinutes) - TimeSpan.FromSeconds(2);

        var cpuThreshold = Math.Clamp(settings.CpuThresholdPercent, 10, 100);
        var cpuResolveThreshold = Math.Max(0, cpuThreshold - 5);
        var isCpuActive = activeIncidents.Any(i => i.IncidentKey == "cpu_high" && i.ResolvedAtUtc is null);

        if (probe.CpuPercent >= cpuThreshold)
        {
            runtimeState.CpuBreachStartedAtUtc ??= now;
            if (!isCpuActive && (now - runtimeState.CpuBreachStartedAtUtc.Value) >= requiredSustainedSpan)
            {
                QueueFireIfMissing(
                    db,
                    activeIncidents,
                    pendingNotifications,
                    server,
                    "cpu_high",
                    string.Create(CultureInfo.InvariantCulture, $"CPU usage at {probe.CpuPercent:0.0}% (>= {cpuThreshold}% sustained for {sustainedMinutes}m)."),
                    now);
            }
        }
        else
        {
            if (!isCpuActive)
            {
                runtimeState.CpuBreachStartedAtUtc = null;
            }
            else if (probe.CpuPercent < cpuResolveThreshold)
            {
                runtimeState.CpuBreachStartedAtUtc = null;
                QueueResolveIfActive(
                    activeIncidents,
                    pendingNotifications,
                    server,
                    "cpu_high",
                    string.Create(CultureInfo.InvariantCulture, $"CPU usage recovered to {probe.CpuPercent:0.0}% (below {cpuResolveThreshold}%)."),
                    now);
            }
        }

        var ramThreshold = Math.Clamp(settings.RamThresholdPercent, 10, 100);
        var ramResolveThreshold = Math.Max(0, ramThreshold - 5);
        var isRamActive = activeIncidents.Any(i => i.IncidentKey == "ram_high" && i.ResolvedAtUtc is null);

        if (probe.RamPercent >= ramThreshold)
        {
            runtimeState.RamBreachStartedAtUtc ??= now;
            if (!isRamActive && (now - runtimeState.RamBreachStartedAtUtc.Value) >= requiredSustainedSpan)
            {
                QueueFireIfMissing(
                    db,
                    activeIncidents,
                    pendingNotifications,
                    server,
                    "ram_high",
                    string.Create(CultureInfo.InvariantCulture, $"RAM usage at {probe.RamPercent:0.0}% (>= {ramThreshold}% sustained for {sustainedMinutes}m)."),
                    now);
            }
        }
        else
        {
            if (!isRamActive)
            {
                runtimeState.RamBreachStartedAtUtc = null;
            }
            else if (probe.RamPercent < ramResolveThreshold)
            {
                runtimeState.RamBreachStartedAtUtc = null;
                QueueResolveIfActive(
                    activeIncidents,
                    pendingNotifications,
                    server,
                    "ram_high",
                    string.Create(CultureInfo.InvariantCulture, $"RAM usage recovered to {probe.RamPercent:0.0}% (below {ramResolveThreshold}%)."),
                    now);
            }
        }

        // 4. Container Health (only when Docker CLI is accessible on the VM)
        if (probe.DockerAvailable)
        {
            var containersByName = new Dictionary<string, InspectedContainerInfo>(StringComparer.Ordinal);
            foreach (var c in probe.Containers)
            {
                containersByName[c.Name] = c;

                if (!c.HasRestartPolicy)
                {
                    continue;
                }

                var incidentKey = $"container_down:{c.Name}";
                string? failureSummary = null;

                if (string.Equals(c.State, "restarting", StringComparison.OrdinalIgnoreCase))
                {
                    failureSummary = $"Container '{c.Name}' is crash-looping (state: restarting).";
                }
                else if (string.Equals(c.Health, "unhealthy", StringComparison.OrdinalIgnoreCase))
                {
                    failureSummary = $"Container '{c.Name}' health check reported unhealthy.";
                }
                else if ((string.Equals(c.State, "exited", StringComparison.OrdinalIgnoreCase)
                          || string.Equals(c.State, "dead", StringComparison.OrdinalIgnoreCase))
                         && c.ExitCode != 0)
                {
                    failureSummary = $"Container '{c.Name}' stopped unexpectedly (state: {c.State}, exit code: {c.ExitCode}).";
                }

                if (failureSummary is not null)
                {
                    QueueFireIfMissing(
                        db,
                        activeIncidents,
                        pendingNotifications,
                        server,
                        incidentKey,
                        failureSummary,
                        now);
                }
            }

            foreach (var incident in activeIncidents.Where(i =>
                         i.ResolvedAtUtc is null
                         && i.IncidentKey.StartsWith("container_down:", StringComparison.Ordinal)).ToList())
            {
                var containerName = incident.IncidentKey["container_down:".Length..];
                if (containersByName.TryGetValue(containerName, out var info))
                {
                    var isHealthyOrNoCheck =
                        string.Equals(info.Health, "none", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(info.Health, "healthy", StringComparison.OrdinalIgnoreCase);

                    if (string.Equals(info.State, "running", StringComparison.OrdinalIgnoreCase) && isHealthyOrNoCheck)
                    {
                        var resolvedSummary = string.Equals(info.Health, "healthy", StringComparison.OrdinalIgnoreCase)
                            ? $"Container '{containerName}' is running and healthy."
                            : $"Container '{containerName}' is running again.";

                        QueueResolveIfActive(
                            activeIncidents,
                            pendingNotifications,
                            server,
                            incident.IncidentKey,
                            resolvedSummary,
                            now);
                    }
                    else if (string.Equals(info.State, "exited", StringComparison.OrdinalIgnoreCase) && info.ExitCode == 0)
                    {
                        QueueResolveIfActive(
                            activeIncidents,
                            pendingNotifications,
                            server,
                            incident.IncidentKey,
                            $"Container '{containerName}' exited cleanly (exit code 0).",
                            now);
                    }
                }
                else
                {
                    // Container was removed from the VM; close active incident silently so it does not stay stuck active
                    incident.ResolvedAtUtc = now;
                }
            }
        }

        await PersistAndNotifyAsync(db, pendingNotifications, botToken, chatId, stoppingToken);
    }

    private static void QueueFireIfMissing(
        AppDbContext db,
        List<ActiveIncident> activeIncidents,
        List<string> pendingNotifications,
        Server server,
        string incidentKey,
        string summary,
        DateTime now)
    {
        if (activeIncidents.Any(i => i.IncidentKey == incidentKey && i.ResolvedAtUtc is null))
        {
            return;
        }

        var clippedKey = incidentKey.Length > 160 ? incidentKey[..160] : incidentKey;
        var clippedSummary = TruncateText(summary, 500);

        var created = new ActiveIncident
        {
            Id = Guid.NewGuid(),
            ServerId = server.Id,
            IncidentKey = clippedKey,
            Summary = clippedSummary,
            FiredAtUtc = now,
            ResolvedAtUtc = null
        };

        db.ActiveIncidents.Add(created);
        activeIncidents.Add(created);
        pendingNotifications.Add(
            TelegramNotificationService.BuildFiringMessage(server, clippedKey, clippedSummary, now));
    }

    private static void QueueResolveIfActive(
        List<ActiveIncident> activeIncidents,
        List<string> pendingNotifications,
        Server server,
        string incidentKey,
        string resolvedSummary,
        DateTime now)
    {
        var matches = activeIncidents
            .Where(i => i.IncidentKey == incidentKey && i.ResolvedAtUtc is null)
            .ToList();

        if (matches.Count == 0)
        {
            return;
        }

        var earliestFiredAt = matches.Min(m => m.FiredAtUtc);
        foreach (var match in matches)
        {
            match.ResolvedAtUtc = now;
        }

        pendingNotifications.Add(
            TelegramNotificationService.BuildResolvedMessage(
                server,
                incidentKey,
                TruncateText(resolvedSummary, 400),
                earliestFiredAt,
                now));
    }

    private async Task PersistAndNotifyAsync(
        AppDbContext db,
        List<string> pendingNotifications,
        string? botToken,
        string? chatId,
        CancellationToken ct)
    {
        if (db.ChangeTracker.HasChanges())
        {
            await db.SaveChangesAsync(ct);
        }

        if (pendingNotifications.Count == 0
            || string.IsNullOrWhiteSpace(botToken)
            || string.IsNullOrWhiteSpace(chatId))
        {
            return;
        }

        foreach (var message in pendingNotifications)
        {
            var res = await telegram.SendMessageAsync(botToken, chatId, message, ct);
            if (!res.Success)
            {
                logger.LogWarning("Failed to send Telegram alert notification: {Error}", res.ErrorMessage);
            }
        }
    }

    private static ProbeData? ParseProbeOutput(SshCommandResult result)
    {
        if (string.IsNullOrWhiteSpace(result.StdOut))
        {
            return null;
        }

        var metrics = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var containers = new List<InspectedContainerInfo>();
        var inContainersSection = false;

        using var reader = new StringReader(result.StdOut);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                continue;
            }

            if (string.Equals(trimmed, "===CONTAINERS===", StringComparison.Ordinal))
            {
                inContainersSection = true;
                continue;
            }

            if (!inContainersSection)
            {
                var eqIdx = trimmed.IndexOf('=');
                if (eqIdx > 0)
                {
                    metrics[trimmed[..eqIdx].Trim()] = trimmed[(eqIdx + 1)..].Trim();
                }
            }
            else
            {
                var parts = trimmed.Split('|');
                if (parts.Length < 5)
                {
                    continue;
                }

                var name = parts[0].Trim().TrimStart('/');
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                var restartPolicy = parts[1].Trim();
                var state = parts[2].Trim();
                _ = int.TryParse(parts[3].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var exitCode);
                var health = parts[4].Trim();

                var hasRestartPolicy =
                    !string.IsNullOrEmpty(restartPolicy)
                    && !string.Equals(restartPolicy, "no", StringComparison.OrdinalIgnoreCase);

                containers.Add(new InspectedContainerInfo(
                    name,
                    hasRestartPolicy,
                    state,
                    exitCode,
                    health));
            }
        }

        if (!metrics.ContainsKey("CPU_PERCENT")
            || !metrics.ContainsKey("RAM_TOTAL")
            || !metrics.ContainsKey("DISK_TOTAL"))
        {
            return null;
        }

        var cpuPercent = Math.Clamp(ParseDouble(metrics, "CPU_PERCENT"), 0, 100);

        var ramTotal = ParseLong(metrics, "RAM_TOTAL");
        var ramAvail = ParseLong(metrics, "RAM_AVAIL");
        var ramUsed = Math.Max(0, ramTotal - ramAvail);
        var ramPercent = ramTotal > 0 ? Math.Clamp(Math.Round(ramUsed * 100.0 / ramTotal, 1), 0, 100) : 0;

        var diskTotal = ParseLong(metrics, "DISK_TOTAL");
        var diskUsed = ParseLong(metrics, "DISK_USED");
        var diskPercent = diskTotal > 0 ? Math.Clamp(Math.Round(diskUsed * 100.0 / diskTotal, 1), 0, 100) : 0;

        var dockerAvailable = metrics.TryGetValue("DOCKER_AVAILABLE", out var da) && da == "1";

        return new ProbeData(cpuPercent, ramPercent, diskPercent, dockerAvailable, containers);
    }

    private static double ParseDouble(Dictionary<string, string> dict, string key) =>
        dict.TryGetValue(key, out var raw)
        && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
            ? v
            : 0;

    private static long ParseLong(Dictionary<string, string> dict, string key) =>
        dict.TryGetValue(key, out var raw)
        && long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
            ? v
            : 0;

    private static string TruncateText(string value, int maxLength) =>
        value.Length <= maxLength ? value : string.Concat(value.AsSpan(0, maxLength - 3), "...");

    private sealed record InspectedContainerInfo(
        string Name,
        bool HasRestartPolicy,
        string State,
        int ExitCode,
        string Health);

    private sealed record ProbeData(
        double CpuPercent,
        double RamPercent,
        double DiskPercent,
        bool DockerAvailable,
        List<InspectedContainerInfo> Containers);
}
