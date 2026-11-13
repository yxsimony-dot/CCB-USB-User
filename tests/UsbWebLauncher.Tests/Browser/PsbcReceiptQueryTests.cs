using UsbWebLauncher.App.Browser;

namespace UsbWebLauncher.Tests.Browser;

public sealed class PsbcReceiptQueryTests
{
    private static readonly PsbcDetailQueryRequest Request = new("prepare", "run", "20261001", "20261031");

    [Fact]
    public async Task SavesAndAcknowledgesBeforeNextAccountAndSkipsVerifiedEmpty()
    {
        var calls = new List<string>();
        var saved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var query = new PsbcReceiptQuery((request, _) =>
        {
            Assert.True(request.Receipt);
            Assert.Equal(Request.RunId, request.RunId);
            Assert.Equal(Request.StartDate, request.StartDate);
            Assert.Equal(Request.EndDate, request.EndDate);
            calls.Add($"{request.Operation}:{request.AccountIndex}");
            return Task.FromResult(new PsbcDetailQueryReply(request.Operation switch
            {
                "prepare" => "accounts-ready",
                "query-account" => request.AccountIndex == 0 ? "query-data" : "query-empty",
                "pdf-saved" or "empty-skipped" => "query-complete",
                _ => "disposed"
            }, 2, "Synthetic Company", "0001"));
        }, _ => { calls.Add("navigate"); return Task.CompletedTask; },
        (request, _, _) => { calls.Add($"save:{request.AccountIndex}"); return saved.Task; });
        var running = query.ExportAsync(Request, 2, _ => { }, default);
        Assert.Equal(["prepare:-1", "navigate", "query-account:0", "save:0"], calls);
        Assert.False(running.IsCompleted);
        saved.SetResult();
        Assert.Equal(new PsbcReceiptQueryResult(1, 1), await running);
        Assert.Equal(["prepare:-1", "navigate", "query-account:0", "save:0", "pdf-saved:0",
            "query-account:1", "empty-skipped:1", "dispose:-1"], calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedOrCancelledSaveNeverAcknowledgesOrMovesOn(bool cancel)
    {
        using var cts = new CancellationTokenSource();
        var calls = new List<PsbcDetailQueryRequest>();
        var query = new PsbcReceiptQuery((request, _) =>
        {
            calls.Add(request);
            return Task.FromResult(new PsbcDetailQueryReply(
                request.Operation == "prepare" ? "accounts-ready" : "query-data", 2));
        }, _ => Task.CompletedTask, (_, _, _) =>
        {
            if (cancel) { cts.Cancel(); return Task.FromCanceled(cts.Token); }
            return Task.FromException(new IOException("synthetic failure"));
        });
        if (cancel)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => query.ExportAsync(Request, 2, _ => { }, cts.Token));
        else
            await Assert.ThrowsAsync<IOException>(() => query.ExportAsync(Request, 2, _ => { }, default));
        Assert.DoesNotContain(calls, request => request.AccountIndex == 1 || request.Operation == "pdf-saved");
        Assert.Equal("dispose", calls[^1].Operation);
    }

    [Theory]
    [InlineData("bank-error")]
    [InlineData("account-missing")]
    [InlineData("pdf-limit")]
    [InlineData("date-rejected")]
    [InlineData("failed")]
    public async Task QueryFailureNeverSilentlySkips(string status)
    {
        var calls = new List<string>();
        var query = new PsbcReceiptQuery((request, _) =>
        {
            calls.Add(request.Operation);
            return Task.FromResult(new PsbcDetailQueryReply(request.Operation == "prepare" ? "accounts-ready" : status, 1));
        }, _ => Task.CompletedTask, (_, _, _) => throw new InvalidOperationException());
        await Assert.ThrowsAsync<StatementExportException>(() => query.ExportAsync(Request, 1, _ => { }, default));
        Assert.Equal(["prepare", "query-account", "dispose"], calls);
    }

    [Fact]
    public async Task HandoffCountMismatchDoesNotNavigate()
    {
        var query = new PsbcReceiptQuery((_, _) => Task.FromResult(new PsbcDetailQueryReply("accounts-ready", 2)),
            _ => throw new InvalidOperationException(), (_, _, _) => throw new InvalidOperationException());
        await Assert.ThrowsAsync<StatementExportException>(() => query.ExportAsync(Request, 1, _ => { }, default));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task AllStatementsFinishBeforeReceiptsAndOnlySavedPdfsQualify(int pdfCount)
    {
        var calls = new List<string>();
        var query = new PsbcDetailQuery((request, _) =>
        {
            calls.Add($"{request.Operation}:{request.AccountIndex}");
            return Task.FromResult(new PsbcDetailQueryReply(request.Operation switch
            {
                "prepare" => "accounts-ready",
                "query-account" => request.AccountIndex < pdfCount ? "query-data" : "query-empty",
                "pdf-saved" or "empty-saved" => "query-complete",
                _ => "disposed"
            }, 2));
        }, captureEmpty: (_, _, _) => Task.CompletedTask, downloadPdf: (_, _, _) => Task.CompletedTask,
        afterStatements: (request, count, _) =>
        {
            Assert.Equal(pdfCount, count);
            Assert.Contains("query-account:1", calls);
            Assert.Equal(pdfCount == 2 ? "pdf-saved:1" : "empty-saved:1", calls[^1]);
            Assert.DoesNotContain("dispose:-1", calls);
            calls.Add("receipts");
            return Task.CompletedTask;
        });
        Assert.Equal(2, await query.QueryAsync(StatementExportMonth.Create(new(2026, 11, 12), 10), _ => { }, default));
        Assert.Equal(pdfCount > 0, calls.Contains("receipts"));
        Assert.Equal("dispose:-1", calls[^1]);
    }

    [Fact]
    public async Task PartialStatementFailureNeverStartsReceipts()
    {
        var query = new PsbcDetailQuery((request, _) => Task.FromResult(new PsbcDetailQueryReply(
            request.Operation switch { "prepare" => "accounts-ready", "pdf-saved" => "query-complete", _ => "query-data" }, 2)),
            downloadPdf: (request, _, _) => request.AccountIndex == 0
                ? Task.CompletedTask : Task.FromException(new IOException("synthetic failure")),
            afterStatements: (_, _, _) => throw new InvalidOperationException("receipt must not start"));
        await Assert.ThrowsAsync<IOException>(() =>
            query.QueryAsync(StatementExportMonth.Create(new(2026, 11, 12), 10), _ => { }, default));
    }

    [Fact]
    public async Task ReceiptFailureStillDisposesOriginalStatementState()
    {
        var calls = new List<string>();
        var query = new PsbcDetailQuery((request, _) =>
        {
            calls.Add(request.Operation);
            return Task.FromResult(new PsbcDetailQueryReply(request.Operation switch
            {
                "prepare" => "accounts-ready", "pdf-saved" => "query-complete", _ => "query-data"
            }, 1));
        }, downloadPdf: (_, _, _) => Task.CompletedTask,
        afterStatements: (_, _, _) => Task.FromException(new IOException("synthetic receipt failure")));
        await Assert.ThrowsAsync<IOException>(() =>
            query.QueryAsync(StatementExportMonth.Create(new(2026, 11, 12), 10), _ => { }, default));
        Assert.Equal("dispose", calls[^1]);
    }
}
