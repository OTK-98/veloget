using DownloadManager.Core;

internal sealed class MediaInspections(MediaEngine engine, CancellationToken stopping)
{
    internal sealed record Inspection(Uri Url, DateTimeOffset CreatedAt, Task<MediaInfo> Task);
    private readonly Dictionary<Guid, Inspection> inspections = [];

    public Guid Start(Uri url)
    {
        lock (inspections)
        {
            foreach (var stale in inspections.Where(item => item.Value.Task.IsCompleted &&
                         item.Value.CreatedAt < DateTimeOffset.UtcNow.AddMinutes(-15)).Select(item => item.Key).ToArray())
                inspections.Remove(stale);
            if (inspections.Count(item => !item.Value.Task.IsCompleted) >= 4)
                throw new InvalidOperationException("Too many media inspections are in progress.");
            if (inspections.Count >= 64)
            {
                var oldest = inspections.Where(item => item.Value.Task.IsCompleted).MinBy(item => item.Value.CreatedAt);
                inspections.Remove(oldest.Key);
            }
            var id = Guid.NewGuid();
            var task = Task.Run(() => engine.InspectAsync(url, stopping), stopping);
            _ = task.ContinueWith(fault => { _ = fault.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            inspections.Add(id, new Inspection(url, DateTimeOffset.UtcNow, task));
            return id;
        }
    }

    public Inspection? Get(Guid id)
    {
        lock (inspections)
            return inspections.GetValueOrDefault(id);
    }
}
