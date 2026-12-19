using System.IO.Compression;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace DownloadManager.Core;

public sealed class MediaTools(string directory, bool autoInstall)
{
    private readonly SemaphoreSlim setup = new(1);
    public string CacheDirectory => Path.Combine(directory, "yt-dlp-cache");

    public string EnsureCacheDirectory()
    {
        try
        {
            Directory.CreateDirectory(CacheDirectory);
            return CacheDirectory;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var fallback = Path.Combine(Path.GetTempPath(), "veloget-yt-dlp-cache");
            Directory.CreateDirectory(fallback);
            return fallback;
        }
    }

    private sealed record ReleaseAsset(Uri Url, string Sha256, long Size);
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        ConnectTimeout = TimeSpan.FromSeconds(15),
        UseCookies = false
    }) { Timeout = TimeSpan.FromMinutes(8) };

    public async Task<(string YtDlp, string Ffmpeg)> EnsureAsync(CancellationToken token)
    {
        await setup.WaitAsync(token);
        try
        {
            var ytDlp = Find("yt-dlp.exe");
            var ffmpeg = Find("ffmpeg.exe");
            if (ytDlp is not null && ffmpeg is not null)
                return (ytDlp, ffmpeg);
            if (!autoInstall)
                throw new DownloadException("Media tools are missing. Supply yt-dlp.exe and ffmpeg.exe in DM_TOOLS_DIR.");
            Directory.CreateDirectory(directory);
            using var installLock = await LockDirectoryAsync(token);
            ytDlp ??= Find("yt-dlp.exe");
            ffmpeg ??= Find("ffmpeg.exe");
            if (ytDlp is null)
            {
                var asset = RuntimeInformation.OSArchitecture switch
                {
                    Architecture.Arm64 => "yt-dlp_arm64.exe",
                    Architecture.X86 => "yt-dlp_x86.exe",
                    _ => "yt-dlp.exe"
                };
                var release = await FindReleaseAssetAsync("yt-dlp/yt-dlp/releases/latest", name => name == asset, token);
                ytDlp = await InstallAsync("yt-dlp.exe", release, token);
            }
            if (ffmpeg is null)
            {
                if (RuntimeInformation.OSArchitecture == Architecture.X86)
                    throw new DownloadException("Provide a 32-bit ffmpeg.exe in DM_TOOLS_DIR.");
                var useTar = File.Exists(Path.Combine(Environment.SystemDirectory, "tar.exe"));
                var release = RuntimeInformation.OSArchitecture == Architecture.Arm64
                    ? await FindReleaseAssetAsync("FFmpeg-Builds/FFmpeg-Builds/releases/tags/latest",
                        name => name == "ffmpeg-master-latest-winarm64-gpl.zip", token)
                    : await FindReleaseAssetAsync("GyanD/codexffmpeg/releases/latest",
                        name => name.EndsWith(useTar ? "-essentials_build.7z" : "-essentials_build.zip", StringComparison.Ordinal), token);
                ffmpeg = await InstallAsync("ffmpeg.exe", release, token);
            }
            return (ytDlp, ffmpeg);
        }
        finally
        {
            setup.Release();
        }
    }

    private async Task<FileStream> LockDirectoryAsync(CancellationToken token)
    {
        var path = Path.Combine(directory, ".setup.lock");
        while (true)
        {
            token.ThrowIfCancellationRequested();
            try { return File.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException ex) when ((ex.HResult & 0xFFFF) is 32 or 33)
            { await Task.Delay(400, token); }
        }
    }

    private string? Find(string name)
    {
        var candidates = new[]
        {
            Path.Combine(directory, name),
            Path.Combine(AppContext.BaseDirectory, name),
            Path.Combine(AppContext.BaseDirectory, "tools", name)
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private static async Task<ReleaseAsset> FindReleaseAssetAsync(string resource, Func<string, bool> nameMatches, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/" + resource);
        request.Headers.UserAgent.ParseAdd("DownloadManager/0.2");
        using var latest = await Client.SendAsync(request, token);
        latest.EnsureSuccessStatusCode();
        using var document = await System.Text.Json.JsonDocument.ParseAsync(await latest.Content.ReadAsStreamAsync(token),
            cancellationToken: token);
        foreach (var item in document.RootElement.GetProperty("assets").EnumerateArray())
        {
            if (item.GetProperty("name").GetString() is not { } name || !nameMatches(name))
                continue;
            var hash = item.GetProperty("digest").GetString();
            var url = item.GetProperty("browser_download_url").GetString();
            if (hash is not null && Regex.IsMatch(hash, @"^sha256:[a-f0-9]{64}$") &&
                Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.Host == "github.com")
                return new ReleaseAsset(uri, hash[7..], item.GetProperty("size").GetInt64());
        }
        throw new DownloadException("A verified media tool package could not be found.");
    }

    private async Task<string> InstallAsync(string name, ReleaseAsset release, CancellationToken token)
    {
        var target = Path.Combine(directory, name);
        var package = target + "." + release.Sha256[..16] + ".download";
        var executable = package + ".exe";
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromMinutes(8));
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    await FetchAsync(release, package, deadline.Token);
                    break;
                }
                catch (Exception ex) when (attempt < 2 && !deadline.IsCancellationRequested &&
                    ex is HttpRequestException or HttpIOException or OperationCanceledException)
                { await Task.Delay(TimeSpan.FromSeconds(attempt + 1), deadline.Token); }
            }
            bool verified;
            await using (var file = File.OpenRead(package))
            {
                var actual = Convert.ToHexString(await SHA256.HashDataAsync(file, deadline.Token));
                verified = actual.Equals(release.Sha256, StringComparison.OrdinalIgnoreCase);
            }
            if (!verified)
            {
                File.Delete(package);
                throw new DownloadException("The media tool archive did not match its SHA-256 checksum.");
            }
            if (release.Url.AbsolutePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                File.Move(package, target, overwrite: true);
            else
            {
                if (release.Url.AbsolutePath.EndsWith(".7z", StringComparison.OrdinalIgnoreCase))
                    await ReadTarArchiveAsync(package, executable, deadline.Token);
                else
                    await ReadZipArchiveAsync(package, executable, deadline.Token);
                File.Move(package + ".probe", Path.Combine(directory, "ffprobe.exe"), overwrite: true);
                File.Move(executable, target, overwrite: true);
                File.Delete(package);
            }
            return target;
        }
        finally
        {
            File.Delete(executable);
            File.Delete(package + ".probe");
        }
    }

    private static async Task FetchAsync(ReleaseAsset release, string path, CancellationToken token)
    {
        if (release.Size is <= 0 or > 500_000_000)
            throw new DownloadException("Unexpected media tool download size.");
        await using var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None,
            128 * 1024, FileOptions.Asynchronous);
        if (file.Length == release.Size)
            return;
        var existing = file.Length < release.Size ? file.Length : 0;
        using var request = new HttpRequestMessage(HttpMethod.Get, release.Url);
        if (existing > 0)
            request.Headers.Range = new RangeHeaderValue(existing, null);
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        if (response.StatusCode == HttpStatusCode.OK)
            existing = 0;
        else if (response.StatusCode != HttpStatusCode.PartialContent ||
                 response.Content.Headers.ContentRange is not { } range ||
                 range.From != existing || range.To != release.Size - 1 || range.Length != release.Size)
            throw new DownloadException("The media tool server returned an invalid byte range.");
        file.SetLength(existing);
        file.Position = existing;
        await using var input = await response.Content.ReadAsStreamAsync(token);
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(token);
        var buffer = new byte[128 * 1024];
        while (file.Position < release.Size)
        {
            idle.CancelAfter(TimeSpan.FromSeconds(30));
            var count = await input.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, release.Size - file.Position)), idle.Token);
            idle.CancelAfter(Timeout.InfiniteTimeSpan);
            if (count == 0)
                throw new HttpRequestException("The media tool download ended prematurely.");
            await file.WriteAsync(buffer.AsMemory(0, count), token);
        }
    }

    private static async Task ReadZipArchiveAsync(string package, string executable, CancellationToken token)
    {
        using var zip = ZipFile.OpenRead(package);
        foreach (var (name, path) in new[] { ("ffmpeg.exe", executable), ("ffprobe.exe", package + ".probe") })
        {
            var entry = zip.Entries.SingleOrDefault(item => item.FullName.EndsWith("/bin/" + name, StringComparison.OrdinalIgnoreCase))
                ?? throw new DownloadException("A required FFmpeg executable is missing from its release archive.");
            await using var input = entry.Open();
            await using var output = File.Create(path);
            await input.CopyToAsync(output, token);
        }
    }

    private static async Task ReadTarArchiveAsync(string package, string executable, CancellationToken token)
    {
        using var listing = new MemoryStream();
        await RunTarAsync(["-tf", package], listing, token);
        var entries = System.Text.Encoding.UTF8.GetString(listing.ToArray()).Split('\n', StringSplitOptions.TrimEntries);
        foreach (var (name, path) in new[] { ("ffmpeg.exe", executable), ("ffprobe.exe", package + ".probe") })
        {
            var entry = entries.SingleOrDefault(item => item.EndsWith("/bin/" + name, StringComparison.OrdinalIgnoreCase))
                ?? throw new DownloadException("A required FFmpeg executable is missing from its release archive.");
            await using var output = File.Create(path);
            await RunTarAsync(["-xOf", package, entry], output, token);
        }
    }

    private static async Task RunTarAsync(string[] arguments, Stream output, CancellationToken token)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "tar.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new DownloadException("Windows tar.exe could not start.");
        using var cancellation = token.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        });
        var errors = process.StandardError.ReadToEndAsync(token);
        await process.StandardOutput.BaseStream.CopyToAsync(output, token);
        await process.WaitForExitAsync(token);
        await errors;
        if (process.ExitCode != 0)
            throw new DownloadException("Windows tar.exe could not unpack the verified FFmpeg archive.");
    }
}
