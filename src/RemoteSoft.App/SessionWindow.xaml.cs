using System.Windows;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using RemoteSoft.Core;
using RemoteSoft.Core.Sessions;

namespace RemoteSoft.App;

/// <summary>What both sides of a session need. The window owns the key and disposes it.</summary>
public sealed record SessionContext(
    SessionClient Client,
    Func<CancellationToken, Task<string?>> GetAccessToken,
    Guid RequestId,
    Guid OwnDeviceId,
    SessionKey OwnKey,
    string OtherKey,
    string OtherName);

/// <summary>
/// One session. The PC being controlled shows it as an always-visible "sharing" bar; the other PC shows
/// the shared screen in it. Closing the window, by any route, ends the session.
/// </summary>
public partial class SessionWindow : Window
{
    private static readonly TimeSpan SetupTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan LostTimeout = TimeSpan.FromSeconds(10);

    private readonly SessionContext _context;
    private readonly ControlApproval? _approval;
    private readonly CancellationTokenSource _closed = new();
    private readonly TaskCompletionSource _connected = new();
    private InputPlayer? _input;
    private int _stateVersion;
    private bool _ending;
    private bool _readyToClose;

    /// <summary>Why the session ended, for the main window.</summary>
    public string Result { get; private set; } = "The session ended.";

    /// <param name="approval">Set on the PC that shares its screen, null on the PC that views it.</param>
    public SessionWindow(SessionContext context, ControlApproval? approval)
    {
        InitializeComponent();
        _context = context;
        _approval = approval;
        if (approval is not null)
        {
            Width = 520;
            Height = 130;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = SystemParameters.WorkArea.Left + (SystemParameters.WorkArea.Width - Width) / 2;
            Top = SystemParameters.WorkArea.Top;
            Header.Background = (Brush)FindResource("DangerBrush");
            StopButton.Content = "Stop Sharing";
        }

        HeaderText.Text = $"Connecting to {context.OtherName}…";
        Rtc.StateChanged += OnStateChanged;
        Rtc.ScreenChosen += label => _input = ScreenArea.FromCaptureLabel(label) is { } screen ? new InputPlayer(screen) : null;
        Rtc.InputReceived += OnInput;
        Loaded += Window_Loaded;
        Closing += (_, e) =>
        {
            // Alt+F4, the close button and sign-out all end the session the same way as the Stop button.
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

    private void Stop_Click(object sender, RoutedEventArgs e) => End("You ended the session.");

    private void OnInput(string message)
    {
        // Only a session that was accepted here, is connected and is not ending may control this PC.
        if (_approval is not null && !_ending && _connected.Task.IsCompleted && RemoteInput.Parse(message) is { } input)
        {
            _input?.Play(input);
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
        await Rtc.StopAsync();
        _readyToClose = true;

        // Not from inside the Closing event, where Close is not allowed.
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
            // Stopped while connecting.
        }
        catch (OperationCanceledException)
        {
            End("The PCs could not connect in time. A firewall may be blocking the connection.");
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
                // Nothing is captured before this check passes.
                if (!approval.TryUse(_context.RequestId, details.Offer, details.OfferSignature))
                {
                    End("The connection did not match the request you accepted. Nothing was shared.");
                    return;
                }

                HeaderText.Text = $"{_context.OtherName} can see your screen";
                var answer = await Rtc.ShareScreenAsync(details.Offer);
                await _context.Client.SendAnswerAsync(
                    await TokenAsync(ct), _context.RequestId, _context.OwnDeviceId, answer,
                    _context.OwnKey.SignAnswer(_context.RequestId, details.Offer, answer), ct);
                return;
            }

            await Task.Delay(TimeSpan.FromSeconds(1), ct);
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
                _connected.TrySetResult();
                if (_approval is null)
                {
                    HeaderText.Text = $"Controlling {_context.OtherName}";
                    Rtc.FocusPage();
                }
                else
                {
                    HeaderText.Text = _input is null
                        ? $"{_context.OtherName} can see your screen"
                        : $"{_context.OtherName} can see and control your screen";
                }

                break;
            case "closed":
                End($"{_context.OtherName} ended the session.");
                break;
            case "failed":
                End("The connection was lost.");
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
