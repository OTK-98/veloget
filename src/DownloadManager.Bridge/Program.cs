using System.Net;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using DownloadManager.Bridge;
using DownloadManager.Core;

if (NativeMessagingHost.ShouldRun(args))
    return await NativeMessagingHost.RunAsync(args);

const int defaultPort = 47831;
var portText = Environment.GetEnvironmentVariable("DM_PORT");
var port = portText is null ? defaultPort : int.Parse(portText);
var dataRoot = Path.GetFullPath(Environment.GetEnvironmentVariable("DM_DATA_DIR") ??
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DownloadManager"));
var downloadRoot = Path.GetFullPath(Environment.GetEnvironmentVariable("DM_DOWNLOAD_DIR") ??
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
Directory.CreateDirectory(dataRoot);
Directory.CreateDirectory(downloadRoot);
using var instance = File.Open(Path.Combine(dataRoot, "bridge.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
var tokenPath = Path.Combine(dataRoot, "bridge.token");
if (!File.Exists(tokenPath))
{
    File.WriteAllText(tokenPath + ".tmp", Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
    File.Move(tokenPath + ".tmp", tokenPath);
}
var secret = File.ReadAllText(tokenPath).Trim();
if (secret.Length != 64 || !secret.All(Uri.IsHexDigit))
    throw new InvalidDataException("The bridge token file is invalid.");
var secretBytes = Encoding.ASCII.GetBytes(secret);

using var client = new HttpClient(new SocketsHttpHandler
{
    AllowAutoRedirect = true,
    MaxAutomaticRedirections = 8,
    AutomaticDecompression = DecompressionMethods.None,
    UseCookies = false,
    ConnectTimeout = TimeSpan.FromSeconds(10),
    MaxConnectionsPerServer = 64,
    PooledConnectionLifetime = TimeSpan.FromMinutes(5)
})
{
    Timeout = TimeSpan.FromSeconds(20),
    DefaultRequestVersion = HttpVersion.Version11
};
client.DefaultRequestHeaders.UserAgent.ParseAdd("DownloadManager/0.1");
var autoInstall = Environment.GetEnvironmentVariable("DM_MEDIA_AUTO_INSTALL") != "0";
var toolsDirectory = Path.GetFullPath(Environment.GetEnvironmentVariable("DM_TOOLS_DIR") ?? Path.Combine(dataRoot, "tools"));
var mediaTools = new MediaTools(toolsDirectory, autoInstall);
var mediaEngine = new MediaEngine(mediaTools);
var engine = new DownloadEngine(client, downloadRoot, mediaEngine);
await using var queue = new DownloadQueue(Path.Combine(dataRoot, "jobs"), engine);

var builder = WebApplication.CreateSlimBuilder(args);
builder.WebHost.ConfigureKestrel(options =>
{
    options.Listen(IPAddress.Loopback, port);
    options.AddServerHeader = false;
    options.Limits.MaxRequestBodySize = 16 * 1024;
});
var app = builder.Build();
var mediaInspections = new MediaInspections(mediaEngine, app.Lifetime.ApplicationStopping);
long desktopSeen = 0;
bool DesktopIsOnline()
{
    var seen = Interlocked.Read(ref desktopSeen);
    return seen != 0 && Stopwatch.GetElapsedTime(seen) < TimeSpan.FromSeconds(8);
}

app.Use(async (context, next) =>
{
    var request = context.Request;
    if (request.Host.Host != "127.0.0.1")
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }
    var origin = request.Headers.Origin.ToString();
    if (origin.Length != 0 && !origin.StartsWith("chrome-extension://", StringComparison.Ordinal))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    var presented = request.Headers.Authorization.ToString();
    if (!presented.StartsWith("Bearer ", StringComparison.Ordinal) || presented.Length != 71 ||
        !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(presented[7..]), secretBytes))
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return;
    }
    context.Response.Headers.CacheControl = "no-store";
    await next(context);
});

app.MapGet("/v1/health", () => Results.Ok(new { status = "ready" }));
app.MapGet("/v1/downloads", () => queue.List());
app.MapGet("/v1/downloads/{id:guid}", (Guid id) =>
    queue.Get(id) is { } job ? Results.Ok(job) : Results.NotFound());
app.MapGet("/v1/desktop/snapshot", () =>
{
    Interlocked.Exchange(ref desktopSeen, Stopwatch.GetTimestamp());
    return Results.Ok(new { jobs = queue.List(), queue.BandwidthKiB, downloadRoot });
});
app.MapPost("/v1/settings/bandwidth", (BandwidthRequest input) =>
{
    try
    {
        queue.SetBandwidth(input.KiBPerSecond);
        return Results.Ok(new { queue.BandwidthKiB });
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

app.MapPost("/v1/media/inspect", (InspectRequest input) =>
{
    try
    {
        var started = mediaInspections.Start(DownloadEngine.ParseUrl(input.Url), input.Prefetch);
        if (started is null)
            return Results.Accepted(null, new { id = (Guid?)null, status = "skipped" });
        var (id, inspection) = started.Value;
        if (inspection.Task.IsCompletedSuccessfully)
            return Results.Accepted($"/v1/media/inspect/{id}", new { id, status = "ready", media = inspection.Task.Result });
        return Results.Accepted($"/v1/media/inspect/{id}", new { id, status = "pending" });
    }
    catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
    catch (InvalidOperationException ex) { return Results.Conflict(new { error = ex.Message }); }
});
app.MapGet("/v1/media/inspect/{id:guid}", (Guid id) =>
{
    var inspection = mediaInspections.Get(id);
    if (inspection is null)
        return Results.NotFound();
    if (!inspection.Task.IsCompleted)
        return Results.Ok(new { id, status = "pending" });
    if (inspection.Task.IsCompletedSuccessfully)
        return Results.Ok(new { id, status = "ready", media = inspection.Task.Result });
    var error = inspection.Task.Exception?.GetBaseException();
    return Results.Ok(new
    {
        id, status = "failed",
        error = error is DownloadException failure ? failure.Message : "Media inspection failed or timed out."
    });
});
app.MapPost("/v1/media/downloads", (MediaRequest input) =>
{
    var inspection = mediaInspections.Get(input.InspectionId);
    if (inspection is null || !inspection.Task.IsCompletedSuccessfully)
        return Results.Conflict(new { error = "Inspect the media link before selecting a format." });
    var info = inspection.Task.Result;
    var option = info.Options.FirstOrDefault(item => item.Id == input.OptionId);
    if (option is null)
        return Results.BadRequest(new { error = "Choose an available media format." });
    try
    {
        var job = queue.Add(inspection.Url, info.Title, 16, option, input.FromBrowser && DesktopIsOnline(),
            input.Directory, input.ScheduledAt);
        return Results.Accepted($"/v1/downloads/{job.Id}", job);
    }
    catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
    catch (InvalidOperationException ex) { return Results.Conflict(new { error = ex.Message }); }
});

app.MapPost("/v1/downloads", async (DownloadRequest input, HttpContext context) =>
{
    try
    {
        var uri = DownloadEngine.ParseUrl(input.Url);
        var connections = input.Connections ?? 16;
        if (connections is < 8 or > 32)
            return Results.BadRequest(new { error = "Connections must be between 8 and 32." });
        if (input.FileName?.Length > 512 || input.ExpectedMime?.Length > 128)
            return Results.BadRequest(new { error = "The file name or media type is too long." });
        var fileName = input.FileName;
        var size = input.ExpectedSize is >= 0 ? input.ExpectedSize : null;
        if (input.VerifyBrowserDownload)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
            deadline.CancelAfter(TimeSpan.FromSeconds(8));
            var metadata = await engine.VerifyBrowserDownloadAsync(uri, input.ExpectedMime, deadline.Token);
            fileName ??= metadata.FileName;
            size = metadata.Size ?? size;
        }
        context.RequestAborted.ThrowIfCancellationRequested();
        var job = queue.Add(uri, fileName, connections, confirm: input.FromBrowser && DesktopIsOnline(),
            destination: input.Directory, scheduledAt: input.ScheduledAt, size: size);
        return Results.Accepted($"/v1/downloads/{job.Id}", job);
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { error = ex.Message });
    }
    catch (Exception ex) when (ex is DownloadException or HttpRequestException or OperationCanceledException)
    {
        return Results.UnprocessableEntity(new { error = "The local app could not verify the direct download." });
    }
});

app.MapPost("/v1/downloads/{id:guid}/pause", (Guid id) =>
    Change(() => queue.Pause(id)));
app.MapPost("/v1/downloads/{id:guid}/cancel", (Guid id, CancelRequest? input) =>
    Change(() => queue.Cancel(id, input?.DeleteParts ?? true)));
app.MapPost("/v1/downloads/clear-finished", () =>
    Results.Ok(new { removed = queue.ClearFinished() }));
app.MapPost("/v1/downloads/{id:guid}/confirm", (Guid id, Confirmation input) =>
    Change(() => queue.Confirm(id, input.Directory, input.ScheduledAt)));
app.MapPost("/v1/downloads/{id:guid}/resume", (Guid id, ResumeRequest? input) =>
    Change(() => queue.Resume(id, input?.Url is { } url ? DownloadEngine.ParseUrl(url) : null)));
app.MapPost("/v1/downloads/{id:guid}/remove", (Guid id, RemoveRequest? input) =>
    Change(() => queue.Remove(id, input?.DeleteFile ?? false)));
app.MapPost("/v1/downloads/{id:guid}/redownload", (Guid id) =>
    Change(() => queue.Redownload(id)));
app.MapPost("/v1/downloads/{id:guid}/path", (Guid id, UpdatePathRequest input) =>
    Change(() => queue.UpdateOutputPath(id, input.OutputPath, input.FileName)));
app.MapPost("/v1/downloads/pause-all", () =>
    Results.Ok(new { count = queue.PauseAll() }));
app.MapPost("/v1/downloads/resume-all", () =>
    Results.Ok(new { count = queue.ResumeAll() }));
app.MapPost("/v1/media/playlist", async (InspectRequest input, HttpContext context) =>
{
    try
    {
        var uri = DownloadEngine.ParseUrl(input.Url);
        var info = await mediaEngine.InspectPlaylistAsync(uri, context.RequestAborted);
        return Results.Ok(info);
    }
    catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
    catch (DownloadException ex) { return Results.UnprocessableEntity(new { error = ex.Message }); }
});
app.MapPost("/v1/media/batch", (BatchRequest input) =>
{
    if (input.Items is null || input.Items.Length == 0)
        return Results.BadRequest(new { error = "Provide at least one URL." });
    var mode = (input.Mode ?? "direct").ToLowerInvariant();
    if (mode is not ("direct" or "mp4" or "mkv" or "mp3" or "m4a"))
        return Results.BadRequest(new { error = "Unsupported batch format mode." });
    var added = 0;
    var failed = 0;
    foreach (var item in input.Items.Take(200))
    {
        try
        {
            var uri = DownloadEngine.ParseUrl(item.Url);
            if (mode == "direct")
            {
                queue.Add(uri, item.Title, 16, destination: input.Directory);
            }
            else
            {
                var optionId = $"max-{mode}-{input.MaxHeight?.ToString() ?? "best"}";
                var option = new MediaOption(optionId, mode, input.MaxHeight, null);
                queue.Add(uri, item.Title, 16, option, confirm: false, destination: input.Directory);
            }
            added++;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            failed++;
        }
    }
    return Results.Ok(new { added, failed });
});

Console.WriteLine($"Bridge token file: {tokenPath}");
Console.WriteLine($"Download directory: {downloadRoot}");
if (autoInstall)
    app.Lifetime.ApplicationStarted.Register(() => _ = Task.Run(async () =>
    {
        try { await mediaTools.EnsureAsync(app.Lifetime.ApplicationStopping); }
        catch (Exception ex) when (!app.Lifetime.ApplicationStopping.IsCancellationRequested)
        { Console.Error.WriteLine($"Could not prepare media tools ({ex.GetType().Name}). The next media request will retry."); }
        catch (OperationCanceledException) { }
    }));
await app.RunAsync();
return 0;

static IResult Change(Func<DownloadJob?> action)
{
    try
    {
        return action() is { } job ? Results.Ok(job) : Results.NotFound();
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { error = ex.Message });
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        return Results.Conflict(new { error = ex.Message });
    }
}

internal sealed record DownloadRequest(string? Url, string? FileName, int? Connections,
    bool VerifyBrowserDownload = false, string? ExpectedMime = null, bool FromBrowser = false,
    string? Directory = null, DateTimeOffset? ScheduledAt = null, long? ExpectedSize = null);
internal sealed record ResumeRequest(string? Url);
internal sealed record CancelRequest(bool? DeleteParts = null);
internal sealed record RemoveRequest(bool? DeleteFile = null);
internal sealed record UpdatePathRequest(string OutputPath, string FileName);
internal sealed record BatchItemRequest(string? Url, string? Title);
internal sealed record BatchRequest(BatchItemRequest[]? Items, string? Mode, int? MaxHeight = null, string? Directory = null);
internal sealed record InspectRequest(string? Url, bool Prefetch = false);
internal sealed record MediaRequest(Guid InspectionId, string OptionId, bool FromBrowser = false,
    string? Directory = null, DateTimeOffset? ScheduledAt = null);
internal sealed record Confirmation(string? Directory, DateTimeOffset? ScheduledAt);
internal sealed record BandwidthRequest(int KiBPerSecond);
