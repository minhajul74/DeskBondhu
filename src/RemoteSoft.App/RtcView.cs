using System.IO;
using System.Text.Json;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace RemoteSoft.App;

/// <summary>Runs web/session.js in WebView2, closed off from everything except that one page.</summary>
public sealed class RtcView : ContentControl, IDisposable
{
    private const string Host = "session.remotesoft.example";
    private const string Page = $"https://{Host}/session.html";

    // Shares the main screen without asking again after Accept.
    // Real local addresses are needed to connect PCs on the same network; only the approved PC gets them.
    private static string BrowserArguments =>
        $"--auto-select-desktop-capture-source=\"{ScreenArea.MainScreenCaptureName()}\" --disable-features=WebRtcHideLocalIpsWithMdns";

    private readonly WebView2 _web = new();

    // A new folder for every session, so nothing is kept and sessions cannot disturb each other.
    private readonly string _dataFolder = AppFolder.NewSessionFolder();
    private bool _captureAllowed;
    private bool _disposed;

    /// <summary>Reports WebRTC connection states: connecting, connected, disconnected, failed or closed.</summary>
    public event Action<string>? StateChanged;

    /// <summary>The kinds of network route offered so far, for explaining a failed connection.</summary>
    public string Routes { get; private set; } = "";

    /// <summary>Reports the label of the captured screen, on the sharing side.</summary>
    public event Action<string>? ScreenChosen;

    /// <summary>Reports an unchecked input message from the other PC, on the sharing side.</summary>
    public event Action<string>? InputReceived;

    /// <summary>Reports "blocked" or "unblocked" from the sharing PC, on the viewing side.</summary>
    public event Action<string>? NoticeReceived;

    public RtcView() => Content = _web;

    /// <summary>Call once, after the control is part of an open window.</summary>
    public async Task StartAsync()
    {
        var environment = await CoreWebView2Environment.CreateAsync(null, _dataFolder,
            new CoreWebView2EnvironmentOptions(BrowserArguments, "en-US"));
        environment.BrowserProcessExited += (_, _) => DeleteFolder(_dataFolder);
        var options = environment.CreateCoreWebView2ControllerOptions();
        options.IsInPrivateModeEnabled = true;
        await _web.EnsureCoreWebView2Async(environment, options);

        var core = _web.CoreWebView2;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.SetVirtualHostNameToFolderMapping(
            Host, Path.Combine(AppContext.BaseDirectory, "web"), CoreWebView2HostResourceAccessKind.Deny);
        core.NavigationStarting += (_, e) => e.Cancel = e.Uri != Page;
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.ScreenCaptureStarting += (_, e) =>
        {
            e.Cancel = !_captureAllowed;
            _captureAllowed = false;
        };
        core.WebMessageReceived += (_, e) =>
        {
            using var message = JsonDocument.Parse(e.WebMessageAsJson);
            var value = message.RootElement.GetProperty("value").GetString() ?? "";
            switch (message.RootElement.GetProperty("type").GetString())
            {
                case "state":
                    StateChanged?.Invoke(value);
                    break;
                case "routes":
                    Routes = value;
                    break;
                case "screen":
                    ScreenChosen?.Invoke(value);
                    break;
                case "notice":
                    NoticeReceived?.Invoke(value);
                    break;
                case "input":
                    InputReceived?.Invoke(value);
                    break;
            }
        };

        var loaded = new TaskCompletionSource<bool>();
        core.NavigationCompleted += (_, e) => loaded.TrySetResult(e.IsSuccess);
        core.ProcessFailed += (_, _) => StateChanged?.Invoke("failed");
        core.Navigate(Page);
        if (!await loaded.Task)
        {
            throw new InvalidOperationException("The session page could not be loaded.");
        }
    }

    /// <summary>Sends key presses to the page.</summary>
    public void FocusPage() => _web.Focus();

    /// <summary>Adds relay servers. Call before creating an offer or sharing the screen.</summary>
    public Task UseServersAsync(string iceServers) => CallAsync($"useServers({iceServers})");

    public Task<string> CreateOfferAsync() => CallAsync("createOffer()");

    /// <summary>Passes a key that the page cannot see to the other PC.</summary>
    public void SendKey(string code, bool down) =>
        _web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(new { code, down }));

    /// <summary>Puts text on the other PC's clipboard. Keys sent afterwards arrive after it.</summary>
    public void SendText(string text) =>
        _web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(new { text }));

    public Task TellAsync(string notice) => CallAsync($"tell({JsonSerializer.Serialize(notice)})");

    public Task AcceptAnswerAsync(string answer) => CallAsync($"acceptAnswer({JsonSerializer.Serialize(answer)})");

    /// <summary>Starts capturing the screen. Call only after the approval for this offer was used.</summary>
    public Task<string> ShareScreenAsync(string offer)
    {
        _captureAllowed = true;
        return CallAsync($"shareScreen({JsonSerializer.Serialize(offer)})");
    }

    /// <summary>Ends the capture and tells the other PC. Never takes longer than half a second.</summary>
    public async Task StopAsync()
    {
        StateChanged = null;
        InputReceived = null;
        _captureAllowed = false;
        if (_web.CoreWebView2 is null)
        {
            return;
        }

        try
        {
            await CallAsync("stop()").WaitAsync(TimeSpan.FromMilliseconds(500));
        }
        catch (Exception ex) when (ex is TimeoutException or InvalidOperationException
            or System.Runtime.InteropServices.COMException)
        {
            // Closing the browser process, which follows, ends the capture in any case.
        }
    }

    /// <summary>Closes the browser process, which also ends any capture.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StateChanged = null;
        InputReceived = null;
        _web.Dispose();
    }

    /// <summary>Removes folders left behind by a crash. Folders still in use stay.</summary>
    public static void DeleteOldFolders()
    {
        foreach (var folder in AppFolder.SessionFolders())
        {
            DeleteFolder(folder);
        }
    }

    private static void DeleteFolder(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Still in use. It is removed at the next start.
        }
    }

    private async Task<string> CallAsync(string expression)
    {
        // Unlike ExecuteScriptAsync, this waits for promises and reports errors.
        var reply = await _web.CoreWebView2.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
            JsonSerializer.Serialize(new { expression, awaitPromise = true, returnByValue = true, userGesture = true }));
        using var json = JsonDocument.Parse(reply);
        if (json.RootElement.TryGetProperty("exceptionDetails", out _))
        {
            throw new InvalidOperationException("The session could not be started.");
        }

        return json.RootElement.GetProperty("result").TryGetProperty("value", out var value)
            ? value.GetString() ?? "" : "";
    }
}
