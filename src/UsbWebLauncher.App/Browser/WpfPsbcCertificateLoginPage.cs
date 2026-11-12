using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using UsbWebLauncher.Core.Authentication;

namespace UsbWebLauncher.App.Browser;

public sealed class WpfPsbcCertificateLoginPage : ICertificateLoginPage
{
    private static readonly string Script = LoadScript();
    private readonly WebView2 _control;
    private readonly CancellationToken _sessionToken;
    private readonly CertificateLoginNavigation _navigation = new();
    private PsbcManualLoginFocus _manualFocus = new();

    public WpfPsbcCertificateLoginPage(WebView2 control, CancellationToken sessionToken = default)
    {
        _control = control;
        _sessionToken = sessionToken;
        WeakEventManager<WebView2, CoreWebView2NavigationStartingEventArgs>.AddHandler(
            control, nameof(control.NavigationStarting), OnNavigationStarting);
        WeakEventManager<WebView2, CoreWebView2NavigationCompletedEventArgs>.AddHandler(
            control, nameof(control.NavigationCompleted), OnNavigationCompleted);
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs args)
    {
        _navigation.NavigationStarting(args.NavigationId);
        _manualFocus = new();
    }
    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs args) =>
        _navigation.NavigationCompleted(args.NavigationId);
    private Uri? CurrentPage => Uri.TryCreate(_control.CoreWebView2?.Source,
        UriKind.Absolute, out var page) ? page : null;

    internal static bool IsAllowedPage(Uri? page)
    {
        if (!IsProfessionalOrigin(page)) return false;
        return page!.Fragment is "#/login" or "#/login?tab=ukeyLogin";
    }

    private static bool IsProfessionalOrigin(Uri? page) => page is { IsAbsoluteUri: true } &&
        page.Scheme == "https" && page.Host == "corpebank.psbc.com" && page.Port == 443 &&
        page.UserInfo.Length == 0 && page.AbsolutePath == "/" && page.Query.Length == 0;

    internal static CertificateLoginPageState GetPageState(Uri? page, bool navigating)
    {
        if (page is null || navigating || page.Scheme == "about")
            return CertificateLoginPageState.WaitingForPage;
        if (IsProfessionalOrigin(page) && page.Fragment is "" or "#" or "#/")
            return CertificateLoginPageState.WaitingForPage;
        return IsAllowedPage(page) ? CertificateLoginPageState.ManualLogin : CertificateLoginPageState.Unsupported;
    }

    public Task<CertificateLoginPageState> InspectAsync(CancellationToken cancellationToken) =>
        OnUiAsync(async () =>
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _sessionToken);
            var token = linked.Token;
            token.ThrowIfCancellationRequested();
            var state = GetPageState(CurrentPage, _navigation.IsNavigating);
            if (state != CertificateLoginPageState.ManualLogin) return state;
            if (PsbcInputTrace.ManualObservation) return CertificateLoginPageState.ManualObservation;
            var inspection = _navigation.BeginInspection(CurrentPage);
            var focusedElement = Keyboard.FocusedElement;
            var ticket = Guid.NewGuid().ToString("N");
            bool CanFocus() => !token.IsCancellationRequested &&
                _navigation.IsCurrent(inspection, CurrentPage) &&
                Window.GetWindow(_control)?.IsActive == true &&
                ReferenceEquals(Keyboard.FocusedElement, focusedElement);
            return await _manualFocus.InspectAsync(
                () => ExecuteManualAsync("manual-inspect", ticket, token), CanFocus, async () =>
                {
                    token.ThrowIfCancellationRequested();
                    if (!CanFocus() || !_control.Focus()) return;
                    await ExecuteManualAsync("manual-focus", ticket, token);
                }, token);
        }, cancellationToken);

    public Task<CertificateLoginResult> TryLoginAsync(ClientCertificatePin pin, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _sessionToken.ThrowIfCancellationRequested();
        // Also reject direct or stale calls, regardless of legacy input-trial environment settings.
        return Task.FromResult(CertificateLoginResult.Unsupported);
    }

    private async Task<T> OnUiAsync<T>(Func<Task<T>> action, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_control.Dispatcher.CheckAccess()) return await action();
        return await _control.Dispatcher.InvokeAsync(action,
            System.Windows.Threading.DispatcherPriority.Normal, token).Task.Unwrap().ConfigureAwait(false);
    }

    private async Task<string?> ExecuteManualAsync(string operation, string ticket, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var payload = JsonSerializer.Serialize(new { operation, ticket });
        var execution = _control.CoreWebView2.ExecuteScriptAsync($"({Script})({payload})");
        var json = await execution.WaitAsync(token);
        using var parsed = JsonDocument.Parse(json);
        return parsed.RootElement.ValueKind == JsonValueKind.Object &&
            parsed.RootElement.TryGetProperty("status", out var status) ? status.GetString() : null;
    }

    private static string LoadScript()
    {
        using var stream = typeof(WpfPsbcCertificateLoginPage).Assembly.GetManifestResourceStream(
            "UsbWebLauncher.App.Browser.PsbcCertificateLogin.js")
            ?? throw new InvalidOperationException("PSBC page adapter unavailable.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
