using System.IO;
using Microsoft.Web.WebView2.Wpf;
using UsbWebLauncher.App.Configuration;

namespace UsbWebLauncher.App.Browser;

internal sealed class WpfDocumentsExporter : IAsyncDisposable
{
    private readonly DownloadDirectorySettings _settings;
    private readonly WpfStatementExporter _statement;
    private readonly WpfReceiptExporter _receipt;
    private readonly WebView2 _browser;
    private readonly BankFlowKind _bank;
    private readonly CancellationTokenSource _lifetime = new();
    private Task? _active;
    private bool _disposed;
    public event EventHandler? StateChanged;
    public bool IsBusy { get; private set; }
    public string? Message { get; private set; }

    public WpfDocumentsExporter(WebView2 browser, DownloadDirectorySettings settings,
        BankFlowKind bank = BankFlowKind.ChinaConstructionBank)
    {
        _browser = browser;
        _bank = bank;
        _settings = settings;
        _statement = new(browser);
        _receipt = new(browser);
        _statement.StateChanged += OnChildStateChanged;
        _receipt.StateChanged += OnChildStateChanged;
    }

    public Task ExportAsync(int month, CancellationToken token)
    {
        if (_disposed || IsBusy) return Task.CompletedTask;
        IsBusy = true;
        _active = RunAsync(month, token);
        return _active;
    }

    private async Task RunAsync(int month, CancellationToken token)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        try
        {
            linked.Token.ThrowIfCancellationRequested();
            if (_bank == BankFlowKind.PostalSavingsBank)
            {
                var selectedMonth = StatementExportMonth.Create(DateTime.Now, month);
                var directory = _settings.GetWritableDirectory();
                await Task.Yield();
                var page = new WpfPsbcExportPage(_browser);
                await new PsbcExportNavigation(page.ExecuteAsync).OpenAsync(Publish, linked.Token);
                var screenshots = 0;
                var pdfs = 0;
                var receipts = new PsbcReceiptQueryResult(0, 0);
                var count = await new PsbcDetailQuery(page.QueryAsync, captureEmpty: async (request, result, cancellation) =>
                {
                    await page.CaptureEmptyAsync(request, result, month, directory, cancellation);
                    screenshots++;
                }, downloadPdf: async (request, result, cancellation) =>
                {
                    await page.DownloadPdfAsync(request, result, month, directory, cancellation);
                    pdfs++;
                }, afterStatements: async (request, savedCount, cancellation) =>
                {
                    receipts = await new PsbcReceiptQuery(page.QueryAsync,
                        ct => new PsbcExportNavigation(page.ExecuteAsync).OpenAsync(Publish, ct, receipts: true),
                        (current, result, ct) => page.DownloadPdfAsync(current, result, month, directory, ct, Publish))
                        .ExportAsync(request, savedCount, Publish, cancellation);
                }).QueryAsync(selectedMonth, Publish, linked.Token);
                Publish($"已完成 {count} 个邮储账号的 {selectedMonth.Year} 年 {month} 月查询，" +
                    $"已保存 {pdfs} 份流水 PDF、{screenshots} 张无数据截图、{receipts.Saved} 份回单 PDF 到下载目录。" +
                    (receipts.Empty > 0 ? $"另有 {receipts.Empty} 个账户无回单，已跳过。" : ""));
                return;
            }
            // Both stages share exactly one year/month/directory snapshot. Each
            // child retains its own bounded timeout, so stage two gets its full budget.
            var context = ExportBatchContext.Create(DateTime.Now, month, _settings.GetWritableDirectory());
            await Task.Yield();
            var coordinator = new DocumentsExportCoordinator(_statement.ExportAsync, _receipt.ExportAsync);
            var result = await coordinator.ExportAsync(context, Publish, linked.Token);
            Publish(result.Message);
        }
        catch (OperationCanceledException) { Publish("导出已取消。"); }
        catch (StatementExportException error) { Publish(error.Message); }
        catch (InvalidOperationException) { Publish("当前月份尚未到达，请选择本年当前月份或之前的月份。"); }
        catch (IOException) { Publish("无法使用下载目录，请检查目录和磁盘空间，或点击“下载目录”重新选择。"); }
        catch (UnauthorizedAccessException) { Publish("无法写入下载目录，请检查权限或点击“下载目录”重新选择。"); }
        catch { Publish("导出未完成，请查看银行页面后重试。"); }
        finally { IsBusy = false; NotifyState(); }
    }

    private void OnChildStateChanged(object? sender, EventArgs args)
    {
        if (_statement.IsBusy && ReferenceEquals(sender, _statement)) Publish("流水（1/2）：" + _statement.Message);
        else if (_receipt.IsBusy && ReferenceEquals(sender, _receipt)) Publish("回单（2/2）：" + _receipt.Message);
        // Child completion must not unlock the outer command or replace the final summary.
    }

    private void Publish(string message) { Message = message; NotifyState(); }

    private void NotifyState()
    {
        // Progress display failures must not erase a saved file or skip cleanup.
        try { StateChanged?.Invoke(this, EventArgs.Empty); } catch { }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _lifetime.Cancel();
        try { if (_active is not null) await _active; }
        finally
        {
            _statement.StateChanged -= OnChildStateChanged;
            _receipt.StateChanged -= OnChildStateChanged;
            try { await _statement.DisposeAsync(); }
            finally
            {
                try { await _receipt.DisposeAsync(); }
                finally { _lifetime.Dispose(); }
            }
        }
    }
}
