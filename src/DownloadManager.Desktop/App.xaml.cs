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
        var mainWindow = new MainWindow();
        MainWindow = mainWindow;
        mainWindow.Show();
    }
}
