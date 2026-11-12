using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace UsbWebLauncher.App.Browser;

internal sealed class WpfPsbcInputTrace : IDisposable
{
    private static readonly string Script = LoadScript();
    private readonly CoreWebView2 _core;
    private readonly CancellationToken _sessionToken;
    private readonly PsbcTraceWriter _write;
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _lifetime = Stopwatch.StartNew();
    private readonly PsbcInputTraceNavigation _navigationState = new();
    private readonly PsbcStaticScriptTrace _staticScripts = new();
    private readonly Dictionary<PsbcStaticScript, PsbcStaticScriptResult> _lastScripts = new();
    private PsbcTraceNavigationState? _lastNavigationState;
    private bool _scriptUnavailable;
    private bool _busy;
    private bool _disposed;
    private long _navigation;
    private int _samples;

    internal WpfPsbcInputTrace(CoreWebView2 core, CancellationToken sessionToken,
        PsbcTraceWriter? write = null)
    {
        _core = core;
        _sessionToken = sessionToken;
        _write = write ?? PsbcInputTrace.Write;
        _core.NavigationStarting += OnNavigationStarting;
        _core.NavigationCompleted += OnNavigationCompleted;
        _core.WebResourceResponseReceived += OnWebResourceResponseReceived;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += OnTick;
        _timer.Start();
        _write(PsbcTraceEvent.Started);
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs args)
    {
        _navigation++;
        _navigationState.Starting(args.NavigationId);
        _staticScripts.Reset(Uri.TryCreate(args.Uri, UriKind.Absolute, out var page) ? page : null);
        _lastScripts.Clear();
    }

    private Uri? CurrentPage => Uri.TryCreate(_core.Source, UriKind.Absolute, out var page) ? page : null;

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        _navigationState.Completed(args.NavigationId, args.IsSuccess, args.HttpStatusCode, CurrentPage);
        if (_navigationState.State(CurrentPage) is PsbcTraceNavigationState.Challenge or
            PsbcTraceNavigationState.LoadFailed or PsbcTraceNavigationState.ForeignDocument)
            _staticScripts.Reset(null);
    }

    private void OnWebResourceResponseReceived(object? sender, CoreWebView2WebResourceResponseReceivedEventArgs args)
    {
        if (_disposed || _sessionToken.IsCancellationRequested) return;
        try
        {
            var page = CurrentPage;
            if (!PsbcStaticScriptTrace.IsObservationDocument(page)) return;
            var request = args.Request;
            if (PsbcStaticScriptTrace.Identify(request.Uri, request.Method) is null) return;
            _staticScripts.UpdateDocument(_navigationState.State(page), page);
            var response = args.Response;
            var type = response.Headers.Contains("Content-Type")
                ? response.Headers.GetHeader("Content-Type") : null;
            _staticScripts.Record(request.Uri, request.Method, response.StatusCode, type,
                () => response.GetContentAsync());
        }
        catch { /* Controller teardown must not affect the banking session. */ }
    }

    private async void OnTick(object? sender, EventArgs args)
    {
        if (_disposed || _busy) return;
        if (_sessionToken.IsCancellationRequested || _lifetime.Elapsed >= TimeSpan.FromMinutes(15) ||
            _samples >= 2048)
        {
            Dispose();
            return;
        }
        // ExecuteScriptAsync grants user activation even for read-only JavaScript.
        // Never run it on a 412 challenge: it changes the next navigation's gesture flag.
        var navigationState = _navigationState.State(CurrentPage);
        if (_lastNavigationState != navigationState)
        {
            _write(PsbcTraceEvent.Navigation, _navigation, navigationState);
            _lastNavigationState = navigationState;
        }
        if (!_navigationState.CanObserve(CurrentPage)) return;
        _busy = true;
        try
        {
            var navigation = _navigation;
            var source = _core.Source;
            var scripts = await _staticScripts.SnapshotAsync(navigationState, _sessionToken, CurrentPage);
            if (_disposed || _sessionToken.IsCancellationRequested ||
                navigation != _navigation || source != _core.Source ||
                !_navigationState.CanObserve(CurrentPage)) return;
            foreach (var script in scripts)
            {
                if (_lastScripts.TryGetValue(script.Script, out var last) && last == script.Result) continue;
                _lastScripts[script.Script] = script.Result;
                _write(PsbcTraceEvent.StaticScript, navigation, navigationState,
                    staticScript: script);
            }
            var json = await _core.ExecuteScriptAsync($"({Script})('drain')");
            if (_disposed || _sessionToken.IsCancellationRequested ||
                navigation != _navigation || source != _core.Source ||
                !_navigationState.CanObserve(CurrentPage)) return;
            foreach (var sample in PsbcInputTrace.Parse(json))
            {
                if (_samples++ >= 2048) break;
                _write(PsbcTraceEvent.State, navigation, navigationState, sample);
            }
            _scriptUnavailable = false;
        }
        catch (OperationCanceledException)
        {
            // A superseded document must not report a failure against the new navigation.
        }
        catch
        {
            // Navigation and controller teardown may interrupt a read-only sample.
            if (!_disposed && !_sessionToken.IsCancellationRequested && !_scriptUnavailable)
                _write(PsbcTraceEvent.ScriptUnavailable, _navigation, _navigationState.State(CurrentPage));
            _scriptUnavailable = true;
        }
        finally { _busy = false; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _timer.Tick -= OnTick;
        _core.NavigationStarting -= OnNavigationStarting;
        _core.NavigationCompleted -= OnNavigationCompleted;
        _core.WebResourceResponseReceived -= OnWebResourceResponseReceived;
        _staticScripts.Dispose();
        _ = StopScriptAsync();
        _write(PsbcTraceEvent.Stopped, _navigation, _navigationState.State(CurrentPage));
    }

    private async Task StopScriptAsync()
    {
        try
        {
            if (_navigationState.CanObserve(CurrentPage))
                await _core.ExecuteScriptAsync($"({Script})('stop')");
        }
        catch { }
    }

    private static string LoadScript()
    {
        using var stream = typeof(WpfPsbcInputTrace).Assembly.GetManifestResourceStream(
            "UsbWebLauncher.App.Browser.PsbcInputTrace.js")
            ?? throw new InvalidOperationException("PSBC input trace unavailable.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
