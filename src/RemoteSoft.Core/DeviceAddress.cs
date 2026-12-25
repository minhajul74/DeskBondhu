using System.Diagnostics.CodeAnalysis;

namespace RemoteSoft.Core;

/// <summary>
/// A 9-digit device address. It identifies a PC; it is not a secret and grants no access.
/// </summary>
public sealed record DeviceAddress
{
    private const int Length = 9;

    public string Value { get; }

    private DeviceAddress(string value) => Value = value;

    /// <summary>Accepts nine ASCII digits, optionally grouped with spaces or hyphens.</summary>
    public static bool TryParse(string? input, [NotNullWhen(true)] out DeviceAddress? address)
    {
        address = null;
        if (input is null)
        {
            return false;
        }

        var digits = input.Replace(" ", "").Replace("-", "");
        if (digits.Length != Length || !digits.All(char.IsAsciiDigit))
        {
            return false;
        }

        address = new DeviceAddress(digits);
        return true;
    }

    /// <summary>Formats the address for display, for example "123 456 789".</summary>
    public override string ToString() => $"{Value[..3]} {Value[3..6]} {Value[6..]}";
}
