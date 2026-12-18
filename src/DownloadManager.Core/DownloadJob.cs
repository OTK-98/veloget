namespace DownloadManager.Core;

public sealed record DownloadJob(Guid Id, string Url, string? FileName, int Connections)
{
    public string Status { get; init; } = "queued";
    public long? Size { get; init; }
    public string? OutputPath { get; init; }
    public string? Error { get; init; }
    public string? DestinationDirectory { get; init; }
    public DateTimeOffset? ScheduledAt { get; init; }
    public MediaOption? Media { get; init; }
    public long ReceivedBytes { get; init; }
    public double? BytesPerSecond { get; init; }
    public bool Processing { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PartProgress[]? Parts { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}

public sealed record PartProgress(int Number, long ReceivedBytes, long? TotalBytes);
public sealed record TransferProgress(long Received, long? Total, double? BytesPerSecond = null,
    bool Processing = false, PartProgress[]? Parts = null);

public sealed class DownloadException(string message, bool retryable = false, bool needsUrl = false)
    : Exception(message)
{
    public bool Retryable { get; } = retryable;
    public bool NeedsUrl { get; } = needsUrl;
}
