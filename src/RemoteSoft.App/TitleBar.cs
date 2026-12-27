using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace RemoteSoft.App;

/// <summary>
/// Keeps the app running while a title-bar button of its own window is pressed. Windows normally stops the
/// whole app there until the mouse button is released. During a session the release comes from the other PC
/// through this app, so it would never arrive.
/// </summary>
public static class TitleBar
{
    private const int ButtonDown = 0x00A1, ButtonUp = 0x00A2, ButtonDoubleClick = 0x00A3, SystemCommand = 0x0112;
    private const int MinimizeButton = 8, MaximizeButton = 9, CloseButton = 20;
    private const int Minimize = 0xF020, Maximize = 0xF030, Close = 0xF060, Restore = 0xF120;

    public static void KeepResponsive(Window window) => window.SourceInitialized += (_, _) =>
    {
        var pressed = 0;
        HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)!.AddHook(
            (nint handle, int message, nint wParam, nint lParam, ref bool handled) =>
            {
                var button = (int)wParam;
                if (message is ButtonDown or ButtonDoubleClick)
                {
                    pressed = button;
                    handled = button is MinimizeButton or MaximizeButton or CloseButton;
                }
                else if (message == ButtonUp && button == pressed)
                {
                    pressed = 0;
                    var command = button switch
                    {
                        MinimizeButton => Minimize,
                        MaximizeButton => window.WindowState == WindowState.Maximized ? Restore : Maximize,
                        CloseButton => Close,
                        _ => 0,
                    };
                    if (command != 0)
                    {
                        PostMessage(handle, SystemCommand, command, 0);
                        handled = true;
                    }
                }

                return 0;
            });
    };

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(nint window, int message, nint wParam, nint lParam);
}