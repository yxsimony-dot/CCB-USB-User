namespace UsbWebLauncher.App.Browser;

public sealed class PsbcExportNavigation(
    Func<string, string, CancellationToken, Task<string>> execute,
    Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;

    public async Task OpenAsync(Action<string> progress, CancellationToken token, bool receipts = false)
    {
        var runId = Guid.NewGuid().ToString("N");
        try
        {
            progress("正在点击邮储顶部首页...");
            await StepAsync("ensure-home", "home-ready", runId, token);
            progress(receipts ? "正在打开账户管理中的电子回单打印..." : "正在打开账户管理中的明细查询...");
            await StepAsync(receipts ? "open-receipts" : "open-details",
                receipts ? "receipts-ready" : "details-ready", runId, token);
        }
        finally
        {
            try { await execute("dispose", runId, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2)); }
            catch { }
        }
    }

    private async Task StepAsync(string operation, string expected, string runId, CancellationToken token)
    {
        using var phase = CancellationTokenSource.CreateLinkedTokenSource(token);
        phase.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            while (true)
            {
                phase.Token.ThrowIfCancellationRequested();
                var status = await execute(operation, runId, phase.Token);
                phase.Token.ThrowIfCancellationRequested();
                if (status == expected) return;
                if (status != "waiting")
                    throw new StatementExportException(status == "unsupported"
                        ? "请先登录邮储企业网银，再点击导出流水和回单。"
                        : operation == "ensure-home"
                            ? "未能确认邮储顶部首页，请查看银行页面后重试。"
                            : "未能确认账户管理中的查询入口，请查看银行页面后重试。");
                await _delay(TimeSpan.FromMilliseconds(350), phase.Token);
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new StatementExportException(operation == "ensure-home"
                ? "等待邮储首页超时，已停止操作。"
                : "等待邮储查询页面超时，已停止操作。");
        }
    }
}
