using System.Text.Json;

namespace RemoteSoft.Core.Sessions;

public enum MouseButton { Left, Middle, Right }

/// <summary>One mouse or keyboard action from the other PC. Positions run from 0 to 1 across the shared screen.</summary>
public abstract record RemoteInput
{
    private const int MaxMessageLength = 200;

    public sealed record Move(double X, double Y) : RemoteInput;
    public sealed record Button(MouseButton Which, bool Down, double X, double Y) : RemoteInput;
    public sealed record Wheel(int Horizontal, int Vertical) : RemoteInput;
    public sealed record Key(ScanCode Code, bool Down) : RemoteInput;

    /// <summary>Reads a message from session.js. Anything unexpected is refused, never guessed.</summary>
    public static RemoteInput? Parse(string message)
    {
        if (message.Length > MaxMessageLength)
        {
            return null;
        }

        try
        {
            using var json = JsonDocument.Parse(message);
            var root = json.RootElement;
            switch (root.GetProperty("t").GetString())
            {
                case "move":
                    return new Move(Position(root, "x"), Position(root, "y"));
                case "button":
                    var which = root.GetProperty("b").GetInt32();
                    return which is >= 0 and <= 2
                        ? new Button((MouseButton)which, root.GetProperty("d").GetBoolean(), Position(root, "x"), Position(root, "y"))
                        : null;
                case "wheel":
                    return new Wheel(Step(root, "x"), Step(root, "y"));
                case "key":
                    return ScanCode.FromBrowserCode(root.GetProperty("c").GetString()) is { } code
                        ? new Key(code, root.GetProperty("d").GetBoolean())
                        : null;
                default:
                    return null;
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private static double Position(JsonElement json, string name)
    {
        var value = json.GetProperty(name).GetDouble();
        return value is >= 0 and <= 1 ? value : throw new FormatException("Position outside the screen.");
    }

    private static int Step(JsonElement json, string name) => Math.Clamp(json.GetProperty(name).GetInt32(), -1200, 1200);
}
