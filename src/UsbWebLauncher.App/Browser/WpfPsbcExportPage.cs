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

    public async Task<PsbcDetailQueryReply> QueryAsync(PsbcDetailQueryRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (browser.CoreWebView2 is not { } core ||
            !Uri.TryCreate(core.Source, UriKind.Absolute, out var page) ||
            page.Scheme != "https" || page.Host != "corpebank.psbc.com" || page.Port != 443 ||
            page.UserInfo.Length != 0 || page.AbsolutePath != "/" || page.Query.Length != 0)
            return new("unsupported");
        var payload = JsonSerializer.Serialize(new
        {
            operation = request.Operation, runId = request.RunId,
            startDate = request.StartDate, endDate = request.EndDate, accountIndex = request.AccountIndex,
            expiresAt = DateTimeOffset.UtcNow.AddSeconds(3).ToUnixTimeMilliseconds()
        });
        var json = await core.ExecuteScriptAsync("(" + QueryScript + ")(" + payload + ")").WaitAsync(token);
        using var parsed = JsonDocument.Parse(json);
        var root = parsed.RootElement;
        return root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.String &&
            root.TryGetProperty("accountCount", out var count) && count.TryGetInt32(out var number)
                ? new(status.GetString() ?? "failed", number,
                    ReadString(root, "companyName"), ReadString(root, "accountLast4")) : new("failed");
    }

    private static string? ReadString(JsonElement root, string property) =>
        root.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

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
            return "unsupported";
        var request = JsonSerializer.Serialize(new
        {
            operation, runId, expiresAt = DateTimeOffset.UtcNow.AddSeconds(3).ToUnixTimeMilliseconds()
        });
        var json = await core.ExecuteScriptAsync("(" + Script + ")(" + request + ")").WaitAsync(token);
        using var parsed = JsonDocument.Parse(json);
        return parsed.RootElement.ValueKind == JsonValueKind.Object &&
            parsed.RootElement.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.String
            ? status.GetString() ?? "failed" : "failed";
    }

    private static string LoadScript(string name = "PsbcExportNavigation.js")
    {
        using var stream = typeof(WpfPsbcExportPage).Assembly.GetManifestResourceStream(
            "UsbWebLauncher.App.Browser." + name) ?? throw new InvalidOperationException();
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
