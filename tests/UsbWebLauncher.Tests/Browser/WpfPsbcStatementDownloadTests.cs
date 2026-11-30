using UsbWebLauncher.App.Browser;

namespace UsbWebLauncher.Tests.Browser;

public sealed class WpfPsbcStatementDownloadTests : IDisposable
{
    private const string Blob = "blob:https://corpebank.psbc.com/12345678-1234-1234-1234-123456789abc";
    private const string Pdf = "%PDF-1.7\nsynthetic statement\n%%EOF";
    private readonly string directory = Path.Combine(Path.GetTempPath(), "psbc-pdf-tests", Guid.NewGuid().ToString("N"));
    public WpfPsbcStatementDownloadTests() => Directory.CreateDirectory(directory);

    [Fact]
    public async Task ReceiptUsesPsbcNamingAndNonOverwritingPublication()
    {
        var existing = Path.Combine(directory, "09-Synthetic Company-邮储0001-回单.pdf");
        await File.WriteAllTextAsync(existing, "existing");
        var source = new Source();
        await using var receiver = new WpfPsbcStatementDownload(source,
            StatementExportIdentity.CreatePsbcReceipt("Synthetic Company", "0001", 9),
            directory, (_, _) => Task.FromResult(true));
        var args = source.Start(mime: "text/plain");
        await args.Deferral.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await File.WriteAllTextAsync(args.ResultFilePath, Pdf);
        args.Operation.SetState(ReceiptDownloadState.Completed);
        var saved = await receiver.WaitAsync(default);
        Assert.Equal("09-Synthetic Company-邮储0001-回单 (2).pdf", Path.GetFileName(saved));
        Assert.Equal(Pdf, await File.ReadAllTextAsync(saved));
        Assert.Equal("existing", await File.ReadAllTextAsync(existing));
    }

    [Theory]
    [InlineData("")]
    [InlineData("application/octet-stream")]
    [InlineData("application/pdf")]
    [InlineData("text/plain")]
    public async Task ConfirmsExactBlobBeforeClaimingAndAgainBeforeNonOverwritingPublication(string mime)
    {
        var existing = Path.Combine(directory, "09-Synthetic Company-邮储0001-对账.pdf");
        await File.WriteAllTextAsync(existing, "existing");
        var source = new Source();
        var confirmation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var checks = 0;
        await using var receiver = Create(source, (uri, _) =>
        {
            Assert.Equal(Blob, uri);
            checks++;
            return confirmation.Task;
        });
        var args = source.Start(mime: mime);
        Assert.False(args.Handled);
        Assert.False(args.Deferral.Task.IsCompleted);
        confirmation.SetResult(true);
        await args.Deferral.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(args.Handled);
        Assert.False(args.Cancel);
        await File.WriteAllTextAsync(args.ResultFilePath, Pdf);
        var waiting = receiver.WaitAsync(default);
        Assert.False(waiting.IsCompleted);
        args.Operation.SetState(ReceiptDownloadState.Completed);
        var final = await waiting;
        Assert.Equal(2, checks);
        Assert.Equal("09-Synthetic Company-邮储0001-对账 (2).pdf", Path.GetFileName(final));
        Assert.Equal(Pdf, await File.ReadAllTextAsync(final));
        Assert.Equal("existing", await File.ReadAllTextAsync(existing));
        Assert.False(File.Exists(args.ResultFilePath));
    }

    [Theory]
    [InlineData("blob:https://example.com/12345678-1234-1234-1234-123456789abc")]
    [InlineData("https://corpebank.psbc.com/other.pdf")]
    [InlineData("blob:https://corpebank.psbc.com.evil/12345678-1234-1234-1234-123456789abc")]
    [InlineData("blob:https://corpebank.psbc.com/not-a-uuid")]
    public async Task UnrelatedDownloadIsNotTouched(string uri)
    {
        var source = new Source();
        await using var receiver = Create(source, (_, _) => throw new InvalidOperationException());
        var args = source.Start(uri);
        Assert.False(args.Handled);
        Assert.False(args.Cancel);
        Assert.Equal(0, args.Deferrals);
    }

    [Fact]
    public async Task UnverifiedBlobDoesNotClaimAndLaterOwnedBlobCanBeSaved()
    {
        var source = new Source();
        var verify = false;
        await using var receiver = Create(source, (_, _) => Task.FromResult(verify));
        var unrelated = source.Start();
        await unrelated.Deferral.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(unrelated.Handled);
        Assert.False(unrelated.Cancel);
        verify = true;
        var owned = source.Start();
        await owned.Deferral.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(owned.Handled);
        Assert.Equal(0, source.Start().Deferrals);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OwnedRejectionEndsTaskImmediatelyWithoutPublishingOrWaitingForTimeout(bool finalCheck)
    {
        var source = new Source();
        var checks = 0;
        const string message = "Synthetic owned download rejected at dates.";
        await using var receiver = Create(source, (_, _) =>
        {
            if (++checks > (finalCheck ? 1 : 0))
                throw new PsbcOwnedDownloadException(message);
            return Task.FromResult(true);
        });
        var args = source.Start();
        await args.Deferral.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(args.Handled);
        if (finalCheck)
        {
            await File.WriteAllTextAsync(args.ResultFilePath, Pdf);
            args.Operation.SetState(ReceiptDownloadState.Completed);
        }
        else Assert.True(args.Cancel);
        var error = await Assert.ThrowsAsync<StatementExportException>(
            () => receiver.WaitAsync(default).WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal(message, error.Message);
        Assert.Equal(1, args.Completions);
        Assert.Empty(Directory.GetFiles(directory));
        Assert.Equal(0, source.Subscribers);
    }

    [Fact]
    public async Task AlreadyHandledOrCancelledDownloadsRemainUntouched()
    {
        var source = new Source();
        source.DownloadStarting += (_, args) => args.Cancel = true;
        await using var receiver = Create(source);
        Assert.Equal(0, source.Start().Deferrals);
    }

    [Fact]
    public async Task FinalSourceChangePreventsPublicationAndCleansTemporaryFile()
    {
        var source = new Source();
        var verify = true;
        await using var receiver = Create(source, (_, _) => Task.FromResult(verify));
        var args = source.Start();
        await args.Deferral.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await File.WriteAllTextAsync(args.ResultFilePath, Pdf);
        verify = false;
        args.Operation.SetState(ReceiptDownloadState.Completed);
        await Assert.ThrowsAsync<StatementExportException>(() => receiver.WaitAsync(default));
        Assert.Empty(Directory.GetFiles(directory));
        Assert.Equal(0, source.Subscribers);
        Assert.Equal(0, args.Operation.Subscribers);
    }

    [Theory]
    [InlineData("text/html", true)]
    [InlineData("application/octet-stream", false)]
    [InlineData("text/plain", false)]
    public async Task InvalidMimeOrSignatureCannotProducePdf(string mime, bool rejectedAtStart)
    {
        var source = new Source();
        await using var receiver = Create(source);
        var args = source.Start(mime: mime);
        await args.Deferral.Task.WaitAsync(TimeSpan.FromSeconds(2));
        if (rejectedAtStart)
        {
            Assert.True(args.Cancel);
            await Assert.ThrowsAsync<StatementExportException>(() => receiver.WaitAsync(default));
        }
        else
        {
            await File.WriteAllTextAsync(args.ResultFilePath, "<html>bank error</html>");
            args.Operation.SetState(ReceiptDownloadState.Completed);
            await Assert.ThrowsAsync<InvalidDataException>(() => receiver.WaitAsync(default));
        }
        Assert.Empty(Directory.GetFiles(directory));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InterruptedOrCancelledDownloadCleansUpAndNeverPublishes(bool cancel)
    {
        var source = new Source();
        await using var receiver = Create(source);
        var args = source.Start();
        await args.Deferral.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await File.WriteAllTextAsync(args.ResultFilePath, Pdf);
        using var cancellation = new CancellationTokenSource();
        var waiting = receiver.WaitAsync(cancellation.Token);
        if (cancel)
        {
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
            Assert.Equal(1, args.Operation.CancelCount);
        }
        else
        {
            args.Operation.SetState(ReceiptDownloadState.Interrupted);
            await Assert.ThrowsAsync<StatementExportException>(() => waiting);
        }
        Assert.Empty(Directory.GetFiles(directory));
        Assert.Equal(0, source.Subscribers);
    }

    [Fact]
    public async Task TimeoutReleasesListenerAndTemporaryFile()
    {
        var source = new Source();
        await using var receiver = Create(source, timeout: TimeSpan.FromMilliseconds(30));
        var error = await Assert.ThrowsAsync<StatementExportException>(() => receiver.WaitAsync(default));
        Assert.Contains("超时", error.Message);
        Assert.Empty(Directory.GetFiles(directory));
        Assert.Equal(0, source.Subscribers);
    }

    [Fact]
    public async Task DisposalDuringVerificationCompletesDeferralOnceWithoutLateClaim()
    {
        var source = new Source();
        var confirmation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var receiver = Create(source, (_, _) => confirmation.Task);
        var args = source.Start();
        await receiver.DisposeAsync();
        confirmation.SetResult(true);
        await args.Deferral.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(args.Handled);
        Assert.Equal(1, args.Completions);
        Assert.Empty(Directory.GetFiles(directory));
    }

    [Fact]
    public async Task DiagnosticsCoverDownloadOwnershipStateAndPublication()
    {
        var events = new List<string>();
        var source = new Source();
        await using var receiver = new WpfPsbcStatementDownload(
            source,
            StatementExportIdentity.CreatePsbcReceipt("Synthetic Company", "0001", 9),
            directory,
            (_, _) => Task.FromResult(true),
            diagnostics: (eventName, _) => events.Add(eventName));
        var args = source.Start(mime: "application/pdf");
        await args.Deferral.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await File.WriteAllTextAsync(args.ResultFilePath, Pdf);
        args.Operation.SetState(ReceiptDownloadState.Completed);

        await receiver.WaitAsync(default);

        Assert.Contains("psbc-download-listener-ready", events);
        Assert.Contains("psbc-download-starting", events);
        Assert.Contains("psbc-download-source-check", events);
        Assert.Contains("psbc-download-file-check", events);
        Assert.Contains("psbc-download-claimed", events);
        Assert.Contains("psbc-download-state", events);
        Assert.Contains("psbc-download-final-source-check", events);
        Assert.Contains("psbc-download-published", events);
    }

    [Fact]
    public void OtherBankOrReceiptIdentityIsRejected()
    {
        foreach (var identity in new[] {
            StatementExportIdentity.Create("Synthetic Company", "0001", 9),
            StatementExportIdentity.CreateReceipt("Synthetic Company", "0001", 9) })
            Assert.Throws<ArgumentException>(() => new WpfPsbcStatementDownload(
                new Source(), identity, directory, (_, _) => Task.FromResult(true)));
        Assert.Empty(Directory.GetFiles(directory));
    }

    private WpfPsbcStatementDownload Create(Source source,
        Func<string, CancellationToken, Task<bool>>? verify = null, TimeSpan? timeout = null) =>
        new(source, StatementExportIdentity.CreatePsbc("Synthetic Company", "0001", 9), directory,
            verify ?? ((_, _) => Task.FromResult(true)), timeout);

    public void Dispose() => Directory.Delete(directory, true);

    private sealed class Source : IReceiptDownloadSource
    {
        public event EventHandler<IReceiptDownloadStarting>? DownloadStarting;
        public int Subscribers => DownloadStarting?.GetInvocationList().Length ?? 0;
        public Starting Start(string uri = Blob, string mime = "")
        {
            var args = new Starting(new Operation(uri, mime));
            DownloadStarting?.Invoke(this, args);
            return args;
        }
        public void Dispose() { }
    }

    private sealed class Starting(Operation operation) : IReceiptDownloadStarting
    {
        public Operation Operation => operation;
        IReceiptDownloadOperation IReceiptDownloadStarting.Operation => operation;
        public string ResultFilePath { get; set; } = "synthetic-bank.pdf";
        public bool Handled { get; set; }
        public bool Cancel { get; set; }
        public int Deferrals { get; private set; }
        public int Completions { get; private set; }
        public TaskCompletionSource Deferral { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Action GetCompleteDeferral()
        {
            Deferrals++;
            return () => { Completions++; Deferral.TrySetResult(); };
        }
    }

    private sealed class Operation(string uri, string mime) : IReceiptDownloadOperation
    {
        public string Uri => uri;
        public string MimeType => mime;
        public ReceiptDownloadState State { get; private set; }
        public event EventHandler? StateChanged;
        public int Subscribers => StateChanged?.GetInvocationList().Length ?? 0;
        public int CancelCount { get; private set; }
        public void SetState(ReceiptDownloadState state) { State = state; StateChanged?.Invoke(this, EventArgs.Empty); }
        public void Cancel() { CancelCount++; SetState(ReceiptDownloadState.Interrupted); }
    }
}
