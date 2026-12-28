using System.IO;
using System.Text.Json;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace DeskBondhu.App;

// Runs web/session.js in a WebView2 that can open only that page.
public sealed class RtcView : ContentControl, IDisposable
{
    private const string Host = "session.deskbondhu.example";
    private const string Page = $"https://{Host}/session.html";

    // Picks the main screen without a second dialog, and uses real local addresses so that
    // PCs on the same network can connect directly.
    private static string BrowserArguments =>
        $"--auto-select-desktop-capture-source=\"{ScreenArea.MainScreenCaptureName()}\" --disable-features=WebRtcHideLocalIpsWithMdns";

    private readonly WebView2 _web = new();

    private readonly string _dataFolder = AppFolder.NewTemporaryFolder();
    private bool _captureAllowed;
    private bool _disposed;

    public event Action<string>? StateChanged;

    // The kinds of network route offered so far, used in error messages.
    public string Routes { get; private set; } = "";

    public event Action<string>? ScreenChosen;

    public event Action<string>? InputReceived;

    // "blocked" or "unblocked", sent by the sharing PC.
    public event Action<string>? NoticeReceived;

    public RtcView() => Content = _web;

    // Call once, after the window is open.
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

    public void FocusPage() => _web.Focus();

    // Adds relay servers. Call before creating an offer or sharing the screen.
    public Task UseServersAsync(string iceServers) => CallAsync($"useServers({iceServers})");

    public Task<string> CreateOfferAsync() => CallAsync("createOffer()");

    public void SendKey(string code, bool down) =>
        _web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(new { code, down }));

    // Puts text on the other PC's clipboard.
    public void SendText(string text) =>
        _web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(new { text }));

    public Task TellAsync(string notice) => CallAsync($"tell({JsonSerializer.Serialize(notice)})");

    public Task AcceptAnswerAsync(string answer) => CallAsync($"acceptAnswer({JsonSerializer.Serialize(answer)})");

    // Call only after ControlApproval has accepted this offer.
    public Task<string> ShareScreenAsync(string offer)
    {
        _captureAllowed = true;
        return CallAsync($"shareScreen({JsonSerializer.Serialize(offer)})");
    }

    // Ends the capture and tells the other PC, within half a second.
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
            // Dispose closes the browser process, which also ends the capture.
        }
    }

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

    public static void DeleteOldFolders()
    {
        foreach (var folder in AppFolder.TemporaryFolders())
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
            // Still in use. The next start removes it.
        }
    }

    private async Task<string> CallAsync(string expression)
    {
        // ExecuteScriptAsync does not wait for promises or report errors.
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
