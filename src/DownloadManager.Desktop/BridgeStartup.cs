using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;

namespace DownloadManager.Desktop;

internal static class BridgeStartup
{
    public static async Task EnsureAsync(BridgeClient bridge, CancellationToken token)
    {
        if (await bridge.IsReadyAsync(token))
            return;
        var occupied = await IsOccupiedAsync(token);
        if (!occupied)
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "Bridge");
            var executable = Path.Combine(folder, "DownloadManager.Bridge.exe");
            if (!File.Exists(executable))
            {
                folder = AppContext.BaseDirectory;
                executable = Path.Combine(folder, "DownloadManager.Bridge.exe");
            }
            if (!File.Exists(executable))
                throw new InvalidOperationException(L10n.T("StartupFilesMissing"));
            var start = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = folder
            };
            start.Environment["DM_PORT"] = BridgeClient.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            foreach (var setting in new[] { "DM_DATA_DIR", "DM_DOWNLOAD_DIR", "DM_TOOLS_DIR" })
                if (Environment.GetEnvironmentVariable(setting) is { Length: > 0 } path)
                    start.Environment[setting] = Path.GetFullPath(path);
            using var process = Process.Start(start) ?? throw new InvalidOperationException(L10n.T("StartupFailed"));
        }

        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(10))
        {
            if (await bridge.IsReadyAsync(token))
                return;
            await Task.Delay(300, token);
        }
        throw new InvalidOperationException(occupied
            ? L10n.Format("StartupPortOccupied", BridgeClient.Port)
            : L10n.Format("StartupPortTimeout", BridgeClient.Port));
    }

    private static async Task<bool> IsOccupiedAsync(CancellationToken token)
    {
        using var socket = new TcpClient(AddressFamily.InterNetwork);
        try
        {
            await socket.ConnectAsync(IPAddress.Loopback, BridgeClient.Port, token);
            return true;
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused)
        {
            return false;
        }
    }
}
