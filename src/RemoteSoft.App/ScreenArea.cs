using System.Runtime.InteropServices;

namespace RemoteSoft.App;

/// <summary>The position of one screen, in pixels.</summary>
public readonly record struct ScreenArea(int Left, int Top, int Width, int Height)
{
    /// <summary>
    /// Finds the screen that is being captured. WebRTC labels it "screen:N:0", where N is the Windows
    /// display number. Returns null when unsure, and then the session stays view-only.
    /// </summary>
    public static ScreenArea? FromCaptureLabel(string label)
    {
        var screens = ConnectedScreens();
        if (screens.Count == 1)
        {
            return screens.Values.Single();
        }

        var parts = label.Split(':');
        return parts.Length >= 2 && parts[0] == "screen" && uint.TryParse(parts[1], out var number)
            && screens.TryGetValue(number, out var found) ? found : null;
    }

    /// <summary>The name Edge gives the main screen when it lists what can be captured.</summary>
    public static string MainScreenCaptureName()
    {
        // Windows always places the main screen at 0, 0. Edge numbers the screens in the same order as Windows.
        var screens = ConnectedScreens().OrderBy(screen => screen.Key).Select(screen => screen.Value).ToList();
        var main = screens.FindIndex(screen => screen is { Left: 0, Top: 0 });
        return screens.Count > 1 && main >= 0 ? $"Screen {main + 1}" : "Entire screen";
    }

    private static Dictionary<uint, ScreenArea> ConnectedScreens()
    {
        var screens = new Dictionary<uint, ScreenArea>();
        var device = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
        for (uint index = 0; EnumDisplayDevices(null, index, ref device, 0); index++)
        {
            var mode = new DeviceMode { Size = (ushort)Marshal.SizeOf<DeviceMode>() };
            if ((device.StateFlags & 1) != 0 && EnumDisplaySettings(device.DeviceName, -1, ref mode))
            {
                screens[index] = new ScreenArea(mode.X, mode.Y, (int)mode.Width, (int)mode.Height);
            }
        }

        return screens;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevices(string? name, uint index, ref DisplayDevice device, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplaySettings(string name, int mode, ref DeviceMode settings);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DeviceMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public ushort SpecVersion, DriverVersion, Size, DriverExtra;
        public uint Fields;
        public int X, Y;
        public uint Orientation, FixedOutput;
        public short Color, Duplex, YResolution, TrueType, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
        public ushort LogPixels;
        public uint BitsPerPixel, Width, Height, Flags, Frequency;
        public uint IcmMethod, IcmIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
    }
}
