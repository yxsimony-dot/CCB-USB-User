using UsbWebLauncher.App.Browser;

namespace UsbWebLauncher.Tests.Browser;

public sealed class PsbcDetailQueryTests
{
    private static readonly StatementExportMonth Month = StatementExportMonth.Create(new(2026, 11, 12), 10);

    [Fact]
    public async Task MixedAccountsSavePdfAndScreenshotBeforeAcknowledgingAndMovingOn()
    {
        var calls = new List<string>();
        var saved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var query = new PsbcDetailQuery((request, _) =>
        {
            calls.Add($"{request.Operation}:{request.AccountIndex}");
            return Task.FromResult(new PsbcDetailQueryReply(request.Operation switch
            {
                "prepare" => "accounts-ready",
                "query-account" => request.AccountIndex == 0 ? "query-data" : "query-empty",
                "pdf-saved" or "empty-saved" => "query-complete",
                _ => "disposed"
            }, 2, "测试公司", "0507"));
        }, captureEmpty: (request, _, _) =>
        {
            calls.Add($"png:{request.AccountIndex}");
            return Task.CompletedTask;
        }, downloadPdf: (request, result, _) =>
        {
            Assert.Equal("测试公司", result.CompanyName);
            Assert.Equal("0507", result.AccountLast4);
            calls.Add($"pdf:{request.AccountIndex}");
            return saved.Task;
        });
        var running = query.QueryAsync(Month, _ => { }, default);
        Assert.Equal(["prepare:-1", "query-account:0", "pdf:0"], calls);
        Assert.False(running.IsCompleted);
        saved.SetResult();
        Assert.Equal(2, await running);
        Assert.Equal(["prepare:-1", "query-account:0", "pdf:0", "pdf-saved:0",
            "query-account:1", "png:1", "empty-saved:1", "dispose:-1"], calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedOrCancelledPdfNeverAcknowledgesOrStartsNextAccount(bool cancel)
    {
        using var cancellation = new CancellationTokenSource();
        var calls = new List<PsbcDetailQueryRequest>();
        var query = new PsbcDetailQuery((request, _) =>
        {
            calls.Add(request);
            return Task.FromResult(new PsbcDetailQueryReply(
                request.Operation == "prepare" ? "accounts-ready" : "query-data", 2, "测试", "0507"));
        }, downloadPdf: (_, _, _) =>
        {
            if (cancel) { cancellation.Cancel(); return Task.FromCanceled(cancellation.Token); }
            return Task.FromException(new IOException("synthetic download failure"));
        });
        if (cancel)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => query.QueryAsync(Month, _ => { }, cancellation.Token));
        else
            await Assert.ThrowsAsync<IOException>(() => query.QueryAsync(Month, _ => { }, default));
        Assert.DoesNotContain(calls, x => x.AccountIndex == 1 || x.Operation == "pdf-saved");
        Assert.Equal("dispose", calls[^1].Operation);
    }

    [Fact]
    public async Task MissingPdfHandlerStopsInsteadOfSilentlySkippingAccount()
    {
        var query = new PsbcDetailQuery((request, _) => Task.FromResult(
            new PsbcDetailQueryReply(request.Operation == "prepare" ? "accounts-ready" : "query-data", 1)));
        var error = await Assert.ThrowsAsync<StatementExportException>(() => query.QueryAsync(Month, _ => { }, default));
        Assert.Contains("PDF", error.Message);
    }

    [Fact]
    public async Task SavesEveryEmptyAccountBeforeAcknowledgementAndNextQuery()
    {
        var calls = new List<string>();
        var query = new PsbcDetailQuery((request, _) =>
        {
            calls.Add($"{request.Operation}:{request.AccountIndex}");
            return Task.FromResult(new PsbcDetailQueryReply(request.Operation switch
            {
                "prepare" => "accounts-ready",
                "query-account" => "query-empty",
                "empty-saved" => "query-complete",
                _ => "disposed"
            }, 2, "测试公司", "0507"));
        }, captureEmpty: (request, result, _) =>
        {
            Assert.Equal("测试公司", result.CompanyName);
            Assert.Equal("0507", result.AccountLast4);
            calls.Add($"save:{request.AccountIndex}");
            return Task.CompletedTask;
        });
        Assert.Equal(2, await query.QueryAsync(Month, _ => { }, default));
        Assert.Equal(["prepare:-1", "query-account:0", "save:0", "empty-saved:0",
            "query-account:1", "save:1", "empty-saved:1", "dispose:-1"], calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedOrCancelledScreenshotNeverAcknowledgesOrStartsNextAccount(bool cancel)
    {
        using var cancellation = new CancellationTokenSource();
        var calls = new List<PsbcDetailQueryRequest>();
        var query = new PsbcDetailQuery((request, _) =>
        {
            calls.Add(request);
            return Task.FromResult(new PsbcDetailQueryReply(
                request.Operation == "prepare" ? "accounts-ready" : "query-empty", 2, "测试", "0507"));
        }, captureEmpty: (_, _, _) =>
        {
            if (cancel) { cancellation.Cancel(); return Task.FromCanceled(cancellation.Token); }
            return Task.FromException(new IOException("synthetic save failure"));
        });
        if (cancel)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => query.QueryAsync(Month, _ => { }, cancellation.Token));
        else
            await Assert.ThrowsAsync<IOException>(() => query.QueryAsync(Month, _ => { }, default));
        Assert.DoesNotContain(calls, x => x.AccountIndex == 1 || x.Operation == "empty-saved");
        Assert.Equal("dispose", calls[^1].Operation);
    }

    [Fact]
    public async Task QueriesAccountsInOrderWithOneMonthSnapshotAndCleanup()
    {
        var calls = new List<PsbcDetailQueryRequest>();
        var attempts = new Dictionary<int, int>();
        var query = new PsbcDetailQuery((request, _) =>
        {
            calls.Add(request);
            var status = request.Operation switch
            {
                "prepare" => "accounts-ready",
                "dispose" => "disposed",
                _ => attempts.TryAdd(request.AccountIndex, 1) ? "waiting" : "query-complete"
            };
            return Task.FromResult(new PsbcDetailQueryReply(status, 3));
        }, (_, _) => Task.CompletedTask);
        Assert.Equal(3, await query.QueryAsync(Month, _ => { }, default));
        Assert.Equal([0, 0, 1, 1, 2, 2], calls.Where(x => x.Operation == "query-account").Select(x => x.AccountIndex));
        Assert.Single(calls.Select(x => x.RunId).Distinct());
        Assert.All(calls, x => { Assert.Equal("20261001", x.StartDate); Assert.Equal("20261031", x.EndDate); });
        Assert.Equal("dispose", calls[^1].Operation);
    }

    [Theory]
    [InlineData("failed")]
    [InlineData("bank-error")]
    [InlineData("date-rejected")]
    [InlineData("currency-required")]
    [InlineData("date-control-unavailable")]
    [InlineData("pdf-limit")]
    public async Task FailureStopsBeforeNextAccount(string status)
    {
        var calls = new List<PsbcDetailQueryRequest>();
        var query = new PsbcDetailQuery((request, _) =>
        {
            calls.Add(request);
            return Task.FromResult(new PsbcDetailQueryReply(request.Operation == "prepare" ? "accounts-ready" : status, 2));
        });
        await Assert.ThrowsAsync<StatementExportException>(() => query.QueryAsync(Month, _ => { }, default));
        Assert.DoesNotContain(calls, x => x.AccountIndex == 1);
        Assert.Equal("dispose", calls[^1].Operation);
    }

    [Fact]
    public async Task MissingDateControlReportsSpecificErrorWithoutQuerying()
    {
        var calls = new List<string>();
        var query = new PsbcDetailQuery((request, _) =>
        {
            calls.Add(request.Operation);
            return Task.FromResult(new PsbcDetailQueryReply("date-control-unavailable"));
        });
        var error = await Assert.ThrowsAsync<StatementExportException>(() => query.QueryAsync(Month, _ => { }, default));
        Assert.Contains("日期控件", error.Message);
        Assert.Equal(["prepare", "dispose"], calls);
    }

    [Theory]
    [InlineData("date-container-missing", "D01")]
    [InlineData("date-container-ambiguous", "D02")]
    [InlineData("date-owner-unavailable", "D03")]
    [InlineData("date-picker-count", "D04")]
    [InlineData("date-picker-owner-unavailable", "D05")]
    [InlineData("date-control-changed", "D06")]
    [InlineData("date-handler-unavailable", "D07")]
    public async Task DateDiagnosticsRemainSpecificAndStopBeforeQuery(string status, string code)
    {
        var calls = new List<string>();
        var query = new PsbcDetailQuery((request, _) =>
        {
            calls.Add(request.Operation);
            return Task.FromResult(new PsbcDetailQueryReply(status));
        });
        var error = await Assert.ThrowsAsync<StatementExportException>(() => query.QueryAsync(Month, _ => { }, default));
        Assert.Contains(code, error.Message);
        Assert.Equal(["prepare", "dispose"], calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1001)]
    public async Task InvalidAccountCountNeverQueries(int count)
    {
        var calls = new List<string>();
        var query = new PsbcDetailQuery((request, _) =>
        {
            calls.Add(request.Operation);
            return Task.FromResult(new PsbcDetailQueryReply("accounts-ready", count));
        });
        await Assert.ThrowsAsync<StatementExportException>(() => query.QueryAsync(Month, _ => { }, default));
        Assert.Equal(["prepare", "dispose"], calls);
    }

    [Fact]
    public async Task CancellationAfterFirstAccountNeverStartsSecond()
    {
        using var cancel = new CancellationTokenSource();
        var calls = new List<PsbcDetailQueryRequest>();
        var query = new PsbcDetailQuery((request, _) =>
        {
            calls.Add(request);
            if (request.Operation == "query-account") cancel.Cancel();
            return Task.FromResult(new PsbcDetailQueryReply(request.Operation == "prepare" ? "accounts-ready" : "query-complete", 2));
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => query.QueryAsync(Month, _ => { }, cancel.Token));
        Assert.DoesNotContain(calls, x => x.AccountIndex == 1);
        Assert.Equal("dispose", calls[^1].Operation);
    }

    [Fact]
    public async Task AlreadyCancelledOnlyCleansUp()
    {
        var calls = new List<string>();
        var query = new PsbcDetailQuery((request, _) =>
        {
            calls.Add(request.Operation);
            return Task.FromResult(new PsbcDetailQueryReply("disposed"));
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => query.QueryAsync(Month, _ => { }, new(true)));
        Assert.Equal(["dispose"], calls);
    }

    [Fact]
    public async Task ChangedCountStopsBeforeNextAccount()
    {
        var calls = new List<PsbcDetailQueryRequest>();
        var query = new PsbcDetailQuery((request, _) =>
        {
            calls.Add(request);
            return Task.FromResult(request.Operation == "prepare"
                ? new PsbcDetailQueryReply("accounts-ready", 2) : new PsbcDetailQueryReply("query-complete", 1));
        });
        await Assert.ThrowsAsync<StatementExportException>(() => query.QueryAsync(Month, _ => { }, default));
        Assert.DoesNotContain(calls, x => x.AccountIndex == 1);
    }

    [Fact]
    public async Task PhaseCancellationReportsTimeoutAndCleansUp()
    {
        var calls = new List<string>();
        var query = new PsbcDetailQuery((request, _) =>
        {
            calls.Add(request.Operation);
            return request.Operation == "dispose"
                ? Task.FromResult(new PsbcDetailQueryReply("disposed"))
                : Task.FromCanceled<PsbcDetailQueryReply>(new(true));
        });
        var error = await Assert.ThrowsAsync<StatementExportException>(() => query.QueryAsync(Month, _ => { }, default));
        Assert.Contains("超时", error.Message);
        Assert.Equal(["prepare", "dispose"], calls);
    }

    [Fact]
    public async Task CancellationInterruptsUnresponsivePageAndStillCleansUp()
    {
        using var cancel = new CancellationTokenSource();
        var pending = new TaskCompletionSource<PsbcDetailQueryReply>();
        var calls = new List<string>();
        var query = new PsbcDetailQuery((request, _) =>
        {
            calls.Add(request.Operation);
            return request.Operation == "dispose"
                ? Task.FromResult(new PsbcDetailQueryReply("disposed")) : pending.Task;
        });
        var running = query.QueryAsync(Month, _ => { }, cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.Equal(["prepare", "dispose"], calls);
    }
}
