using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using DeskBondhu.Core;
using DeskBondhu.Core.Auth;
using DeskBondhu.Core.Sessions;

namespace DeskBondhu.App;

public partial class MainWindow : Window
{
    private const int MinimumPasswordLength = 8;
    private static readonly Version AppVersion = Version.Parse(typeof(MainWindow).Assembly.GetName().Version!.ToString(3));
    private readonly UpdateClient _updates = new(new HttpClient { Timeout = TimeSpan.FromSeconds(15) });
    private readonly CancellationTokenSource _closed = new();
    private AppUpdate? _update;
    private SessionManager? _sessions;
    private DeviceClient? _devices;
    private RegisteredDevice? _device;
    private RequestClient? _requests;
    private SessionClient? _sessionDetails;
    private RealtimeClient? _realtime;
    private bool _creating;

    public MainWindow()
    {
        InitializeComponent();
        TitleBar.KeepResponsive(this);
        RtcView.DeleteOldFolders();
        VersionText.Text = $"Version {AppVersion}";
        if (Administrator.IsActive)
        {
            // The browser would also run as administrator.
            WebsiteButton.Visibility = Visibility.Collapsed;
            InstallsButton.Visibility = Visibility.Collapsed;
            InstallsText.Visibility = Visibility.Visible;
        }

        Loaded += Window_Loaded;
        Closed += (_, _) =>
        {
            _closed.Cancel();
            Requests.Stop();
        };
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        _ = LookForUpdateAsync();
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

    private async Task LookForUpdateAsync()
    {
        // As administrator the setup would run with rights it does not need.
        if (Administrator.IsActive)
        {
            return;
        }

        _update = await _updates.FindAsync(AppVersion, _closed.Token);
        if (_update is not null)
        {
            UpdateText.Text = $"New version available: {_update.Version}";
            UpdateBar.Visibility = Visibility.Visible;
        }
    }

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        if (_update is null || Requests.IsBusy)
        {
            UpdateText.Text = "Finish your session or request first, then press Update.";
            return;
        }

        UpdateButton.IsEnabled = false;
        UpdateText.Text = await InstallUpdateAsync(_update);
        UpdateButton.IsEnabled = true;
    }

    // Closes DeskBondhu when the setup has started. The setup opens the new version. Returns what to show.
    private async Task<string> InstallUpdateAsync(AppUpdate update)
    {
        try
        {
            var folder = AppFolder.NewTemporaryFolder();
            Directory.CreateDirectory(folder);
            var setup = Path.Combine(folder, UpdateClient.SetupName);
            var progress = new Progress<int>(percent => UpdateText.Text = $"Downloading the new version: {percent}%");
            if (!await _updates.DownloadAsync(update, setup, progress, _closed.Token))
            {
                return "The update could not be downloaded. Try again later.";
            }

            // Someone may have connected during the download.
            if (Requests.IsBusy)
            {
                return "Finish your session or request first, then press Update.";
            }

            Process.Start(new ProcessStartInfo(setup, "/SILENT /UPDATE=1"))?.Dispose();
            Close();
            return "Installing the new version…";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            return "The update could not be started.";
        }
    }

    private void Switch_Click(object sender, RoutedEventArgs e)
    {
        StatusText.Text = "";
        ShowForm(!_creating);
    }

    private void ShowForm(bool creating)
    {
        _creating = creating;
        CreateFields.Visibility = creating ? Visibility.Visible : Visibility.Collapsed;
        ForgotButton.Visibility = creating ? Visibility.Collapsed : Visibility.Visible;
        ForgotText.Visibility = Visibility.Collapsed;
        TitleText.Text = creating ? "Create Account" : "Sign In";
        SubtitleText.Text = creating ? "All you need is an email and a password." : "Connect to a friend's PC, with their permission.";
        SubmitButton.Content = TitleText.Text;
        SwitchText.Text = creating ? "Already have an account?" : "Don't have an account?";
        SwitchButton.Content = creating ? "Sign in" : "Create account";
        ConfirmInput.Clear();
    }

    private void Forgot_Click(object sender, RoutedEventArgs e)
    {
        StatusText.Text = "";
        ForgotText.Visibility = Visibility.Visible;
    }

    private async void Submit_Click(object sender, RoutedEventArgs e)
    {
        ForgotText.Visibility = Visibility.Collapsed;
        var email = EmailBox.Text.Trim();
        var password = PasswordInput.Password;
        if (email.Length == 0 || password.Length == 0)
        {
            StatusText.Text = "Enter your email and password.";
        }
        else if (_creating)
        {
            await CreateAccountAsync(email, password);
        }
        else
        {
            await RunAsync("Signing in…", async sessions =>
            {
                await sessions.SignInAsync(email, password);
                return await RegisterThisPcAsync(sessions);
            });
        }
    }

    private async Task CreateAccountAsync(string email, string password)
    {
        if (password.Length < MinimumPasswordLength)
        {
            StatusText.Text = $"Use a password with at least {MinimumPasswordLength} characters.";
            return;
        }

        if (password != ConfirmInput.Password)
        {
            StatusText.Text = "The two passwords are not the same.";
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

    private void Website_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://deskbondhu.com") { UseShellExecute = true })?.Dispose();
        }
        catch (Win32Exception)
        {
            StatusText.Text = "The browser could not be opened. The address is deskbondhu.com.";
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
            StatusText.Text = "DeskBondhu was not restarted. Installs are still not allowed.";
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
            StatusText.Text = "DeskBondhu could not update its files on this PC.";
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
            ShowForm(creating: false);
        }
    }
}
