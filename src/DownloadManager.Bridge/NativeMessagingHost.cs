using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DownloadManager.Bridge;

internal static class NativeMessagingHost
{
    private const int DefaultPort = 47831;
    private const int MaxMessageBytes = 65536;
    private const string HostVersion = "1.3.2";

    public static bool ShouldRun(string[] args)
    {
        foreach (var arg in args)
        {
            if (arg.Equals("--native-host", StringComparison.OrdinalIgnoreCase) ||
                arg.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    public static async Task<int> RunAsync(string[] args)
    {
        try
        {
            using var stdin = Console.OpenStandardInput();
            using var stdout = Console.OpenStandardOutput();

            var requestDoc = await ReadMessageAsync(stdin);
            var type = "get-config";
            var ensureBridge = false;

            if (requestDoc is not null)
            {
                var root = requestDoc.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    if (root.TryGetProperty("type", out var typeProp) && typeProp.ValueKind == JsonValueKind.String)
                        type = typeProp.GetString()?.Trim().ToLowerInvariant() ?? "get-config";
                    if (root.TryGetProperty("ensureBridge", out var ensureProp) &&
                        (ensureProp.ValueKind == JsonValueKind.True || ensureProp.ValueKind == JsonValueKind.False))
                    {
                        ensureBridge = ensureProp.GetBoolean();
                    }
                }
                requestDoc.Dispose();
            }

            if (type == "open-desktop")
            {
                var opened = TryOpenDesktopApp();
                await WriteMessageAsync(stdout, new { ok = opened });
                return 0;
            }

            var port = ResolvePort();
            var dataRoot = ResolveDataRoot();
            var token = EnsureToken(dataRoot);
            var bridgeRunning = await IsBridgeListeningAsync(port);

            if (ensureBridge && !bridgeRunning)
            {
                TryStartBridgeProcess(port, dataRoot);
                var deadline = Stopwatch.StartNew();
                while (deadline.Elapsed < TimeSpan.FromSeconds(5))
                {
                    await Task.Delay(150);
                    if (await IsBridgeListeningAsync(port))
                    {
                        bridgeRunning = true;
                        break;
                    }
                }
            }

            await WriteMessageAsync(stdout, new
            {
                ok = true,
                token,
                port,
                bridgeRunning,
                version = HostVersion
            });
            return 0;
        }
        catch (Exception ex)
        {
            try
            {
                using var stdout = Console.OpenStandardOutput();
                await WriteMessageAsync(stdout, new { ok = false, error = ex.Message });
            }
            catch
            {
                // Nothing can be written if stdout is closed.
            }
            return 1;
        }
    }

    private static int ResolvePort()
    {
        var portText = Environment.GetEnvironmentVariable("DM_PORT");
        if (int.TryParse(portText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
            parsed is >= 1024 and <= 65535)
        {
            return parsed;
        }
        return DefaultPort;
    }

    private static string ResolveDataRoot()
    {
        var envRoot = Environment.GetEnvironmentVariable("DM_DATA_DIR");
        var root = !string.IsNullOrWhiteSpace(envRoot)
            ? Path.GetFullPath(envRoot)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DownloadManager");
        Directory.CreateDirectory(root);
        return root;
    }

    private static string EnsureToken(string dataRoot)
    {
        var tokenPath = Path.Combine(dataRoot, "bridge.token");
        if (File.Exists(tokenPath))
        {
            var existing = File.ReadAllText(tokenPath).Trim();
            if (existing.Length == 64 && existing.All(Uri.IsHexDigit))
                return existing.ToUpperInvariant();
        }

        var generated = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var tempPath = Path.Combine(dataRoot, $"bridge.token.{Guid.NewGuid():N}.tmp");
        File.WriteAllText(tempPath, generated, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(tempPath, tokenPath, overwrite: true);
        return generated;
    }

    private static async Task<bool> IsBridgeListeningAsync(int port)
    {
        try
        {
            using var socket = new TcpClient(AddressFamily.InterNetwork);
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(350));
            await socket.ConnectAsync(IPAddress.Loopback, port, cts.Token);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void TryStartBridgeProcess(int port, string dataRoot)
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            return;

        var start = new ProcessStartInfo(exePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = AppContext.BaseDirectory
        };
        start.Environment["DM_PORT"] = port.ToString(CultureInfo.InvariantCulture);
        start.Environment["DM_DATA_DIR"] = dataRoot;
        foreach (var setting in new[] { "DM_DOWNLOAD_DIR", "DM_TOOLS_DIR" })
        {
            if (Environment.GetEnvironmentVariable(setting) is { Length: > 0 } value)
                start.Environment[setting] = Path.GetFullPath(value);
        }

        using var _ = Process.Start(start);
    }

    private static bool TryOpenDesktopApp()
    {
        var baseDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var candidates = new[]
        {
            Path.Combine(baseDir, "DownloadManager.Desktop.exe"),
            Path.GetFullPath(Path.Combine(baseDir, "..", "DownloadManager.Desktop.exe"))
        };
        foreach (var candidate in candidates)
        {
            if (!File.Exists(candidate)) continue;
            using var _ = Process.Start(new ProcessStartInfo(candidate)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(candidate) ?? baseDir
            });
            return true;
        }
        return false;
    }

    private static async Task<JsonDocument?> ReadMessageAsync(Stream stdin)
    {
        var header = new byte[4];
        var headerRead = await ReadExactAsync(stdin, header);
        if (headerRead == 0) return null;
        if (headerRead < 4) throw new InvalidDataException("Incomplete native messaging header.");

        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length <= 0 || length > MaxMessageBytes)
            throw new InvalidDataException("Invalid native messaging payload length.");

        var payload = new byte[length];
        var payloadRead = await ReadExactAsync(stdin, payload);
        if (payloadRead < length) throw new InvalidDataException("Incomplete native messaging payload.");

        return JsonDocument.Parse(payload);
    }

    private static async Task<int> ReadExactAsync(Stream stream, byte[] buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total, buffer.Length - total));
            if (read == 0) break;
            total += read;
        }
        return total;
    }

    private static async Task WriteMessageAsync<T>(Stream stdout, T payload)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload);
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
        await stdout.WriteAsync(header);
        await stdout.WriteAsync(bytes);
        await stdout.FlushAsync();
    }
}
