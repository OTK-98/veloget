using System.Windows;

namespace DownloadManager.Desktop;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Any(a => a.Equals("--register-browser", StringComparison.OrdinalIgnoreCase)))
        {
            BrowserIntegration.RegisterBrowserExtensions();
            Shutdown(0);
            return;
        }

        if (e.Args.Any(a => a.Equals("--unregister-browser", StringComparison.OrdinalIgnoreCase)))
        {
            BrowserIntegration.UnregisterBrowserExtensions();
            Shutdown(0);
            return;
        }

        BrowserIntegration.EnsureNativeMessagingRegistered();
        var startMinimized = e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        var mainWindow = new MainWindow(startMinimized);
        MainWindow = mainWindow;
        if (startMinimized)
        {
            mainWindow.StartSilentlyInTray();
        }
        else
        {
            mainWindow.Show();
        }
    }
}
