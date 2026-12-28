using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using RemoteSoft.Core;
using RemoteSoft.Core.Sessions;

namespace RemoteSoft.App;

public sealed record SessionContext(
    SessionClient Client,
    Func<CancellationToken, Task<string?>> GetAccessToken,
    Guid RequestId,
    Guid OwnDeviceId,
    SessionKey OwnKey,
    string OtherKey,
    string OtherName);

// Shows the remote screen on one PC and the red sharing tab on the other.
public partial class SessionWindow : Window
{
    private static readonly TimeSpan SetupTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan LostTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan CountInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan WarningTime = TimeSpan.FromMinutes(5);

    private readonly SessionContext _context;
    private readonly ControlApproval? _approval;
    private readonly CancellationTokenSource _closed = new();
    private readonly TaskCompletionSource _connected = new();
    private readonly DispatcherTimer _promptTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer _countdown = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly CopiedText _copied = new();
    private readonly Stopwatch _sinceCount = new();
    private InputPlayer? _input;
    private KeyboardCapture? _keyboard;
    private TimeSpan _allowed = SessionClient.DailyLimit;
    private bool _relayLimitReached;
    private int _stateVersion;
    private bool _ending;
    private bool _readyToClose;

    public string Result { get; private set; } = "The session ended.";

    // approval is set on the sharing PC and null on the viewing PC.
    public SessionWindow(SessionContext context, ControlApproval? approval)
    {
        InitializeComponent();
        TitleBar.KeepResponsive(this);
        _context = context;
        _approval = approval;
        if (approval is not null)
        {
            ShowAsSharingTab();
        }
        else
        {
            WindowState = WindowState.Maximized;
        }

        HeaderText.Text = $"Connecting to {context.OtherName}…";
        _countdown.Tick += (_, _) => ShowTimeLeft();
        Rtc.StateChanged += OnStateChanged;
        Rtc.ScreenChosen += label => _input = ScreenArea.FromCaptureLabel(label) is { } screen ? new InputPlayer(screen) : null;
        Rtc.InputReceived += OnInput;
        Rtc.NoticeReceived += OnNotice;
        Loaded += Window_Loaded;
        Closing += (_, e) =>
        {
            // Alt+F4, the close button and signing out must also end the session properly.
            if (!_readyToClose)
            {
                e.Cancel = true;
                End("You ended the session.");
            }
        };
        Closed += (_, _) =>
        {
            Rtc.Dispose();
            _context.OwnKey.Dispose();
        };
    }

    private void ShowAsSharingTab()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        Height = 26;
        SizeToContent = SizeToContent.Width;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Top = SystemParameters.WorkArea.Top;

        // The page stops capturing when it has no size.
        Rtc.Width = Rtc.Height = 1;
        var red = (Brush)FindResource("DangerBrush");
        Background = Header.Background = red;
        HeaderText.TextWrapping = TextWrapping.NoWrap;
        HeaderText.FontSize = StopButton.FontSize = 12;
        HeaderText.Margin = new Thickness(10, 0, 0, 0);
        StopButton.Content = "Stop sharing";
        StopButton.Background = StopButton.BorderBrush = red;
        StopButton.Foreground = Brushes.White;
        StopButton.FontWeight = FontWeights.SemiBold;
        StopButton.Margin = new Thickness(0);
        StopButton.Padding = new Thickness(8, 2, 10, 2);

        var moved = false;
        SizeChanged += (_, _) =>
        {
            if (!moved)
            {
                Left = SystemParameters.WorkArea.Left + (SystemParameters.WorkArea.Width - ActualWidth) / 2;
            }
        };
        Header.Cursor = Cursors.SizeAll;
        Header.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                moved = true;
                DragMove();
            }
        };
    }

    // The tab shows only a dot and the Stop button. Its tooltip says who is connected.
    private void ShowSharingState()
    {
        var state = _input is null ? "Can see your screen" : "Can see and control your screen";
        HeaderText.Text = "●";
        Header.ToolTip = $"{state}: {_context.OtherName}";
        AutomationProperties.SetName(HeaderText, (string)Header.ToolTip);
    }

    // The picture freezes while a UAC prompt is open, so the viewer is told why.
    private void WatchForPrompts()
    {
        if (_promptTimer.IsEnabled)
        {
            return;
        }

        var open = false;
        _promptTimer.Tick += async (_, _) =>
        {
            if (Administrator.IsPromptOpen() != open)
            {
                open = !open;
                try
                {
                    await Rtc.TellAsync(open ? "blocked" : "unblocked");
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
                {
                    // The session is ending.
                }
            }
        };
        _promptTimer.Start();
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => End("You ended the session.");

    private void OnInput(string message)
    {
        if (_approval is not null && !_ending && _connected.Task.IsCompleted && RemoteInput.Parse(message) is { } input)
        {
            _input?.Play(input);
        }
    }

    // Copied text leaves this PC only when the person pastes it into the session.
    private void SendKey(string code, bool down)
    {
        if (_copied.TakeForPaste(code, down) is { } text)
        {
            if (text.Length > RemoteInput.MaxTextLength)
            {
                // Sending the key without the text would paste something else.
                HeaderText.Text = $"The copied text is too long to paste. The limit is {RemoteInput.MaxTextLength:N0} characters.";
                return;
            }

            HeaderText.Text = ControllingText;
            Rtc.SendText(text);
        }

        Rtc.SendKey(code, down);
    }

    private void OnNotice(string notice)
    {
        // The other PC must not be able to change the text on the sharing tab.
        if (_approval is null && !_ending)
        {
            HeaderText.Text = notice == "blocked"
                ? $"Windows is asking for permission on {_context.OtherName}. The person there must answer. The picture waits."
                : ControllingText;
        }
    }

    private TimeSpan TimeLeft => _allowed - _sinceCount.Elapsed;

    private string ControllingText => $"Controlling {_context.OtherName}";

    private string LimitText => _approval is null
        ? SessionClient.DailyLimitMessage
        : $"{_context.OtherName} has used up today's 2 hours.";

    private void ShowTimeLeft()
    {
        var left = TimeSpan.FromSeconds(Math.Max(0, Math.Ceiling(TimeLeft.TotalSeconds)));
        TimeText.Text = "Time left today: " + left.ToString(@"h\:mm\:ss");
        TimeText.Background = TimeLeft < WarningTime ? (Brush)FindResource("DangerBrush") : null;
        TimeText.Visibility = Visibility.Visible;
    }

    // Runs on both PCs, so a changed app on one side cannot make the session longer.
    private async Task WatchDailyLimitAsync()
    {
        _sinceCount.Start();
        try
        {
            while (!_ending)
            {
                try
                {
                    _allowed = await _context.Client.CountTimeAsync(
                        await TokenAsync(_closed.Token), _context.RequestId, ended: false, _closed.Token);
                    _sinceCount.Restart();
                }
                catch (ServiceException ex) when (ex.Error == ServiceError.Unavailable)
                {
                    // Keep counting down from the last answer.
                }

                if (TimeLeft <= TimeSpan.Zero)
                {
                    End(LimitText);
                    return;
                }

                if (_approval is null)
                {
                    ShowTimeLeft();
                    _countdown.Start();
                }

                await Task.Delay(TimeLeft < CountInterval ? TimeLeft : CountInterval, _closed.Token);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ServiceException ex)
        {
            End(ex.Message);
        }
    }

    private async Task CountLastTimeAsync()
    {
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await _context.Client.CountTimeAsync(await TokenAsync(limit.Token), _context.RequestId, ended: true, limit.Token);
        }
        catch (Exception ex) when (ex is ServiceException or OperationCanceledException)
        {
            // The other PC reports the end as well.
        }
    }

    private async void End(string result)
    {
        if (_ending)
        {
            return;
        }

        _ending = true;
        Result = result;
        StopButton.IsEnabled = false;
        _closed.Cancel();
        _approval?.Revoke();
        _input?.Dispose();
        _keyboard?.Dispose();
        _promptTimer.Stop();
        _countdown.Stop();
        WriteLog();
        if (_connected.Task.IsCompleted)
        {
            _ = CountLastTimeAsync();
        }

        await Rtc.StopAsync();
        _readyToClose = true;

        // Close cannot be called from inside the Closing event.
        _ = Dispatcher.BeginInvoke(Close);
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            using var setup = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
            setup.CancelAfter(SetupTimeout);
            await Rtc.StartAsync();
            await (_approval is null ? ConnectAsync(setup.Token) : ShareAsync(_approval, setup.Token));
            await _connected.Task.WaitAsync(setup.Token);
        }
        catch (OperationCanceledException) when (_ending)
        {
        }
        catch (OperationCanceledException)
        {
            End(ConnectionProblem());
        }
        catch (ServiceException ex)
        {
            End(ex.Message);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            End("Microsoft Edge WebView2 Runtime is missing. Install it and try again.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException
            or System.Runtime.InteropServices.COMException)
        {
            End("The session could not be started.");
        }
    }

    private async Task ConnectAsync(CancellationToken ct)
    {
        await UseRelayAsync(ct);
        var offer = await Rtc.CreateOfferAsync();
        await _context.Client.SendOfferAsync(
            await TokenAsync(ct), _context.RequestId, offer, _context.OwnKey.SignOffer(_context.RequestId, offer), ct);

        while (true)
        {
            var details = await _context.Client.GetAsync(await TokenAsync(ct), _context.RequestId, ct);
            if (details is { Answer: { } answer, AnswerSignature: { } signature })
            {
                if (!SessionKey.VerifyAnswer(_context.OtherKey, _context.RequestId, offer, answer, signature))
                {
                    End("The reply did not come from the PC that accepted. The session was stopped.");
                    return;
                }

                await Rtc.AcceptAnswerAsync(answer);
                return;
            }

            await Task.Delay(TimeSpan.FromSeconds(1), ct);
        }
    }

    private async Task ShareAsync(ControlApproval approval, CancellationToken ct)
    {
        while (true)
        {
            var details = await _context.Client.GetAsync(await TokenAsync(ct), _context.RequestId, ct);
            if (details is not null)
            {
                // The screen must not be captured before this check.
                if (!approval.TryUse(_context.RequestId, details.Offer, details.OfferSignature))
                {
                    End("The connection did not match the request you accepted. Nothing was shared.");
                    return;
                }

                new SharingLine(this).Show();
                ShowSharingState();
                await UseRelayAsync(ct);
                var answer = await Rtc.ShareScreenAsync(details.Offer);
                await _context.Client.SendAnswerAsync(
                    await TokenAsync(ct), _context.RequestId, _context.OwnDeviceId, answer,
                    _context.OwnKey.SignAnswer(_context.RequestId, details.Offer, answer), ct);
                return;
            }

            await Task.Delay(TimeSpan.FromSeconds(1), ct);
        }
    }

    private async Task UseRelayAsync(CancellationToken ct)
    {
        var relay = await _context.Client.GetRelayAsync(await TokenAsync(ct), _context.RequestId, ct);
        _relayLimitReached = relay.LimitReached;
        if (relay.Servers is { } servers)
        {
            await Rtc.UseServersAsync(servers);
        }
    }

    private string ConnectionProblem() =>
        Rtc.Routes.Length == 0 || Rtc.Routes.EndsWith("other PC none", StringComparison.Ordinal)
            ? "The other PC did not answer in time. Send a new request."
        : Rtc.Routes.Contains("relay", StringComparison.Ordinal)
            ? $"The PCs could not connect, even through the relay. ({Rtc.Routes})"
        : _relayLimitReached
            ? "RemoteSoft's relay has reached its monthly limit, and these two networks need it. "
                + "Please tell the person who gave you RemoteSoft. It works again next month."
            : $"These two networks do not allow a direct connection, and no relay was available. ({Rtc.Routes})";

    private void WriteLog()
    {
        try
        {
            var log = AppFolder.File("session.log");
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            var role = _approval is null ? "viewer" : "sharing";
            var connected = _connected.Task.IsCompleted ? "connected" : "never connected";
            File.AppendAllText(log, $"{DateTime.Now:u} {role}, {connected}, {Rtc.Routes}\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The session does not need the log.
        }
    }

    private async Task<string> TokenAsync(CancellationToken ct) => await _context.GetAccessToken(ct)
        ?? throw new ServiceException(ServiceError.Rejected, "Your session has ended. Sign in again.");

    private async void OnStateChanged(string state)
    {
        var version = ++_stateVersion;
        switch (state)
        {
            case "connected":
                if (_connected.TrySetResult())
                {
                    _ = WatchDailyLimitAsync();
                }

                if (_approval is null)
                {
                    HeaderText.Text = ControllingText;
                    Rtc.FocusPage();
                    _keyboard ??= new KeyboardCapture(this, SendKey);
                }
                else
                {
                    ShowSharingState();
                    WatchForPrompts();
                }

                break;
            case "closed":
                // The other PC may have reached the limit a moment earlier.
                End(TimeLeft < TimeSpan.FromSeconds(3) ? LimitText : $"{_context.OtherName} ended the session.");
                break;
            case "failed":
                End(_connected.Task.IsCompleted ? "The connection was lost." : ConnectionProblem());
                break;
            case "disconnected":
                HeaderText.Text = "Connection interrupted. Trying to reconnect…";
                await Task.Delay(LostTimeout);
                if (version == _stateVersion)
                {
                    End("The connection was lost.");
                }

                break;
        }
    }
}
