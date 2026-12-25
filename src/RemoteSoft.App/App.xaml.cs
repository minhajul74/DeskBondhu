using System.Windows;

namespace RemoteSoft.App;

public partial class App : Application
{
    private EventWaitHandle? _instance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Two copies would share one address. A second start brings the first window to the front instead.
        _instance = new EventWaitHandle(false, EventResetMode.AutoReset, AppFolder.InstanceName, out var first);
        if (!first)
        {
            _instance.Set();
            Shutdown();
            return;
        }

        ThreadPool.RegisterWaitForSingleObject(
            _instance, (_, _) => Dispatcher.BeginInvoke(ShowMainWindow), null, Timeout.Infinite, executeOnlyOnce: false);
        MainWindow = new MainWindow();
        MainWindow.Closed += (_, _) => Shutdown();
        MainWindow.Show();
    }

    private void ShowMainWindow()
    {
        if (MainWindow is not { } window)
        {
            return;
        }

        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        window.Activate();
    }
}