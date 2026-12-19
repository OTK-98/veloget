using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace DownloadManager.Core;

public sealed record MediaOption(string Id, string Container, int? Height, long? ApproximateSize, int? Width = null);
public sealed record MediaInfo(string Title, IReadOnlyList<MediaOption> Options);
public sealed record PlaylistEntry(string Url, string Title);
public sealed record PlaylistInfo(string Title, IReadOnlyList<PlaylistEntry> Entries);

public sealed class MediaEngine(MediaTools tools)
{
    private sealed record Format(int? Height, int? Width, bool Video, bool Audio, long? Size);

    public static Uri NormalizeMediaUri(Uri uri)
    {
        var host = uri.Host.ToLowerInvariant();
        if (host is "youtu.be")
        {
            var id = uri.AbsolutePath.Trim('/').Split('/')[0];
            if (IsValidYouTubeId(id))
                return new Uri($"https://www.youtube.com/watch?v={id}");
        }
        else if (host is "youtube.com" or "www.youtube.com" or "m.youtube.com" or "music.youtube.com" or "youtube-nocookie.com" or "www.youtube-nocookie.com")
        {
            var path = uri.AbsolutePath;
            if (path.Equals("/watch", StringComparison.OrdinalIgnoreCase))
            {
                var id = ReadQueryParam(uri.Query, "v");
                if (IsValidYouTubeId(id))
                    return new Uri($"https://www.youtube.com/watch?v={id}");
            }
            else if (path.StartsWith("/shorts/", StringComparison.OrdinalIgnoreCase))
            {
                var id = path["/shorts/".Length..].Trim('/').Split('/')[0];
                if (IsValidYouTubeId(id))
                    return new Uri($"https://www.youtube.com/watch?v={id}");
            }
        }
        else if (host is "tiktok.com" or "www.tiktok.com" or "m.tiktok.com")
        {
            var cleanPath = uri.AbsolutePath.TrimEnd('/');
            if (IsTikTokVideoPath(cleanPath))
                return new Uri($"https://www.tiktok.com{cleanPath}");
        }
        return uri;
    }

    private static bool IsTikTokVideoPath(string path)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 3 &&
               parts[0].StartsWith('@') && parts[0].Length >= 2 &&
               parts[1].Equals("video", StringComparison.OrdinalIgnoreCase) &&
               parts[2].Length >= 6 && parts[2].All(char.IsAsciiDigit);
    }

    private static bool IsValidYouTubeId(string? id) =>
        id is { Length: >= 6 and <= 20 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    private static string? ReadQueryParam(string query, string name)
    {
        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            if (eq > 0 && pair[..eq].Equals(name, StringComparison.OrdinalIgnoreCase))
                return Uri.UnescapeDataString(pair[(eq + 1)..]);
        }
        return null;
    }

    public async Task<MediaInfo> InspectAsync(Uri uri, CancellationToken token)
    {
        var target = NormalizeMediaUri(uri);
        var (ytDlp, ffmpeg) = await tools.EnsureAsync(token);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(65));
        var output = await RunAsync(ytDlp,
            [.. Common(ffmpeg, socketTimeout: 15), "--no-warnings", "--no-check-formats",
                "--extractor-args", "youtube:skip=translated_subs",
                "--dump-single-json", "--skip-download", "--", target.AbsoluteUri],
            AppContext.BaseDirectory, null, deadline.Token);
        using var json = JsonDocument.Parse(output);
        var info = json.RootElement;
        if (info.TryGetProperty("entries", out _))
            throw new DownloadException("Open a single video instead of a playlist.");
        var formats = info.TryGetProperty("formats", out var entries) && entries.ValueKind == JsonValueKind.Array
            ? entries.EnumerateArray().Select(ReadFormat).OfType<Format>().ToArray()
            : new[] { ReadFormat(info) }.OfType<Format>().ToArray();
        var options = new List<MediaOption>();
        var audio = formats.LastOrDefault(item => item.Audio && !item.Video) ?? formats.LastOrDefault(item => item.Audio);
        foreach (var group in formats.Where(item => item.Video && item.Height is > 0)
                     .GroupBy(item => item.Height!.Value).OrderByDescending(group => group.Key))
        {
            var f = group.Last();
            var estimate = f.Audio ? f.Size : f.Size + audio?.Size;
            options.Add(new MediaOption($"mp4-{group.Key}", "mp4", group.Key, estimate, f.Width));
            options.Add(new MediaOption($"mkv-{group.Key}", "mkv", group.Key, estimate, f.Width));
        }
        if (options.Count == 0 && formats.Any(f => f.Video))
        {
            options.Add(new MediaOption("mp4", "mp4", null, null));
            options.Add(new MediaOption("mkv", "mkv", null, null));
        }
        if (audio is not null)
        {
            options.Add(new MediaOption("mp3", "mp3", null, null));
            options.Add(new MediaOption("m4a", "m4a", null, null));
        }
        if (options.Count == 0)
            throw new DownloadException("No downloadable audio or video formats were found.");
        return new MediaInfo(String(info, "title") ?? "media", options);
    }

    public async Task<PlaylistInfo> InspectPlaylistAsync(Uri uri, CancellationToken token)
    {
        var (ytDlp, ffmpeg) = await tools.EnsureAsync(token);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(40));
        string[] args =
        [
            "--ignore-config", "--no-plugin-dirs", "--no-cookies", "--socket-timeout", "20",
            "--cache-dir", tools.EnsureCacheDirectory(), "--js-runtimes", "node", "--ffmpeg-location", ffmpeg,
            "--no-warnings", "--flat-playlist", "--dump-single-json", "--skip-download", "--", uri.AbsoluteUri
        ];
        var output = await RunAsync(ytDlp, args, AppContext.BaseDirectory, null, deadline.Token);
        using var json = JsonDocument.Parse(output);
        var info = json.RootElement;
        var title = String(info, "title") ?? "Playlist";
        var list = new List<PlaylistEntry>();
        if (info.TryGetProperty("entries", out var entries) && entries.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in entries.EnumerateArray())
            {
                if (list.Count >= 200)
                    break;
                var entryTitle = String(entry, "title") ?? "media";
                var rawUrl = String(entry, "webpage_url") ?? String(entry, "url");
                if (string.IsNullOrWhiteSpace(rawUrl))
                {
                    var id = String(entry, "id");
                    var ieKey = String(entry, "ie_key");
                    if (!string.IsNullOrWhiteSpace(id) &&
                        (ieKey is null || ieKey.Contains("youtube", StringComparison.OrdinalIgnoreCase)))
                        rawUrl = $"https://www.youtube.com/watch?v={id}";
                }
                else if (!rawUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                         !rawUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    var ieKey = String(entry, "ie_key");
                    if (ieKey is null || ieKey.Contains("youtube", StringComparison.OrdinalIgnoreCase))
                        rawUrl = $"https://www.youtube.com/watch?v={rawUrl}";
                }
                if (!string.IsNullOrWhiteSpace(rawUrl) &&
                    Uri.TryCreate(rawUrl, UriKind.Absolute, out var parsed) &&
                    parsed.Scheme is "http" or "https")
                {
                    list.Add(new PlaylistEntry(parsed.AbsoluteUri, entryTitle));
                }
            }
        }
        if (list.Count == 0)
            list.Add(new PlaylistEntry(uri.AbsoluteUri, title));
        return new PlaylistInfo(title, list);
    }

    internal async Task RenderAsync(DownloadJob job, string work, string assembled,
        long rate, Action<TransferProgress> progress, CancellationToken token)
    {
        var option = job.Media!;
        var (ytDlp, ffmpeg) = await tools.EnsureAsync(token);
        var height = option.Height is { } value
            ? (option.Id.StartsWith("max-", StringComparison.Ordinal) ? $"[height<={value}]" : $"[height={value}]")
            : "";
        var selector = option.Container is "mp3" or "m4a" ? "ba/b" : $"bv{height}+ba/b{height}/bv{height}/b";
        List<string> args =
        [
            .. Common(ffmpeg), "--continue", "--no-overwrites", "--retries", "4", "--fragment-retries", "4",
            "--concurrent-fragments", "4", "--format", selector, "--merge-output-format", "mkv",
            "--output", "source.%(ext)s", "--no-simulate", "--newline", "--progress", "--progress-delta", "0.4",
            "--progress-template", "download:DM_PROGRESS %(info.format_id)s|%(progress)j",
            "--print", "after_move:DM_FILE %(filepath)s"
        ];
        if (rate > 0)
            args.AddRange(["--limit-rate", rate.ToString(CultureInfo.InvariantCulture)]);
        args.AddRange(["--", job.Url]);
        string? source = null;
        var received = new Dictionary<string, long>();
        await RunAsync(ytDlp, args, work, line =>
        {
            if (line.StartsWith("DM_FILE ", StringComparison.Ordinal))
                source = line[8..];
            const string prefix = "DM_PROGRESS ";
            var pipe = line.IndexOf('|');
            if (!line.StartsWith(prefix, StringComparison.Ordinal) || pipe < prefix.Length)
                return;
            try
            {
                using var data = JsonDocument.Parse(line[(pipe + 1)..]);
                var details = data.RootElement;
                received[line[prefix.Length..pipe]] = Number(details, "downloaded_bytes") ?? 0;
                var bytes = received.Values.Sum();
                var total = option.ApproximateSize ?? (received.Count == 1
                    ? Number(details, "total_bytes") ?? Number(details, "total_bytes_estimate")
                    : null);
                var speed = details.TryGetProperty("speed", out var item) && item.ValueKind == JsonValueKind.Number
                    ? item.GetDouble() : (double?)null;
                progress(new TransferProgress(bytes, total, speed));
            }
            catch (JsonException) { }
        }, token);
        if (source is null)
            throw new DownloadException("yt-dlp did not report a downloaded source file.");
        var fullSource = Path.GetFullPath(source, work);
        if (!string.Equals(Path.GetDirectoryName(fullSource), work, StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFileName(fullSource).StartsWith("source.", StringComparison.Ordinal) || !File.Exists(fullSource))
            throw new DownloadException("yt-dlp reported an unexpected output path.");

        progress(new TransferProgress(received.Values.Sum(), option.ApproximateSize, Processing: true));
        List<string> convert = ["-nostdin", "-hide_banner", "-loglevel", "error", "-y",
            "-protocol_whitelist", "file,crypto,data", "-i", fullSource];
        switch (option.Container)
        {
            case "mp3":
                await RunAsync(ffmpeg, [.. convert, "-map", "0:a:0", "-c:a", "libmp3lame", "-q:a", "2", "-f", "mp3", assembled], work, null, token);
                break;
            case "m4a":
                await RunAsync(ffmpeg, [.. convert, "-map", "0:a:0", "-c:a", "aac", "-b:a", "192k", "-f", "ipod", assembled], work, null, token);
                break;
            case "mkv":
                await RunAsync(ffmpeg, [.. convert, "-map", "0:v:0", "-map", "0:a:0?", "-c", "copy", "-f", "matroska", assembled], work, null, token);
                break;
            case "mp4":
                convert.AddRange(["-map", "0:v:0", "-map", "0:a:0?", "-movflags", "+faststart"]);
                try
                {
                    await RunAsync(ffmpeg, [.. convert, "-c", "copy", "-f", "mp4", assembled], work, null, token);
                }
                catch (DownloadException)
                {
                    await RunAsync(ffmpeg, [.. convert, "-c:v", "libx264", "-preset", "veryfast",
                        "-c:a", "aac", "-f", "mp4", assembled], work, null, token);
                }
                break;
        }
    }

    private IEnumerable<string> Common(string ffmpeg, int socketTimeout = 20) =>
    [
        "--ignore-config", "--no-plugin-dirs", "--no-playlist", "--no-cookies",
        "--socket-timeout", socketTimeout.ToString(CultureInfo.InvariantCulture),
        "--cache-dir", tools.EnsureCacheDirectory(), "--js-runtimes", "node", "--ffmpeg-location", ffmpeg
    ];

    private static Format? ReadFormat(JsonElement value)
    {
        if (value.TryGetProperty("has_drm", out var drm) && drm.ValueKind == JsonValueKind.True)
            return null;
        var audio = String(value, "acodec");
        var video = String(value, "vcodec");
        var ext = String(value, "ext");
        var height = Number(value, "height");
        var width = Number(value, "width");
        var hasVideo = video is not null and not "none" || height is > 0 ||
                       video is null && ext is "mp4" or "webm" or "mkv" or "mov" or "m4v" or "ts";
        var hasAudio = audio is not null and not "none" ||
                       audio is null && (hasVideo || ext is "mp3" or "m4a" or "ogg" or "opus" or "wav" or "flac");
        return hasVideo || hasAudio
            ? new Format(height is > 0 and <= 32768 ? (int?)height : null,
                width is > 0 and <= 32768 ? (int?)width : null,
                hasVideo, hasAudio, Number(value, "filesize") ?? Number(value, "filesize_approx"))
            : null;
    }

    private static string? String(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.String ? item.GetString() : null;

    private static long? Number(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.Number && item.TryGetInt64(out var n) ? n : null;

    private static async Task<string> RunAsync(string executable, IEnumerable<string> arguments, string directory,
        Action<string>? observe, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(executable)
            {
                WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            }
        };
        foreach (var argument in arguments)
            process.StartInfo.ArgumentList.Add(argument);
        process.StartInfo.Environment["PYTHONIOENCODING"] = "utf-8";
        process.Start();
        using var cancellation = token.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        });
        var errors = DrainAsync(process.StandardError, null, 8192);
        var output = DrainAsync(process.StandardOutput, observe, 12 * 1024 * 1024);
        await process.WaitForExitAsync();
        var stderr = await errors;
        var stdout = await output;
        token.ThrowIfCancellationRequested();
        if (process.ExitCode != 0)
        {
            var error = stderr.Split('\n').LastOrDefault(line => line.StartsWith("ERROR:", StringComparison.Ordinal))
                ?? stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
            throw new DownloadException(string.IsNullOrWhiteSpace(error) ? "Media processing failed." : error[..Math.Min(400, error.Length)]);
        }
        return stdout;
    }

    private static async Task<string> DrainAsync(StreamReader reader, Action<string>? observe, int limit)
    {
        var result = new StringBuilder();
        while (await reader.ReadLineAsync() is { } line)
        {
            observe?.Invoke(line);
            if (line.Length > limit)
                continue;
            if (result.Length + line.Length > limit)
                result.Clear();
            result.AppendLine(line);
        }
        return result.ToString();
    }
}
