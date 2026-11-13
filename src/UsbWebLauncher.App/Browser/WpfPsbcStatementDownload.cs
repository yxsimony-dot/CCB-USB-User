using System.IO;

namespace UsbWebLauncher.App.Browser;

// Only raise this after correlating the exact blob with the active export.
internal sealed class PsbcOwnedDownloadException(string message) : Exception(message);

// PSBC generates an untyped blob on the parent page. The page must correlate the
// exact download anchor with this account's consumed "all PDF" and sort actions.
internal sealed class WpfPsbcStatementDownload : IStatementExportDownload
{
    private readonly IReceiptDownloadSource _source;
    private readonly Func<string, CancellationToken, Task<bool>> _verify;
    private readonly StatementPdfFile _file;
    private readonly TimeSpan _timeout;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly TaskCompletionSource _completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private IReceiptDownloadOperation? _download;
    private Task? _verification;
    private Action? _deferral;
    private bool _pending;
    private bool _disposed;

    internal WpfPsbcStatementDownload(IReceiptDownloadSource source, StatementExportIdentity identity,
        string directory, Func<string, CancellationToken, Task<bool>> verify, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(verify);
        if (identity.DocumentKind is not (ExportDocumentKind.Statement or ExportDocumentKind.ElectronicReceipt) ||
            identity.BankName != "邮储")
            throw new ArgumentException("下载命名必须属于本次邮储流水或回单。", nameof(identity));
        _source = source;
        _verify = verify;
        _timeout = timeout ?? TimeSpan.FromSeconds(90);
        _file = StatementPdfFile.Create(directory, identity);
        try { _source.DownloadStarting += OnStarting; }
        catch { Dispose(); throw; }
    }

    private void OnStarting(object? sender, IReceiptDownloadStarting args)
    {
        if (_disposed || _pending || _download is not null || _completed.Task.IsCompleted ||
            !ReferenceEquals(sender, _source) || args.Handled || args.Cancel) return;
        const string prefix = "blob:https://corpebank.psbc.com/";
        var uri = args.Operation.Uri;
        if (!uri.StartsWith(prefix, StringComparison.Ordinal) ||
            !Guid.TryParseExact(uri[prefix.Length..], "D", out _)) return;
        try
        {
            _pending = true;
            var complete = args.GetCompleteDeferral();
            var done = false;
            _deferral = () => { if (!done) { done = true; complete(); } };
            _verification = ClaimAsync(args, _deferral);
        }
        catch { _pending = false; Fail("无法接收邮储 PDF 下载，请重试。"); }
    }

    private async Task ClaimAsync(IReceiptDownloadStarting args, Action complete)
    {
        var verified = false;
        try
        {
            verified = await _verify(args.Operation.Uri, _lifetime.Token)
                .WaitAsync(TimeSpan.FromSeconds(5), _lifetime.Token);
            if (_disposed || !verified || args.Handled || args.Cancel) return;
            var mime = args.Operation.MimeType.Split(';')[0].Trim();
            // WebView may classify PSBC's untyped blob as text/plain. The exact
            // owned anchor, .pdf suffix and file signature remain mandatory.
            if ((!string.IsNullOrEmpty(mime) &&
                !mime.Equals("application/pdf", StringComparison.OrdinalIgnoreCase) &&
                !mime.Equals("text/plain", StringComparison.OrdinalIgnoreCase) &&
                !mime.Equals("application/octet-stream", StringComparison.OrdinalIgnoreCase)) ||
                !Path.GetExtension(args.ResultFilePath).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                args.Cancel = args.Handled = true;
                Fail("银行返回的邮储文件不是 PDF，已停止导出。");
                return;
            }
            _download = args.Operation;
            args.ResultFilePath = _file.TempPath;
            args.Handled = true;
            _download.StateChanged += OnStateChanged;
            OnStateChanged(_download, EventArgs.Empty);
        }
        catch (OperationCanceledException) when (_disposed) { }
        catch (PsbcOwnedDownloadException error)
        {
            if (!_disposed)
            {
                try { args.Cancel = args.Handled = true; } catch { }
                Fail(error.Message);
            }
        }
        catch
        {
            if (verified && !_disposed)
                try { args.Cancel = args.Handled = true; } catch { }
            Fail("无法核对邮储 PDF 下载来源，已停止导出。");
        }
        finally
        {
            try { complete(); } catch { }
            if (ReferenceEquals(_deferral, complete)) _deferral = null;
            _pending = false;
        }
    }

    private void OnStateChanged(object? sender, EventArgs args)
    {
        if (_disposed || _download is null || !ReferenceEquals(sender, _download)) return;
        try
        {
            if (_download.State == ReceiptDownloadState.Completed) _completed.TrySetResult();
            else if (_download.State == ReceiptDownloadState.Interrupted)
                Fail("邮储 PDF 下载中断，未继续后续账号，请重试。");
        }
        catch { Fail("无法确认邮储 PDF 下载完成。"); }
    }

    private void Fail(string message)
    {
        if (!_disposed) _completed.TrySetException(new StatementExportException(message));
    }

    public async Task<string> WaitAsync(CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        timeout.CancelAfter(_timeout);
        try
        {
            await _completed.Task.WaitAsync(timeout.Token);
            if (_download is null || !await _verify(_download.Uri, timeout.Token)
                    .WaitAsync(TimeSpan.FromSeconds(5), timeout.Token))
                throw new StatementExportException("邮储账户或查询结果已变化，PDF 未保存，已停止导出。");
            return await _file.CompleteAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested && !_disposed)
        {
            Dispose();
            throw new StatementExportException("等待邮储 PDF 下载超时，未继续后续账号，请查看银行页面。");
        }
        catch (PsbcOwnedDownloadException error)
        {
            Dispose();
            throw new StatementExportException(error.Message);
        }
        catch { Dispose(); throw; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _lifetime.Cancel();
        try { _source.DownloadStarting -= OnStarting; } catch { }
        try { _deferral?.Invoke(); } catch { }
        _deferral = null;
        if (_download is not null)
        {
            try { _download.StateChanged -= OnStateChanged; } catch { }
            try { if (_download.State == ReceiptDownloadState.InProgress) _download.Cancel(); } catch { }
        }
        try { _source.Dispose(); } catch { }
        _file.Dispose();
        _completed.TrySetCanceled();
        if (_completed.Task.IsFaulted) _ = _completed.Task.Exception;
    }

    public async ValueTask DisposeAsync()
    {
        Dispose();
        if (_verification is not null)
            try { await _verification.WaitAsync(TimeSpan.FromSeconds(1)); } catch { }
        for (var attempt = 0; attempt < 10 && File.Exists(_file.TempPath); attempt++)
        {
            await Task.Delay(100);
            _file.Dispose();
        }
        _lifetime.Dispose();
    }
}
