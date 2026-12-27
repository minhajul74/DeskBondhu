using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using RemoteSoft.Core.Sessions;

namespace RemoteSoft.App;

/// <summary>
/// Sends every key to the other PC while the viewing window is in front, including keys that Windows would
/// otherwise use on this PC, such as PrtSc, the Windows key and Alt+Tab. Any other window gets its keys as
/// usual, and nothing is stored. Windows does not let apps catch Ctrl+Alt+Del or Windows+L.
/// </summary>
public sealed class KeyboardCapture : IDisposable
{
    private const int KeyboardHook = 13, KeyDown = 0x0100, SystemKeyDown = 0x0104;

    private readonly Window _window;
    private readonly nint _windowHandle;
    private readonly Action<string, bool> _send;
    private readonly HashSet<string> _held = [];

    // Kept in a field: Windows calls it, so it must not be cleaned up.
    private readonly HookCallback _callback;
    private readonly nint _hook;

    public KeyboardCapture(Window window, Action<string, bool> send)
    {
        _window = window;
        _windowHandle = new WindowInteropHelper(window).Handle;
        _send = send;
        _callback = OnKey;
        _hook = SetWindowsHookEx(KeyboardHook, _callback, GetModuleHandle(null), 0);
        _window.Deactivated += ReleaseAll;
    }

    public void Dispose()
    {
        _window.Deactivated -= ReleaseAll;
        UnhookWindowsHookEx(_hook);
        _held.Clear();
    }

    private nint OnKey(int code, nint message, ref HookKey key)
    {
        if (code == 0 && key.ExtraInfo != InputPlayer.Mark && Handle(key, message is KeyDown or SystemKeyDown))
        {
            return 1;
        }

        return CallNextHookEx(0, code, message, ref key);
    }

    /// <summary>Returns true when the key was for the other PC and Windows must not use it here.</summary>
    private bool Handle(HookKey key, bool down)
    {
        if (new ScanCode((ushort)key.ScanCode, (key.Flags & 1) != 0).ToBrowserCode() is not { } name)
        {
            return false;
        }

        // A key that was already down before this window came to the front is released on this PC.
        if (down ? GetForegroundWindow() != _windowHandle : !_held.Remove(name))
        {
            return false;
        }

        if (down)
        {
            _held.Add(name);
        }

        // Windows waits for this method, so the sending happens afterwards. The order is kept.
        _window.Dispatcher.BeginInvoke(() => _send(name, down));
        return true;
    }

    private void ReleaseAll(object? sender, EventArgs e)
    {
        foreach (var name in _held)
        {
            _send(name, false);
        }

        _held.Clear();
    }

    private delegate nint HookCallback(int code, nint message, ref HookKey key);

    [StructLayout(LayoutKind.Sequential)]
    private struct HookKey
    {
        public uint VirtualKey;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SetWindowsHookEx(int kind, HookCallback callback, nint module, uint thread);

    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hook, int code, nint message, ref HookKey key);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(nint hook);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? name);
}