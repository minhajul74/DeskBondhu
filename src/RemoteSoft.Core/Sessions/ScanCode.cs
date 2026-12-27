namespace RemoteSoft.Core.Sessions;

/// <summary>
/// A physical key, as Windows numbers it. Sending the physical key lets the controlled PC apply its own
/// keyboard layout.
/// </summary>
public readonly record struct ScanCode(ushort Value, bool Extended)
{
    // Browser names (KeyboardEvent.code) in the order of consecutive scan codes.
    private static readonly (ushort First, string[] Names)[] Rows =
    [
        (0x01, ["Escape", "Digit1", "Digit2", "Digit3", "Digit4", "Digit5", "Digit6", "Digit7", "Digit8", "Digit9",
            "Digit0", "Minus", "Equal", "Backspace", "Tab"]),
        (0x10, ["KeyQ", "KeyW", "KeyE", "KeyR", "KeyT", "KeyY", "KeyU", "KeyI", "KeyO", "KeyP", "BracketLeft",
            "BracketRight", "Enter", "ControlLeft"]),
        (0x1E, ["KeyA", "KeyS", "KeyD", "KeyF", "KeyG", "KeyH", "KeyJ", "KeyK", "KeyL", "Semicolon", "Quote",
            "Backquote", "ShiftLeft", "Backslash"]),
        (0x2C, ["KeyZ", "KeyX", "KeyC", "KeyV", "KeyB", "KeyN", "KeyM", "Comma", "Period", "Slash", "ShiftRight",
            "NumpadMultiply", "AltLeft", "Space", "CapsLock"]),
        (0x3B, ["F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10"]),
        (0x46, ["ScrollLock", "Numpad7", "Numpad8", "Numpad9", "NumpadSubtract", "Numpad4", "Numpad5", "Numpad6",
            "NumpadAdd", "Numpad1", "Numpad2", "Numpad3", "Numpad0", "NumpadDecimal"]),
        (0x56, ["IntlBackslash", "F11", "F12"]),
    ];

    private static readonly Dictionary<string, ScanCode> Codes = Rows
        .SelectMany(row => row.Names.Select((name, index) => (name, new ScanCode((ushort)(row.First + index), false))))
        .Concat(new (string, ScanCode)[]
        {
            ("NumpadEnter", new(0x1C, true)), ("ControlRight", new(0x1D, true)), ("NumpadDivide", new(0x35, true)),
            ("PrintScreen", new(0x37, true)), ("AltRight", new(0x38, true)), ("NumLock", new(0x45, true)), ("Home", new(0x47, true)),
            ("ArrowUp", new(0x48, true)), ("PageUp", new(0x49, true)), ("ArrowLeft", new(0x4B, true)),
            ("ArrowRight", new(0x4D, true)), ("End", new(0x4F, true)), ("ArrowDown", new(0x50, true)),
            ("PageDown", new(0x51, true)), ("Insert", new(0x52, true)), ("Delete", new(0x53, true)),
            ("MetaLeft", new(0x5B, true)), ("MetaRight", new(0x5C, true)), ("ContextMenu", new(0x5D, true)),
        })
        .ToDictionary(pair => pair.Item1, pair => pair.Item2);

    private static readonly Dictionary<ScanCode, string> Names = Codes.ToDictionary(pair => pair.Value, pair => pair.Key);

    /// <summary>The browser name of this key, or null when it is not a normal key.</summary>
    public string? ToBrowserCode() =>
        // Windows sometimes marks the right Shift key as extended although it is not.
        Names.GetValueOrDefault(this) ?? (Value == 0x36 ? "ShiftRight" : null);

    public static ScanCode? FromBrowserCode(string? code) =>
        code is not null && Codes.TryGetValue(code, out var found) ? found : null;
}
