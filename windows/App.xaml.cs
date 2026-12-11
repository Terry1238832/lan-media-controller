using System.Windows;
using LanMediaController.Services;

namespace LanMediaController;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        AutoStartManager.RefreshPathIfEnabled();

        bool startMinimized = e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        var win = new MainWindow(startMinimized);
        MainWindow = win;
        if (!startMinimized)
        {
            win.Show();
        }
    }
}
