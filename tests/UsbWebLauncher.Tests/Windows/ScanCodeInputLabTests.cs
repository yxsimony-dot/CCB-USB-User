using UsbWebLauncher.Windows.Authentication.NativePrompt;
using UsbWebLauncher.Windows.Authentication;

namespace UsbWebLauncher.Tests.Windows;

public sealed class ScanCodeInputLabTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConvertedBufferIsClearedOnSuccessAndFailure(bool fail)
    {
        NativePromptInput[]? sent = null;
        uint Send(NativePromptInput[] batch)
        {
            sent = batch;
            Assert.Equal((ushort)0x1e, batch[0].Data.Keyboard.ScanCode);
            if (fail) throw new InvalidOperationException();
            return (uint)batch.Length;
        }
        uint Run() => WebViewScanCodeInput.Send(
            [NativePromptInput.VirtualKey(0x41, false)], _ => 0x1e, Send);
        if (fail) Assert.Throws<InvalidOperationException>(() => Run());
        else Assert.Equal(1u, Run());
        Assert.NotNull(sent);
        Assert.All(sent!, key =>
        {
            Assert.Equal(0u, key.Type);
            Assert.Equal((ushort)0, key.Data.Keyboard.ScanCode);
            Assert.Equal(0u, key.Data.Keyboard.Flags);
        });
    }

    [Fact]
    public void MissingMappingDoesNotSendAnyPrefix()
    {
        var calls = 0;
        Assert.Equal(0u, WebViewScanCodeInput.Send(
            [NativePromptInput.VirtualKey(0x41, false), NativePromptInput.VirtualKey(0x42, false)],
            key => key == 0x41 ? 0x1eu : 0u,
            _ => { calls++; return 1; }));
        Assert.Equal(0, calls);
    }

    [Fact]
    public void ConvertsDownAndUpWithoutChangingSourceOrAddingEvents()
    {
        NativePromptInput[] source =
        [
            NativePromptInput.VirtualKey(0x41, false),
            NativePromptInput.VirtualKey(0x41, true)
        ];
        var converted = WebViewScanCodeInput.Convert(source, _ => 0x1e)!;
        Assert.Equal(source.Length, converted.Length);
        Assert.All(converted, input =>
        {
            Assert.Equal((ushort)0, input.Data.Keyboard.VirtualKey);
            Assert.Equal((ushort)0x1e, input.Data.Keyboard.ScanCode);
        });
        Assert.Equal(WebViewScanCodeInput.ScanCodeFlag, converted[0].Data.Keyboard.Flags);
        Assert.Equal(WebViewScanCodeInput.ScanCodeFlag | NativePromptInput.KeyUpFlag,
            converted[1].Data.Keyboard.Flags);
        Assert.All(source, input => Assert.Equal((ushort)0x41, input.Data.Keyboard.VirtualKey));
    }

    [Fact]
    public void CleanupKeyUpRetainsExtendedScanIdentity()
    {
        var converted = WebViewScanCodeInput.Convert(
            [NativePromptInput.VirtualKey(0x27, true)], _ => 0xe04d)!;
        var key = Assert.Single(converted).Data.Keyboard;
        Assert.Equal((ushort)0x4d, key.ScanCode);
        Assert.Equal(WebViewScanCodeInput.ScanCodeFlag | WebViewScanCodeInput.ExtendedKeyFlag |
            NativePromptInput.KeyUpFlag, key.Flags);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(0xe000u)]
    [InlineData(0xe11du)]
    [InlineData(0x1001eu)]
    public void UnsupportedMappingRejectsEntireBatch(uint scan)
    {
        var calls = 0;
        Assert.Null(WebViewScanCodeInput.Convert(
            [NativePromptInput.VirtualKey(0x41, false), NativePromptInput.VirtualKey(0x42, false)],
            _ => ++calls == 1 ? 0x1e : scan));
        Assert.Equal(2, calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(255)]
    public void InvalidVirtualKeyCannotBeMapped(int key)
    {
        Assert.Null(WebViewScanCodeInput.Convert([NativePromptInput.VirtualKey((ushort)key, false)],
            _ => throw new InvalidOperationException("Must not map invalid key.")));
    }

    [Fact]
    public void RejectsUnicodeAndAlreadyConvertedInput()
    {
        var input = NativePromptInput.VirtualKey(0x41, false);
        input.Data.Keyboard.Flags = NativePromptInput.UnicodeKeyFlag;
        Assert.Null(WebViewScanCodeInput.Convert([input], _ => 0x1e));
        input.Data.Keyboard.Flags = 0;
        input.Data.Keyboard.ScanCode = 0x1e;
        Assert.Null(WebViewScanCodeInput.Convert([input], _ => 0x1e));
    }
}
