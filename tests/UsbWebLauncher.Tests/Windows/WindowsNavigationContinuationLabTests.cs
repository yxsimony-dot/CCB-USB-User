using System.Text;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Xunit.Abstractions;

namespace UsbWebLauncher.Tests.Windows;

public sealed class WindowsNavigationContinuationLabTests(ITestOutputHelper output)
{
    [NavigationLabFact]
    [Trait("Category", "Hardware")]
    public async Task TimerNavigations_RecordNativeGestureFlags()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(new Action(async () =>
            {
                try
                {
                    await RunAsync(deadline.Token);
                    completion.TrySetResult();
                }
                catch (Exception exception) { completion.TrySetException(exception); }
                finally { dispatcher.InvokeShutdown(); }
            }));
            Dispatcher.Run();
        }) { IsBackground = true, Name = "Offline navigation lab" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        try { await completion.Task.WaitAsync(TimeSpan.FromSeconds(50)); }
        finally
        {
            deadline.Cancel();
            Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
        }
    }

    private async Task RunAsync(CancellationToken token)
    {
        var profile = Path.Combine(Path.GetTempPath(), "UsbWebLauncher-NavigationLab", Guid.NewGuid().ToString("N"));
        using var view = new WebView2();
        var window = new Window
        {
            Title = "USB Web Launcher - Offline Navigation Lab",
            Width = 320, Height = 180, Content = view, ShowActivated = false, ShowInTaskbar = false
        };
        try
        {
            window.Show();
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: profile).WaitAsync(token);
            await view.EnsureCoreWebView2Async(environment).WaitAsync(token);
            var core = view.CoreWebView2;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            core.DownloadStarting += (_, args) => args.Cancel = true;
            var scripts = new Dictionary<string, string>
            {
                ["/reload"] = "location.reload()",
                ["/replace"] = "location.replace('/done')",
                ["/assign"] = "location.href = '/done'",
                ["/anchor"] = "document.getElementById('next').click()"
            };
            var documentCount = 0;
            var starts = new List<(bool UserInitiated, CoreWebView2NavigationKind Kind)>();
            TaskCompletionSource? loaded = null;
            core.NavigationStarting += (_, args) =>
            {
                args.Cancel = !Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri) ||
                    uri.Host != "continuation.invalid";
                if (!args.Cancel)
                    starts.Add((args.IsUserInitiated, args.NavigationKind));
            };
            // Every resource is answered locally; no bank, certificate or keyboard is used.
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, args) =>
            {
                var body = "";
                if (args.ResourceContext == CoreWebView2WebResourceContext.Document)
                {
                    var path = new Uri(args.Request.Uri).AbsolutePath;
                    documentCount++;
                    body = "<!doctype html><title>Offline fixture</title><a id='next' href='/done'>Next</a>";
                    if (documentCount == 1 && scripts.TryGetValue(path, out var script))
                        body += $"<script>setTimeout(() => {{ {script}; }}, 150);</script>";
                }
                args.Response = environment.CreateWebResourceResponse(
                    new MemoryStream(Encoding.UTF8.GetBytes(body)), 200, "OK",
                    "Content-Type: text/html\r\nCache-Control: no-store");
            };
            core.NavigationCompleted += (_, args) =>
            {
                if (documentCount >= 2 && args.IsSuccess) loaded?.TrySetResult();
            };
            foreach (var path in scripts.Keys)
            {
                documentCount = 0;
                starts.Clear();
                loaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
                core.Navigate("https://continuation.invalid" + path);
                await loaded.Task.WaitAsync(token);
                Assert.Equal(2, starts.Count);
                output.WriteLine($"{path}: timer navigation userInitiated={starts[1].UserInitiated}, kind={starts[1].Kind}");
            }
        }
        finally
        {
            view.Dispose();
            window.Close();
            // Leave the unique profile in place until WebView's asynchronous shutdown finishes.
        }
    }
}

public sealed class NavigationLabFactAttribute : FactAttribute
{
    public NavigationLabFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("USB_WEB_LAUNCHER_RUN_NAVIGATION_LAB") != "1")
            Skip = "Explicit offline WebView navigation lab opt-in required.";
    }
}
