using System.IO;
using System.Net.Http;
using System.Windows;
using RemoteSoft.Core;
using RemoteSoft.Core.Auth;
using RemoteSoft.Core.Sessions;

namespace RemoteSoft.App;

public partial class MainWindow : Window
{
    private const int MinimumPasswordLength = 8;
    private SessionManager? _sessions;
    private DeviceClient? _devices;
    private RegisteredDevice? _device;
    private RequestClient? _requests;
    private SessionClient? _sessionDetails;
    private RealtimeClient? _realtime;

    public MainWindow()
    {
        InitializeComponent();
        TitleBar.KeepResponsive(this);
        RtcView.DeleteOldFolders();
        if (Administrator.IsActive)
        {
            InstallsButton.Visibility = Visibility.Collapsed;
            InstallsText.Visibility = Visibility.Visible;
        }

        Loaded += Window_Loaded;
        Closed += (_, _) => Requests.Stop();
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var configPath = Path.Combine(AppContext.BaseDirectory, "appsettings.Local.json");
            var options = SupabaseOptions.Parse(File.ReadAllText(configPath));
            var http = new SupabaseHttp(new HttpClient { Timeout = TimeSpan.FromSeconds(15) }, options);
            _devices = new DeviceClient(http);
            _sessions = new SessionManager(
                new AuthClient(http), new EncryptedSessionStore(AppFolder.File("session.bin")));
            _requests = new RequestClient(http);
            _sessionDetails = new SessionClient(http);
            _realtime = new RealtimeClient(RealtimeClient.SocketUri(options), GetAccessTokenAsync);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            SignInPanel.IsEnabled = false;
            StatusText.Text = ex is ArgumentException
                ? ex.Message
                : "appsettings.Local.json is missing. Copy appsettings.example.json and fill in your project settings.";
            return;
        }

        await RunAsync("Checking your saved sign-in…", async sessions =>
        {
            await sessions.RestoreAsync();
            return await RegisterThisPcAsync(sessions);
        });
    }

    private async void SignIn_Click(object sender, RoutedEventArgs e)
    {
        if (!TryReadCredentials(out var email, out var password))
        {
            return;
        }

        await RunAsync("Signing in…", async sessions =>
        {
            await sessions.SignInAsync(email, password);
            return await RegisterThisPcAsync(sessions);
        });
    }

    private async void Register_Click(object sender, RoutedEventArgs e)
    {
        if (!TryReadCredentials(out var email, out var password))
        {
            return;
        }

        if (password.Length < MinimumPasswordLength)
        {
            StatusText.Text = $"Use a password with at least {MinimumPasswordLength} characters.";
            return;
        }

        await RunAsync("Creating your account…", async sessions =>
            await sessions.SignUpAsync(email, password)
                ? await RegisterThisPcAsync(sessions)
                : "Check your email for a confirmation link, then sign in. If you already have an account, just sign in.");
    }

    private async void SignOut_Click(object sender, RoutedEventArgs e) =>
        await RunAsync("Signing out…", async sessions =>
        {
            _device = null;
            Requests.Stop();
            await sessions.SignOutAsync();
            return "You are signed out.";
        });

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(AddressText.Text);
            StatusText.Text = "Address copied.";
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            StatusText.Text = "Another program is using the clipboard. Try again.";
        }
    }

    private void Installs_Click(object sender, RoutedEventArgs e)
    {
        if (Administrator.TryStart())
        {
            Close();
        }
        else
        {
            StatusText.Text = "RemoteSoft was not restarted. Installs are still not allowed.";
        }
    }

    private async void Retry_Click(object sender, RoutedEventArgs e) =>
        await RunAsync("Getting this PC's address…", RegisterThisPcAsync);

    private async Task<string?> GetAccessTokenAsync(CancellationToken ct) =>
        _sessions is null ? null : (await _sessions.GetValidSessionAsync(ct))?.AccessToken;

    private async Task<string> RegisterThisPcAsync(SessionManager sessions)
    {
        _device = null;
        Requests.Stop();
        if (_devices is null || await sessions.GetValidSessionAsync() is not { } session)
        {
            return "";
        }

        _device = await _devices.RegisterAsync(
            session.AccessToken, Environment.MachineName, InstallationId.LoadOrCreate(AppFolder.File("installation.id")));
        if (_requests is not null && _sessionDetails is not null)
        {
            Requests.Start(_requests, _sessionDetails, _realtime, _device.Id, GetAccessTokenAsync);
        }

        return "";
    }

    private bool TryReadCredentials(out string email, out string password)
    {
        email = EmailBox.Text.Trim();
        password = PasswordInput.Password;
        if (email.Length > 0 && password.Length > 0)
        {
            return true;
        }

        StatusText.Text = "Enter your email and password.";
        return false;
    }

    /// <summary>Runs one operation with the buttons disabled, then shows its message and the current state.</summary>
    private async Task RunAsync(string progress, Func<SessionManager, Task<string>> action)
    {
        if (_sessions is null)
        {
            return;
        }

        SignInPanel.IsEnabled = AccountPanel.IsEnabled = false;
        StatusText.Text = progress;
        try
        {
            StatusText.Text = await action(_sessions);
        }
        catch (ServiceException ex)
        {
            StatusText.Text = ex.Message;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = "RemoteSoft could not update its files on this PC.";
        }
        finally
        {
            SignInPanel.IsEnabled = AccountPanel.IsEnabled = true;
            ShowCurrentState();
        }
    }

    private void ShowCurrentState()
    {
        var session = _sessions?.Current;
        SignInPanel.Visibility = session is null ? Visibility.Visible : Visibility.Collapsed;
        AccountPanel.Visibility = session is null ? Visibility.Collapsed : Visibility.Visible;
        AccountEmail.Text = session?.Email ?? "";
        AddressText.Text = _device?.Address.ToString() ?? "Not available";
        RetryButton.Visibility = _device is null ? Visibility.Visible : Visibility.Collapsed;
        CopyButton.Visibility = _device is null ? Visibility.Collapsed : Visibility.Visible;
        RequestsCard.Visibility = _device is null ? Visibility.Collapsed : Visibility.Visible;
        if (session is not null)
        {
            PasswordInput.Clear();
        }
    }
}
