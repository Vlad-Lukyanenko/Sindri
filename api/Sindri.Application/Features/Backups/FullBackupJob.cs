using System.Collections.Concurrent;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Sindri.Application.Features.Backups;

/// <summary>
/// Mutable, lock-protected in-memory state for a single full-infrastructure backup.
/// Never contains the passphrase or the blueprint document. All mutations are guarded
/// so <see cref="Snapshot"/> observes a consistent view for status polling.
/// </summary>
public sealed class FullBackupJob
{
    private readonly object gate = new();
    private readonly List<FullBackupItemStatusDto> items = [];

    private string status = FullBackupStatuses.Running;
    private DateTime? finishedAt;
    private string? packagePath;
    private string? errorMessage;
    private FullBackupStepStatusDto blueprint = new(FullBackupStatuses.Pending);

    internal FullBackupJob(Guid id, Guid ownerUserId, Guid destinationId)
    {
        Id = id;
        OwnerUserId = ownerUserId;
        DestinationId = destinationId;
    }

    public Guid Id { get; }
    public Guid OwnerUserId { get; }
    public Guid DestinationId { get; }
    public DateTime StartedAt { get; } = DateTime.UtcNow;

    public bool IsRunning
    {
        get
        {
            lock (gate)
            {
                return status == FullBackupStatuses.Running;
            }
        }
    }

    public FullBackupJobStatusDto Snapshot()
    {
        lock (gate)
        {
            return new FullBackupJobStatusDto(
                Id,
                status,
                StartedAt,
                finishedAt,
                packagePath,
                blueprint,
                items.ToArray(),
                errorMessage);
        }
    }

    internal void SetItems(IEnumerable<FullBackupItemStatusDto> seed)
    {
        lock (gate)
        {
            items.Clear();
            items.AddRange(seed);
        }
    }

    internal void SetBlueprintRunning()
    {
        lock (gate)
        {
            blueprint = new FullBackupStepStatusDto(FullBackupStatuses.Running);
        }
    }

    internal void SetBlueprintDone()
    {
        lock (gate)
        {
            blueprint = new FullBackupStepStatusDto(FullBackupStatuses.Done);
        }
    }

    internal void SetBlueprintFailed(string error)
    {
        lock (gate)
        {
            blueprint = new FullBackupStepStatusDto(FullBackupStatuses.Failed, error);
        }
    }

    internal void SetItemRunning(Guid appId)
    {
        lock (gate)
        {
            var idx = items.FindIndex(i => i.AppId == appId);
            if (idx >= 0)
            {
                items[idx] = items[idx] with { Status = FullBackupStatuses.Running, ErrorMessage = null };
            }
        }
    }

    internal void SetItemDone(Guid appId, long? sizeBytes)
    {
        lock (gate)
        {
            var idx = items.FindIndex(i => i.AppId == appId);
            if (idx >= 0)
            {
                items[idx] = items[idx] with { Status = FullBackupStatuses.Done, SizeBytes = sizeBytes, ErrorMessage = null };
            }
        }
    }

    internal void SetItemFailed(Guid appId, string error)
    {
        lock (gate)
        {
            var idx = items.FindIndex(i => i.AppId == appId);
            if (idx >= 0)
            {
                items[idx] = items[idx] with { Status = FullBackupStatuses.Failed, ErrorMessage = error };
            }
        }
    }

    internal void Complete(string finalStatus, string? finalPackagePath, string? finalError = null)
    {
        lock (gate)
        {
            status = finalStatus;
            packagePath = finalPackagePath;
            errorMessage = finalError;
            finishedAt = DateTime.UtcNow;
        }
    }
}

/// <summary>
/// Holds in-memory full-backup jobs and the per-server semaphores used to serialize
/// archive + DB dump work on weak single-core VMs. Jobs are pruned 24h after completion.
/// </summary>
public sealed class FullBackupJobRegistry(
    IServiceScopeFactory scopeFactory,
    IHostApplicationLifetime lifetime,
    ILogger<FullBackupJobRegistry> logger)
{
    private readonly ConcurrentDictionary<Guid, FullBackupJob> jobs = new();
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> serverSemaphores = new();
    private readonly object pruneGate = new();

    public FullBackupJob Start(
        Guid userId,
        string? userEmail,
        bool isAdmin,
        StartFullBackupRequestDto request)
    {
        var conflicting = jobs.Values.FirstOrDefault(j =>
            j.OwnerUserId == userId && j.DestinationId == request.DestinationId && j.IsRunning);
        if (conflicting is not null)
        {
            throw new InvalidOperationException("A full backup is already running for this destination.");
        }

        PruneCompletedLocked();

        var job = new FullBackupJob(Guid.NewGuid(), userId, request.DestinationId);
        if (!jobs.TryAdd(job.Id, job))
        {
            throw new InvalidOperationException("Could not register the full backup job.");
        }

        // Run off the HTTP request: the caller gets a jobId immediately and polls.
        _ = Task.Run(() => RunJobAsync(job, userId, userEmail, isAdmin, request));

        return job;
    }

    public FullBackupJob? Get(Guid jobId, Guid ownerUserId) =>
        jobs.TryGetValue(jobId, out var job) && job.OwnerUserId == ownerUserId ? job : null;

    internal SemaphoreSlim ForServer(Guid serverId) =>
        serverSemaphores.GetOrAdd(serverId, _ => new SemaphoreSlim(1, 1));

    private async Task RunJobAsync(
        FullBackupJob job,
        Guid userId,
        string? userEmail,
        bool isAdmin,
        StartFullBackupRequestDto request)
    {
        using var cancelReg = lifetime.ApplicationStopping.Register(() =>
        {
            // Cancellation removes nothing from the registry here; the scope below
            // observes ApplicationStopping so SSH streams are disposed promptly.
        });

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<FullBackupService>();
            await service.RunAsync(job, userId, userEmail, isAdmin, request, lifetime.ApplicationStopping);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Full backup job {JobId} failed.", job.Id);
            job.Complete(FullBackupStatuses.Failed,
                job.Snapshot().PackagePath,
                ex.Message.Length > 500 ? ex.Message[..500] : ex.Message);
        }
    }

    private void PruneCompletedLocked()
    {
        lock (pruneGate)
        {
            var cutoff = DateTime.UtcNow.AddHours(-24);
            foreach (var pair in jobs)
            {
                var snap = pair.Value.Snapshot();
                if (snap.FinishedAt is { } finished && finished < cutoff)
                {
                    jobs.TryRemove(pair.Key, out _);
                }
            }
        }
    }
}