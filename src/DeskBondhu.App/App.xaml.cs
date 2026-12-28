using System.IO;
using System.Windows;

namespace DeskBondhu.App;

public partial class App : Application
{
    private EventWaitHandle? _instance;
    private bool _failed;

    public App()
    {
        DispatcherUnhandledException += (_, e) =>
        {
            e.Handled = true;
            Fail(e.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Fail(e.ExceptionObject as Exception);
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Two copies would share one address, so a second start only shows the first window.
        if (!TryBecomeOnlyInstance(e.Args.Contains(Administrator.RestartArgument)))
        {
            Shutdown();
            return;
        }

        if (IsOldVersionOpen())
        {
            MessageBox.Show("Close RemoteSoft first. DeskBondhu is its new name.", "DeskBondhu");
            Shutdown();
            return;
        }

        AppFolder.MoveOldFiles();
        ThreadPool.RegisterWaitForSingleObject(
            _instance!, (_, _) => Dispatcher.BeginInvoke(ShowMainWindow), null, Timeout.Infinite, executeOnlyOnce: false);
        MainWindow = new MainWindow();
        MainWindow.Closed += (_, _) => Shutdown();
        MainWindow.Show();
    }

    private bool TryBecomeOnlyInstance(bool restarting)
    {
        try
        {
            // After a restart as administrator, wait for the previous copy to close.
            for (var attempt = 0; ; attempt++)
            {
                _instance = new EventWaitHandle(false, EventResetMode.AutoReset, AppFolder.InstanceName, out var first);
                if (first)
                {
                    return true;
                }

                if (!restarting || attempt >= 50)
                {
                    _instance.Set();
                    return false;
                }

                _instance.Dispose();
                Thread.Sleep(200);
            }
        }
        catch (UnauthorizedAccessException)
        {
            MessageBox.Show("DeskBondhu is already open as administrator.", "DeskBondhu");
            return false;
        }
    }

    private static bool IsOldVersionOpen()
    {
        try
        {
            var open = EventWaitHandle.TryOpenExisting(AppFolder.OldInstanceName, out var old);
            old?.Dispose();
            return open;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    private void Fail(Exception? error)
    {
        if (_failed)
        {
            return;
        }

        _failed = true;
        var log = AppFolder.File("error.log");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            File.WriteAllText(log, $"{DateTime.Now:u} {Environment.OSVersion}\n{error}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        if (Dispatcher.CheckAccess())
        {
            // Stop sharing before the message box blocks the app.
            foreach (var session in Windows.OfType<SessionWindow>().ToList())
            {
                session.Close();
            }
        }

        MessageBox.Show(
            $"DeskBondhu has to close because of an unexpected error.\n\n{error?.GetType().Name}: {error?.Message}\n\nDetails: {log}",
            "DeskBondhu", MessageBoxButton.OK, MessageBoxImage.Error);
        Environment.Exit(1);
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
