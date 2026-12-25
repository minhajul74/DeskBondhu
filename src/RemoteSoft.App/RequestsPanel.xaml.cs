using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using RemoteSoft.Core;
using RemoteSoft.Core.Sessions;

namespace RemoteSoft.App;

/// <summary>Sends requests from this PC and asks for permission when one arrives.</summary>
public partial class RequestsPanel : UserControl
{
    // Realtime normally reports changes at once. This timer covers a lost connection.
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(10) };
    private readonly HashSet<Guid> _handled = [];
    private readonly ControlApproval _approval = new();

    private RequestClient? _requests;
    private SessionClient? _sessionDetails;
    private Func<CancellationToken, Task<string?>>? _getAccessToken;
    private CancellationTokenSource? _running;
    private Guid _deviceId;
    private SentRequest? _sent;
    private SessionKey? _sentKey;
    private SessionWindow? _session;
    private DeviceAddress? _target;
    private RequestDialog? _dialog;
    private bool _refreshing;
    private bool _refreshAgain;

    public RequestsPanel()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => Refresh();
    }

    public void Start(
        RequestClient requests, SessionClient sessionDetails, RealtimeClient? realtime, Guid deviceId,
        Func<CancellationToken, Task<string?>> getAccessToken)
    {
        Stop();
        _requests = requests;
        _sessionDetails = sessionDetails;
        _deviceId = deviceId;
        _getAccessToken = getAccessToken;
        _running = new CancellationTokenSource();
        _timer.Start();
        if (realtime is not null)
        {
            var ct = _running.Token;
            _ = Task.Run(() => realtime.RunAsync(deviceId, () => Dispatcher.BeginInvoke(Refresh), ct));
        }

        Refresh();
    }

    public void Stop()
    {
        _timer.Stop();
        _running?.Cancel();
        _running = null;
        _dialog?.Dismiss();
        _session?.Close();
        _approval.Revoke();
        _handled.Clear();
        SetSent(null);
        TargetBox.Clear();
        RequestStatusText.Text = "";
    }

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        if (!DeviceAddress.TryParse(TargetBox.Text, out var target))
        {
            RequestStatusText.Text = "Enter the 9-digit address of the other PC.";
            return;
        }

        await RunAsync(async (token, ct) =>
        {
            RequestStatusText.Text = "Sending the request…";
            var key = new SessionKey();
            var sent = await _requests!.SendAsync(token, _deviceId, target, key.PublicKey, ct);
            _target = target;
            SetSent(sent, key);
            RequestStatusText.Text = sent is null
                ? "No PC has this address. Check it and try again."
                : $"Waiting for {target} to answer…";
        });
    }

    private async void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_sent is not { } sent)
        {
            return;
        }

        await RunAsync(async (token, ct) =>
        {
            await _requests!.CancelAsync(token, sent.Id, ct);
            SetSent(null);
            RequestStatusText.Text = "You cancelled the request.";
        });
        Refresh();
    }

    /// <summary>Reads the current requests. Calls that arrive while one is running cause one more pass.</summary>
    private async void Refresh()
    {
        if (_refreshing)
        {
            _refreshAgain = true;
            return;
        }

        _refreshing = true;
        try
        {
            do
            {
                _refreshAgain = false;
                await RefreshOnceAsync();
            }
            while (_refreshAgain);
        }
        finally
        {
            _refreshing = false;
        }
    }

    private async Task RefreshOnceAsync()
    {
        if (_running is not { } running || _requests is null)
        {
            return;
        }

        var ct = running.Token;
        try
        {
            if (await _getAccessToken!(ct) is not { } token)
            {
                return;
            }

            if (_sent is { } sent)
            {
                var (status, receiverKey) = await _requests.GetStateAsync(token, sent.Id, ct);
                if (!ct.IsCancellationRequested && _sent == sent && status != RequestStatus.Pending)
                {
                    var key = _sentKey;
                    _sentKey = null;
                    SetSent(null);
                    RequestStatusText.Text = status switch
                    {
                        RequestStatus.Accepted => $"{_target} accepted.",
                        RequestStatus.Rejected => $"{_target} rejected the request.",
                        RequestStatus.Expired => $"{_target} did not answer in time.",
                        _ => "The request was cancelled.",
                    };
                    if (status == RequestStatus.Accepted && key is not null && receiverKey is not null && _session is null)
                    {
                        OpenSession(new SessionContext(_sessionDetails!, _getAccessToken!, sent.Id, _deviceId, key,
                            receiverKey, _target!.ToString()), null);
                    }
                    else
                    {
                        key?.Dispose();
                    }
                }
            }

            var incoming = await _requests.ListIncomingAsync(token, _deviceId, ct);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            if (_dialog is { } open && incoming.All(request => request.Id != open.RequestId))
            {
                open.Dismiss();
            }

            // One session at a time: a request that arrives during a session waits, and expires on its own.
            if (_dialog is null && _session is null && incoming.FirstOrDefault(request => !_handled.Contains(request.Id)) is { } next)
            {
                Ask(next);
            }
        }
        catch (Exception ex) when (ex is ServiceException or OperationCanceledException)
        {
            // The timer tries again.
        }
    }

    private void Ask(IncomingRequest request)
    {
        _handled.Add(request.Id);
        var dialog = new RequestDialog(request);
        _dialog = dialog;
        dialog.Closed += async (_, _) =>
        {
            _dialog = null;
            if (dialog.Answer is not { } accept)
            {
                Refresh();
                return;
            }

            await RunAsync(async (token, ct) =>
            {
                // A session may have started while the question was open.
                if (!accept || _session is not null)
                {
                    await _requests!.RespondAsync(token, request.Id, _deviceId, null, ct);
                    RequestStatusText.Text = $"You rejected {request.SenderEmail}.";
                    return;
                }

                var key = new SessionKey();
                _approval.Grant(request.Id, request.SenderKey);
                try
                {
                    await _requests!.RespondAsync(token, request.Id, _deviceId, key.PublicKey, ct);

                    // Never start sharing after a sign-out.
                    ct.ThrowIfCancellationRequested();
                }
                catch
                {
                    _approval.Revoke();
                    key.Dispose();
                    throw;
                }

                RequestStatusText.Text = $"You accepted {request.SenderEmail}.";
                OpenSession(new SessionContext(_sessionDetails!, _getAccessToken!, request.Id, _deviceId, key,
                    request.SenderKey, request.SenderEmail), _approval);
            });
            Refresh();
        };
        dialog.Show();
        dialog.Activate();
    }

    private async Task RunAsync(Func<string, CancellationToken, Task> action)
    {
        if (_running is not { } running)
        {
            return;
        }

        SendButton.IsEnabled = CancelButton.IsEnabled = false;
        try
        {
            if (await _getAccessToken!(running.Token) is { } token)
            {
                await action(token, running.Token);
            }
            else
            {
                RequestStatusText.Text = "Your session has ended. Sign out and sign in again.";
            }
        }
        catch (ServiceException ex)
        {
            RequestStatusText.Text = ex.Message;
        }
        catch (OperationCanceledException)
        {
            // Signed out meanwhile.
        }
        finally
        {
            CancelButton.IsEnabled = true;
            SendButton.IsEnabled = _session is null;
        }
    }

    private void OpenSession(SessionContext context, ControlApproval? approval)
    {
        var window = new SessionWindow(context, approval);
        _session = window;
        SendButton.IsEnabled = false;
        window.Closed += (_, _) =>
        {
            _session = null;
            SendButton.IsEnabled = true;
            RequestStatusText.Text = window.Result;
        };
        window.Show();
    }

    private void SetSent(SentRequest? sent, SessionKey? key = null)
    {
        _sentKey?.Dispose();
        _sentKey = sent is null ? null : key;
        if (sent is null)
        {
            key?.Dispose();
        }

        _sent = sent;
        TargetBox.IsEnabled = sent is null;
        SendButton.Visibility = sent is null ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.Visibility = sent is null ? Visibility.Collapsed : Visibility.Visible;
    }
}
