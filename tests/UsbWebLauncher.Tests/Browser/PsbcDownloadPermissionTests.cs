using UsbWebLauncher.App.Browser;

namespace UsbWebLauncher.Tests.Browser;

public sealed class PsbcDownloadPermissionTests
{
    [Fact]
    public async Task WaitsForLoadingToSettleBeforeReturningPermissionIdentity()
    {
        var checks = 0;
        var ready = new PsbcDetailQueryReply("pdf-permission-ready", 1, "Synthetic Company", "0001");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        var result = await WpfPsbcExportPage.WaitForDownloadPermissionAsync(_ =>
            Task.FromResult(++checks < 3 ? new PsbcDetailQueryReply("waiting") : ready), deadline.Token);

        Assert.Same(ready, result);
        Assert.Equal(3, checks);
    }

    [Theory]
    [InlineData("failed")]
    [InlineData("unsupported")]
    [InlineData("bank-error")]
    [InlineData("query-complete")]
    public async Task DoesNotRetryTerminalFailures(string status)
    {
        var checks = 0;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var result = await WpfPsbcExportPage.WaitForDownloadPermissionAsync(_ =>
            Task.FromResult(new PsbcDetailQueryReply(++checks == 1 ? "waiting" : status)), deadline.Token);

        Assert.Equal(status, result.Status);
        Assert.Equal(2, checks);
    }

    [Fact]
    public async Task PersistentLoadingHonorsDeadline()
    {
        var checks = 0;
        using var deadline = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            WpfPsbcExportPage.WaitForDownloadPermissionAsync(_ =>
            {
                checks++;
                return Task.FromResult(new PsbcDetailQueryReply("waiting"));
            }, deadline.Token));

        Assert.True(checks > 0);
    }

    [Fact]
    public async Task UnresponsiveQueryHonorsCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var pending = new TaskCompletionSource<PsbcDetailQueryReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiting = WpfPsbcExportPage.WaitForDownloadPermissionAsync(_ => pending.Task, cancellation.Token);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.WaitAsync(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task CancellationBeforeCheckDoesNotTouchPage()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            WpfPsbcExportPage.WaitForDownloadPermissionAsync(
                _ => throw new InvalidOperationException("Page must not be queried."), cancellation.Token));
    }

    [Fact]
    public async Task CancellationDuringSuccessfulCheckDoesNotReturnPermissionReady()
    {
        using var cancellation = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            WpfPsbcExportPage.WaitForDownloadPermissionAsync(_ =>
            {
                cancellation.Cancel();
                return Task.FromResult(new PsbcDetailQueryReply("pdf-permission-ready", 1, "Synthetic Company", "0001"));
            }, cancellation.Token));
    }

    [Fact]
    public async Task QueryExceptionPropagatesToPermissionDenial()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            WpfPsbcExportPage.WaitForDownloadPermissionAsync(
                _ => throw new InvalidOperationException("Synthetic failure."), CancellationToken.None));
    }
}
