namespace UsbWebLauncher.App.Browser;

public sealed record PsbcDetailQueryRequest(
    string Operation, string RunId, string StartDate, string EndDate, int AccountIndex = -1,
    string? DownloadUri = null, bool Receipt = false);

public sealed record PsbcDetailQueryReply(
    string Status, int AccountCount = 0, string? CompanyName = null, string? AccountLast4 = null,
    bool DownloadOwned = false, string? FailureReason = null, string? DownloadStage = null);

public sealed class PsbcDetailQuery(
    Func<PsbcDetailQueryRequest, CancellationToken, Task<PsbcDetailQueryReply>> execute,
    Func<TimeSpan, CancellationToken, Task>? delay = null,
    Func<PsbcDetailQueryRequest, PsbcDetailQueryReply, CancellationToken, Task>? captureEmpty = null,
    Func<PsbcDetailQueryRequest, PsbcDetailQueryReply, CancellationToken, Task>? downloadPdf = null,
    Func<PsbcDetailQueryRequest, int, CancellationToken, Task>? afterStatements = null)
{
    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;

    public async Task<int> QueryAsync(StatementExportMonth month, Action<string> progress, CancellationToken token)
    {
        var request = new PsbcDetailQueryRequest("prepare", Guid.NewGuid().ToString("N"),
            month.StartDate, month.EndDate);
        try
        {
            progress("正在准备邮储账号列表和查询日期控件...");
            var ready = await StepAsync(request, "accounts-ready", token);
            if (ready.AccountCount is < 1 or > 1000)
                throw new StatementExportException("未找到可查询的邮储账号，已停止操作。");
            var savedPdfs = 0;
            for (var index = 0; index < ready.AccountCount; index++)
            {
                token.ThrowIfCancellationRequested();
                progress($"正在查询邮储第 {index + 1}/{ready.AccountCount} 个账号（{month.Year} 年 {month.Month} 月）...");
                var result = await StepAsync(request with { Operation = "query-account", AccountIndex = index },
                    "query-complete", token);
                if (result.AccountCount != ready.AccountCount)
                    throw new StatementExportException("邮储账号列表发生变化，已停止操作，请重试。");
                if (result.Status == "query-empty")
                {
                    if (captureEmpty is null)
                        throw new StatementExportException("邮储无数据截图功能不可用，已停止操作。");
                    var current = request with { Operation = "query-account", AccountIndex = index };
                    progress($"邮储第 {index + 1}/{ready.AccountCount} 个账号无数据，正在保存截图...");
                    await captureEmpty(current, result, token).WaitAsync(token);
                    await StepAsync(current with { Operation = "empty-saved" }, "query-complete", token);
                    progress($"邮储第 {index + 1}/{ready.AccountCount} 个账号的无数据截图已保存到下载目录。");
                }
                else if (result.Status == "query-data")
                {
                    if (downloadPdf is null)
                        throw new StatementExportException("邮储流水 PDF 下载功能不可用，已停止操作。");
                    var current = request with { Operation = "query-account", AccountIndex = index };
                    progress($"邮储第 {index + 1}/{ready.AccountCount} 个账号有数据，正在下载全部流水 PDF...");
                    await downloadPdf(current, result, token).WaitAsync(token);
                    token.ThrowIfCancellationRequested();
                    await StepAsync(current with { Operation = "pdf-saved" }, "query-complete", token);
                    savedPdfs++;
                    progress($"邮储第 {index + 1}/{ready.AccountCount} 个账号的流水 PDF 已保存到下载目录。");
                }
            }
            token.ThrowIfCancellationRequested();
            if (savedPdfs > 0 && afterStatements is not null)
                await afterStatements(request, savedPdfs, token).WaitAsync(token);
            return ready.AccountCount;
        }
        finally
        {
            try
            {
                await execute(request with { Operation = "dispose" }, CancellationToken.None)
                    .WaitAsync(TimeSpan.FromSeconds(2));
            }
            catch { }
        }
    }

    private async Task<PsbcDetailQueryReply> StepAsync(
        PsbcDetailQueryRequest request, string expected, CancellationToken token)
    {
        using var phase = CancellationTokenSource.CreateLinkedTokenSource(token);
        phase.CancelAfter(TimeSpan.FromSeconds(90));
        try
        {
            while (true)
            {
                phase.Token.ThrowIfCancellationRequested();
                var result = await execute(request, phase.Token).WaitAsync(phase.Token);
                phase.Token.ThrowIfCancellationRequested();
                if (result.Status == expected ||
                    (expected == "query-complete" && request.Operation == "query-account" &&
                        result.Status is "query-empty" or "query-data")) return result;
                if (result.Status != "waiting")
                    throw new StatementExportException(result.Status switch
                    {
                        "no-accounts" => "未找到可查询的邮储账号，已停止操作。",
                        "currency-required" => "当前账号的币种无法自动确认，已停止，请查看银行页面。",
                        "date-control-unavailable" => "未识别到邮储明细查询日期控件，已停止，请反馈当前页面截图。",
                        "date-container-missing" => "未找到邮储起止日期区域（D01），已停止，请反馈截图。",
                        "date-container-ambiguous" => "邮储起止日期区域不唯一（D02），已停止，请反馈截图。",
                        "date-owner-unavailable" => "未识别到邮储日期区域的组件（D03），已停止，请反馈截图。",
                        "date-picker-count" => "邮储起止日期框数量不符（D04），已停止，请反馈截图。",
                        "date-picker-owner-unavailable" => "未识别到邮储日期输入框的组件（D05），已停止，请反馈截图。",
                        "date-control-changed" => "邮储日期组件已被替换（D06），已停止，请重试。",
                        "date-handler-unavailable" => "邮储日期变更接口不匹配（D07），已停止，请反馈截图。",
                        "date-rejected" => "邮储查询日期未能按所选月份生效，已停止操作。",
                        "bank-error" => "邮储页面提示查询异常，已停止，请查看银行页面。",
                        "pdf-limit" => "当前邮储账号超过 1000 条明细，银行要求使用高级明细查询下载，已停止，未继续后续账号。",
                        _ => "邮储账号或查询页面状态发生变化，已停止操作，请查看页面后重试。"
                    });
                await _delay(TimeSpan.FromMilliseconds(350), phase.Token);
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new StatementExportException("等待邮储账号或查询结果超时，已停止，未继续查询后续账号。");
        }
    }
}
