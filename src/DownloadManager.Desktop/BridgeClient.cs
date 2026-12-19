using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace DownloadManager.Desktop;

internal sealed class BridgeClient : IDisposable
{
    public static int Port { get; } = ReadPort();
    private readonly HttpClient client = new()
    {
        BaseAddress = new Uri($"http://127.0.0.1:{Port}/v1/"),
        Timeout = TimeSpan.FromSeconds(45)
    };
    private readonly string tokenPath = Path.Combine(Environment.GetEnvironmentVariable("DM_DATA_DIR") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DownloadManager"), "bridge.token");

    public string? ReadToken() =>
        File.Exists(tokenPath) ? File.ReadAllText(tokenPath).Trim() : null;

    public Task<Snapshot> SnapshotAsync() => SendAsync<Snapshot>("desktop/snapshot");
    public async Task<bool> IsReadyAsync(CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(600));
        try
        {
            var response = await SendAsync<JsonElement>("health", token: timeout.Token);
            return response.TryGetProperty("status", out var status) && status.GetString() == "ready";
        }
        catch (Exception ex) when (!token.IsCancellationRequested &&
            ex is HttpRequestException or OperationCanceledException or IOException or InvalidOperationException or JsonException)
        {
            return false;
        }
    }
    public Task<Job> AddAsync(string url, string? directory, DateTimeOffset? scheduledAt) =>
        SendAsync<Job>("downloads", new { url, directory, scheduledAt });
    public Task<Job> AddMediaAsync(Guid inspectionId, string optionId, string? directory, DateTimeOffset? scheduledAt) =>
        SendAsync<Job>("media/downloads", new { inspectionId, optionId, directory, scheduledAt });
    public Task<Job> ConfirmAsync(Guid id, string? directory, DateTimeOffset? scheduledAt) =>
        SendAsync<Job>($"downloads/{id}/confirm", new { directory, scheduledAt });
    public Task<Job> ChangeAsync(Guid id, string command, string? url = null) =>
        SendAsync<Job>($"downloads/{id}/{command}", new { url });
    public Task<Job> CancelAsync(Guid id, bool deleteParts) =>
        SendAsync<Job>($"downloads/{id}/cancel", new { deleteParts });
    public Task<ClearResult> ClearFinishedAsync() =>
        SendAsync<ClearResult>("downloads/clear-finished", new { });
    public Task<Job> RemoveAsync(Guid id, bool deleteFile) =>
        SendAsync<Job>($"downloads/{id}/remove", new { deleteFile });
    public Task<Job> RedownloadAsync(Guid id) =>
        SendAsync<Job>($"downloads/{id}/redownload", new { });
    public Task<Job> UpdatePathAsync(Guid id, string outputPath, string fileName) =>
        SendAsync<Job>($"downloads/{id}/path", new { outputPath, fileName });
    public Task<CountResult> PauseAllAsync() =>
        SendAsync<CountResult>("downloads/pause-all", new { });
    public Task<CountResult> ResumeAllAsync() =>
        SendAsync<CountResult>("downloads/resume-all", new { });
    public Task<PlaylistInfo> InspectPlaylistAsync(string url, CancellationToken token) =>
        SendAsync<PlaylistInfo>("media/playlist", new { url }, token);
    public Task<BatchResult> AddBatchAsync(BatchItem[] items, string mode, int? maxHeight, string? directory) =>
        SendAsync<BatchResult>("media/batch", new { items, mode, maxHeight, directory });
    public Task<JsonElement> SetBandwidthAsync(int kiBPerSecond) =>
        SendAsync<JsonElement>("settings/bandwidth", new { kiBPerSecond });

    public async Task<Inspection> InspectAsync(string url, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(6));
        var pending = await SendAsync<Inspection>("media/inspect", new { url }, deadline.Token);
        while (pending.Status == "pending")
        {
            await Task.Delay(250, deadline.Token);
            pending = await SendAsync<Inspection>($"media/inspect/{pending.Id}", token: deadline.Token);
        }
        if (pending.Media is null)
            throw new InvalidOperationException(pending.Error ?? L10n.T("BridgeInspectFailed"));
        return pending;
    }

    private async Task<T> SendAsync<T>(string path, object? body = null, CancellationToken token = default)
    {
        if (!File.Exists(tokenPath))
            throw new InvalidOperationException(L10n.T("BridgeTokenMissing"));
        var secret = (await File.ReadAllTextAsync(tokenPath, token)).Trim();
        using var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        using var response = await client.SendAsync(request, token);
        if (!response.IsSuccessStatusCode)
        {
            var failure = response.Content.Headers.ContentType?.MediaType == "application/json"
                ? await response.Content.ReadFromJsonAsync<Failure>(cancellationToken: token)
                : null;
            throw new InvalidOperationException(failure?.Error ?? L10n.Format("BridgeHttpFailed", (int)response.StatusCode));
        }
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: token)
            ?? throw new InvalidOperationException(L10n.T("BridgeEmptyResponse"));
    }

    public void Dispose() => client.Dispose();

    private static int ReadPort() => int.TryParse(Environment.GetEnvironmentVariable("DM_PORT"), out var port) && port is > 0 and < 65536
        ? port : 47831;

    private sealed record Failure(string? Error);
}

internal sealed record ClearResult(int Removed);
internal sealed record CountResult(int Count);
internal sealed record BatchItem(string Url, string? Title);
internal sealed record BatchResult(int Added, int Failed);
internal sealed record PlaylistEntry(string Url, string Title);
internal sealed record PlaylistInfo(string Title, PlaylistEntry[] Entries);
internal sealed record Snapshot(Job[] Jobs, int BandwidthKiB, string DownloadRoot);
internal sealed record Job(Guid Id, string Url, string? FileName, int Connections, string Status, long? Size, long ReceivedBytes,
    double? BytesPerSecond, bool Processing, string? OutputPath, string? Error, DateTimeOffset? ScheduledAt, Format? Media,
    Part[]? Parts);
internal sealed record Part(int Number, long ReceivedBytes, long? TotalBytes)
{
    public string Label => L10n.Format("ConnectionNumber", Number);
    public string Bytes => $"{DownloadRow.HumanSize(ReceivedBytes)} / {DownloadRow.HumanSize(TotalBytes)}";
    public double Percent => TotalBytes is > 0 ? Math.Clamp(100d * ReceivedBytes / TotalBytes.Value, 0, 100) : 0;
}
internal sealed record Inspection(Guid Id, string Status, Media? Media, string? Error);
internal sealed record Media(string Title, Format[] Options);
internal sealed record Format(string Id, string Container, int? Height, long? ApproximateSize, int? Width = null)
{
    public string Label
    {
        get
        {
            var res = Width is > 0 && Height is > 0 ? Math.Min(Width.Value, Height.Value) : Height;
            return $"{Container.ToUpperInvariant()} · " + (res is { } h ? $"{h}p"
                : Container is "mp3" or "m4a" ? L10n.T("FormatAudio") : L10n.T("FormatOriginal"));
        }
    }
}
