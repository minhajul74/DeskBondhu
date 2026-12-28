using System.Runtime.InteropServices;
using DeskBondhu.Core.Sessions;

namespace DeskBondhu.App;

// Plays the other person's mouse and keyboard input. Dispose releases anything still held.
public sealed class InputPlayer(ScreenArea screen) : IDisposable
{
    // Tags our own input so that KeyboardCapture ignores it.
    public const nint Mark = 0x52534F46;

    private const uint MouseMove = 0x0001, MouseWheel = 0x0800, MouseHorizontalWheel = 0x1000;
    private const uint MouseVirtualDesk = 0x4000, MouseAbsolute = 0x8000;
    private const uint KeyExtended = 0x0001, KeyUp = 0x0002, KeyIsScanCode = 0x0008;
    private const uint MouseType = 0, KeyboardType = 1;
    private const int VirtualLeft = 76, VirtualTop = 77, VirtualWidth = 78, VirtualHeight = 79;

    private readonly HashSet<ScanCode> _keys = [];
    private readonly HashSet<MouseButton> _buttons = [];
    private bool _disposed;

    public void Play(RemoteInput input)
    {
        if (_disposed)
        {
            return;
        }

        switch (input)
        {
            case RemoteInput.Text text:
                CopiedText.TrySet(text.Value);
                break;
            case RemoteInput.Move move:
                Send(MouseAt(move.X, move.Y, 0));
                break;
            case RemoteInput.Button button:
                if (button.Down ? _buttons.Add(button.Which) : _buttons.Remove(button.Which))
                {
                    Send(MouseAt(button.X, button.Y, ButtonFlag(button.Which, button.Down)));
                }

                break;
            case RemoteInput.Wheel wheel:
                if (wheel.Vertical != 0)
                {
                    Send(Mouse(0, 0, wheel.Vertical, MouseWheel));
                }

                if (wheel.Horizontal != 0)
                {
                    Send(Mouse(0, 0, wheel.Horizontal, MouseHorizontalWheel));
                }

                break;
            case RemoteInput.Key key:
                if (key.Down)
                {
                    _keys.Add(key.Code);
                    Send(Keyboard(key.Code, true));
                }
                else if (_keys.Remove(key.Code))
                {
                    Send(Keyboard(key.Code, false));
                }

                break;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var key in _keys)
        {
            Send(Keyboard(key, false));
        }

        foreach (var button in _buttons)
        {
            Send(Mouse(0, 0, 0, ButtonFlag(button, false)));
        }
    }

    private Input MouseAt(double x, double y, uint flags)
    {
        // SendInput expects 0 to 65535 across all screens together.
        var left = GetSystemMetrics(VirtualLeft);
        var top = GetSystemMetrics(VirtualTop);
        var width = GetSystemMetrics(VirtualWidth);
        var height = GetSystemMetrics(VirtualHeight);
        var pixelX = screen.Left + Math.Min((int)(x * screen.Width), screen.Width - 1);
        var pixelY = screen.Top + Math.Min((int)(y * screen.Height), screen.Height - 1);
        return Mouse(
            (int)(((pixelX - left) * 65536L + 32768) / width),
            (int)(((pixelY - top) * 65536L + 32768) / height),
            0, flags | MouseMove | MouseAbsolute | MouseVirtualDesk);
    }

    private static uint ButtonFlag(MouseButton button, bool down) => button switch
    {
        MouseButton.Left => down ? 0x0002u : 0x0004u,
        MouseButton.Right => down ? 0x0008u : 0x0010u,
        _ => down ? 0x0020u : 0x0040u,
    };

    private static Input Mouse(int x, int y, int data, uint flags) => new()
    {
        Type = MouseType,
        Data = new InputData { Mouse = new MouseInput { X = x, Y = y, MouseData = data, Flags = flags, ExtraInfo = Mark } },
    };

    private static Input Keyboard(ScanCode code, bool down) => new()
    {
        Type = KeyboardType,
        Data = new InputData
        {
            Keyboard = new KeyboardInput
            {
                Scan = code.Value,
                Flags = KeyIsScanCode | (code.Extended ? KeyExtended : 0) | (down ? 0 : KeyUp),
                ExtraInfo = Mark,
            },
        },
    };

    private static void Send(Input input) => SendInput(1, [input], Marshal.SizeOf<Input>());

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputData Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputData
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X;
        public int Y;
        public int MouseData;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort Scan;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }
}
