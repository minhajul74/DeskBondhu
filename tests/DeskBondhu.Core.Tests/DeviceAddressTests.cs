using DeskBondhu.Core;

namespace DeskBondhu.Core.Tests;

public class DeviceAddressTests
{
    [Theory]
    [InlineData("123456789")]
    [InlineData("123 456 789")]
    [InlineData(" 123-456-789 ")]
    public void TryParse_accepts_nine_digits(string input)
    {
        Assert.True(DeviceAddress.TryParse(input, out var address));
        Assert.Equal("123456789", address.Value);
        Assert.Equal("123 456 789", address.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("12345678")]
    [InlineData("1234567890")]
    [InlineData("12345678a")]
    [InlineData("১২৩৪৫৬৭৮৯")]
    public void TryParse_rejects_anything_else(string? input)
    {
        Assert.False(DeviceAddress.TryParse(input, out var address));
        Assert.Null(address);
    }
}
