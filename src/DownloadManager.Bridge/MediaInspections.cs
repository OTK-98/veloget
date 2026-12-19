using DownloadManager.Core;

internal sealed class MediaInspections(MediaEngine engine, CancellationToken stopping)
{
    internal sealed record Inspection(Uri Url, DateTimeOffset CreatedAt, Task<MediaInfo> Task);
    private readonly Dictionary<Guid, Inspection> inspections = [];
    private readonly Dictionary<string, Guid> byUrl = [];

    public (Guid Id, Inspection Inspection)? Start(Uri url, bool prefetch = false)
    {
        var normalized = MediaEngine.NormalizeMediaUri(url);
        var key = normalized.AbsoluteUri;
        var now = DateTimeOffset.UtcNow;

        lock (inspections)
        {
            foreach (var stale in inspections.Where(item =>
                     {
                         var task = item.Value.Task;
                         if (!task.IsCompleted)
                             return false;
                         var maxAge = task.IsCompletedSuccessfully
                             ? TimeSpan.FromMinutes(10)
                             : TimeSpan.FromSeconds(15);
                         return item.Value.CreatedAt < now - maxAge;
                     }).Select(item => item.Key).ToArray())
            {
                RemoveEntry(stale);
            }

            if (byUrl.TryGetValue(key, out var existingId))
            {
                if (inspections.TryGetValue(existingId, out var existing) &&
                    (!existing.Task.IsCompleted || existing.Task.IsCompletedSuccessfully))
                {
                    return (existingId, existing);
                }
                RemoveEntry(existingId);
                byUrl.Remove(key);
            }

            var active = inspections.Count(item => !item.Value.Task.IsCompleted);
            if (prefetch && active >= 2)
                return null;
            if (active >= 6)
                throw new InvalidOperationException("Too many media inspections are in progress.");

            if (inspections.Count >= 64)
            {
                var oldest = inspections.Where(item => item.Value.Task.IsCompleted).MinBy(item => item.Value.CreatedAt);
                if (oldest.Key != Guid.Empty)
                    RemoveEntry(oldest.Key);
            }

            var id = Guid.NewGuid();
            var task = Task.Run(() => engine.InspectAsync(normalized, stopping), stopping);
            _ = task.ContinueWith(fault => { _ = fault.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            var inspection = new Inspection(normalized, now, task);
            inspections.Add(id, inspection);
            byUrl[key] = id;
            return (id, inspection);
        }
    }

    public Inspection? Get(Guid id)
    {
        lock (inspections)
            return inspections.GetValueOrDefault(id);
    }

    private void RemoveEntry(Guid id)
    {
        if (inspections.Remove(id, out var removed))
        {
            var removedKey = removed.Url.AbsoluteUri;
            if (byUrl.TryGetValue(removedKey, out var mapped) && mapped == id)
                byUrl.Remove(removedKey);
        }
    }
}
