using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace DownloadManager.Core;

public sealed class DownloadEngine(HttpClient client, string outputRoot, MediaEngine media)
{
    private const int MinimumPartSize = 1024 * 1024;
    private const int BufferSize = 128 * 1024;
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(20);
    private static readonly object PublishGate = new();

    private sealed record Plan(string Source, string EffectiveUrl, string Tag, long Size, int Parts);
    private sealed record Probe(Uri EffectiveUrl, string? FileName, string? Tag, long? Size, bool Ranges);
    private sealed record Ready(string FileName, long Size, string? OutputPath = null);

    public static Uri ParseUrl(string? value)
    {
        if (value is null || value.Length > 8192 ||
            !Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") || uri.Host.Length == 0 || uri.UserInfo.Length != 0)
            throw new ArgumentException("Enter an HTTP(S) URL without embedded credentials.");
        return new UriBuilder(uri) { Fragment = "" }.Uri;
    }

    public async Task<(string? FileName, long? Size)> VerifyBrowserDownloadAsync(Uri uri, string? expectedMime, CancellationToken token)
    {
        using var response = await RequestAsync(uri, new RangeHeaderValue(0, 0), null, token);
        CheckStatus(response);
        var mime = response.Content.Headers.ContentType?.MediaType;
        if (response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.PartialContent) ||
            (response.StatusCode == HttpStatusCode.PartialContent &&
                !MatchesRange(response.Content.Headers.ContentRange, 0, 0)) ||
            mime?.ToLowerInvariant() is "text/html" or "application/xhtml+xml" ||
            (!string.IsNullOrWhiteSpace(expectedMime) && !string.Equals(mime, expectedMime, StringComparison.OrdinalIgnoreCase)))
            throw new DownloadException("Chrome should handle this response.");
        var disposition = response.Content.Headers.ContentDisposition;
        var name = disposition?.FileNameStar ?? disposition?.FileName;
        var size = response.StatusCode == HttpStatusCode.PartialContent
            ? response.Content.Headers.ContentRange?.Length
            : response.Content.Headers.ContentLength;
        return (name is null ? null : SafeName(name, uri), size);
    }

    public async Task<(string Path, long Size)> DownloadAsync(DownloadJob job, Func<long> rate,
        Action<TransferProgress> report, CancellationToken token)
    {
        var root = job.DestinationDirectory ?? outputRoot;
        var work = Path.Combine(root, ".parts", job.Id.ToString("N"));
        Directory.CreateDirectory(work);
        var readyPath = Path.Combine(work, "ready.json");
        var assembled = Path.Combine(work, "assembled");
        if (File.Exists(readyPath))
            return Publish(root, assembled, ReadJson<Ready>(readyPath), readyPath);

        if (job.Media is { } mediaOption)
        {
            await media.RenderAsync(job, work, assembled, rate(), report, token);
            return Complete(root, assembled, readyPath,
                SafeName((job.FileName ?? "media") + "." + mediaOption.Container, ParseUrl(job.Url)),
                new FileInfo(assembled).Length, token);
        }

        var uri = ParseUrl(job.Url);
        var probe = await RetryAsync(ct => ProbeAsync(uri, ct), token);
        report(new TransferProgress(0, probe.Size));
        var name = SafeName(job.FileName ?? probe.FileName, uri);
        var parts = probe.Ranges && probe.Tag is not null && probe.Size is > 0
            ? (int)Math.Min(job.Connections, Math.Max(1, probe.Size.Value / MinimumPartSize))
            : 1;

        long size;
        if (parts > 1)
        {
            var plan = new Plan(uri.AbsoluteUri, probe.EffectiveUrl.AbsoluteUri, probe.Tag!, probe.Size!.Value, parts);
            var planPath = Path.Combine(work, "plan.json");
            if (!File.Exists(planPath) || ReadJson<Plan>(planPath) != plan)
            {
                foreach (var path in Directory.EnumerateFiles(work, "part-*"))
                    File.Delete(path);
                WriteJson(planPath, plan);
            }

            try
            {
                var transfer = new DirectTransfer(rate, report, plan.Size, parts);
                await DownloadPartsAsync(work, plan, transfer, token);
                transfer.Processing(plan.Size);
                await using var output = OpenOutput(assembled, FileMode.Create);
                for (var i = 0; i < plan.Parts; i++)
                {
                    await using var part = File.OpenRead(PartPath(work, i) + ".done");
                    await part.CopyToAsync(output, BufferSize, token);
                }
                size = output.Length;
                if (size != plan.Size)
                    throw new DownloadException("Assembled file has an unexpected length.");
                output.Flush(flushToDisk: true);
            }
            catch (RangeUnavailableException)
            {
                size = await RetryAsync(ct => DownloadSingleAsync(uri, assembled, rate, report, ct), token);
            }
        }
        else
        {
            size = await RetryAsync(ct => DownloadSingleAsync(uri, assembled, rate, report, ct), token);
        }

        return Complete(root, assembled, readyPath, name, size, token);
    }

    private static (string Path, long Size) Complete(string root, string assembled, string readyPath,
        string name, long size, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (OperatingSystem.IsWindows() && Path.GetPathRoot(assembled) is { Length: 3 } drive &&
            new DriveInfo(drive).DriveFormat == "NTFS")
            File.WriteAllText(assembled + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n");
        var ready = new Ready(name, size);
        WriteJson(readyPath, ready);
        return Publish(root, assembled, ready, readyPath);
    }

    public void CleanParts(DownloadJob job)
    {
        var path = Path.Combine(job.DestinationDirectory ?? outputRoot, ".parts", job.Id.ToString("N"));
        if (Directory.Exists(path))
            Directory.Delete(path, recursive: true);
    }

    private static (string, long) Publish(string root, string assembled, Ready ready, string readyPath)
    {
        lock (PublishGate)
        {
            Directory.CreateDirectory(root);
            if (File.Exists(assembled))
            {
                var destination = UniqueDestination(root, ready.FileName);
                File.Move(assembled, destination);
                try { WriteJson(readyPath, ready with { OutputPath = destination }); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                return (destination, ready.Size);
            }
            var existing = ready.OutputPath ?? Path.Combine(root, ready.FileName);
            if (!File.Exists(existing) || new FileInfo(existing).Length != ready.Size)
                throw new DownloadException("The completed file is missing or has changed.");
            return (existing, ready.Size);
        }
    }

    private static string UniqueDestination(string root, string fileName)
    {
        var candidate = Path.Combine(root, fileName);
        if (!File.Exists(candidate) && !Directory.Exists(candidate))
            return candidate;
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        for (var i = 1; ; i++)
        {
            candidate = Path.Combine(root, $"{stem} ({i}){ext}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
                return candidate;
        }
    }

    private async Task<Probe> ProbeAsync(Uri uri, CancellationToken token)
    {
        using var response = await RequestAsync(uri, new RangeHeaderValue(0, 0), null, token);
        var range = response.Content.Headers.ContentRange;
        var effectiveUrl = response.RequestMessage!.RequestUri!;
        var disposition = response.Content.Headers.ContentDisposition;
        var name = disposition?.FileNameStar ?? disposition?.FileName ?? Uri.UnescapeDataString(effectiveUrl.Segments[^1]);
        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && range?.Length == 0)
            return new Probe(effectiveUrl, name, null, 0, false);
        CheckStatus(response);
        return response.StatusCode switch
        {
            HttpStatusCode.PartialContent when MatchesRange(range, 0, 0) && range!.Length is > 0 =>
                new Probe(effectiveUrl, name, StrongTag(response), range.Length, true),
            HttpStatusCode.OK => new Probe(effectiveUrl, name, null, response.Content.Headers.ContentLength, false),
            _ => throw new DownloadException("The server returned an invalid response to the range probe.")
        };
    }

    private async Task DownloadPartsAsync(string work, Plan plan, DirectTransfer transfer, CancellationToken token)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        Exception? firstFailure = null;
        var tasks = Enumerable.Range(0, plan.Parts).Select(RunPart).ToArray();
        try
        {
            await Task.WhenAll(tasks);
        }
        catch when (!token.IsCancellationRequested && firstFailure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(firstFailure).Throw();
        }

        async Task RunPart(int index)
        {
            try
            {
                await RetryAsync(async ct =>
                {
                    await DownloadPartAsync(work, plan, index, transfer, ct);
                    return true;
                }, stop.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Interlocked.CompareExchange(ref firstFailure, ex, null);
                await stop.CancelAsync();
                throw;
            }
        }
    }

    private async Task DownloadPartAsync(string work, Plan plan, int index, DirectTransfer transfer, CancellationToken token)
    {
        var span = plan.Size / plan.Parts;
        var start = index * span;
        var length = DirectTransfer.PartSize(plan.Size, plan.Parts, index);
        var end = start + length - 1;
        var partial = PartPath(work, index);
        var done = partial + ".done";
        if (File.Exists(done) && new FileInfo(done).Length == length)
        {
            transfer.Advance(index, length, baseline: true);
            return;
        }
        File.Delete(done);

        await using (var file = OpenOutput(partial, FileMode.OpenOrCreate))
        {
            if (file.Length >= length)
                file.SetLength(0);
            var existing = file.Length;
            transfer.Advance(index, existing, baseline: true);
            var offset = start + existing;
            using var response = await RequestAsync(new Uri(plan.Source), new RangeHeaderValue(offset, end), plan.Tag, token);
            CheckStatus(response);
            if (response.RequestMessage!.RequestUri!.AbsoluteUri != plan.EffectiveUrl ||
                response.StatusCode == HttpStatusCode.PreconditionFailed)
                throw new DownloadException("The file version or its destination changed. Resume to probe again.");
            if (response.StatusCode == HttpStatusCode.OK)
                throw new RangeUnavailableException();
            var contentRange = response.Content.Headers.ContentRange;
            var responseLength = response.Content.Headers.ContentLength;
            if (response.StatusCode != HttpStatusCode.PartialContent ||
                !MatchesRange(contentRange, offset, end) || contentRange!.Length != plan.Size ||
                StrongTag(response) != plan.Tag || (responseLength.HasValue && responseLength != end - offset + 1))
                throw new DownloadException("The server returned a range inconsistent with the file version.");
            file.Position = file.Length;
            await TransferAsync(response, file, end - offset + 1, transfer,
                bytes => transfer.Advance(index, existing + bytes), token);
            file.Flush(flushToDisk: true);
        }

        File.Move(partial, done);
    }

    private async Task<long> DownloadSingleAsync(Uri uri, string path, Func<long> rate,
        Action<TransferProgress> report, CancellationToken token)
    {
        using var response = await RequestAsync(uri, null, null, token);
        CheckStatus(response);
        if (response.StatusCode != HttpStatusCode.OK)
            throw new DownloadException("The server did not return a complete file response.");
        await using var output = OpenOutput(path, FileMode.Create);
        var size = response.Content.Headers.ContentLength;
        var transfer = new DirectTransfer(rate, report, size, 1);
        transfer.Advance(0, 0, baseline: true);
        await TransferAsync(response, output, size, transfer, bytes => transfer.Advance(0, bytes), token);
        output.Flush(flushToDisk: true);
        return output.Length;
    }

    private async Task<HttpResponseMessage> RequestAsync(
        Uri uri, RangeHeaderValue? range, string? tag, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.AcceptEncoding.ParseAdd("identity");
        request.Headers.Range = range;
        if (tag is not null)
            request.Headers.IfMatch.Add(EntityTagHeaderValue.Parse(tag));
        var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (response.IsSuccessStatusCode &&
            response.Content.Headers.ContentEncoding.Any(value => !value.Equals("identity", StringComparison.OrdinalIgnoreCase)))
        {
            response.Dispose();
            throw new DownloadException("The server did not honor identity transfer encoding.");
        }
        return response;
    }

    private static async Task TransferAsync(
        HttpResponseMessage response, FileStream output, long? length, DirectTransfer transfer,
        Action<long> report, CancellationToken token)
    {
        await using var input = await response.Content.ReadAsStreamAsync(token);
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(token);
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        long received = 0;
        try
        {
            while (true)
            {
                idle.CancelAfter(IdleTimeout);
                var count = await input.ReadAsync(buffer.AsMemory(0, BufferSize), idle.Token);
                idle.CancelAfter(Timeout.InfiniteTimeSpan);
                if (count == 0)
                    break;
                if (length.HasValue && count > length.Value - received)
                    throw new DownloadException("The response exceeded the declared length.");
                await transfer.LimitAsync(count, token);
                await output.WriteAsync(buffer.AsMemory(0, count), token);
                received += count;
                report(received);
            }
            if (length.HasValue && received != length.Value)
                throw new DownloadException("The response ended before all bytes arrived.", retryable: true);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static void CheckStatus(HttpResponseMessage response)
    {
        var status = (int)response.StatusCode;
        if (status is 401 or 403 or 410)
            throw new DownloadException($"HTTP {status}. Provide a fresh direct URL.", needsUrl: true);
        if (status is 408 or 429 || status >= 500)
            throw new DownloadException($"Temporary HTTP error {status}.", retryable: true);
        if (status >= 400 && status is not (412 or 416))
            throw new DownloadException($"The download server returned HTTP {status}.");
    }

    private static async Task<T> RetryAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken token)
    {
        for (var attempt = 0; ; attempt++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                return await action(token);
            }
            catch (Exception ex) when (attempt < 4 && !token.IsCancellationRequested &&
                ex is HttpRequestException or HttpIOException or OperationCanceledException or DownloadException { Retryable: true })
            {
                await Task.Delay(TimeSpan.FromMilliseconds((500 << attempt) + Random.Shared.Next(300)), token);
            }
        }
    }

    private static string? StrongTag(HttpResponseMessage response) =>
        response.Headers.ETag is { IsWeak: false } tag && tag.Tag != "*" ? tag.ToString() : null;

    private static bool MatchesRange(ContentRangeHeaderValue? range, long start, long end) =>
        range is { Unit: "bytes" } && range.From == start && range.To == end;

    private static string PartPath(string work, int index) => Path.Combine(work, $"part-{index:D2}");

    private static FileStream OpenOutput(string path, FileMode mode) =>
        new(path, mode, FileAccess.Write, FileShare.None, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);

    private static string SafeName(string? suggested, Uri uri)
    {
        var name = (suggested ?? Uri.UnescapeDataString(uri.Segments[^1])).Trim().Trim('"');
        name = new string(name.Select(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c) ? '_' : c).ToArray());
        if (name.Length > 140)
        {
            var extension = Path.GetExtension(name);
            if (extension.Length > 16)
                extension = "";
            var prefix = name[..(140 - extension.Length)];
            if (char.IsHighSurrogate(prefix[^1]))
                prefix = prefix[..^1];
            name = prefix.TrimEnd(' ', '.') + extension;
        }
        name = name.Trim(' ', '.');
        if (name.Length == 0)
            return "download.bin";
        var stem = name.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && "123456789¹²³".Contains(stem[3])))
            return "_" + name;
        return name;
    }

    internal static void WriteJson<T>(string path, T value)
    {
        var temp = path + ".tmp";
        using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(file, value);
            file.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
    }

    internal static T ReadJson<T>(string path) =>
        JsonSerializer.Deserialize<T>(File.ReadAllBytes(path)) ?? throw new InvalidDataException("Invalid download state.");

    private sealed class RangeUnavailableException : Exception;
}
