using System.IO;
using System.Windows;

namespace RemoteSoft.App;

public partial class App : Application
{
    private EventWaitHandle? _instance;
    private bool _failed;

    public App()
    {
        // Without these, an unexpected error would close the app with no explanation.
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

        // Two copies would share one address. A second start brings the first window to the front instead.
        if (!TryBecomeOnlyInstance(e.Args.Contains(Administrator.RestartArgument)))
        {
            Shutdown();
            return;
        }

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
            // After a restart as administrator the previous copy needs a moment to close.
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
            MessageBox.Show("RemoteSoft is already open as administrator.", "RemoteSoft");
            return false;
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
            // The message below still shows the error.
        }

        if (Dispatcher.CheckAccess())
        {
            // Sharing must not continue behind the message.
            foreach (var session in Windows.OfType<SessionWindow>().ToList())
            {
                session.Close();
            }
        }

        MessageBox.Show(
            $"RemoteSoft has to close because of an unexpected error.\n\n{error?.GetType().Name}: {error?.Message}\n\nDetails: {log}",
            "RemoteSoft", MessageBoxButton.OK, MessageBoxImage.Error);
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