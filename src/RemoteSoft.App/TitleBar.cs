using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace RemoteSoft.App;

// Windows blocks the UI thread while a title-bar button is held. In a session the release comes through
// that same thread, so the app would freeze.
public static class TitleBar
{
    private const int ButtonDown = 0x00A1, ButtonUp = 0x00A2, ButtonDoubleClick = 0x00A3, SystemCommand = 0x0112;
    private const int DarkMode = 20;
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

    // Older Windows 10 versions ignore this and keep a light title bar.
    public static void UseDarkColors(Window window) => window.SourceInitialized += (_, _) =>
    {
        var on = 1;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, DarkMode, ref on, sizeof(int));
    };

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(nint window, int message, nint wParam, nint lParam);
}