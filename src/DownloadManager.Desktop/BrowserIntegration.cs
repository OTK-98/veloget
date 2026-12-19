using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace DownloadManager.Desktop;

internal static class BrowserIntegration
{
    public const string NativeHostName = "com.veloget.bridge";
    public const string ChromeWebStoreUpdateUrl = "https://clients2.google.com/service/update2/crx";
    // Updated with the permanent 32-character Extension ID from Chrome Web Store.
    public const string ChromeWebStoreExtensionId = "jnfcbjbkhhmcfjiolgpiecpgkfigdgjg";

    private static readonly Regex ExtensionIdPattern = new("^[a-p]{32}$", RegexOptions.Compiled);

    private static readonly string[] BrowserRoots =
    [
        @"Software\Google\Chrome",
        @"Software\Microsoft\Edge",
        @"Software\BraveSoftware\Brave-Browser",
        @"Software\Chromium",
        @"Software\Vivaldi"
    ];

    public static void EnsureNativeMessagingRegistered()
    {
        try
        {
            var bridgeExe = FindBridgeExecutable();
            if (bridgeExe is null) return;

            var dataRoot = ResolveDataRoot();
            Directory.CreateDirectory(dataRoot);
            var manifestPath = Path.Combine(dataRoot, $"{NativeHostName}.json");

            var allowedOrigins = CollectAllowedOrigins(dataRoot);
            var manifest = new
            {
                name = NativeHostName,
                description = "VeloGet local browser integration host",
                path = bridgeExe,
                type = "stdio",
                allowed_origins = allowedOrigins
            };

            var json = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
            var tempPath = manifestPath + ".tmp";
            File.WriteAllText(tempPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tempPath, manifestPath, overwrite: true);

            foreach (var root in BrowserRoots)
            {
                try
                {
                    using var key = Registry.CurrentUser.CreateSubKey($@"{root}\NativeMessagingHosts\{NativeHostName}");
                    key.SetValue(null, manifestPath, RegistryValueKind.String);
                }
                catch
                {
                    // Best effort per browser hive.
                }
            }
        }
        catch
        {
            // Never block desktop startup if registry or filesystem is restricted.
        }
    }

    public static void RegisterBrowserExtensions()
    {
        EnsureNativeMessagingRegistered();

        if (!ExtensionIdPattern.IsMatch(ChromeWebStoreExtensionId))
            return;

        foreach (var root in BrowserRoots)
        {
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey($@"{root}\Extensions\{ChromeWebStoreExtensionId}");
                key.SetValue("update_url", ChromeWebStoreUpdateUrl, RegistryValueKind.String);
            }
            catch
            {
                // Best effort per browser hive.
            }
        }
    }

    public static void UnregisterBrowserExtensions()
    {
        foreach (var root in BrowserRoots)
        {
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree($@"{root}\NativeMessagingHosts\{NativeHostName}", throwOnMissingSubKey: false);
            }
            catch
            {
                // Best effort cleanup.
            }

            if (ExtensionIdPattern.IsMatch(ChromeWebStoreExtensionId))
            {
                try
                {
                    Registry.CurrentUser.DeleteSubKeyTree($@"{root}\Extensions\{ChromeWebStoreExtensionId}", throwOnMissingSubKey: false);
                }
                catch
                {
                    // Best effort cleanup.
                }
            }
        }

        try
        {
            var manifestPath = Path.Combine(ResolveDataRoot(), $"{NativeHostName}.json");
            if (File.Exists(manifestPath)) File.Delete(manifestPath);
        }
        catch
        {
            // Best effort cleanup.
        }
    }

    private static string ResolveDataRoot()
    {
        var envRoot = Environment.GetEnvironmentVariable("DM_DATA_DIR");
        return !string.IsNullOrWhiteSpace(envRoot)
            ? Path.GetFullPath(envRoot)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DownloadManager");
    }

    private static string? FindBridgeExecutable()
    {
        var nested = Path.Combine(AppContext.BaseDirectory, "Bridge", "DownloadManager.Bridge.exe");
        if (File.Exists(nested)) return Path.GetFullPath(nested);

        var sibling = Path.Combine(AppContext.BaseDirectory, "DownloadManager.Bridge.exe");
        if (File.Exists(sibling)) return Path.GetFullPath(sibling);

        return null;
    }

    private static string[] CollectAllowedOrigins(string dataRoot)
    {
        var origins = new HashSet<string>(StringComparer.Ordinal);
        if (ExtensionIdPattern.IsMatch(ChromeWebStoreExtensionId))
            origins.Add($"chrome-extension://{ChromeWebStoreExtensionId}/");

        var extraPath = Path.Combine(dataRoot, "allowed-extensions.txt");
        if (File.Exists(extraPath))
        {
            foreach (var raw in File.ReadAllLines(extraPath))
            {
                var id = raw.Trim().ToLowerInvariant();
                if (ExtensionIdPattern.IsMatch(id))
                    origins.Add($"chrome-extension://{id}/");
            }
        }

        return [.. origins];
    }
}
