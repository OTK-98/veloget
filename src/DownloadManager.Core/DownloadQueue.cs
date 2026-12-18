namespace DownloadManager.Core;

public sealed class DownloadQueue : IAsyncDisposable
{
    private sealed record Work(CancellationTokenSource Cancellation, Task Task);

    private const int MaxPending = 64;
    private readonly string stateDirectory;
    private readonly DownloadEngine engine;
    private readonly Dictionary<Guid, DownloadJob> jobs = [];
    private readonly Dictionary<Guid, Work> active = [];
    private readonly HashSet<Guid> keepPartsOnCancel = [];
    private readonly SemaphoreSlim slots = new(2);
    private readonly object gate = new();
    private readonly Timer scheduler;
    private readonly string settingsPath;
    private int bandwidthKiB;
    private bool stopping;

    public DownloadQueue(string stateDirectory, DownloadEngine engine)
    {
        this.stateDirectory = stateDirectory;
        this.engine = engine;
        Directory.CreateDirectory(stateDirectory);
        settingsPath = Path.Combine(Path.GetDirectoryName(stateDirectory)!, "settings.json");
        if (File.Exists(settingsPath))
            bandwidthKiB = DownloadEngine.ReadJson<int>(settingsPath);
        foreach (var path in Directory.EnumerateFiles(stateDirectory, "*.json"))
        {
            var job = DownloadEngine.ReadJson<DownloadJob>(path);
            if (job.Status is "downloading" or "pausing" or "queued")
                Save(job with { Status = "paused", Error = "The local service restarted." });
            else if (job.Status == "cancelling")
                Save(job with { Status = "cancelled", BytesPerSecond = null, Processing = false });
            else
                jobs.Add(job.Id, job);
            if (job.Status is "completed" or "cancelled" or "cancelling")
                CleanParts(job);
        }
        scheduler = new Timer(_ => StartDueJobs(), null, TimeSpan.Zero, TimeSpan.FromSeconds(1));
    }

    public int BandwidthKiB => Volatile.Read(ref bandwidthKiB);

    public void SetBandwidth(int value)
    {
        if (value is < 0 or > 1_048_576)
            throw new ArgumentException("Bandwidth must be between 0 and 1048576 KiB/s.");
        lock (gate)
        {
            DownloadEngine.WriteJson(settingsPath, value);
            Volatile.Write(ref bandwidthKiB, value);
        }
    }

    private long JobRate() => BandwidthKiB * 1024L / 2;

    public DownloadJob[] List()
    {
        lock (gate)
            return jobs.Values.OrderByDescending(job => job.CreatedAt).ToArray();
    }

    public DownloadJob? Get(Guid id)
    {
        lock (gate)
            return jobs.GetValueOrDefault(id);
    }

    public DownloadJob Add(Uri uri, string? fileName, int connections, MediaOption? media = null,
        bool confirm = false, string? destination = null, DateTimeOffset? scheduledAt = null, long? size = null)
    {
        lock (gate)
        {
            var job = new DownloadJob(Guid.NewGuid(), uri.AbsoluteUri, fileName, connections)
            {
                Media = media, Size = size ?? media?.ApproximateSize,
                DestinationDirectory = Destination(destination), ScheduledAt = scheduledAt,
                Status = confirm ? "awaiting_confirmation" : "queued"
            };
            if (confirm && jobs.Values.Count(item => item.Status == "awaiting_confirmation") >= MaxPending)
                throw new InvalidOperationException("The confirmation queue is full.");
            return confirm ? Save(job) : ScheduleOrStart(job);
        }
    }

    public DownloadJob? Confirm(Guid id, string? directory, DateTimeOffset? scheduledAt)
    {
        lock (gate)
        {
            if (!jobs.TryGetValue(id, out var job))
                return null;
            if (job.Status != "awaiting_confirmation")
                throw new InvalidOperationException("This job is no longer awaiting confirmation.");
            return ScheduleOrStart(job with { DestinationDirectory = Destination(directory), ScheduledAt = scheduledAt });
        }
    }

    public DownloadJob? Cancel(Guid id, bool deleteParts = true)
    {
        lock (gate)
        {
            if (!jobs.TryGetValue(id, out var job))
                return null;
            if (job.Status is "cancelled" or "cancelling")
            {
                if (job.Status == "cancelled" && deleteParts)
                    CleanParts(job);
                return job;
            }
            if (job.Status == "completed")
                throw new InvalidOperationException("The download has already completed.");
            if (active.TryGetValue(id, out var work))
            {
                if (deleteParts) keepPartsOnCancel.Remove(id);
                else keepPartsOnCancel.Add(id);
                var updated = Save(job with { Status = "cancelling", BytesPerSecond = null });
                work.Cancellation.Cancel();
                return updated;
            }
            keepPartsOnCancel.Remove(id);
            var cancelled = Save(job with { Status = "cancelled", BytesPerSecond = null, Processing = false });
            if (deleteParts)
                CleanParts(job);
            return cancelled;
        }
    }

    public DownloadJob? Pause(Guid id)
    {
        lock (gate)
        {
            if (!jobs.TryGetValue(id, out var job))
                return null;
            if (job.Status is "paused" or "pausing")
                return job;
            if (job.Status == "scheduled")
                return Save(job with { Status = "paused", ScheduledAt = null });
            if (!active.TryGetValue(id, out var work) || job.Status is not ("queued" or "downloading"))
                throw new InvalidOperationException("Only queued or downloading jobs can be paused.");
            var updated = job with { Status = "pausing" };
            Save(updated);
            work.Cancellation.Cancel();
            return updated;
        }
    }

    public DownloadJob? Resume(Guid id, Uri? replacement)
    {
        lock (gate)
        {
            if (!jobs.TryGetValue(id, out var job))
                return null;
            if (active.ContainsKey(id) || job.Status is not ("paused" or "failed" or "needs_url" or "scheduled" or "cancelled"))
                throw new InvalidOperationException("Wait for the job to stop before resuming.");
            if (job.Status == "needs_url" && replacement is null)
                throw new InvalidOperationException("Provide a fresh direct URL to resume this job.");
            EnsureCapacity();
            if (job.Media is not null && replacement is not null && replacement.AbsoluteUri != job.Url)
                throw new InvalidOperationException("Inspect the replacement media link as a new job.");
            keepPartsOnCancel.Remove(id);
            return Start(job with { Url = replacement?.AbsoluteUri ?? job.Url, Status = "queued", Error = null, ScheduledAt = null });
        }
    }

    public int ClearFinished()
    {
        lock (gate)
        {
            var finished = jobs.Values
                .Where(job => job.Status is "completed" or "cancelled" && !active.ContainsKey(job.Id))
                .ToArray();
            foreach (var job in finished)
            {
                jobs.Remove(job.Id);
                keepPartsOnCancel.Remove(job.Id);
                DeleteStateFile(job.Id);
                CleanParts(job);
            }
            return finished.Length;
        }
    }

    public DownloadJob? Remove(Guid id, bool deleteFile = false)
    {
        lock (gate)
        {
            if (!jobs.TryGetValue(id, out var job))
                return null;
            if (active.ContainsKey(id))
                throw new InvalidOperationException("Pause or cancel the active download before removing it.");
            jobs.Remove(id);
            keepPartsOnCancel.Remove(id);
            DeleteStateFile(id);
            CleanParts(job);
            if (deleteFile && job.OutputPath is { } outputPath && File.Exists(outputPath))
                File.Delete(outputPath);
            return job;
        }
    }

    public DownloadJob? Redownload(Guid id)
    {
        lock (gate)
        {
            if (!jobs.TryGetValue(id, out var job))
                return null;
            if (active.ContainsKey(id))
                throw new InvalidOperationException("Wait for the job to stop before redownloading.");
            EnsureCapacity();
            keepPartsOnCancel.Remove(id);
            CleanParts(job);
            return Start(job with
            {
                Status = "queued",
                OutputPath = null,
                Error = null,
                ReceivedBytes = 0,
                BytesPerSecond = null,
                Processing = false,
                Parts = null,
                ScheduledAt = null
            });
        }
    }

    public DownloadJob? UpdateOutputPath(Guid id, string outputPath, string fileName)
    {
        if (string.IsNullOrWhiteSpace(outputPath) || outputPath.Length > 1000 || !Path.IsPathFullyQualified(outputPath))
            throw new ArgumentException("Choose a valid absolute file path.");
        if (string.IsNullOrWhiteSpace(fileName))
            throw new ArgumentException("File name cannot be empty.");
        lock (gate)
        {
            if (!jobs.TryGetValue(id, out var job))
                return null;
            var full = Path.GetFullPath(outputPath);
            return Save(job with
            {
                OutputPath = full,
                FileName = fileName,
                DestinationDirectory = Path.GetDirectoryName(full)
            });
        }
    }

    public int PauseAll()
    {
        lock (gate)
        {
            var targets = jobs.Values
                .Where(job => job.Status is "downloading" or "queued" or "scheduled")
                .ToArray();
            var count = 0;
            foreach (var job in targets)
            {
                try
                {
                    Pause(job.Id);
                    count++;
                }
                catch (InvalidOperationException) { }
            }
            return count;
        }
    }

    public int ResumeAll()
    {
        lock (gate)
        {
            var targets = jobs.Values
                .Where(job => !active.ContainsKey(job.Id) && job.Status is "paused" or "failed")
                .OrderByDescending(job => job.CreatedAt)
                .ToArray();
            var count = 0;
            foreach (var job in targets)
            {
                if (stopping || active.Count >= MaxPending)
                    break;
                try
                {
                    Resume(job.Id, null);
                    count++;
                }
                catch (InvalidOperationException) { }
            }
            return count;
        }
    }

    private void DeleteStateFile(Guid id)
    {
        var stateFile = Path.Combine(stateDirectory, id.ToString("N") + ".json");
        try
        {
            if (File.Exists(stateFile))
                File.Delete(stateFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Unable to delete state file for job {id}.");
        }
    }

    private static string? Destination(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
            return null;
        if (directory.Length > 1000 || !Path.IsPathFullyQualified(directory))
            throw new ArgumentException("Choose an absolute destination folder.");
        return Path.GetFullPath(directory);
    }

    private DownloadJob ScheduleOrStart(DownloadJob job)
    {
        if (job.ScheduledAt > DateTimeOffset.UtcNow)
            return Save(job with { Status = "scheduled" });
        EnsureCapacity();
        return Start(job with { Status = "queued", ScheduledAt = null });
    }

    private void StartDueJobs()
    {
        lock (gate)
        {
            if (stopping)
                return;
            foreach (var job in jobs.Values.Where(job => job.Status == "scheduled" && job.ScheduledAt <= DateTimeOffset.UtcNow)
                         .OrderBy(job => job.ScheduledAt).Take(MaxPending - active.Count).ToArray())
            {
                try { Start(job with { Status = "queued", ScheduledAt = null }); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { Console.Error.WriteLine($"Unable to start scheduled job {job.Id}."); }
            }
        }
    }

    private DownloadJob Start(DownloadJob job)
    {
        Save(job);
        var cancellation = new CancellationTokenSource();
        active.Add(job.Id, new Work(cancellation, Task.Run(() => RunAsync(job, cancellation))));
        return job;
    }

    private async Task RunAsync(DownloadJob job, CancellationTokenSource cancellation)
    {
        var token = cancellation.Token;
        var acquired = false;
        var result = job;
        try
        {
            await slots.WaitAsync(token);
            acquired = true;
            lock (gate)
            {
                token.ThrowIfCancellationRequested();
                Save(job with { Status = "downloading" });
            }
            var (path, size) = await engine.DownloadAsync(job, JobRate, progress => UpdateProgress(job.Id, progress), token);
            result = job with { Status = "completed", Size = size, OutputPath = path, ReceivedBytes = size };
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
            result = job with { Status = "paused" };
        }
        catch (DownloadException ex)
        {
            result = job with { Status = ex.NeedsUrl ? "needs_url" : "failed", Error = ex.Message };
        }
        catch (Exception ex)
        {
            var message = ex switch
            {
                HttpRequestException or HttpIOException or OperationCanceledException => "The connection could not be recovered. Resume to retry.",
                IOException or UnauthorizedAccessException => "Unable to read or write the download files.",
                _ => "Unexpected download error."
            };
            result = job with { Status = "failed", Error = message };
            Console.Error.WriteLine($"Job {job.Id}: {ex.GetType().Name}");
        }
        finally
        {
            lock (gate)
            {
                try
                {
                    var current = jobs[job.Id];
                    if (current.Status == "cancelling" && result.Status != "completed")
                        result = result with { Status = "cancelled", Error = null };
                    Save(result with
                    {
                        Size = result.Size ?? current.Size, BytesPerSecond = null, Processing = false, Parts = null,
                        ReceivedBytes = result.Status == "completed" ? result.ReceivedBytes : current.ReceivedBytes
                    });
                    var keepParts = keepPartsOnCancel.Remove(job.Id);
                    if (result.Status == "completed" || (result.Status == "cancelled" && !keepParts))
                        CleanParts(job);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    jobs[job.Id] = job with { Status = "failed", Error = "Unable to save job state. Resume to retry." };
                    Console.Error.WriteLine($"Unable to save job {job.Id}.");
                }
                finally
                {
                    if (acquired)
                        slots.Release();
                    active.Remove(job.Id);
                    cancellation.Dispose();
                }
            }
        }
    }

    private void UpdateProgress(Guid id, TransferProgress progress)
    {
        lock (gate)
        {
            var current = jobs[id];
            if (current.Status != "downloading")
                return;
            jobs[id] = current with
            {
                Size = progress.Total, ReceivedBytes = progress.Received,
                BytesPerSecond = progress.BytesPerSecond, Processing = progress.Processing, Parts = progress.Parts
            };
        }
    }

    private void CleanParts(DownloadJob job)
    {
        try
        {
            engine.CleanParts(job);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Unable to clean partial files for job {job.Id}.");
        }
    }

    private DownloadJob Save(DownloadJob job)
    {
        DownloadEngine.WriteJson(Path.Combine(stateDirectory, job.Id.ToString("N") + ".json"), job);
        jobs[job.Id] = job;
        return job;
    }

    private void EnsureCapacity()
    {
        if (stopping || active.Count >= MaxPending)
            throw new InvalidOperationException("The download queue is full or the service is stopping.");
    }

    public async ValueTask DisposeAsync()
    {
        Task[] pending;
        lock (gate)
        {
            stopping = true;
            pending = active.Values.Select(work => work.Task).ToArray();
            foreach (var work in active.Values)
                work.Cancellation.Cancel();
        }
        await scheduler.DisposeAsync();
        await Task.WhenAll(pending);
        slots.Dispose();
    }
}
