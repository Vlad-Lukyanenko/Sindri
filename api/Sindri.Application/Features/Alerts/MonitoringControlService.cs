using System.Collections.Concurrent;

namespace Sindri.Application.Features.Alerts;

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