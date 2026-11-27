using System.Collections.Concurrent;
using FrameForge.Application.Services;
using FrameForge.Domain.Entities;
using FrameForge.Domain.Enums;

namespace FrameForge.Application.Queue;

public sealed class QueueJobItem
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string InputFilePath { get; init; }
    public string FileName => Path.GetFileName(InputFilePath);
    public MediaInfo? SourceInfo { get; set; }
    public required CompressionPreset Preset { get; set; }
    public string? CustomOutputDirectory { get; set; }
    public JobStatus Status { get; set; } = JobStatus.Pending;
    public string StatusMessage { get; set; } = "Đang chờ";
    public EncodingProgress? Progress { get; set; }
    public JobExecutionResult? Result { get; set; }
    public DateTimeOffset CreatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}

public sealed class QueueManager
{
    private readonly JobExecutionService _executionService;
    private readonly SettingsService _settingsService;
    private readonly List<QueueJobItem> _items = [];
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _activeCts = new();
    private readonly Lock _listLock = new();
    private int _isProcessing;

    public event Action<QueueJobItem>? JobUpdated;
    public event Action? QueueChanged;

    public QueueManager(JobExecutionService executionService, SettingsService settingsService)
    {
        _executionService = executionService;
        _settingsService = settingsService;
    }

    public IReadOnlyList<QueueJobItem> GetSnapshot()
    {
        lock (_listLock)
        {
            return _items.ToList();
        }
    }

    public bool HasActiveJobs => !_activeCts.IsEmpty;

    public QueueJobItem Enqueue(string inputFilePath, CompressionPreset preset, MediaInfo? preProbedInfo = null, string? customOutputDir = null)
    {
        var item = new QueueJobItem
        {
            InputFilePath = inputFilePath,
            Preset = preset,
            SourceInfo = preProbedInfo,
            CustomOutputDirectory = customOutputDir,
            Status = JobStatus.Pending,
            StatusMessage = "Đang chờ"
        };

        lock (_listLock)
        {
            _items.Add(item);
        }

        QueueChanged?.Invoke();
        return item;
    }

    public bool Remove(Guid jobId)
    {
        if (_activeCts.ContainsKey(jobId))
            return false;

        bool removed;
        lock (_listLock)
        {
            removed = _items.RemoveAll(j => j.Id == jobId) > 0;
        }

        if (removed) QueueChanged?.Invoke();
        return removed;
    }

    public bool Move(Guid jobId, int delta)
    {
        bool moved = false;
        lock (_listLock)
        {
            int idx = _items.FindIndex(j => j.Id == jobId);
            int targetIdx = idx + delta;
            if (idx >= 0 && targetIdx >= 0 && targetIdx < _items.Count)
            {
                var item = _items[idx];
                _items.RemoveAt(idx);
                _items.Insert(targetIdx, item);
                moved = true;
            }
        }
        if (moved) QueueChanged?.Invoke();
        return moved;
    }

    public void ApplyPresetToPending(CompressionPreset preset)
    {
        lock (_listLock)
        {
            foreach (var item in _items.Where(j => j.Status == JobStatus.Pending))
            {
                item.Preset = preset;
            }
        }
        QueueChanged?.Invoke();
    }

    public void CancelJob(Guid jobId)
    {
        if (_activeCts.TryGetValue(jobId, out var cts))
        {
            try { cts.Cancel(); } catch { }
            return;
        }

        QueueJobItem? pending = null;
        lock (_listLock)
        {
            pending = _items.FirstOrDefault(j => j.Id == jobId && j.Status == JobStatus.Pending);
            if (pending is not null)
            {
                pending.Status = JobStatus.Cancelled;
                pending.StatusMessage = "Đã hủy";
            }
        }
        if (pending is not null) JobUpdated?.Invoke(pending);
    }

    public void CancelAll()
    {
        foreach (var kv in _activeCts)
        {
            try { kv.Value.Cancel(); } catch { }
        }

        lock (_listLock)
        {
            foreach (var item in _items.Where(j => j.Status == JobStatus.Pending))
            {
                item.Status = JobStatus.Cancelled;
                item.StatusMessage = "Đã hủy";
            }
        }
        QueueChanged?.Invoke();
    }

    public bool RetryJob(Guid jobId)
    {
        QueueJobItem? target = null;
        lock (_listLock)
        {
            target = _items.FirstOrDefault(j => j.Id == jobId && j.Status is JobStatus.Failed or JobStatus.Cancelled);
            if (target is not null)
            {
                target.Status = JobStatus.Pending;
                target.StatusMessage = "Đang chờ";
                target.Progress = null;
                target.Result = null;
            }
        }
        if (target is not null)
        {
            JobUpdated?.Invoke(target);
            return true;
        }
        return false;
    }

    public void ClearCompleted()
    {
        lock (_listLock)
        {
            _items.RemoveAll(j => j.Status is JobStatus.Completed or JobStatus.Cancelled);
        }
        QueueChanged?.Invoke();
    }

    public async Task StartProcessingAsync()
    {
        if (Interlocked.CompareExchange(ref _isProcessing, 1, 0) != 0)
            return;

        try
        {
            var settings = await _settingsService.LoadAsync().ConfigureAwait(false);
            int maxParallel = Math.Clamp(settings.MaxParallelJobs, 1, 4);
            using var semaphore = new SemaphoreSlim(maxParallel, maxParallel);

            while (true)
            {
                List<QueueJobItem> pending;
                lock (_listLock)
                {
                    pending = _items.Where(j => j.Status == JobStatus.Pending).ToList();
                }

                if (pending.Count == 0) break;

                var tasks = new List<Task>();
                foreach (var job in pending)
                {
                    await semaphore.WaitAsync().ConfigureAwait(false);

                    // Re-check status in case cancelled while waiting
                    if (job.Status != JobStatus.Pending)
                    {
                        semaphore.Release();
                        continue;
                    }

                    var task = Task.Run(async () =>
                    {
                        using var cts = new CancellationTokenSource();
                        _activeCts[job.Id] = cts;
                        try
                        {
                            var latestSettings = await _settingsService.LoadAsync().ConfigureAwait(false);
                            var progress = new Progress<EncodingProgress>(p =>
                            {
                                job.Progress = p;
                                JobUpdated?.Invoke(job);
                            });

                            var result = await _executionService.ExecuteAsync(
                                job.InputFilePath,
                                job.Preset,
                                latestSettings,
                                job.SourceInfo,
                                job.CustomOutputDirectory,
                                progress,
                                (status, msg) =>
                                {
                                    job.Status = status;
                                    if (!string.IsNullOrWhiteSpace(msg)) job.StatusMessage = msg;
                                    JobUpdated?.Invoke(job);
                                },
                                cts.Token).ConfigureAwait(false);

                            job.Result = result;
                            job.Status = result.FinalStatus;
                            if (result.FinalStatus == JobStatus.Failed && !string.IsNullOrWhiteSpace(result.ErrorMessage))
                            {
                                job.StatusMessage = result.ErrorMessage;
                            }
                            JobUpdated?.Invoke(job);
                        }
                        finally
                        {
                            _activeCts.TryRemove(job.Id, out _);
                            semaphore.Release();
                        }
                    });

                    tasks.Add(task);
                }

                await Task.WhenAll(tasks).ConfigureAwait(false);
            }
        }
        finally
        {
            Interlocked.Exchange(ref _isProcessing, 0);
            QueueChanged?.Invoke();
        }
    }
}
