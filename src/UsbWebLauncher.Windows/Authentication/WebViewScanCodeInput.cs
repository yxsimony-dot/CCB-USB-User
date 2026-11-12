using UsbWebLauncher.Windows.Authentication.NativePrompt;

namespace UsbWebLauncher.Windows.Authentication;

// Selected before an attempt; never used as a retry after virtual-key input.
internal static class WebViewScanCodeInput
{
    internal const uint ScanCodeFlag = 0x0008;
    internal const uint ExtendedKeyFlag = 0x0001;

    internal static uint Send(NativePromptInput[] source, Func<ushort, uint> map,
        Func<NativePromptInput[], uint> send)
    {
        var converted = Convert(source, map);
        if (converted is null) return 0;
        try { return send(converted); }
        finally { Array.Clear(converted); }
    }

    internal static NativePromptInput[]? Convert(
        NativePromptInput[] source, Func<ushort, uint> map)
    {
        var converted = new NativePromptInput[source.Length];
        var complete = false;
        try
        {
            for (var i = 0; i < source.Length; i++)
            {
                var key = source[i].Data.Keyboard;
                if (source[i].Type != NativePromptInput.KeyboardType ||
                    key.VirtualKey is 0 or > 254 ||
                    key.ScanCode != 0 ||
                    (key.Flags & ~NativePromptInput.KeyUpFlag) != 0)
                    return null;

                var scan = map(key.VirtualKey);
                var prefix = scan >> 8;
                // E1 sequences (for example Pause) need separate handling.
                if ((scan & 0xff) == 0 || (prefix != 0 && prefix != 0xe0))
                    return null;
                converted[i] = source[i];
                converted[i].Data.Keyboard.VirtualKey = 0;
                converted[i].Data.Keyboard.ScanCode = (ushort)(scan & 0xff);
                converted[i].Data.Keyboard.Flags = key.Flags | ScanCodeFlag |
                    (prefix == 0xe0 ? ExtendedKeyFlag : 0);
            }
            complete = true;
            return converted;
        }
        finally
        {
            if (!complete) Array.Clear(converted);
        }
    }
}
