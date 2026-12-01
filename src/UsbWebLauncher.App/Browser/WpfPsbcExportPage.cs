using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace UsbWebLauncher.App.Browser;

internal sealed class WpfPsbcExportPage(WebView2 browser)
{
    private static readonly string Script = LoadScript();
    private static readonly string QueryScript = LoadScript("PsbcDetailQuery.js");
    private static readonly string ReceiptScript = LoadScript("PsbcReceiptQuery.js");

    public async Task<PsbcDetailQueryReply> QueryAsync(PsbcDetailQueryRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (browser.CoreWebView2 is not { } core ||
            !Uri.TryCreate(core.Source, UriKind.Absolute, out var page) ||
            page.Scheme != "https" || page.Host != "corpebank.psbc.com" || page.Port != 443 ||
            page.UserInfo.Length != 0 || page.AbsolutePath != "/" || page.Query.Length != 0)
        {
            WriteQueryDiagnostic(request, new("unsupported"));
            return new("unsupported");
        }
        var payload = JsonSerializer.Serialize(new
        {
            operation = request.Operation, runId = request.RunId,
            startDate = request.StartDate, endDate = request.EndDate, accountIndex = request.AccountIndex,
            downloadUri = request.DownloadUri,
            expiresAt = DateTimeOffset.UtcNow.AddSeconds(3).ToUnixTimeMilliseconds()
        });
        var json = await core.ExecuteScriptAsync("(" + (request.Receipt ? ReceiptScript : QueryScript) +
            ")(" + payload + ")").WaitAsync(token);
        using var parsed = JsonDocument.Parse(json);
        var root = parsed.RootElement;
        PsbcDetailQueryReply reply = root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.String &&
            root.TryGetProperty("accountCount", out var count) && count.TryGetInt32(out var number)
                ? new(status.GetString() ?? "failed", number,
                    ReadString(root, "companyName"), ReadString(root, "accountLast4"),
                    root.TryGetProperty("downloadOwned", out var owned) && owned.ValueKind == JsonValueKind.True,
                    ReadString(root, "failureReason"), ReadString(root, "downloadStage")) : new("failed");
        WriteQueryDiagnostic(request, reply);
        return reply;
    }

    private static string? ReadString(JsonElement root, string property) =>
        root.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    public async Task DownloadPdfAsync(PsbcDetailQueryRequest request, PsbcDetailQueryReply result,
        int month, string directory, CancellationToken token, Action<string>? progress = null)
    {
        var identity = request.Receipt
            ? StatementExportIdentity.CreatePsbcReceipt(result.CompanyName!, result.AccountLast4!, month)
            : StatementExportIdentity.CreatePsbc(result.CompanyName!, result.AccountLast4!, month);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(120));
        var core = browser.CoreWebView2;
        string? downloadStage = null;
        var fileStarted = false;
        Task permissionCheck = Task.CompletedTask;
        async Task CheckPermissionAsync(CoreWebView2PermissionRequestedEventArgs args)
        {
            using var deferral = args.GetDeferral();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                var check = await WaitForDownloadPermissionAsync(
                    cancellation => QueryAsync(request with { Operation = "validate-pdf-permission" }, cancellation),
                    deadline.Token);
                if (args.Handled || args.State != CoreWebView2PermissionState.Default)
                {
                    CertificateLoginDiagnostics.Write("psbc-download-permission-result", new
                    {
                        AlreadyDecided = true,
                        Allowed = args.State == CoreWebView2PermissionState.Allow,
                        CheckStatus = check.Status
                    });
                    return;
                }
                args.SavesInProfile = false;
                args.State = !deadline.IsCancellationRequested && check.Status == "pdf-permission-ready" &&
                    check.CompanyName == result.CompanyName && check.AccountLast4 == result.AccountLast4
                    ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
                args.Handled = true;
                CertificateLoginDiagnostics.Write("psbc-download-permission-result", new
                {
                    AlreadyDecided = false,
                    Allowed = args.State == CoreWebView2PermissionState.Allow,
                    CheckStatus = check.Status,
                    IdentityMatched = check.CompanyName == result.CompanyName &&
                        check.AccountLast4 == result.AccountLast4,
                    TimedOut = deadline.IsCancellationRequested
                });
            }
            catch
            {
                if (!args.Handled && args.State == CoreWebView2PermissionState.Default)
                {
                    args.SavesInProfile = false;
                    args.State = CoreWebView2PermissionState.Deny;
                    args.Handled = true;
                }
                CertificateLoginDiagnostics.Write("psbc-download-permission-result", new
                {
                    AlreadyDecided = false,
                    Allowed = false,
                    CheckStatus = "exception",
                    TimedOut = deadline.IsCancellationRequested
                });
            }
        }
        void OnPermissionRequested(object? sender, CoreWebView2PermissionRequestedEventArgs args)
        {
            var expectedKind =
                args.PermissionKind == CoreWebView2PermissionKind.MultipleAutomaticDownloads;
            var expectedOrigin = Uri.TryCreate(args.Uri, UriKind.Absolute, out var origin) &&
                origin.Scheme == "https" && origin.Host == "corpebank.psbc.com" && origin.Port == 443 &&
                origin.UserInfo.Length == 0;
            CertificateLoginDiagnostics.Write("psbc-download-permission-requested", new
            {
                ExpectedKind = expectedKind,
                ExpectedOrigin = expectedOrigin,
                AlreadyHandled = args.Handled,
                DefaultState = args.State == CoreWebView2PermissionState.Default,
                PreviousCheckCompleted = permissionCheck.IsCompleted,
                TimedOut = timeout.IsCancellationRequested
            });
            if (!expectedKind ||
                args.Handled || args.State != CoreWebView2PermissionState.Default ||
                !permissionCheck.IsCompleted || timeout.IsCancellationRequested ||
                !expectedOrigin) return;
            permissionCheck = CheckPermissionAsync(args);
        }
        core.PermissionRequested += OnPermissionRequested;
        try
        {
            await using var download = new WpfPsbcStatementDownload(
                new WebViewDownloadSource(browser.CoreWebView2), identity, directory, async (uri, cancellation) =>
                {
                    while (true)
                    {
                        var check = await QueryAsync(request with
                        {
                            Operation = "validate-pdf-download", DownloadUri = uri
                        }, cancellation);
                        if (check.Status != "waiting")
                        {
                            var verified = check.Status == "pdf-verified" && check.CompanyName == result.CompanyName &&
                                check.AccountLast4 == result.AccountLast4;
                            if (!verified && check.DownloadOwned)
                                throw new PsbcOwnedDownloadException(DownloadFailureMessage(check.FailureReason));
                            return verified;
                        }
                        await Task.Delay(150, cancellation);
                    }
                }, diagnostics: CertificateLoginDiagnostics.Write);
            using var menu = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            menu.CancelAfter(TimeSpan.FromSeconds(request.Receipt ? 90 : 20));
            while (true)
            {
                var step = await QueryAsync(request with { Operation = "download-pdf" }, menu.Token);
                if (request.Receipt && step.DownloadStage != downloadStage)
                {
                    downloadStage = step.DownloadStage;
                    progress?.Invoke($"邮储回单：{DownloadStageMessage(downloadStage)}...");
                }
                if (step.Status == "pdf-started") { fileStarted = true; break; }
                if (step.Status != "waiting")
                    throw new StatementExportException(step.Status == "pdf-limit"
                        ? (request.Receipt ? "当前邮储账号超过 2000 条回单，请使用银行异步批量下载，已停止操作。"
                            : "当前邮储账号超过 1000 条明细，请使用银行高级明细查询下载，已停止操作。")
                        : request.Receipt
                            ? $"邮储回单操作未生效（{DownloadStageMessage(downloadStage)}），已停止，请查看银行页面。"
                            : "未能确认邮储 PDF 下载菜单或确认窗口，已停止，请查看银行页面。");
                await Task.Delay(250, menu.Token);
            }
            await download.WaitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            CertificateLoginDiagnostics.Write("psbc-download-timeout", new
            {
                Receipt = request.Receipt,
                FileStarted = fileStarted,
                DownloadStage = downloadStage
            });
            throw new StatementExportException(request.Receipt
                ? $"邮储回单等待超时（{(fileStarted ? "保存下载文件" : DownloadStageMessage(downloadStage))}），未继续后续账号，请查看银行页面。"
                : "等待邮储 PDF 下载超时，未继续后续账号，请查看银行页面。");
        }
        catch (InvalidDataException)
        {
            throw new StatementExportException("银行返回的文件不是有效 PDF，文件未保存，已停止操作。");
        }
        finally
        {
            core.PermissionRequested -= OnPermissionRequested;
            timeout.Cancel();
            await permissionCheck;
        }
    }

    internal static async Task<PsbcDetailQueryReply> WaitForDownloadPermissionAsync(
        Func<CancellationToken, Task<PsbcDetailQueryReply>> check, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var reply = await check(token).WaitAsync(token);
            token.ThrowIfCancellationRequested();
            if (reply.Status != "waiting") return reply;
            // The bank may click its download anchor before the loading overlay disappears.
            // Keep the permission deferral open until validation settles or its deadline expires.
            await Task.Delay(150, token);
        }
    }

    private static void WriteQueryDiagnostic(
        PsbcDetailQueryRequest request,
        PsbcDetailQueryReply reply) =>
        CertificateLoginDiagnostics.Write("psbc-export-query", new
        {
            request.Operation,
            request.Receipt,
            reply.Status,
            reply.FailureReason,
            reply.DownloadStage,
            reply.DownloadOwned
        });

    private static string DownloadStageMessage(string? stage) => stage switch
    {
        "download-menu" => "打开 PDF 下载菜单",
        "download-dialog" => "等待下载回单弹窗",
        "download-order" => "选择并核对下载顺序",
        "download-confirm" => "点击确定并等待弹窗关闭",
        "download-file" => "等待银行生成回单 PDF",
        "loading" => "等待银行加载遮罩消失",
        "account-control" or "account" or "account-filters" => "核对回单账号",
        "date-control" or "dates" => "核对回单日期",
        "query-result" => "核对回单查询结果",
        _ => "核对下载页面"
    };

    private static string DownloadFailureMessage(string? reason)
    {
        var stage = reason switch
        {
            "page" => "页面或弹窗",
            "account-control" => "账号控件",
            "account" => "账号归属",
            "date-control" => "日期控件",
            "account-filters" => "账号或筛选条件",
            "dates" => "查询日期",
            "query-result" => "查询结果",
            "download-result" => "回单列表或下载来源",
            _ => "任务状态"
        };
        return $"邮储回单下载校验失败（{stage}），未保存或自动命名，已停止任务，请重试。";
    }

    public async Task CaptureEmptyAsync(PsbcDetailQueryRequest request, PsbcDetailQueryReply result,
        int month, string directory, CancellationToken token)
    {
        var identity = StatementExportIdentity.CreatePsbc(result.CompanyName!, result.AccountLast4!, month);
        var owner = Window.GetWindow(browser) ??
            throw new StatementExportException("未找到银行窗口，无法保存邮储无数据截图。");
        var originalState = owner.WindowState;
        var originalZoom = browser.ZoomFactor;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var captureToken = timeout.Token;
        try
        {
            owner.WindowState = WindowState.Maximized;
            var ready = false;
            for (var attempt = 0; attempt < 7; attempt++)
            {
                browser.ZoomFactor = Math.Max(0.5, Math.Min(originalZoom, 1.0) - attempt * 0.1);
                await owner.Dispatcher.InvokeAsync(() => { },
                    System.Windows.Threading.DispatcherPriority.ApplicationIdle).Task.WaitAsync(captureToken);
                await Task.Delay(200, captureToken);
                var positioned = await QueryAsync(request with { Operation = "prepare-empty-screenshot" }, captureToken);
                if (positioned.Status != "screenshot-positioned") throw ScreenshotChanged();
                await Task.Delay(200, captureToken);
                var check = await QueryAsync(request with { Operation = "validate-empty-screenshot" }, captureToken);
                if (check.Status == "screenshot-ready" &&
                    check.CompanyName == result.CompanyName && check.AccountLast4 == result.AccountLast4)
                {
                    ready = true;
                    break;
                }
                if (check.Status != "screenshot-too-large") throw ScreenshotChanged();
            }
            if (!ready)
                throw new StatementExportException("账号、日期和无数据面板未能完整显示，邮储截图未保存，请扩大窗口后重试。");

            using var file = StatementPngFile.Create(directory, identity);
            await using (var stream = new FileStream(file.TempPath, FileMode.Create, FileAccess.Write,
                FileShare.None, 64 * 1024, useAsync: true))
            {
                // Capture only the bank viewport, never launcher controls or the desktop.
                await browser.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
                captureToken.ThrowIfCancellationRequested();
                await stream.FlushAsync(captureToken);
            }
            var final = await QueryAsync(request with { Operation = "validate-empty-screenshot" }, captureToken);
            if (final.Status != "screenshot-ready" || final.CompanyName != result.CompanyName ||
                final.AccountLast4 != result.AccountLast4) throw ScreenshotChanged();
            await file.CompleteAsync(captureToken);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new StatementExportException("邮储无数据截图超时，未继续查询后续账号。");
        }
        finally
        {
            try
            {
                if (!owner.Dispatcher.HasShutdownStarted)
                {
                    browser.ZoomFactor = originalZoom;
                    owner.WindowState = originalState;
                }
            }
            catch (InvalidOperationException) { }
        }
    }

    private static StatementExportException ScreenshotChanged() =>
        new("邮储查询结果或页面状态已变化，无数据截图未保存，请重试。");

    public async Task<string> ExecuteAsync(string operation, string runId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (browser.CoreWebView2 is not { } core ||
            !Uri.TryCreate(core.Source, UriKind.Absolute, out var page) ||
            page.Scheme != "https" || page.Host != "corpebank.psbc.com" || page.Port != 443 ||
            page.UserInfo.Length != 0 || page.AbsolutePath != "/" || page.Query.Length != 0)
        {
            WriteNavigationDiagnostic(operation, "unsupported");
            return "unsupported";
        }
        var request = JsonSerializer.Serialize(new
        {
            operation, runId, expiresAt = DateTimeOffset.UtcNow.AddSeconds(3).ToUnixTimeMilliseconds()
        });
        var json = await core.ExecuteScriptAsync("(" + Script + ")(" + request + ")").WaitAsync(token);
        using var parsed = JsonDocument.Parse(json);
        var result = parsed.RootElement.ValueKind == JsonValueKind.Object &&
            parsed.RootElement.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.String
            ? status.GetString() ?? "failed" : "failed";
        WriteNavigationDiagnostic(operation, result, parsed.RootElement.ValueKind == JsonValueKind.Object
            ? ReadString(parsed.RootElement, "stage") : null);
        return result;
    }

    private static void WriteNavigationDiagnostic(string operation, string status, string? stage = null) =>
        CertificateLoginDiagnostics.Write("psbc-export-navigation", new { operation, status, stage });

    private static string LoadScript(string name = "PsbcExportNavigation.js")
    {
        using var stream = typeof(WpfPsbcExportPage).Assembly.GetManifestResourceStream(
            "UsbWebLauncher.App.Browser." + name) ?? throw new InvalidOperationException();
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
