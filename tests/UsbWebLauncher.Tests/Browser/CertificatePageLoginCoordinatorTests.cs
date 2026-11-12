using UsbWebLauncher.App.Browser;
using UsbWebLauncher.Core.Authentication;

namespace UsbWebLauncher.Tests.Browser;

public sealed class CertificatePageLoginCoordinatorTests
{
    [Fact]
    public async Task ManualLoginDoesNotReadPinOrSubmitAcrossNotificationsAndNewAttempts()
    {
        var store = new PinStore();
        var page = new Page { Inspect = _ => Task.FromResult(CertificateLoginPageState.ManualLogin) };
        await using var coordinator = Create(store, page);
        for (var cycle = 0; cycle < 2; cycle++)
        {
            coordinator.BeginAttempt();
            await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => coordinator.ObserveAsync()));
            Assert.Equal("请在邮储网页手工输入登录密码并点击登录。", coordinator.Message);
            coordinator.Cancel();
        }
        Assert.Equal(2, page.Inspections);
        Assert.Equal(0, store.ReadCount);
        Assert.Equal(0, page.Submissions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelledManualHandoffDoesNotPublishLateMessage(bool revokeSession)
    {
        using var session = new CancellationTokenSource();
        var entered = Signal();
        var release = new TaskCompletionSource<CertificateLoginPageState>(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new PinStore();
        var page = new Page { Inspect = _ => { entered.TrySetResult(); return release.Task; } };
        await using var coordinator = new CertificatePageLoginCoordinator(store, "configured-target", page,
            sessionToken: session.Token);
        coordinator.BeginAttempt();
        var work = coordinator.ObserveAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        if (revokeSession) await session.CancelAsync();
        else coordinator.Cancel();
        var message = coordinator.Message;
        release.SetResult(CertificateLoginPageState.ManualLogin);
        await work;
        Assert.Equal(message, coordinator.Message);
        Assert.Equal(0, store.ReadCount);
        Assert.Equal(0, page.Submissions);
    }

    [Fact]
    public async Task ManualObservationDoesNotReadPinSubmitOrRetry()
    {
        var store = new PinStore();
        var page = new Page { Inspect = _ => Task.FromResult(CertificateLoginPageState.ManualObservation) };
        await using var coordinator = Create(store, page);
        coordinator.BeginAttempt();
        await coordinator.ObserveAsync();
        page.Inspect = _ => Task.FromResult(CertificateLoginPageState.Ready);
        await coordinator.ObserveAsync();
        Assert.Equal(1, page.Inspections);
        Assert.Equal(0, store.ReadCount);
        Assert.Equal(0, page.Submissions);
        Assert.Contains("已暂停", coordinator.Message);
        Assert.DoesNotContain("不支持", coordinator.Message);
    }

    [Fact]
    public async Task RevokedSessionRejectsLateInspectionBeforeCredentialReadOrSubmission()
    {
        using var session = new CancellationTokenSource();
        var entered = Signal();
        var release = new TaskCompletionSource<CertificateLoginPageState>(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new PinStore();
        var page = new Page { Inspect = _ => { entered.TrySetResult(); return release.Task; } };
        await using var coordinator = new CertificatePageLoginCoordinator(store, "configured-target", page,
            sessionToken: session.Token);
        coordinator.BeginAttempt();
        var work = coordinator.ObserveAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var revocation = session.CancelAsync();
        release.SetResult(CertificateLoginPageState.Ready);
        await Task.WhenAll(work, revocation);
        coordinator.BeginAttempt();
        await coordinator.ObserveAsync();
        Assert.Equal(1, page.Inspections);
        Assert.Equal(0, store.ReadCount);
        Assert.Equal(0, page.Submissions);
        Assert.DoesNotContain("已填写", coordinator.Message ?? string.Empty);
    }

    [Fact]
    public async Task RevokedSessionDropsDelayedPinEvenBeforeCoordinatorDispose()
    {
        using var session = new CancellationTokenSource();
        var entered = Signal();
        var release = Signal();
        var store = new PinStore { BeforeRead = _ => { entered.TrySetResult(); return release.Task; } };
        var page = new Page();
        await using var coordinator = new CertificatePageLoginCoordinator(store, "configured-target", page,
            sessionToken: session.Token);
        coordinator.BeginAttempt();
        var work = coordinator.ObserveAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var revocation = session.CancelAsync();
        release.SetResult();
        await Task.WhenAll(work, revocation);
        Assert.Equal(0, page.Submissions);
        Assert.All(store.LastPin!.AsMemory().ToArray(), c => Assert.Equal('\0', c));
        Assert.DoesNotContain("已填写", coordinator.Message ?? string.Empty);
    }

    [Fact]
    public async Task ExplicitAttempt_ReadsConfiguredPinAndSubmitsOnlyOnce_ThenClearsBuffer()
    {
        var store = new PinStore();
        var page = new Page();
        await using var coordinator = Create(store, page);
        await coordinator.ObserveAsync();
        Assert.Equal(0, store.ReadCount);
        Assert.Equal(0, page.Inspections);

        coordinator.BeginAttempt();
        await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => coordinator.ObserveAsync()));
        await coordinator.ObserveAsync();

        Assert.Equal(1, store.ReadCount);
        Assert.Equal("configured-target", store.LastTarget);
        Assert.Equal(1, page.Submissions);
        Assert.True(page.ReceivedExpectedPin);
        Assert.All(store.LastPin!.AsMemory().ToArray(), c => Assert.Equal('\0', c));
        Assert.Contains("提交", coordinator.Message);
    }

    [Fact]
    public async Task WaitingPage_DoesNotReadPinUntilReady()
    {
        var inspected = Signal();
        var ready = new TaskCompletionSource<CertificateLoginPageState>(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new PinStore();
        var page = new Page { Inspect = token => { inspected.TrySetResult(); return ready.Task.WaitAsync(token); } };
        await using var coordinator = Create(store, page);
        coordinator.BeginAttempt();
        var work = coordinator.ObserveAsync();
        await inspected.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(0, store.ReadCount);
        ready.SetResult(CertificateLoginPageState.Ready);
        await work;
        Assert.Equal(1, page.Submissions);
    }

    [Fact]
    public async Task PageNeverReady_TimesOutWithoutSecretReadAndDoesNotRetry()
    {
        var store = new PinStore();
        var page = new Page { Inspect = _ => Task.FromResult(CertificateLoginPageState.WaitingForPage) };
        await using var coordinator = Create(store, page, TimeSpan.FromMilliseconds(25));
        coordinator.BeginAttempt();
        await coordinator.ObserveAsync();
        var count = page.Inspections;
        page.Inspect = _ => Task.FromResult(CertificateLoginPageState.Ready);
        await coordinator.ObserveAsync();
        Assert.Equal(0, store.ReadCount);
        Assert.Equal(0, page.Submissions);
        Assert.Equal(count, page.Inspections);
        Assert.Contains("超时", coordinator.Message);
    }

    [Fact]
    public async Task UnsupportedPage_DoesNotExposePin()
    {
        var store = new PinStore();
        var page = new Page { Inspect = _ => Task.FromResult(CertificateLoginPageState.Unsupported) };
        await using var coordinator = Create(store, page);
        coordinator.BeginAttempt();
        await coordinator.ObserveAsync();
        Assert.Equal(0, store.ReadCount);
        Assert.Equal(0, page.Submissions);
        Assert.Contains("手动", coordinator.Message);
    }

    [Fact]
    public async Task MissingPin_DoesNotSubmitOrRetry()
    {
        var store = new PinStore { Missing = true };
        var page = new Page();
        await using var coordinator = Create(store, page);
        coordinator.BeginAttempt();
        await coordinator.ObserveAsync();
        await coordinator.ObserveAsync();
        Assert.Equal(1, store.ReadCount);
        Assert.Equal(0, page.Submissions);
        Assert.Contains("设置 PIN", coordinator.Message);
    }

    [Theory]
    [InlineData(CertificateLoginResult.Failed)]
    [InlineData(CertificateLoginResult.Unsupported)]
    [InlineData(CertificateLoginResult.InputNotReady)]
    [InlineData(CertificateLoginResult.SendFailed)]
    [InlineData(CertificateLoginResult.AcceptanceTimeout)]
    [InlineData(CertificateLoginResult.TargetChanged)]
    [InlineData(CertificateLoginResult.SubmissionUnknown)]
    public async Task NonSuccess_DoesNotRetry(CertificateLoginResult result)
    {
        var store = new PinStore();
        var page = new Page { Submit = _ => Task.FromResult(result) };
        await using var coordinator = Create(store, page);
        coordinator.BeginAttempt();
        await coordinator.ObserveAsync();
        await coordinator.ObserveAsync();
        Assert.Equal(1, page.Submissions);
        Assert.All(store.LastPin!.AsMemory().ToArray(), c => Assert.Equal('\0', c));
        Assert.DoesNotContain("已填写", coordinator.Message);
    }

    [Theory]
    [InlineData(CertificateLoginResult.InputNotReady, "尚未就绪")]
    [InlineData(CertificateLoginResult.SendFailed, "密码输入未完成")]
    [InlineData(CertificateLoginResult.AcceptanceTimeout, "未确认收到完整密码")]
    [InlineData(CertificateLoginResult.TargetChanged, "页面或焦点已变化")]
    [InlineData(CertificateLoginResult.SubmissionUnknown, "提交结果不确定")]
    public async Task PsbcFailureMessageExplainsStageWithoutClaimingSuccess(
        CertificateLoginResult result, string expected)
    {
        var store = new PinStore();
        var page = new Page { Submit = _ => Task.FromResult(result) };
        await using var coordinator = Create(store, page);
        coordinator.BeginAttempt();
        await coordinator.ObserveAsync();
        await coordinator.ObserveAsync();
        Assert.Contains(expected, coordinator.Message);
        Assert.DoesNotContain("登录成功", coordinator.Message);
        Assert.DoesNotContain("test-only-pin", coordinator.Message);
        Assert.Equal(1, store.ReadCount);
        Assert.Equal(1, page.Submissions);
        Assert.All(store.LastPin!.AsMemory().ToArray(), c => Assert.Equal('\0', c));
    }

    [Theory]
    [InlineData(CertificateLoginResult.Submitted, "已填写登录密码并提交登录，请查看页面结果。")]
    [InlineData(CertificateLoginResult.Unsupported, "当前登录控件不支持自动填写，请手动登录。")]
    [InlineData(CertificateLoginResult.Failed, "自动登录未完成，请查看页面并手动处理；不会重复提交。")]
    public async Task ExistingAdapterMessagesRemainUnchanged(CertificateLoginResult result, string expected)
    {
        await using var coordinator = Create(new PinStore(),
            new Page { Submit = _ => Task.FromResult(result) });
        coordinator.BeginAttempt();
        await coordinator.ObserveAsync();
        Assert.Equal(expected, coordinator.Message);
    }

    [Fact]
    public async Task PsbcUnknownSubmissionDoesNotBecomeReadinessTimeout()
    {
        var store = new PinStore();
        var page = new Page { Submit = async token =>
        {
            var input = new CancelledSubmissionInput();
            using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
            return await PsbcPageLoginSubmission.RunAsync(input, pin, token, activationDelay: TimeSpan.Zero);
        }};
        await using var coordinator = Create(store, page);
        coordinator.BeginAttempt();
        await coordinator.ObserveAsync();
        await coordinator.ObserveAsync();
        Assert.Contains("提交结果不确定", coordinator.Message);
        Assert.DoesNotContain("等待登录页面超时", coordinator.Message);
        Assert.Equal(1, page.Submissions);
    }

    [Fact]
    public async Task AdapterException_DoesNotLeakDetailsOrRetry_AndClearsPin()
    {
        var store = new PinStore();
        var page = new Page { Submit = _ => throw new InvalidOperationException("test-only-pin") };
        await using var coordinator = Create(store, page);
        var messages = new List<string?>();
        coordinator.StateChanged += (_, _) => messages.Add(coordinator.Message);
        coordinator.BeginAttempt();
        await coordinator.ObserveAsync();
        await coordinator.ObserveAsync();
        Assert.Equal(1, page.Submissions);
        Assert.All(messages, message => Assert.DoesNotContain("test-only-pin", message ?? ""));
        Assert.All(store.LastPin!.AsMemory().ToArray(), c => Assert.Equal('\0', c));
    }

    [Fact]
    public async Task CancelDuringPinRead_DropsLateSecretAndSuppressesSubmission()
    {
        var entered = Signal();
        var release = Signal();
        var store = new PinStore { BeforeRead = _ => { entered.TrySetResult(); return release.Task; } };
        var page = new Page();
        await using var coordinator = Create(store, page);
        coordinator.BeginAttempt();
        var work = coordinator.ObserveAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        coordinator.Cancel();
        release.SetResult();
        await work;
        await coordinator.ObserveAsync();
        Assert.Equal(0, page.Submissions);
        Assert.Null(coordinator.Message);
        Assert.All(store.LastPin!.AsMemory().ToArray(), c => Assert.Equal('\0', c));
    }

    [Fact]
    public async Task NewExplicitAttempt_WaitsForOldAdapterAndRejectsItsLateResult()
    {
        var entered = Signal();
        var release = new TaskCompletionSource<CertificateLoginResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new PinStore();
        var page = new Page { Submit = _ => { entered.TrySetResult(); return release.Task; } };
        await using var coordinator = Create(store, page);
        coordinator.BeginAttempt();
        var old = coordinator.ObserveAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        coordinator.BeginAttempt();
        var current = coordinator.ObserveAsync();
        Assert.Equal(1, page.Submissions);
        Assert.Null(coordinator.Message);
        page.Submit = _ => Task.FromResult(CertificateLoginResult.Failed);
        release.SetResult(CertificateLoginResult.Submitted);
        await Task.WhenAll(old, current);
        Assert.Equal(2, page.Submissions);
        Assert.DoesNotContain("已填写", coordinator.Message);
    }

    [Fact]
    public async Task Dispose_CancelsWaitingAndRejectsFurtherAttempts()
    {
        var entered = Signal();
        var store = new PinStore();
        var page = new Page { Inspect = async token =>
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
            return CertificateLoginPageState.Ready;
        }};
        var coordinator = Create(store, page);
        coordinator.BeginAttempt();
        var work = coordinator.ObserveAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await coordinator.DisposeAsync();
        await work;
        coordinator.BeginAttempt();
        await coordinator.ObserveAsync();
        Assert.Equal(0, store.ReadCount);
        Assert.Equal(0, page.Submissions);
    }

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static CertificatePageLoginCoordinator Create(PinStore store, Page page,
        TimeSpan? timeout = null) => new(store, "configured-target", page,
            TimeSpan.FromMilliseconds(1), timeout ?? TimeSpan.FromSeconds(2));

    private sealed class PinStore : IClientCertificatePinStore
    {
        public int ReadCount;
        public string? LastTarget;
        public ClientCertificatePin? LastPin;
        public Func<CancellationToken, Task>? BeforeRead;
        public bool Missing;
        public async ValueTask<ClientCertificatePin?> ReadAsync(string targetName, CancellationToken cancellationToken = default)
        {
            ReadCount++;
            LastTarget = targetName;
            if (BeforeRead is not null) await BeforeRead(cancellationToken);
            return Missing ? null : LastPin = ClientCertificatePin.CopyOf("test-only-pin".AsMemory());
        }
        public ValueTask SaveAsync(string targetName, ClientCertificatePin pin, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask DeleteAsync(string targetName, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class Page : ICertificateLoginPage
    {
        public int Inspections;
        public int Submissions;
        public bool ReceivedExpectedPin;
        public Func<CancellationToken, Task<CertificateLoginPageState>> Inspect = _ => Task.FromResult(CertificateLoginPageState.Ready);
        public Func<CancellationToken, Task<CertificateLoginResult>> Submit = _ => Task.FromResult(CertificateLoginResult.Submitted);
        public Task<CertificateLoginPageState> InspectAsync(CancellationToken cancellationToken)
        {
            Inspections++;
            return Inspect(cancellationToken);
        }
        public Task<CertificateLoginResult> TryLoginAsync(ClientCertificatePin pin, CancellationToken cancellationToken)
        {
            Submissions++;
            ReceivedExpectedPin = pin.AsMemory().Span.SequenceEqual("test-only-pin".AsSpan());
            return Submit(cancellationToken);
        }
    }

    private sealed class CancelledSubmissionInput : IPsbcPageLoginInput
    {
        private bool _sent;
        public Task<bool> PrepareAsync(CancellationToken token) => Task.FromResult(true);
        public Task<string?> CheckAsync(int length, CancellationToken token) =>
            Task.FromResult<string?>(_sent ? "filled" : "empty");
        public bool Send(ClientCertificatePin pin, CancellationToken token) => _sent = true;
        public Task<string?> SubmitAsync(int length, CancellationToken token) =>
            throw new OperationCanceledException();
        public Task ReleaseAsync() => Task.CompletedTask;
    }
}
