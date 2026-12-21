using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DownloadManager.Desktop;

internal sealed record ReleaseUpdate(
    string TagName,
    string Version,
    string InstallerUrl,
    long InstallerSizeBytes,
    string? ChecksumsUrl,
    string ReleaseUrl,
    string ReleaseNotes);

internal static class AppUpdater
{
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/OTK-98/veloget/releases/latest";
    public const string InstallerAssetName = "VeloGet-Setup.exe";
    public const string ChecksumsAssetName = "SHA256SUMS.txt";

    private static readonly Regex VersionDigits = new(@"^v?(\d+)(?:\.(\d+))?(?:\.(\d+))?", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex SafeTagChars = new(@"[^A-Za-z0-9._-]", RegexOptions.Compiled);

    private static readonly HttpClient ApiClient = CreateClient(TimeSpan.FromSeconds(15));
    private static readonly HttpClient DownloadClient = CreateClient(TimeSpan.FromMinutes(10));

    public static string CurrentVersion
    {
        get
        {
            var version = Assembly.GetExecutingAssembly().GetName().Version;
            if (version is null) return "1.3.1";
            var build = version.Build >= 0 ? version.Build : 0;
            return $"{version.Major}.{version.Minor}.{build}";
        }
    }

    public static bool IsNewerVersion(string? candidate, string? current)
    {
        var c = ParseSemVer(candidate);
        var cur = ParseSemVer(current);
        if (c is null || cur is null) return false;
        if (c.Value.Major != cur.Value.Major) return c.Value.Major > cur.Value.Major;
        if (c.Value.Minor != cur.Value.Minor) return c.Value.Minor > cur.Value.Minor;
        return c.Value.Patch > cur.Value.Patch;
    }

    public static async Task<ReleaseUpdate?> CheckLatestAsync(CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await ApiClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"GitHub API returned HTTP {(int)response.StatusCode}.");

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var root = doc.RootElement;

        if (root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True)
            return null;
        if (root.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True)
            return null;

        var tagName = root.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString()?.Trim() ?? "" : "";
        if (string.IsNullOrEmpty(tagName) || !IsNewerVersion(tagName, CurrentVersion))
            return null;

        if (!root.TryGetProperty("assets", out var assetsProp) || assetsProp.ValueKind != JsonValueKind.Array)
            return null;

        string? installerUrl = null;
        long installerSize = 0;
        string? checksumsUrl = null;

        foreach (var asset in assetsProp.EnumerateArray())
        {
            var name = asset.TryGetProperty("name", out var nameProp) ? nameProp.GetString() : null;
            var dlUrl = asset.TryGetProperty("browser_download_url", out var urlProp) ? urlProp.GetString() : null;
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(dlUrl) || !IsTrustedGitHubUrl(dlUrl))
                continue;

            if (name.Equals(InstallerAssetName, StringComparison.OrdinalIgnoreCase))
            {
                installerUrl = dlUrl;
                installerSize = asset.TryGetProperty("size", out var sizeProp) && sizeProp.TryGetInt64(out var s) ? s : 0;
            }
            else if (name.Equals(ChecksumsAssetName, StringComparison.OrdinalIgnoreCase))
            {
                checksumsUrl = dlUrl;
            }
        }

        if (installerUrl is null)
            return null;

        var releaseUrl = root.TryGetProperty("html_url", out var htmlProp) ? htmlProp.GetString() ?? "" : "";
        var body = root.TryGetProperty("body", out var bodyProp) ? bodyProp.GetString() ?? "" : "";
        var normalizedVersion = tagName.TrimStart('v', 'V').Split('-', '+')[0];

        return new ReleaseUpdate(tagName, normalizedVersion, installerUrl, installerSize, checksumsUrl, releaseUrl, body);
    }

    public static async Task<string> DownloadAndVerifyInstallerAsync(
        ReleaseUpdate update,
        IProgress<int>? progress = null,
        Action? onVerifying = null,
        CancellationToken ct = default)
    {
        if (!IsTrustedGitHubUrl(update.InstallerUrl))
            throw new InvalidDataException("Untrusted installer download URL.");

        var safeTag = SafeTagChars.Replace(update.TagName, "_");
        if (string.IsNullOrWhiteSpace(safeTag)) safeTag = "latest";
        var finalPath = Path.Combine(Path.GetTempPath(), $"VeloGet-Setup-{safeTag}.exe");
        var partPath = finalPath + ".part";

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, update.InstallerUrl);
            using var response = await DownloadClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength ?? update.InstallerSizeBytes;
            await using (var remote = await response.Content.ReadAsStreamAsync(ct))
            await using (var local = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                long received = 0;
                var lastPct = -1;
                int read;
                while ((read = await remote.ReadAsync(buffer, ct)) > 0)
                {
                    await local.WriteAsync(buffer.AsMemory(0, read), ct);
                    received += read;
                    if (totalBytes > 0)
                    {
                        var pct = (int)Math.Clamp(received * 100 / totalBytes, 0, 100);
                        if (pct != lastPct)
                        {
                            lastPct = pct;
                            progress?.Report(pct);
                        }
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(update.ChecksumsUrl) && IsTrustedGitHubUrl(update.ChecksumsUrl))
            {
                onVerifying?.Invoke();
                var sumsText = await ApiClient.GetStringAsync(update.ChecksumsUrl, ct);
                var expectedHash = ParseExpectedSha256(sumsText, InstallerAssetName);
                if (expectedHash is null)
                    throw new InvalidDataException($"Missing SHA-256 entry for {InstallerAssetName}.");

                await using var checkStream = new FileStream(partPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
                var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(checkStream, ct)).ToLowerInvariant();
                if (!CryptographicOperations.FixedTimeEquals(
                        System.Text.Encoding.ASCII.GetBytes(actualHash),
                        System.Text.Encoding.ASCII.GetBytes(expectedHash)))
                {
                    throw new InvalidDataException("SHA-256 checksum mismatch for downloaded installer.");
                }
            }

            File.Move(partPath, finalPath, overwrite: true);
            return finalPath;
        }
        catch
        {
            try
            {
                if (File.Exists(partPath)) File.Delete(partPath);
            }
            catch
            {
                // Ignore temp cleanup errors.
            }
            throw;
        }
    }

    private static string? ParseExpectedSha256(string sumsText, string fileName)
    {
        foreach (var rawLine in sumsText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            var candidateHash = parts[0].ToLowerInvariant();
            var candidateName = parts[^1].TrimStart('*');
            if (candidateHash.Length == 64 &&
                candidateHash.All(Uri.IsHexDigit) &&
                candidateName.Equals(fileName, StringComparison.OrdinalIgnoreCase))
            {
                return candidateHash;
            }
        }
        return null;
    }

    private static bool IsTrustedGitHubUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (!uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)) return false;
        var host = uri.Host;
        return host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
               host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);
    }

    private static (int Major, int Minor, int Patch)? ParseSemVer(string? version)
    {
        if (string.IsNullOrWhiteSpace(version)) return null;
        var cleaned = version.Trim().Split('-', '+')[0];
        var match = VersionDigits.Match(cleaned);
        if (!match.Success) return null;
        var major = int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        var minor = match.Groups[2].Success ? int.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        var patch = match.Groups[3].Success ? int.Parse(match.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        return (major, minor, patch);
    }

    private static HttpClient CreateClient(TimeSpan timeout)
    {
        var client = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        })
        {
            Timeout = timeout
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"VeloGet-Desktop/{CurrentVersion}");
        return client;
    }
}
