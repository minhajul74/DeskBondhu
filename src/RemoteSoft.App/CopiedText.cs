using System.Runtime.InteropServices;
using System.Windows;

namespace RemoteSoft.App;

/// <summary>
/// Finds the moment when text copied on this PC has to go to the other PC: when the person presses a paste
/// key in the session. Only text, only in that direction, and nothing is sent just because it was copied.
/// </summary>
public sealed class CopiedText
{
    private readonly HashSet<string> _held = [];
    private uint _handledVersion;

    /// <summary>Call for every key sent to the other PC. Returns text that must arrive before this key.</summary>
    public string? TakeForPaste(string code, bool down)
    {
        if (!down)
        {
            _held.Remove(code);
            return null;
        }

        _held.Add(code);
        var control = _held.Contains("ControlLeft") || _held.Contains("ControlRight");
        var shift = _held.Contains("ShiftLeft") || _held.Contains("ShiftRight");
        var version = GetClipboardSequenceNumber();
        if (control && code is "KeyC" or "KeyX" or "Insert")
        {
            // Something was copied on the other PC. That is newer than what was copied here.
            _handledVersion = version;
            return null;
        }

        if (!(control && code == "KeyV" || shift && code == "Insert") || version == _handledVersion)
        {
            return null;
        }

        _handledVersion = version;
        try
        {
            return Clipboard.ContainsText() && Clipboard.GetText() is { Length: > 0 } text ? text : null;
        }
        catch (ExternalException)
        {
            // Another program is using the clipboard. The next paste tries again.
            _handledVersion = 0;
            return null;
        }
    }

    public static void TrySet(string text)
    {
        try
        {
            Clipboard.SetText(text);
        }
        catch (ExternalException)
        {
            // Another program is using the clipboard.
        }
    }

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();
}