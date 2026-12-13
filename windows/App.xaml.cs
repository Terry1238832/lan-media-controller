using System.Windows;
using LanMediaController.Services;

namespace LanMediaController;

public partial class App : System.Windows.Application
{
    private EventWaitHandle? _showRequested;
    private RegisteredWaitHandle? _listener;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool minimized = e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));

        // Opening the portable EXE again should restore the tray instance, not start
        // a second sync engine with the same device ID and competing media commands.
        _showRequested = new EventWaitHandle(false, EventResetMode.AutoReset,
            @"Local\LanMediaController.ShowWindow", out var first);
        if (!first)
        {
            if (!minimized) _showRequested.Set();
            Shutdown();
            return;
        }

        AutoStartManager.RefreshPathIfEnabled();
        var win = new MainWindow();
        MainWindow = win;
        win.Start(minimized);
        _listener = ThreadPool.RegisterWaitForSingleObject(_showRequested, (_, _) =>
        {
            if (!Dispatcher.HasShutdownStarted)
                Dispatcher.InvokeAsync(win.RestoreWindow);
        }, null, Timeout.Infinite, false);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _listener?.Unregister(null);
        _showRequested?.Dispose();
        base.OnExit(e);
    }
}
