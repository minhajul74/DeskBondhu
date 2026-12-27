using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace RemoteSoft.App;

/// <summary>A thin red line across the top of the shared screen. Clicks go through it.</summary>
public sealed class SharingLine : Window
{
    private const int ExtendedStyle = -20;
    private const int ClickThrough = 0x20, NoTaskSwitch = 0x80, NeverActive = 0x08000000;

    public SharingLine(Window owner)
    {
        Owner = owner;
        Title = "RemoteSoft is sharing this screen";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = (Brush)FindResource("DangerBrush");
        Topmost = true;
        ShowActivated = false;
        ShowInTaskbar = false;
        Left = Top = 0;
        Width = SystemParameters.PrimaryScreenWidth;
        Height = 3;
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            _ = SetWindowLong(handle, ExtendedStyle,
                GetWindowLong(handle, ExtendedStyle) | ClickThrough | NoTaskSwitch | NeverActive);
        };
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(nint window, int index, int value);
}