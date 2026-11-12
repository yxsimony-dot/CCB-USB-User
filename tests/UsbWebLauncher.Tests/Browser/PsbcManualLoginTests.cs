using Microsoft.Web.WebView2.Wpf;
using UsbWebLauncher.App.Browser;
using UsbWebLauncher.Core.Authentication;

namespace UsbWebLauncher.Tests.Browser;

[CollectionDefinition("PSBC manual login environment", DisableParallelization = true)]
public sealed class PsbcManualLoginEnvironmentCollection;

[Collection("PSBC manual login environment")]
public sealed class PsbcManualLoginTests
{
    [Theory]
    [InlineData(null, false, CertificateLoginPageState.WaitingForPage)]
    [InlineData("about:blank", false, CertificateLoginPageState.WaitingForPage)]
    [InlineData("https://corpebank.psbc.com/", false, CertificateLoginPageState.WaitingForPage)]
    [InlineData("https://corpebank.psbc.com/#/", false, CertificateLoginPageState.WaitingForPage)]
    [InlineData("https://corpebank.psbc.com/#/login", true, CertificateLoginPageState.WaitingForPage)]
    [InlineData("https://corpebank.psbc.com/#/login", false, CertificateLoginPageState.ManualLogin)]
    [InlineData("https://corpebank.psbc.com/#/login?tab=ukeyLogin", false, CertificateLoginPageState.ManualLogin)]
    [InlineData("https://corpebank.psbc.com/#/transfer", false, CertificateLoginPageState.Unsupported)]
    [InlineData("https://corpebank.psbc.com.evil.invalid/#/login", false, CertificateLoginPageState.Unsupported)]
    [InlineData("http://corpebank.psbc.com/#/login", false, CertificateLoginPageState.Unsupported)]
    public void RecognizedLoginPagesRequireManualInput(string? url, bool navigating, CertificateLoginPageState expected) =>
        Assert.Equal(expected, WpfPsbcCertificateLoginPage.GetPageState(url is null ? null : new Uri(url), navigating));

    [Theory]
    [InlineData(null)]
    [InlineData("virtual-key")]
    [InlineData("scan-code")]
    [InlineData("key-event")]
    public async Task LegacyTrialSettingsCannotEnableInputOrSubmission(string? encoding)
    {
        const string variable = "USBWEBLAUNCHER_PSBC_INPUT_ENCODING";
        var previous = Environment.GetEnvironmentVariable(variable);
        try
        {
            Environment.SetEnvironmentVariable(variable, encoding);
            await OnStaAsync(async () =>
            {
                using var control = new WebView2();
                var page = new WpfPsbcCertificateLoginPage(control);
                Assert.Equal(CertificateLoginPageState.WaitingForPage,
                    await page.InspectAsync(default));
                Assert.Equal(CertificateLoginPageState.ManualLogin,
                    WpfPsbcCertificateLoginPage.GetPageState(new Uri("https://corpebank.psbc.com/#/login"), false));
                // A disposed synthetic PIN and uninitialized WebView cannot be used for input.
                using var pin = ClientCertificatePin.CopyOf("public-test-only".AsSpan());
                pin.Dispose();
                for (var attempt = 0; attempt < 2; attempt++)
                    Assert.Equal(CertificateLoginResult.Unsupported,
                        await page.TryLoginAsync(pin, default));
                Assert.False(control.IsKeyboardFocusWithin);
                Assert.Null(control.CoreWebView2);
            });
        }
        finally { Environment.SetEnvironmentVariable(variable, previous); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RevokedCallsDoNotTouchThePage(bool revokeSession) => OnStaAsync(async () =>
    {
        using var cancellation = new CancellationTokenSource();
        using var control = new WebView2();
        var page = new WpfPsbcCertificateLoginPage(control,
            revokeSession ? cancellation.Token : default);
        cancellation.Cancel();
        var token = revokeSession ? default : cancellation.Token;
        using var pin = ClientCertificatePin.CopyOf("public-test-only".AsSpan());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => page.InspectAsync(token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => page.TryLoginAsync(pin, token));
        Assert.Null(control.CoreWebView2);
        Assert.False(control.IsKeyboardFocusWithin);
    });

    private static async Task OnStaAsync(Func<Task> action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(async () =>
        {
            try { await action(); completion.SetResult(); }
            catch (Exception exception) { completion.SetException(exception); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
