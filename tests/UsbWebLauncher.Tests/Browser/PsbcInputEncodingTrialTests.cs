using UsbWebLauncher.App.Browser;

namespace UsbWebLauncher.Tests.Browser;

public sealed class PsbcInputEncodingTrialTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("scan-code", true)]
    [InlineData("Scan-Code", false)]
    [InlineData(" scan-code", false)]
    [InlineData("scan-code ", false)]
    [InlineData("true", false)]
    [InlineData("manual", false)]
    public void OnlyExactOptInSelectsScanCodes(string? value, bool expected) =>
        Assert.Equal(expected, PsbcInputEncodingTrial.IsEnabled(value));

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("key-event", true)]
    [InlineData("Key-Event", false)]
    [InlineData(" key-event", false)]
    [InlineData("key-event ", false)]
    [InlineData("scan-code", false)]
    public void OnlyExactOptInSelectsEvents(string? value, bool expected)
    {
        Assert.Equal(expected, PsbcInputEncodingTrial.IsEventEnabled(value));
        if (expected) Assert.False(PsbcInputEncodingTrial.IsEnabled(value));
    }
}
