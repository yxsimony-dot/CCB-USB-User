using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using UsbWebLauncher.App.Browser;

namespace UsbWebLauncher.Tests.Windows;

[Collection(UsbHardwareCollection.Name)]
public sealed class WindowsPsbcStaticScriptLabTests
{
    [InputLabFact]
    [Trait("Category", "Hardware")]
    public Task RetainedSyntheticResponseStreamsCanBeComparedAfterNavigationWithoutRefetching() =>
        RunOnDispatcherAsync(RunAsync);

    [InputLabFact]
    [Trait("Category", "Hardware")]
    public Task ActualObserverReportsAfterSameDocumentLoginTransitionWithoutRefetching() =>
        RunOnDispatcherAsync(token => RunObserverAsync(token));

    [InputLabFact]
    [Trait("Category", "Hardware")]
    public Task ActualObserverRetainsParserScriptsOnLoginDocument() =>
        RunOnDispatcherAsync(token => RunObserverAsync(token,
            "https://corpebank.psbc.com/#/login", parserScripts: true));

    [InputLabFact]
    [Trait("Category", "Hardware")]
    public Task ActualObserverRetainsParserScriptsOnRootBeforeLoginTransition() =>
        RunOnDispatcherAsync(token => RunObserverAsync(token,
            "https://corpebank.psbc.com/", parserScripts: true));

    [InputLabFact]
    [Trait("Category", "Hardware")]
    public Task ActualObserverDoesNotRecoverScriptsLoadedOnExcludedRoute() =>
        RunOnDispatcherAsync(token => RunObserverAsync(token,
            "https://corpebank.psbc.com/#/index", parserScripts: true));

    [InputLabFact]
    [Trait("Category", "Hardware")]
    public Task ActualObserverRetainsResponsesAfterParserMovesToAllowedLoginRoute() =>
        RunOnDispatcherAsync(token => RunObserverAsync(token,
            "https://corpebank.psbc.com/#/index", parserScripts: true, loginDuringParsing: true));

    private const string ParserScripts = """
        <script src="https://corpebankcdn.psbc.com/dist/script/writeObject.js"></script>
        <script src="https://corpebankcdn.psbc.com/dist/js/chunk-a27ac326.e93cd2dc.js"></script>
        <script src="https://corpebankcdn.psbc.com/dist/script/jquery-3.5.1.min.js"></script>
        """;

    private static async Task RunOnDispatcherAsync(Func<CancellationToken, Task> run)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(new Action(async () =>
            {
                try
                {
                    await run(deadline.Token);
                    completion.TrySetResult();
                }
                catch (Exception exception) { completion.TrySetException(exception); }
                finally { dispatcher.InvokeShutdown(); }
            }));
            Dispatcher.Run();
        }) { IsBackground = true, Name = "Offline static response lab" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        try { await completion.Task.WaitAsync(TimeSpan.FromSeconds(35)); }
        finally
        {
            deadline.Cancel();
            Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
        }
    }

    private static async Task RunObserverAsync(CancellationToken token,
        string initial = "https://corpebank.psbc.com/#/index", bool parserScripts = false,
        bool loginDuringParsing = false)
    {
        Assert.Empty(Process.GetProcessesByName("UsbWebLauncher.App"));
        const string login = "https://corpebank.psbc.com/#/login";
        var profile = Path.Combine(Path.GetTempPath(), "UsbWebLauncher-InputLab", Guid.NewGuid().ToString("N"));
        using var view = new WebView2();
        var window = new Window
        {
            Title = "USB Web Launcher - Offline Observer Lab",
            Width = 480, Height = 240, Content = view, ShowActivated = false
        };
        try
        {
            window.Show();
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: profile).WaitAsync(token);
            await view.EnsureCoreWebView2Async(environment).WaitAsync(token);
            var core = view.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.NavigationStarting += (_, args) => args.Cancel = args.Uri != initial && args.Uri != login;
            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            core.DownloadStarting += (_, args) => args.Cancel = true;
            var requests = 0;
            var documents = 0;
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, args) =>
            {
                string? body = null;
                var type = "text/plain";
                // Public-looking addresses are intercepted before any network request.
                if ((args.Request.Uri.TrimEnd('#') == "https://corpebank.psbc.com/" ||
                     args.Request.Uri == initial || args.Request.Uri == login) &&
                    args.ResourceContext == CoreWebView2WebResourceContext.Document)
                {
                    documents++;
                    body = "<!doctype html><title>Offline observer fixture</title><p>Local fixture</p>" +
                        (loginDuringParsing ? "<script>history.replaceState(null, '', '/#/login');</script>" : "") +
                        (parserScripts ? ParserScripts : "");
                    type = "text/html";
                }
                else if (PsbcStaticScriptTrace.Identify(args.Request.Uri, args.Request.Method) is not null)
                {
                    requests++;
                    body = "window.localStaticFixture = true;";
                    type = "application/javascript";
                }
                args.Response = environment.CreateWebResourceResponse(
                    new MemoryStream(Encoding.UTF8.GetBytes(body ?? "")), body is null ? 403 : 200,
                    body is null ? "Blocked" : "OK", $"Content-Type: {type}\r\nCache-Control: no-store");
            };
            var observed = new List<PsbcStaticScriptTrace.Sample>();
            var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var missing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var compared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var stateSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var navigations = 0;
            var completed = false;
            var allowedResponses = 0;
            core.NavigationStarting += (_, _) => navigations++;
            core.NavigationCompleted += (_, args) =>
                completed = args.IsSuccess && args.HttpStatusCode == 200;
            core.WebResourceResponseReceived += (_, args) =>
            {
                if (PsbcStaticScriptTrace.Identify(args.Request.Uri, args.Request.Method) is not null &&
                    Uri.TryCreate(core.Source, UriKind.Absolute, out var current) &&
                    PsbcStaticScriptTrace.IsObservationDocument(current))
                    allowedResponses++;
            };
            using var observer = new WpfPsbcInputTrace(core, token, (kind, _, state, sample, script) =>
            {
                if (kind == PsbcTraceEvent.Navigation &&
                    state is PsbcTraceNavigationState.WaitingForLogin or PsbcTraceNavigationState.Ready)
                    waiting.TrySetResult();
                if (kind == PsbcTraceEvent.State && sample is not null)
                {
                    Assert.True(completed);
                    stateSeen.TrySetResult();
                }
                if (kind != PsbcTraceEvent.StaticScript || script is null) return;
                Assert.True(completed);
                Assert.Equal(PsbcTraceNavigationState.Ready, state);
                observed.Add(script);
                if (observed.Count(x => x.Result == PsbcStaticScriptResult.NotObserved) == 3)
                    missing.TrySetResult();
                if (observed.Count(x => x.Result == PsbcStaticScriptResult.DifferentContent) == 3)
                    compared.TrySetResult();
            });
            core.Navigate(initial);
            await waiting.Task.WaitAsync(token);
            var initialNavigations = navigations;
            if (initial != login && !loginDuringParsing)
            {
                Assert.Empty(observed);
                Assert.False(stateSeen.Task.IsCompleted);
                await core.ExecuteScriptAsync("location.hash = '#/login';").WaitAsync(token);
            }
            if (parserScripts)
            {
                var expected = loginDuringParsing || PsbcStaticScriptTrace.IsObservationDocument(new Uri(initial))
                    ? PsbcStaticScriptResult.DifferentContent : PsbcStaticScriptResult.NotObserved;
                await stateSeen.Task.WaitAsync(token);
                await Task.Delay(600, token);
                Assert.Equal(initialNavigations, navigations);
                Assert.Equal(1, documents);
                Assert.Equal(3, requests);
                Assert.Equal(expected == PsbcStaticScriptResult.DifferentContent ? 3 : 0, allowedResponses);
                Assert.Equal(3, observed.Count);
                Assert.Equal(3, observed.Select(x => x.Script).Distinct().Count());
                Assert.All(observed, sample => Assert.Equal(expected, sample.Result));
                return;
            }
            await Task.WhenAll(missing.Task, stateSeen.Task).WaitAsync(token);
            Assert.Equal(initialNavigations, navigations);
            Assert.Equal(1, documents);
            Assert.Equal(0, requests);
            Assert.Equal(3, observed.Select(x => x.Script).Distinct().Count());

            await core.ExecuteScriptAsync("""
                for (const src of [
                  'https://corpebankcdn.psbc.com/dist/script/writeObject.js',
                  'https://corpebankcdn.psbc.com/dist/js/chunk-a27ac326.e93cd2dc.js',
                  'https://corpebankcdn.psbc.com/dist/script/jquery-3.5.1.min.js'
                ]) {
                  const script = document.createElement('script');
                  script.src = src;
                  document.head.appendChild(script);
                }
                """).WaitAsync(token);
            await compared.Task.WaitAsync(token);
            await Task.Delay(600, token);
            Assert.Equal(6, observed.Count);
            Assert.Equal(3, requests);
            Assert.Equal(1, documents);
        }
        finally
        {
            view.Dispose();
            window.Close();
        }
    }

    private static async Task RunAsync(CancellationToken token)
    {
        Assert.Empty(Process.GetProcessesByName("UsbWebLauncher.App"));
        const string address = "https://static-response-lab.invalid/";
        var profile = Path.Combine(Path.GetTempPath(), "UsbWebLauncher-InputLab", Guid.NewGuid().ToString("N"));
        using var view = new WebView2();
        var window = new Window
        {
            Title = "USB Web Launcher - Offline Response Lab",
            Width = 480, Height = 240, Content = view, ShowActivated = false
        };
        try
        {
            window.Show();
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: profile).WaitAsync(token);
            await view.EnsureCoreWebView2Async(environment).WaitAsync(token);
            var core = view.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.NavigationStarting += (_, args) => args.Cancel = args.Uri != address;
            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            core.DownloadStarting += (_, args) => args.Cancel = true;
            var html = """
                <!doctype html><title>Offline response fixture</title><p>Local fixture</p>
                <script src="https://corpebankcdn.psbc.com/dist/script/writeObject.js"></script>
                <script src="https://corpebankcdn.psbc.com/dist/js/chunk-a27ac326.e93cd2dc.js"></script>
                <script src="https://corpebankcdn.psbc.com/dist/script/jquery-3.5.1.min.js"></script>
                """;
            var requests = 0;
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, args) =>
            {
                string? body = null;
                var type = "text/plain";
                if (args.Request.Uri == address && args.ResourceContext == CoreWebView2WebResourceContext.Document)
                {
                    body = html;
                    type = "text/html";
                }
                else if (PsbcStaticScriptTrace.Identify(args.Request.Uri, args.Request.Method) is not null)
                {
                    requests++;
                    body = "window.localStaticFixture = true;";
                    type = "application/javascript";
                }
                // All requests are handled locally, including the public-looking script URLs.
                args.Response = environment.CreateWebResourceResponse(
                    new MemoryStream(Encoding.UTF8.GetBytes(body ?? "")), body is null ? 403 : 200,
                    body is null ? "Blocked" : "OK", $"Content-Type: {type}\r\nCache-Control: no-store");
            };
            using var trace = new PsbcStaticScriptTrace();
            trace.Reset(new Uri("https://corpebank.psbc.com/#/login"));
            var responses = 0;
            var reads = new List<string>();
            var allResponses = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            core.WebResourceResponseReceived += (_, args) =>
            {
                if (PsbcStaticScriptTrace.Identify(args.Request.Uri, args.Request.Method) is null) return;
                var response = args.Response;
                trace.Record(args.Request.Uri, args.Request.Method, response.StatusCode,
                    response.Headers.GetHeader("Content-Type"), async () =>
                    {
                        try
                        {
                            var content = await response.GetContentAsync();
                            reads.Add(content is null ? "MissingStream" : "StreamAvailable");
                            return content!;
                        }
                        catch (Exception exception)
                        {
                            reads.Add(exception.GetType().Name + ":" + exception.HResult.ToString("X8"));
                            throw;
                        }
                    });
                if (++responses == 3) allResponses.TrySetResult();
            };
            var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            core.NavigationCompleted += (_, args) =>
            {
                if (args.IsSuccess && args.HttpStatusCode == 200) loaded.TrySetResult();
                else loaded.TrySetException(new InvalidOperationException("Offline fixture failed to load."));
            };
            core.Navigate(address);
            await Task.WhenAll(loaded.Task, allResponses.Task).WaitAsync(token);
            var login = new Uri("https://corpebank.psbc.com/#/login");
            Assert.Empty(await trace.SnapshotAsync(PsbcTraceNavigationState.Challenge, token, login));
            var samples = await trace.SnapshotAsync(PsbcTraceNavigationState.Ready, token, login);
            Assert.True(reads.Count == 3 && reads.All(x => x == "StreamAvailable"),
                "Synthetic stream reads: " + string.Join(", ", reads));
            Assert.Equal(3, samples.Count);
            Assert.All(samples, sample => Assert.Equal(PsbcStaticScriptResult.DifferentContent, sample.Result));
            Assert.Equal(samples, await trace.SnapshotAsync(PsbcTraceNavigationState.Ready, token, login));
            Assert.Equal(3, requests);
            Assert.Equal(3, responses);
        }
        finally
        {
            view.Dispose();
            window.Close();
            // Retain this isolated fixture profile for WebView's asynchronous shutdown.
        }
    }
}
