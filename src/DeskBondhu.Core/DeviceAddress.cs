using System.Diagnostics.CodeAnalysis;

namespace DeskBondhu.Core;

// Identifies a PC. It is not a secret and gives no access.
public sealed record DeviceAddress
{
    private const int Length = 9;

    public string Value { get; }

    private DeviceAddress(string value) => Value = value;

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

    public override string ToString() => $"{Value[..3]} {Value[3..6]} {Value[6..]}";
}
