using System.Windows;
using System.Windows.Threading;
using RemoteSoft.Core;

namespace RemoteSoft.App;

/// <summary>Asks the person at this PC for permission. Closing it any way other than Accept is not consent.</summary>
public partial class RequestDialog : Window
{
    // Ignores a click or key press that was meant for another window when this one appeared.
    private static readonly TimeSpan AcceptDelay = TimeSpan.FromSeconds(1);

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DateTime _shownAt = DateTime.UtcNow;
    private readonly DateTime _expiresAt;
    private bool _dismissed;

    public Guid RequestId { get; }

    /// <summary>True for Accept, false for Reject or closing the window, null when the request ended by itself.</summary>
    public bool? Answer { get; private set; }

    public RequestDialog(IncomingRequest request)
    {
        InitializeComponent();
        TitleBar.KeepResponsive(this);
        RequestId = request.Id;
        _expiresAt = _shownAt + request.TimeLeft;
        SenderEmail.Text = request.SenderEmail;
        SenderDevice.Text = $"Address {request.SenderAddress}, PC name \"{request.SenderDeviceName}\"";
        InstallsText.Visibility = Administrator.IsActive ? Visibility.Visible : Visibility.Collapsed;
        AcceptButton.IsEnabled = false;
        _timer.Tick += (_, _) => UpdateTime();
        _timer.Start();
        UpdateTime();
        Loaded += (_, _) => RejectButton.Focus();
        Closed += (_, _) =>
        {
            _timer.Stop();
            Answer ??= _dismissed ? null : false;
        };
    }

    /// <summary>Closes the dialog because the request was cancelled or expired.</summary>
    public void Dismiss()
    {
        _dismissed = true;
        Close();
    }

    private void UpdateTime()
    {
        var now = DateTime.UtcNow;
        if (now >= _expiresAt)
        {
            Dismiss();
            return;
        }

        AcceptButton.IsEnabled = now - _shownAt >= AcceptDelay;
        TimeLeftText.Text = $"This request ends in {Math.Ceiling((_expiresAt - now).TotalSeconds)} seconds.";
    }

    private void Accept_Click(object sender, RoutedEventArgs e)
    {
        Answer = true;
        Close();
    }

    private void Reject_Click(object sender, RoutedEventArgs e)
    {
        Answer = false;
        Close();
    }
}
