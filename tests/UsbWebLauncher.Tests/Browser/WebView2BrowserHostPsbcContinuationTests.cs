using UsbWebLauncher.App.Browser;

namespace UsbWebLauncher.Tests.Browser;

public sealed partial class WebView2BrowserHostTests
{
    private static readonly Uri PsbcTarget = new("https://corpebank.psbc.com/#/login");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PsbcContinuation_SameOriginUserNavigationKeepsOriginalAttempt(bool overlapping)
    {
        var control = new RecordingWebViewControl();
        var reporter = new RecordingAuthenticationReporter();
        var handler = new RecordingCertificateHandler(true) { ResultAttempt = new(1, 1, 1) };
        await using var host = new WebView2BrowserHost(control);
        await host.ConfigureClientCertificateAuthenticationAsync(handler, reporter, TimeSpan.FromSeconds(30));
        var navigation = host.NavigateAsync(PsbcTarget);
        await control.NavigationInvoked.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await control.RaiseClientCertificateRequestAsync(CreateMatchingWebRequest());
        control.CompleteNavigation(1, false, "Unknown (HTTP 412)", 412, PsbcTarget);
        if (overlapping)
            await control.RaiseExternalNavigationStarting(4, PsbcTarget, false).AuthenticationBindingTask;

        var target = new Uri("https://corpebank.psbc.com/?entry=login");
        var start = control.RaiseExternalNavigationStarting(7, target, true);
        await start.AuthenticationBindingTask.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(start.AllowsPsbcContinuationReplacement);
        control.CompleteNavigation(4, false, "ConnectionAborted", 200, PsbcTarget);
        Assert.False(navigation.IsCompleted);
        Assert.Null(reporter.SuccessAttempt);
        Assert.Null(reporter.FailureAttempt);
        control.CompleteNavigation(7, true, httpStatusCode: 200, target: target);
        await navigation.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(handler.ResultAttempt, reporter.SuccessAttempt);
        Assert.Null(reporter.FailureAttempt);
        Assert.Equal(1, handler.CallCount);
        Assert.Equal(1, control.NavigateCount);
        Assert.Single(reporter.NavigationLifecycleEvents);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PsbcContinuation_OverlappingNavigationIgnoresSupersededCompletion(bool staleSuccess)
    {
        var control = new RecordingWebViewControl();
        var reporter = new RecordingAuthenticationReporter();
        var handler = new RecordingCertificateHandler(true) { ResultAttempt = new(1, 1, 1) };
        await using var host = new WebView2BrowserHost(control);
        await host.ConfigureClientCertificateAuthenticationAsync(handler, reporter, TimeSpan.FromSeconds(30));
        var navigation = host.NavigateAsync(PsbcTarget);
        await control.NavigationInvoked.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await control.RaiseClientCertificateRequestAsync(CreateMatchingWebRequest());
        control.CompleteNavigation(1, false, "Unknown (HTTP 412)", 412, PsbcTarget);
        await control.RaiseExternalNavigationStarting(4, PsbcTarget, false).AuthenticationBindingTask;
        await control.RaiseExternalNavigationStarting(7, PsbcTarget, false).AuthenticationBindingTask;

        control.CompleteNavigation(4, staleSuccess, "ConnectionAborted", 200, PsbcTarget);
        Assert.False(navigation.IsCompleted);
        Assert.Null(reporter.FailureAttempt);
        Assert.Null(reporter.SuccessAttempt);
        control.CompleteNavigation(7, true, httpStatusCode: 200, target: PsbcTarget);
        await navigation.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(handler.ResultAttempt, reporter.SuccessAttempt);
        Assert.Null(reporter.FailureAttempt);
        Assert.Equal(1, handler.CallCount);
        Assert.Equal(1, control.NavigateCount);
        Assert.Single(reporter.NavigationLifecycleEvents);
    }

    [Fact]
    public async Task Psbc412ThenAutomatic200_CompletesOriginalAttemptWithoutAnotherSelection()
    {
        var control = new RecordingWebViewControl();
        var reporter = new RecordingAuthenticationReporter();
        var handler = new RecordingCertificateHandler(true) { ResultAttempt = new(1, 1, 1) };
        await using var host = new WebView2BrowserHost(control);
        await host.ConfigureClientCertificateAuthenticationAsync(handler, reporter, TimeSpan.FromSeconds(30));
        var navigation = host.NavigateAsync(PsbcTarget);
        await control.NavigationInvoked.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await control.RaiseClientCertificateRequestAsync(CreateMatchingWebRequest());

        control.CompleteNavigation(1, false, "Unknown (HTTP 412)", 412, PsbcTarget);

        Assert.False(navigation.IsCompleted);
        Assert.Null(reporter.FailureAttempt);
        Assert.Null(reporter.SuccessAttempt);
        var continuation = control.RaiseExternalNavigationStarting(4, PsbcTarget, false);
        await continuation.AuthenticationBindingTask.WaitAsync(TimeSpan.FromSeconds(2));
        // Duplicate callbacks from the first document cannot finish the new one.
        control.CompleteNavigation(1, true, httpStatusCode: 200, target: PsbcTarget);
        Assert.False(navigation.IsCompleted);
        control.CompleteNavigation(4, true, httpStatusCode: 200, target: PsbcTarget);
        await navigation.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(handler.ResultAttempt, reporter.SuccessAttempt);
        Assert.Null(reporter.FailureAttempt);
        Assert.Equal(1, handler.CallCount);
        Assert.Equal(1, control.NavigateCount);
        Assert.Single(reporter.NavigationLifecycleEvents);
    }

    [Theory]
    [InlineData("https://corpebank.psbc.com/", 403, null)]
    [InlineData("https://corpebank.psbc.com/", 500, null)]
    [InlineData("https://b2b.ccb.com/", 412, null)]
    [InlineData("http://corpebank.psbc.com/", 412, null)]
    [InlineData("https://corpebank.psbc.com:444/", 412, null)]
    [InlineData("https://corpebank.psbc.com/", 412, "ERR_CONNECTION_CLOSED")]
    public async Task NonQualifyingFailure_DoesNotWaitForContinuation(
        string target, int status, string? networkError)
    {
        var uri = new Uri(target);
        var control = new RecordingWebViewControl();
        var reporter = new RecordingAuthenticationReporter();
        var handler = new RecordingCertificateHandler(true) { ResultAttempt = new(1, 1, 1) };
        await using var host = new WebView2BrowserHost(control);
        await host.ConfigureClientCertificateAuthenticationAsync(handler, reporter, TimeSpan.FromSeconds(30));
        var navigation = host.NavigateAsync(uri);
        await control.NavigationInvoked.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await control.RaiseClientCertificateRequestAsync(CreateMatchingWebRequest());
        control.CompleteNavigation(1, false, $"Unknown (HTTP {status})", status, uri, networkError);

        await Assert.ThrowsAsync<BrowserNavigationException>(
            () => navigation.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.NotNull(reporter.FailureAttempt);
        Assert.Null(reporter.SuccessAttempt);
    }

    [Fact]
    public async Task Psbc412WithoutSelectedCertificate_DoesNotWaitOrAuthorize()
    {
        var control = new RecordingWebViewControl();
        var reporter = new RecordingAuthenticationReporter();
        await using var host = new WebView2BrowserHost(control);
        await host.ConfigureClientCertificateAuthenticationAsync(
            new RecordingCertificateHandler(), reporter, TimeSpan.FromSeconds(30));
        var navigation = host.NavigateAsync(PsbcTarget);
        await control.NavigationInvoked.Task.WaitAsync(TimeSpan.FromSeconds(2));
        control.CompleteNavigation(1, false, "Unknown (HTTP 412)", 412, PsbcTarget);

        await Assert.ThrowsAsync<BrowserNavigationException>(() => navigation.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.False(reporter.PreCertificateNavigationSucceeded);
        Assert.Null(reporter.SuccessAttempt);
    }

    [Theory]
    [InlineData("https://example.com/", false, false)]
    [InlineData("https://corpebank.psbc.com.evil.example/", false, false)]
    [InlineData("http://corpebank.psbc.com/", false, false)]
    [InlineData("https://corpebank.psbc.com:444/", false, false)]
    [InlineData("https://user@corpebank.psbc.com/", false, false)]
    [InlineData("https://example.com/", true, false)]
    [InlineData("https://corpebank.psbc.com.evil.example/", true, false)]
    [InlineData("http://corpebank.psbc.com/", true, false)]
    [InlineData("https://corpebank.psbc.com:444/", true, false)]
    [InlineData("https://user@corpebank.psbc.com/", true, false)]
    [InlineData("https://example.com/", false, true)]
    [InlineData("https://corpebank.psbc.com.evil.example/", false, true)]
    [InlineData("http://corpebank.psbc.com/", false, true)]
    [InlineData("https://corpebank.psbc.com:444/", false, true)]
    [InlineData("https://user@corpebank.psbc.com/", false, true)]
    [InlineData("https://example.com/", true, true)]
    [InlineData("https://corpebank.psbc.com.evil.example/", true, true)]
    [InlineData("http://corpebank.psbc.com/", true, true)]
    [InlineData("https://corpebank.psbc.com:444/", true, true)]
    [InlineData("https://user@corpebank.psbc.com/", true, true)]
    public async Task PsbcContinuation_RejectsForeignOriginRegardlessOfGesture(
        string target, bool userInitiated, bool overlapping)
    {
        var control = new RecordingWebViewControl();
        var reporter = new RecordingAuthenticationReporter();
        var handler = new RecordingCertificateHandler(true) { ResultAttempt = new(1, 1, 1) };
        await using var host = new WebView2BrowserHost(control);
        await host.ConfigureClientCertificateAuthenticationAsync(handler, reporter, TimeSpan.FromSeconds(30));
        var navigation = host.NavigateAsync(PsbcTarget);
        await control.NavigationInvoked.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await control.RaiseClientCertificateRequestAsync(CreateMatchingWebRequest());
        control.CompleteNavigation(1, false, "Unknown (HTTP 412)", 412, PsbcTarget);
        if (overlapping)
            await control.RaiseExternalNavigationStarting(3, PsbcTarget, false).AuthenticationBindingTask;
        var start = control.RaiseExternalNavigationStarting(4, new Uri(target), userInitiated);
        await Assert.ThrowsAsync<InvalidOperationException>(() => start.AuthenticationBindingTask);
        control.CompleteNavigation(4, true, httpStatusCode: 200, target: new Uri(target));

        await Assert.ThrowsAsync<BrowserNavigationException>(() => navigation.WaitAsync(TimeSpan.FromSeconds(2)));
        await control.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(host.IsAvailable);
        Assert.NotNull(reporter.FailureAttempt);
        Assert.Null(reporter.SuccessAttempt);
    }

    [Theory]
    [InlineData("https://example.com/", 200, true, false)]
    [InlineData("https://corpebank.psbc.com/", 412, false, false)]
    [InlineData("https://corpebank.psbc.com/", 500, false, false)]
    [InlineData("https://corpebank.psbc.com/", 200, false, false)]
    [InlineData("https://corpebank.psbc.com/", 0, true, false)]
    [InlineData("https://example.com/", 200, true, true)]
    [InlineData("https://corpebank.psbc.com/", 412, false, true)]
    [InlineData("https://corpebank.psbc.com/", 500, false, true)]
    [InlineData("https://corpebank.psbc.com/", 200, false, true)]
    [InlineData("https://corpebank.psbc.com/", 0, true, true)]
    public async Task PsbcContinuation_RequiresSuccessfulSameOriginFinalResponse(
        string finalTarget, int status, bool success, bool userInitiated)
    {
        var control = new RecordingWebViewControl();
        var reporter = new RecordingAuthenticationReporter();
        await using var host = new WebView2BrowserHost(control);
        await host.ConfigureClientCertificateAuthenticationAsync(
            new RecordingCertificateHandler(true) { ResultAttempt = new(1, 1, 1) },
            reporter, TimeSpan.FromSeconds(30));
        var navigation = host.NavigateAsync(PsbcTarget);
        await control.NavigationInvoked.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await control.RaiseClientCertificateRequestAsync(CreateMatchingWebRequest());
        control.CompleteNavigation(1, false, "Unknown (HTTP 412)", 412, PsbcTarget);
        await control.RaiseExternalNavigationStarting(3, PsbcTarget, false).AuthenticationBindingTask;
        await control.RaiseExternalNavigationStarting(4, PsbcTarget, userInitiated).AuthenticationBindingTask;
        control.CompleteNavigation(3, false, "ConnectionAborted", 200, PsbcTarget);
        control.CompleteNavigation(4, success,
            status == 200 ? "ConnectionAborted" : $"Unknown (HTTP {status})", status, new Uri(finalTarget));

        var error = await Assert.ThrowsAsync<BrowserNavigationException>(
            () => navigation.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Contains("HTTP 412", error.Message);
        Assert.NotNull(reporter.FailureAttempt);
        Assert.Null(reporter.SuccessAttempt);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task PsbcContinuation_RejectsRepeatedCertificateWithoutCallingHandler(
        bool overlapping, bool userInitiated)
    {
        var control = new RecordingWebViewControl();
        var reporter = new RecordingAuthenticationReporter();
        var handler = new RecordingCertificateHandler(true) { ResultAttempt = new(1, 1, 1) };
        await using var host = new WebView2BrowserHost(control);
        await host.ConfigureClientCertificateAuthenticationAsync(handler, reporter, TimeSpan.FromSeconds(30));
        var navigation = host.NavigateAsync(PsbcTarget);
        await control.NavigationInvoked.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await control.RaiseClientCertificateRequestAsync(CreateMatchingWebRequest());
        control.CompleteNavigation(1, false, "Unknown (HTTP 412)", 412, PsbcTarget);
        await control.RaiseExternalNavigationStarting(4, PsbcTarget, userInitiated).AuthenticationBindingTask;
        if (overlapping)
            await control.RaiseExternalNavigationStarting(7, PsbcTarget, userInitiated).AuthenticationBindingTask;
        var repeat = await control.RaiseClientCertificateRequestAsync(CreateMatchingWebRequest());

        Assert.Null(repeat.SelectedCertificate);
        Assert.Equal(1, handler.CallCount);
        await Assert.ThrowsAsync<BrowserNavigationException>(() => navigation.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Null(reporter.SuccessAttempt);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public async Task PsbcContinuation_TimeoutDisposesBeforeAnyFurtherAttempt(
        int continuationCount, bool userInitiated)
    {
        var control = new RecordingWebViewControl();
        var reporter = new RecordingAuthenticationReporter();
        await using var host = new WebView2BrowserHost(control, new BrowserTimeoutScheduler(),
            TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(150));
        await host.ConfigureClientCertificateAuthenticationAsync(
            new RecordingCertificateHandler(true) { ResultAttempt = new(1, 1, 1) },
            reporter, TimeSpan.FromSeconds(30));
        var navigation = host.NavigateAsync(PsbcTarget);
        await control.NavigationInvoked.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await control.RaiseClientCertificateRequestAsync(CreateMatchingWebRequest());
        control.CompleteNavigation(1, false, "Unknown (HTTP 412)", 412, PsbcTarget);
        if (continuationCount > 0)
            await control.RaiseExternalNavigationStarting(4, PsbcTarget, userInitiated).AuthenticationBindingTask;
        if (continuationCount > 1)
            await control.RaiseExternalNavigationStarting(7, PsbcTarget, userInitiated).AuthenticationBindingTask;

        var error = await Assert.ThrowsAsync<BrowserNavigationException>(
            () => navigation.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Contains("HTTP 412", error.Message);
        Assert.False(host.IsAvailable);
        await control.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(2));
        control.CompleteNavigation(4, true, httpStatusCode: 200, target: PsbcTarget);
        control.CompleteNavigation(7, true, httpStatusCode: 200, target: PsbcTarget);
        Assert.Null(reporter.SuccessAttempt);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => host.NavigateAsync(PsbcTarget));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public async Task PsbcContinuation_CancellationCannotBecomeReadyFromLateCompletion(
        int continuationCount, bool userInitiated)
    {
        var control = new RecordingWebViewControl();
        var reporter = new RecordingAuthenticationReporter();
        using var cancellation = new CancellationTokenSource();
        await using var host = new WebView2BrowserHost(control);
        await host.ConfigureClientCertificateAuthenticationAsync(
            new RecordingCertificateHandler(true) { ResultAttempt = new(1, 1, 1) },
            reporter, TimeSpan.FromSeconds(30));
        var navigation = host.NavigateAsync(PsbcTarget, cancellation.Token);
        await control.NavigationInvoked.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await control.RaiseClientCertificateRequestAsync(CreateMatchingWebRequest());
        control.CompleteNavigation(1, false, "Unknown (HTTP 412)", 412, PsbcTarget);
        if (continuationCount > 0)
            await control.RaiseExternalNavigationStarting(4, PsbcTarget, userInitiated).AuthenticationBindingTask;
        if (continuationCount > 1)
            await control.RaiseExternalNavigationStarting(7, PsbcTarget, userInitiated).AuthenticationBindingTask;
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => navigation.WaitAsync(TimeSpan.FromSeconds(2)));
        await control.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(2));
        control.CompleteNavigation(4, true, httpStatusCode: 200, target: PsbcTarget);
        control.CompleteNavigation(7, true, httpStatusCode: 200, target: PsbcTarget);
        Assert.False(host.IsAvailable);
        Assert.Null(reporter.SuccessAttempt);
    }
}
