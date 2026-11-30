using UsbWebLauncher.App.Browser;
using UsbWebLauncher.Core.Authentication;
using System.Text.Json;

namespace UsbWebLauncher.Tests.Browser;

public sealed class PsbcPageLoginSubmissionTests
{
    [Theory]
    [InlineData("https://corpebank.psbc.com/#/login", true)]
    [InlineData("https://corpebank.psbc.com/#/login?tab=ukeyLogin", true)]
    [InlineData("https://corpebank.psbc.com/#/login?tab=userLogin", false)]
    [InlineData("https://corpebank.psbc.com/#/index", false)]
    [InlineData("https://corpebank.psbc.com/path#/login", false)]
    [InlineData("https://corpebank.psbc.com/?x=y#/login", false)]
    [InlineData("http://corpebank.psbc.com/#/login", false)]
    [InlineData("https://corpebank.psbc.com:444/#/login", false)]
    [InlineData("https://user@corpebank.psbc.com/#/login", false)]
    [InlineData("https://corpebankq.psbc.com/#/login", false)]
    [InlineData("https://corpebankcdn.psbc.com/dist/index.html#/login", false)]
    public void AllowsOnlyProfessionalTopLevelLogin(string address, bool allowed) =>
        Assert.Equal(allowed, WpfPsbcCertificateLoginPage.IsAllowedPage(new Uri(address)));

    [Fact]
    public async Task SendsOnceThenWaitsForAcknowledgementBeforeSubmitting()
    {
        var input = new Input("empty", "pending", "filled");
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        Assert.Equal(CertificateLoginResult.Submitted,
            await Run(input, pin, acknowledgementTimeout: TimeSpan.FromSeconds(5)));
        Assert.Equal(1, input.Sends);
        Assert.Equal(1, input.Submits);
        Assert.Equal(1, input.Releases);
    }

    [Theory]
    [InlineData("failed", CertificateLoginResult.Failed)]
    [InlineData("filled", CertificateLoginResult.TargetChanged)]
    [InlineData("pending", CertificateLoginResult.TargetChanged)]
    public async Task DoesNotOverwriteOrSendWhenInitialStateIsNotEmpty(
        string initial, CertificateLoginResult expected)
    {
        var input = new Input(initial);
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        Assert.Equal(expected, await Run(input, pin));
        Assert.Equal(0, input.Sends);
        Assert.Equal(0, input.Submits);
        Assert.Equal(1, input.Releases);
    }

    [Fact]
    public async Task PartialSendIsNeverRetriedOrSubmitted()
    {
        var input = new Input("empty") { SendResult = false };
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        Assert.Equal(CertificateLoginResult.SendFailed, await Run(input, pin));
        Assert.Equal(1, input.Sends);
        Assert.Equal(0, input.Submits);
    }

    [Fact]
    public async Task LostFocusAfterSendStopsBeforeClick()
    {
        var input = new Input("empty", "failed");
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        Assert.Equal(CertificateLoginResult.Failed, await Run(input, pin));
        Assert.Equal(1, input.Sends);
        Assert.Equal(0, input.Submits);
    }

    [Fact]
    public async Task MissingAcknowledgementTimesOutWithoutRetry()
    {
        var input = new Input("empty");
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        Assert.Equal(CertificateLoginResult.AcceptanceTimeout, await Run(input, pin));
        Assert.Equal(1, input.Sends);
        Assert.Equal(0, input.Submits);
        Assert.Equal(1, input.Releases);
    }

    [Fact]
    public async Task CancellationAfterSendReleasesControlWithoutClick()
    {
        using var stop = new CancellationTokenSource();
        var input = new Input("empty", "filled") { OnSend = stop.Cancel };
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run(input, pin, stop.Token));
        Assert.Equal(1, input.Sends);
        Assert.Equal(0, input.Submits);
        Assert.Equal(1, input.Releases);
    }

    [Fact]
    public async Task AmbiguousClickIsNotRepeated()
    {
        var input = new Input("empty", "filled") { SubmitThrows = true };
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        Assert.Equal(CertificateLoginResult.SubmissionUnknown, await Run(input, pin));
        Assert.Equal(1, input.Submits);
        Assert.Equal(1, input.Releases);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(21)]
    public async Task InvalidLengthNeverStartsCapture(int length)
    {
        var input = new Input("empty", "filled");
        using var pin = ClientCertificatePin.CopyOf(new string('a', length).AsSpan());
        Assert.Equal(CertificateLoginResult.Unsupported, await Run(input, pin));
        Assert.Equal(0, input.Prepares);
        Assert.Equal(0, input.Sends);
        Assert.Equal(0, input.Submits);
    }

    [Fact]
    public async Task FailedPreparationReleasesWithoutSending()
    {
        var input = new Input("empty") { PrepareResult = false };
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        Assert.Equal(CertificateLoginResult.InputNotReady, await Run(input, pin));
        Assert.Equal(0, input.Sends);
        Assert.Equal(0, input.Submits);
        Assert.Equal(1, input.Releases);
    }

    [Fact]
    public async Task DiagnosticsSeparateSendingFromAcceptanceAndDoNotRepeatPolls()
    {
        var input = new Input("empty");
        var samples = new List<PsbcPageLoginDiagnostics.Sample>();
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        Assert.Equal(CertificateLoginResult.AcceptanceTimeout, await Run(input, pin, observe: samples.Add));
        Assert.Contains(samples, x => x.Stage == "Sending" && x.Outcome == "Sent");
        Assert.Single(samples, x => x.Stage == "Acceptance" && x.Outcome == "Empty");
        Assert.Contains(samples, x => x.Stage == "Acceptance" && x.Outcome == "TimedOut");
        Assert.DoesNotContain(samples, x => x.Stage == "Submission");
        Assert.Equal(0, input.Submits);
    }

    [Fact]
    public async Task CompleteAcceptancePrecedesSubmissionInDiagnostics()
    {
        var input = new Input("empty", "pending", "filled");
        var samples = new List<PsbcPageLoginDiagnostics.Sample>();
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        Assert.Equal(CertificateLoginResult.Submitted,
            await Run(input, pin, observe: samples.Add, acknowledgementTimeout: TimeSpan.FromSeconds(5)));
        Assert.Contains(samples, x => x.Stage == "Activation" && x.Outcome == "Empty");
        Assert.Contains(samples, x => x.Stage == "Acceptance" && x.Outcome == "Partial");
        var complete = samples.FindIndex(x => x.Stage == "Acceptance" && x.Outcome == "Complete");
        var submit = samples.FindIndex(x => x.Stage == "Submission" && x.Outcome == "Started");
        Assert.True(complete >= 0 && submit > complete);
        Assert.Equal("Submitted", samples.Last().Outcome);
    }

    [Fact]
    public async Task UntrustedStatusAndExceptionTextNeverEnterDiagnostics()
    {
        const string sensitive = "SYNTHETIC_ACCOUNT_CERTIFICATE_AND_PIN";
        var samples = new List<PsbcPageLoginDiagnostics.Sample>();
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        Assert.Equal(CertificateLoginResult.Failed,
            await Run(new Input("empty", sensitive), pin, observe: samples.Add));
        var failing = new Input("empty", "filled") { SubmitThrows = true };
        Assert.Equal(CertificateLoginResult.SubmissionUnknown, await Run(failing, pin, observe: samples.Add));
        var json = JsonSerializer.Serialize(samples);
        Assert.DoesNotContain(sensitive, json);
        Assert.DoesNotContain("Test123!", json);
        Assert.Contains(samples, x => x.Stage == "Acceptance" && x.Outcome == "Unknown");
        Assert.Contains(samples, x => x.Stage == "Submission" && x.Outcome == "Unknown");
        using var parsed = JsonDocument.Parse(json);
        foreach (var sample in parsed.RootElement.EnumerateArray())
            Assert.Equal(new[] { "Stage", "Outcome", "ElapsedMs" },
                sample.EnumerateObject().Select(x => x.Name));
        Assert.Equal("unknown", PsbcPageLoginDiagnostics.InspectionStatus(sensitive));
    }

    [Fact]
    public async Task DiagnosticsDistinguishPreparationFailureSendFailureAndCancellation()
    {
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        var samples = new List<PsbcPageLoginDiagnostics.Sample>();
        await Run(new Input("empty") { PrepareResult = false }, pin, observe: samples.Add);
        Assert.Contains(samples, x => x.Stage == "Preparation" && x.Outcome == "Failed");
        Assert.DoesNotContain(samples, x => x.Stage == "Sending");
        samples.Clear();
        await Run(new Input("empty") { SendResult = false }, pin, observe: samples.Add);
        Assert.Contains(samples, x => x.Stage == "Sending" && x.Outcome == "Failed");
        Assert.DoesNotContain(samples, x => x.Stage == "Acceptance");
        samples.Clear();
        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Run(new Input("empty") { OnSend = stop.Cancel }, pin, stop.Token, samples.Add));
        Assert.Contains(samples, x => x.Stage == "Acceptance" && x.Outcome == "Cancelled");
    }

    [Fact]
    public async Task BrokenDiagnosticSinkDoesNotChangeLoginBehavior()
    {
        var input = new Input("empty", "filled");
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        Assert.Equal(CertificateLoginResult.Submitted, await Run(input, pin,
            observe: _ => throw new InvalidOperationException()));
        Assert.Equal(1, input.Sends);
        Assert.Equal(1, input.Submits);
        Assert.Equal(1, input.Releases);
    }

    [Fact]
    public void InvalidDiagnosticEnumValuesAreNotSerialized()
    {
        var samples = new List<PsbcPageLoginDiagnostics.Sample>();
        var diagnostics = new PsbcPageLoginDiagnostics(samples.Add);
        diagnostics.Record((PsbcInputStage)999, PsbcInputOutcome.Started);
        diagnostics.Record(PsbcInputStage.Sending, (PsbcInputOutcome)999);
        Assert.Empty(samples);
    }

    [Theory]
    [InlineData("host-target-changed", "HostTargetChanged", CertificateLoginResult.TargetChanged)]
    [InlineData("host-focus-lost", "HostFocusLost", CertificateLoginResult.TargetChanged)]
    [InlineData("page-not-ready", "PageNotReady", CertificateLoginResult.InputNotReady)]
    [InlineData("page-unsupported", "PageUnsupported", CertificateLoginResult.Unsupported)]
    [InlineData("page-target-changed", "PageTargetChanged", CertificateLoginResult.TargetChanged)]
    [InlineData("attempt-submitted", "AttemptSubmitted", CertificateLoginResult.TargetChanged)]
    [InlineData("attempt-not-started", "AttemptNotStarted", CertificateLoginResult.Failed)]
    [InlineData("document-focus-lost", "DocumentFocusLost", CertificateLoginResult.TargetChanged)]
    [InlineData("control-focus-lost", "ControlFocusLost", CertificateLoginResult.TargetChanged)]
    [InlineData("capture-inactive", "CaptureInactive", CertificateLoginResult.InputNotReady)]
    [InlineData("capture-stopped", "CaptureStopped", CertificateLoginResult.InputNotReady)]
    [InlineData("invalid-request", "InvalidRequest", CertificateLoginResult.Failed)]
    [InlineData("invalid-feedback", "InvalidFeedback", CertificateLoginResult.Failed)]
    [InlineData("script-failed", "ScriptFailed", CertificateLoginResult.Failed)]
    public async Task CheckFailureReasonsRemainTerminalAndNeverResendOrClick(
        string status, string outcome, CertificateLoginResult expected)
    {
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        foreach (var afterSend in new[] { false, true })
        {
            var input = afterSend ? new Input("empty", status) : new Input(status);
            var samples = new List<PsbcPageLoginDiagnostics.Sample>();
            Assert.Equal(expected, await Run(input, pin, observe: samples.Add));
            Assert.Equal(1, input.Prepares);
            Assert.Equal(afterSend ? 1 : 0, input.Sends);
            Assert.Equal(0, input.Submits);
            Assert.Equal(1, input.Releases);
            Assert.Contains(samples, x => x.Stage == (afterSend ? "Acceptance" : "Activation") &&
                x.Outcome == outcome);
            var json = JsonSerializer.Serialize(samples);
            Assert.DoesNotContain("Test123!", json);
            using var parsed = JsonDocument.Parse(json);
            foreach (var sample in parsed.RootElement.EnumerateArray())
                Assert.Equal(new[] { "Stage", "Outcome", "ElapsedMs" },
                    sample.EnumerateObject().Select(x => x.Name));
        }
    }

    [Theory]
    [InlineData("empty", CertificateLoginResult.AcceptanceTimeout)]
    [InlineData("pending", CertificateLoginResult.AcceptanceTimeout)]
    [InlineData("invalid-feedback", CertificateLoginResult.Failed)]
    public async Task IncompleteOrInvalidAcceptanceNeverClicks(string feedback, CertificateLoginResult expected)
    {
        var input = new Input("empty", feedback);
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        Assert.Equal(expected, await Run(input, pin));
        Assert.Equal(1, input.Sends);
        Assert.Equal(0, input.Submits);
        Assert.Equal(1, input.Releases);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("failed")]
    [InlineData("submission-unknown")]
    [InlineData("SYNTHETIC_SECRET")]
    public async Task UnconfirmedSubmissionIsUnknownWithoutRetry(string? response)
    {
        var input = new Input("empty", "filled") { SubmitResponse = response };
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        Assert.Equal(CertificateLoginResult.SubmissionUnknown, await Run(input, pin));
        Assert.Equal(1, input.Sends);
        Assert.Equal(1, input.Submits);
        Assert.Equal(1, input.Releases);
    }

    [Fact]
    public async Task AcceptanceDeadlineRejectsLateCompleteResponse()
    {
        var input = new Input("empty", "filled")
        {
            BeforeCheck = async token =>
            {
                try { await Task.Delay(Timeout.Infinite, token); }
                catch (OperationCanceledException) { }
            }
        };
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        Assert.Equal(CertificateLoginResult.AcceptanceTimeout, await Run(input, pin));
        Assert.Equal(1, input.Sends);
        Assert.Equal(0, input.Submits);
        Assert.Equal(1, input.Releases);
    }

    [Fact]
    public async Task StalledAcceptanceCannotOutliveDeadlineOrSubmitLater()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var input = new Input("empty", "filled") { BeforeCheck = _ => release.Task };
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        try
        {
            Assert.Equal(CertificateLoginResult.AcceptanceTimeout,
                await Run(input, pin).WaitAsync(TimeSpan.FromSeconds(3)));
        }
        finally { release.TrySetResult(); }
        Assert.Equal(1, input.Sends);
        Assert.Equal(0, input.Submits);
        Assert.Equal(1, input.Releases);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelledSubmissionResponseIsUnknownNotPageReadinessTimeout(bool cancelSession)
    {
        using var stop = new CancellationTokenSource();
        var input = new Input("empty", "filled")
        {
            OnSubmit = () =>
            {
                if (cancelSession) stop.Cancel();
                throw new OperationCanceledException();
            }
        };
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        Assert.Equal(CertificateLoginResult.SubmissionUnknown, await Run(input, pin, stop.Token));
        Assert.Equal(1, input.Sends);
        Assert.Equal(1, input.Submits);
        Assert.Equal(1, input.Releases);
    }

    [Fact]
    public async Task SendExceptionStopsWithSendFailureWithoutLeakingOrRetrying()
    {
        var input = new Input("empty")
        {
            OnSend = () => throw new InvalidOperationException("SYNTHETIC_SECRET")
        };
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        Assert.Equal(CertificateLoginResult.SendFailed, await Run(input, pin));
        Assert.Equal(1, input.Sends);
        Assert.Equal(0, input.Submits);
        Assert.Equal(1, input.Releases);
    }

    [Theory]
    [InlineData(false, CertificateLoginResult.Submitted)]
    [InlineData(true, CertificateLoginResult.SubmissionUnknown)]
    public async Task ReleaseFailureDoesNotChangeOutcomeOrRepeatSubmit(
        bool submitThrows, CertificateLoginResult expected)
    {
        var input = new Input("empty", "filled")
        {
            SubmitThrows = submitThrows, ReleaseThrows = true
        };
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        Assert.Equal(expected, await Run(input, pin));
        Assert.Equal(1, input.Sends);
        Assert.Equal(1, input.Submits);
        Assert.Equal(1, input.Releases);
    }

    [Fact]
    public async Task AsyncDispatchIsAwaitedBeforeAcceptanceOrSubmission()
    {
        var dispatched = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var input = new Input("empty", "filled") { BeforeSend = token => dispatched.Task.WaitAsync(token) };
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        var result = Run(input, pin);
        Assert.False(result.IsCompleted);
        Assert.Equal(0, input.Sends);
        Assert.Equal(0, input.Submits);
        dispatched.SetResult();
        Assert.Equal(CertificateLoginResult.Submitted, await result);
        Assert.Equal(1, input.Sends);
        Assert.Equal(1, input.Submits);
    }

    [Fact]
    public async Task CancellationDuringAsyncDispatchCannotSubmitOrRetry()
    {
        using var cancel = new CancellationTokenSource();
        var input = new Input("empty", "filled")
        {
            BeforeSend = token => Task.Delay(Timeout.Infinite, token)
        };
        using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
        var result = Run(input, pin, cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => result);
        Assert.Equal(0, input.Sends);
        Assert.Equal(0, input.Submits);
        Assert.Equal(1, input.Releases);
    }

    private static Task<CertificateLoginResult> Run(Input input, ClientCertificatePin pin,
        CancellationToken token = default, Action<PsbcPageLoginDiagnostics.Sample>? observe = null,
        TimeSpan? acknowledgementTimeout = null) =>
        PsbcPageLoginSubmission.RunAsync(input, pin, token,
            acknowledgementTimeout ?? TimeSpan.FromMilliseconds(250), TimeSpan.Zero, observe);

    private sealed class Input(params string[] statuses) : IPsbcPageLoginInput
    {
        private int _index;
        public int Prepares, Sends, Submits, Releases;
        public bool PrepareResult = true, SendResult = true, SubmitThrows, ReleaseThrows;
        public Action? OnSend, OnSubmit;
        public Func<CancellationToken, Task>? BeforeCheck;
        public Func<CancellationToken, Task>? BeforeSend;
        public string? SubmitResponse = "submitted";
        public Task<bool> PrepareAsync(CancellationToken token) { Prepares++; return Task.FromResult(PrepareResult); }
        public async Task<string?> CheckAsync(int length, CancellationToken token)
        {
            if (_index > 0 && BeforeCheck is not null) await BeforeCheck(token);
            return statuses[Math.Min(_index++, statuses.Length - 1)];
        }
        public bool Send(ClientCertificatePin pin, CancellationToken token)
        {
            Sends++;
            OnSend?.Invoke();
            return SendResult;
        }
        public async Task<bool> SendAsync(ClientCertificatePin pin, CancellationToken token)
        {
            if (BeforeSend is not null) await BeforeSend(token);
            return Send(pin, token);
        }
        public Task<string?> SubmitAsync(int length, CancellationToken token)
        {
            Submits++;
            OnSubmit?.Invoke();
            if (SubmitThrows) throw new InvalidOperationException("SYNTHETIC_ACCOUNT_CERTIFICATE_AND_PIN");
            return Task.FromResult(SubmitResponse);
        }
        public Task ReleaseAsync()
        {
            Releases++;
            if (ReleaseThrows) throw new InvalidOperationException("SYNTHETIC_SECRET");
            return Task.CompletedTask;
        }
    }
}
