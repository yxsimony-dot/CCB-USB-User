using UsbWebLauncher.App.Browser;

namespace UsbWebLauncher.Tests.Browser;

public sealed class PsbcManualLoginFocusTests
{
    [Fact]
    public async Task WaitsForPageThenFocusesOnceWithoutASecretOrSubmission()
    {
        var attempt = new PsbcManualLoginFocus();
        var inspections = 0;
        var focuses = 0;
        Task<string?> Inspect() => Task.FromResult<string?>(++inspections == 1 ? "waiting" : "ready");
        Task Focus() { focuses++; return Task.CompletedTask; }
        Assert.Equal(CertificateLoginPageState.WaitingForPage,
            await attempt.InspectAsync(Inspect, () => true, Focus, default));
        for (var i = 0; i < 3; i++)
            Assert.Equal(CertificateLoginPageState.ManualLogin,
                await attempt.InspectAsync(Inspect, () => true, Focus, default));
        Assert.Equal(2, inspections);
        Assert.Equal(1, focuses);
    }

    [Theory]
    [InlineData("manual")]
    [InlineData("unsupported")]
    [InlineData("failed")]
    [InlineData(null)]
    public async Task NonReadyTerminalResultNeverFocusesOrRetries(string? status)
    {
        var attempt = new PsbcManualLoginFocus();
        var inspections = 0;
        var focuses = 0;
        Task<string?> Inspect() { inspections++; return Task.FromResult(status); }
        Task Focus() { focuses++; return Task.CompletedTask; }
        for (var i = 0; i < 2; i++)
            Assert.Equal(CertificateLoginPageState.ManualLogin,
                await attempt.InspectAsync(Inspect, () => true, Focus, default));
        Assert.Equal(1, inspections);
        Assert.Equal(0, focuses);
    }

    [Fact]
    public async Task InactiveWindowIsNotActivatedWhenItLaterBecomesActive()
    {
        var attempt = new PsbcManualLoginFocus();
        var inspections = 0;
        var focuses = 0;
        Task<string?> Inspect() { inspections++; return Task.FromResult<string?>("ready"); }
        Task Focus() { focuses++; return Task.CompletedTask; }
        await attempt.InspectAsync(Inspect, () => false, Focus, default);
        await attempt.InspectAsync(Inspect, () => true, Focus, default);
        Assert.Equal(0, inspections);
        Assert.Equal(0, focuses);
    }

    [Fact]
    public async Task NavigationOrFocusChangeDuringInspectionPreventsFocus()
    {
        var attempt = new PsbcManualLoginFocus();
        var current = true;
        var focuses = 0;
        Task<string?> Inspect() { current = false; return Task.FromResult<string?>("ready"); }
        Task Focus() { focuses++; return Task.CompletedTask; }
        Assert.Equal(CertificateLoginPageState.ManualLogin,
            await attempt.InspectAsync(Inspect, () => current, Focus, default));
        current = true;
        await attempt.InspectAsync(Inspect, () => current, Focus, default);
        Assert.Equal(0, focuses);
    }

    [Fact]
    public async Task CancellationDiscardsLateReadiness()
    {
        var attempt = new PsbcManualLoginFocus();
        using var cancellation = new CancellationTokenSource();
        var ready = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var focuses = 0;
        Task Focus() { focuses++; return Task.CompletedTask; }
        var work = attempt.InspectAsync(() => ready.Task, () => true, Focus, cancellation.Token);
        cancellation.Cancel();
        ready.SetResult("ready");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => work);
        await attempt.InspectAsync(() => Task.FromResult<string?>("ready"), () => true, Focus, default);
        Assert.Equal(0, focuses);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExceptionsDoNotTriggerAnotherAttempt(bool duringFocus)
    {
        var attempt = new PsbcManualLoginFocus();
        var inspections = 0;
        var focuses = 0;
        Task<string?> Inspect()
        {
            inspections++;
            return duringFocus ? Task.FromResult<string?>("ready") : throw new InvalidOperationException();
        }
        Task Focus() { focuses++; throw new InvalidOperationException(); }
        for (var i = 0; i < 2; i++)
            Assert.Equal(CertificateLoginPageState.ManualLogin,
                await attempt.InspectAsync(Inspect, () => true, Focus, default));
        Assert.Equal(1, inspections);
        Assert.Equal(duringFocus ? 1 : 0, focuses);
    }

    [Fact]
    public async Task ReentrantNotificationsCannotFocusTwice()
    {
        var attempt = new PsbcManualLoginFocus();
        var ready = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var focuses = 0;
        CertificateLoginPageState? reentrantState = null;
        var reentrantFocuses = 0;
        Task<string?> Inspect() => ready.Task;
        async Task Focus()
        {
            focuses++;
            reentrantState = await attempt.InspectAsync(Inspect, () => true, () =>
            {
                reentrantFocuses++;
                return Task.CompletedTask;
            }, default);
        }
        var work = attempt.InspectAsync(Inspect, () => true, Focus, default);
        Assert.Equal(CertificateLoginPageState.WaitingForPage,
            await attempt.InspectAsync(Inspect, () => true, Focus, default));
        ready.SetResult("ready");
        await work;
        Assert.Equal(1, focuses);
        Assert.Equal(0, reentrantFocuses);
        Assert.Equal(CertificateLoginPageState.ManualLogin, reentrantState);
    }
}
