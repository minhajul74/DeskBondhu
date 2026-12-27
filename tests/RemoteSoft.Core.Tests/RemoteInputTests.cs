using RemoteSoft.Core.Sessions;

namespace RemoteSoft.Core.Tests;

public class RemoteInputTests
{
    [Fact]
    public void Parse_reads_every_kind_of_action()
    {
        Assert.Equal(new RemoteInput.Move(0.5, 1), RemoteInput.Parse("""{"t":"move","x":0.5,"y":1}"""));
        Assert.Equal(new RemoteInput.Button(MouseButton.Right, true, 0, 0.25),
            RemoteInput.Parse("""{"t":"button","b":2,"d":true,"x":0,"y":0.25}"""));
        Assert.Equal(new RemoteInput.Wheel(0, -120), RemoteInput.Parse("""{"t":"wheel","x":0,"y":-120}"""));
        Assert.Equal(new RemoteInput.Key(new ScanCode(0x1E, false), true),
            RemoteInput.Parse("""{"t":"key","c":"KeyA","d":true}"""));
    }

    [Fact]
    public void Parse_reads_text_up_to_the_limit()
    {
        static string Message(string text) => $$"""{"t":"text","v":{{System.Text.Json.JsonSerializer.Serialize(text)}}}""";
        Assert.Equal(new RemoteInput.Text("আমি \"a\"\r\n"), RemoteInput.Parse(Message("আমি \"a\"\r\n")));

        var longest = new string('\u0001', RemoteInput.MaxTextLength);
        Assert.Equal(new RemoteInput.Text(longest), RemoteInput.Parse(Message(longest)));
        Assert.Null(RemoteInput.Parse(Message(longest + "a")));
        Assert.Null(RemoteInput.Parse(Message("")));
        Assert.Null(RemoteInput.Parse("""{"t":"text","v":5}"""));
    }

    [Theory]
    [InlineData("")]
    [InlineData("bye")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"t":"run","c":"cmd"}""")]
    [InlineData("""{"t":"move","x":1.01,"y":0}""")]
    [InlineData("""{"t":"move","x":-0.1,"y":0}""")]
    [InlineData("""{"t":"move","x":"0","y":0}""")]
    [InlineData("""{"t":"button","b":3,"d":true,"x":0,"y":0}""")]
    [InlineData("""{"t":"key","c":"Unknown","d":true}""")]
    [InlineData("""{"t":"key","c":null,"d":true}""")]
    [InlineData("""{"t":"wheel","x":0,"y":1.5}""")]
    public void Parse_refuses_anything_else(string message) => Assert.Null(RemoteInput.Parse(message));

    [Fact]
    public void Parse_limits_size_and_scrolling()
    {
        Assert.Null(RemoteInput.Parse("""{"t":"move","x":0,"y":0,"z":"PAD"}""".Replace("PAD", new string('a', 200))));
        Assert.Equal(new RemoteInput.Wheel(0, 1200), RemoteInput.Parse("""{"t":"wheel","x":0,"y":999999}"""));
    }

    [Theory]
    [InlineData("Escape", 0x01, false)]
    [InlineData("Tab", 0x0F, false)]
    [InlineData("Enter", 0x1C, false)]
    [InlineData("ControlLeft", 0x1D, false)]
    [InlineData("Backslash", 0x2B, false)]
    [InlineData("ShiftRight", 0x36, false)]
    [InlineData("Space", 0x39, false)]
    [InlineData("F10", 0x44, false)]
    [InlineData("NumpadDecimal", 0x53, false)]
    [InlineData("F12", 0x58, false)]
    [InlineData("Delete", 0x53, true)]
    [InlineData("ArrowUp", 0x48, true)]
    [InlineData("PrintScreen", 0x37, true)]
    [InlineData("MetaLeft", 0x5B, true)]
    public void Scan_codes_match_the_standard_keyboard(string name, int value, bool extended)
    {
        var code = new ScanCode((ushort)value, extended);
        Assert.Equal(code, ScanCode.FromBrowserCode(name));
        Assert.Equal(name, code.ToBrowserCode());
    }

    [Fact]
    public void Unusual_scan_codes_have_no_wrong_name()
    {
        Assert.Equal("ShiftRight", new ScanCode(0x36, true).ToBrowserCode());
        Assert.Null(new ScanCode(0x21D, false).ToBrowserCode());
        Assert.Null(new ScanCode(0, false).ToBrowserCode());
    }
}
