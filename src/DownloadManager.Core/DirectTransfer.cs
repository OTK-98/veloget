using System.Diagnostics;

namespace DownloadManager.Core;

internal sealed class DirectTransfer(Func<long> rate, Action<TransferProgress> report, long? total, int count)
{
    private readonly SemaphoreSlim throttle = new(1);
    private readonly long[] positions = new long[count];
    private long sampledBytes;
    private long lastSample = Stopwatch.GetTimestamp();
    private double credits;
    private long lastCredit = Stopwatch.GetTimestamp();

    public async ValueTask LimitAsync(int bytes, CancellationToken token)
    {
        if (rate() == 0)
            return;
        await throttle.WaitAsync(token);
        try
        {
            while (rate() is var maximum && maximum > 0)
            {
                var now = Stopwatch.GetTimestamp();
                credits = Math.Min(bytes, credits + Stopwatch.GetElapsedTime(lastCredit, now).TotalSeconds * maximum);
                lastCredit = now;
                if (credits >= bytes)
                {
                    credits -= bytes;
                    break;
                }
                await Task.Delay(TimeSpan.FromMilliseconds(Math.Clamp((bytes - credits) * 1000 / maximum, 5, 200)), token);
            }
        }
        finally
        {
            throttle.Release();
        }
    }

    internal static long PartSize(long size, int count, int part) =>
        part == count - 1 ? size - (size / count) * part : size / count;

    public void Advance(int part, long position, bool baseline = false)
    {
        lock (positions)
        {
            if (baseline)
                sampledBytes += position - positions[part];
            positions[part] = position;
            var now = Stopwatch.GetTimestamp();
            var elapsed = Stopwatch.GetElapsedTime(lastSample, now).TotalSeconds;
            if (elapsed < 0.35 && !baseline)
                return;
            var received = positions.Sum();
            // Baselines already on disk should contribute to progress but not network speed.
            report(new TransferProgress(received, total, baseline ? null : Math.Max(0, received - sampledBytes) / elapsed,
                Parts: Snapshot()));
            if (!baseline)
            {
                sampledBytes = received;
                lastSample = now;
            }
        }
    }

    public void Processing(long size) => report(new TransferProgress(size, size, Processing: true, Parts: Snapshot()));

    private PartProgress[] Snapshot() => positions.Select((position, index) =>
        new PartProgress(index + 1, position, total is { } size ? PartSize(size, count, index) : null)).ToArray();
}
