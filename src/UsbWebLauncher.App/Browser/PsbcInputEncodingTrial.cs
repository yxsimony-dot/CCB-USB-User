namespace UsbWebLauncher.App.Browser;

internal static class PsbcInputEncodingTrial
{
    internal static bool UseScanCodes { get; } = IsEnabled(
        Environment.GetEnvironmentVariable("USBWEBLAUNCHER_PSBC_INPUT_ENCODING"));

    internal static bool UseEvents { get; } = IsEventEnabled(
        Environment.GetEnvironmentVariable("USBWEBLAUNCHER_PSBC_INPUT_ENCODING"));

    internal static bool IsEventEnabled(string? value) =>
        string.Equals(value, "key-event", StringComparison.Ordinal);

    internal static bool IsEnabled(string? value) =>
        string.Equals(value, "scan-code", StringComparison.Ordinal);
}
