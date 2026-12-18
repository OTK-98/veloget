using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace DownloadManager.Desktop;

internal static class WindowStyleHelper
{
    public static void AttachRoundedCorners(Window window)
    {
        window.SourceInitialized += (_, _) =>
        {
            if (PresentationSource.FromVisual(window) is HwndSource source)
            {
                try
                {
                    var rounded = 2; // DWMWCP_ROUND on Windows 11
                    _ = DwmSetWindowAttribute(source.Handle, 33, ref rounded, sizeof(int));
                }
                catch (Exception) { }
            }
        };
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int pvAttribute, int cbAttribute);
}
