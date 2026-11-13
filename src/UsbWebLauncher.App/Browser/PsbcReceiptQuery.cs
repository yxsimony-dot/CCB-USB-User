namespace UsbWebLauncher.App.Browser;

public sealed record PsbcReceiptQueryResult(int Saved, int Empty);

public sealed class PsbcReceiptQuery(
    Func<PsbcDetailQueryRequest, CancellationToken, Task<PsbcDetailQueryReply>> execute,
    Func<CancellationToken, Task> navigate,
    Func<PsbcDetailQueryRequest, PsbcDetailQueryReply, CancellationToken, Task> download,
    Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    public async Task<PsbcReceiptQueryResult> ExportAsync(PsbcDetailQueryRequest statements, int expectedCount,
        Action<string> progress, CancellationToken token)
    {
        var request = statements with { Operation = "prepare", AccountIndex = -1, Receipt = true };
        var saved = 0;
        var empty = 0;
        try
        {
            var ready = await StepAsync(request, "accounts-ready", token);
            if (expectedCount < 1 || ready.AccountCount != expectedCount)
                throw new StatementExportException("邮储回单账户与本次已保存流水不一致，已停止操作。");
            await navigate(token);
            for (var index = 0; index < expectedCount; index++)
            {
                token.ThrowIfCancellationRequested();
                var current = request with { Operation = "query-account", AccountIndex = index };
                progress($"正在查询邮储第 {index + 1}/{expectedCount} 个账户的电子回单...");
                var result = await StepAsync(current, "query-result", token);
                if (result.AccountCount != expectedCount)
                    throw new StatementExportException("邮储回单账户列表发生变化，已停止操作。");
                if (result.Status == "query-empty")
                {
                    await StepAsync(current with { Operation = "empty-skipped" }, "query-complete", token);
                    empty++;
                    progress($"邮储第 {index + 1}/{expectedCount} 个账户没有回单，已跳过。");
                }
                else
                {
                    progress($"正在下载邮储第 {index + 1}/{expectedCount} 个账户的全部回单 PDF...");
                    await download(current, result, token).WaitAsync(token);
                    token.ThrowIfCancellationRequested();
                    await StepAsync(current with { Operation = "pdf-saved" }, "query-complete", token);
                    saved++;
                }
            }
            return new(saved, empty);
        }
        finally
        {
            try { await execute(request with { Operation = "dispose" }, CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(2)); }
            catch { }
        }
    }

    private async Task<PsbcDetailQueryReply> StepAsync(
        PsbcDetailQueryRequest request, string expected, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        try
        {
            while (true)
            {
                timeout.Token.ThrowIfCancellationRequested();
                var result = await execute(request, timeout.Token).WaitAsync(timeout.Token);
                timeout.Token.ThrowIfCancellationRequested();
                if (result.Status == expected ||
                    (expected == "query-result" && result.Status is "query-data" or "query-empty")) return result;
                if (result.Status != "waiting")
                    throw new StatementExportException(result.Status switch
                    {
                        "pdf-limit" => "当前邮储账号超过 2000 条回单，请使用银行异步批量下载，已停止操作。",
                        "account-missing" => "回单页面未找到本次流水对应的完整账号，已停止操作。",
                        "bank-error" => "邮储回单查询异常，已停止，请查看银行提示。",
                        "date-rejected" => "邮储回单日期未按所选月份生效，已停止操作。",
                        _ => "邮储回单页面或账户状态发生变化，已停止，请查看银行页面后重试。"
                    });
                await (delay ?? Task.Delay)(TimeSpan.FromMilliseconds(350), timeout.Token);
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new StatementExportException("等待邮储回单查询超时，已停止，未继续后续账户。");
        }
    }
}
