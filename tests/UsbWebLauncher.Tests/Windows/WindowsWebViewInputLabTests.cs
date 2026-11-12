using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using UsbWebLauncher.App.Browser;
using UsbWebLauncher.Core.Authentication;
using UsbWebLauncher.Windows.Authentication;
using UsbWebLauncher.Windows.Authentication.NativePrompt;
using Xunit.Abstractions;

namespace UsbWebLauncher.Tests.Windows;

// Deliberately excluded from nonhardware runs. This test opens its own window
// and sends only a hard-coded public fixture through the production sender.
[Collection(UsbHardwareCollection.Name)]
public sealed class WindowsWebViewInputLabTests(ITestOutputHelper output)
{
    private const string LabAddress = "https://input-lab.invalid/";

    [InputLabFact]
    [Trait("Category", "Hardware")]
    public Task SyntheticPage_SeparatesDeliveryReadinessAndAcceptance() => RunOnDesktopAsync(false);

    [InputLabFact]
    [Trait("Category", "Hardware")]
    public Task SyntheticPage_ComparesVirtualKeysWithScanCodes() => RunOnDesktopAsync(true);

    [InputLabFact]
    [Trait("Category", "Hardware")]
    public Task SyntheticPage_ComparesLegacyKeyEvents() => RunOnDesktopAsync(false, true);

    private async Task RunOnDesktopAsync(bool compareEncodings, bool compareEvents = false)
    {
        var manualStart = Environment.GetEnvironmentVariable("USB_WEB_LAUNCHER_INPUT_LAB_WAIT_FOR_START") == "1";
        var timeout = TimeSpan.FromSeconds(manualStart ? 180 : 60);
        using var deadline = new CancellationTokenSource(timeout);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(new Action(async () =>
            {
                try
                {
                    await RunLabAsync(deadline.Token, compareEncodings, compareEvents, manualStart);
                    completion.TrySetResult();
                }
                catch (Exception exception) { completion.TrySetException(exception); }
                finally { dispatcher.InvokeShutdown(); }
            }));
            Dispatcher.Run();
        }) { IsBackground = true, Name = "Isolated WebView input lab" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        try { await completion.Task.WaitAsync(timeout + TimeSpan.FromSeconds(5)); }
        finally
        {
            deadline.Cancel();
            Assert.True(thread.Join(TimeSpan.FromSeconds(5)), "Input lab UI did not stop.");
        }
    }

    private async Task RunLabAsync(CancellationToken token, bool compareEncodings, bool compareEvents,
        bool manualStart)
    {
        Assert.Empty(Process.GetProcessesByName("UsbWebLauncher.App"));
        var profile = Path.Combine(Path.GetTempPath(), "UsbWebLauncher-InputLab", Guid.NewGuid().ToString("N"));
        using var view = new WebView2();
        var window = new Window
        {
            Title = "USB Web Launcher - Local Input Lab",
            Width = 720, Height = 420, Content = view,
            WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        using var closed = CancellationTokenSource.CreateLinkedTokenSource(token);
        window.Closed += (_, _) => closed.Cancel();
        var lifetime = closed.Token;
        try
        {
            Task? operatorStart = null;
            Button? start = null;
            if (manualStart)
            {
                var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                start = new Button { Content = "Start local test", Height = 44 };
                var panel = new DockPanel();
                window.Content = null;
                DockPanel.SetDock(start, Dock.Top);
                panel.Children.Add(start);
                panel.Children.Add(view);
                window.Content = panel;
                start.Click += (_, _) =>
                {
                    start.IsEnabled = false;
                    started.TrySetResult();
                };
                operatorStart = started.Task;
            }
            window.Show(); // Normal initial activation only; never recover foreground.
            var environment = await CoreWebView2Environment.CreateAsync(
                userDataFolder: profile).WaitAsync(lifetime);
            await view.EnsureCoreWebView2Async(environment).WaitAsync(lifetime);
            var core = view.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.NavigationStarting += (_, args) => args.Cancel = args.Uri != LabAddress;
            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            core.DownloadStarting += (_, args) => args.Cancel = true;
            using var fixtureStream = typeof(WindowsWebViewInputLabTests).Assembly.GetManifestResourceStream(
                "UsbWebLauncher.Tests.TestData.secure-input-lab.html")!;
            using var fixtureReader = new StreamReader(fixtureStream);
            var fixture = System.Text.Encoding.UTF8.GetBytes(await fixtureReader.ReadToEndAsync(lifetime));
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, args) =>
                args.Response = args.Request.Uri == LabAddress &&
                    args.ResourceContext == CoreWebView2WebResourceContext.Document
                    ? environment.CreateWebResourceResponse(new MemoryStream(fixture, writable: false),
                        200, "OK", "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store")
                    : environment.CreateWebResourceResponse(null, 403, "Blocked", "");

            if (operatorStart is not null)
            {
                output.WriteLine(JsonSerializer.Serialize(new
                {
                    Stage = "WaitingForOperator",
                    window.IsVisible,
                    window.IsActive,
                    StartVisible = start!.IsVisible && start.ActualWidth > 0 && start.ActualHeight > 0
                }));
                try { await operatorStart.WaitAsync(TimeSpan.FromSeconds(120), lifetime); }
                catch (TimeoutException)
                {
                    throw new TimeoutException("Local start button was not clicked; no keys were sent.");
                }
            }
            var cases = compareEvents ? new[]
            {
                new LabCase("native", false, CertificateLoginResult.Submitted, true, true, KeyEvent: true),
                new LabCase("capture", false, CertificateLoginResult.Submitted, true, true, KeyEvent: true),
                new LabCase("code-capture", false, CertificateLoginResult.Submitted, true, true, KeyEvent: true),
                new LabCase("plain-div", false, CertificateLoginResult.AcceptanceTimeout, true, false, KeyEvent: true),
                new LabCase("partial", false, CertificateLoginResult.AcceptanceTimeout, true, false, KeyEvent: true),
                new LabCase("never-ready", true, CertificateLoginResult.InputNotReady, false, false, KeyEvent: true)
            } : compareEncodings ? new[]
            {
                new LabCase("native", false, CertificateLoginResult.Submitted, true, true),
                new LabCase("native", false, CertificateLoginResult.Submitted, true, true, true),
                new LabCase("capture", false, CertificateLoginResult.Submitted, true, true),
                new LabCase("capture", false, CertificateLoginResult.Submitted, true, true, true),
                new LabCase("code-capture", false, CertificateLoginResult.AcceptanceTimeout, true, false),
                new LabCase("code-capture", false, CertificateLoginResult.Submitted, true, true, true)
            } : new[]
            {
                new LabCase("native", false, CertificateLoginResult.Submitted, true, true),
                new LabCase("plain-div", false, CertificateLoginResult.AcceptanceTimeout, true, false),
                new LabCase("capture", false, CertificateLoginResult.Submitted, true, true),
                new LabCase("delayed", false, CertificateLoginResult.AcceptanceTimeout, true, false),
                new LabCase("delayed", true, CertificateLoginResult.Submitted, true, true),
                new LabCase("partial", false, CertificateLoginResult.AcceptanceTimeout, true, false),
                new LabCase("never-ready", true, CertificateLoginResult.InputNotReady, false, false)
            };
            foreach (var scenario in cases)
            {
                lifetime.ThrowIfCancellationRequested();
                Assert.True(window.IsActive, "Lab lost foreground; no focus recovery or retry.");
                await LoadFixtureAsync(core, lifetime);
                await core.ExecuteScriptAsync(
                    $"window.lab.configure({JsonSerializer.Serialize(scenario.Mode)})").WaitAsync(lifetime);
                var input = new LabInput(view, window, scenario.WaitForReady, scenario.ScanCode, scenario.KeyEvent);
                var samples = new List<PsbcPageLoginDiagnostics.Sample>();
                using var pin = ClientCertificatePin.CopyOf("Test123!".AsSpan());
                var result = await PsbcPageLoginSubmission.RunAsync(input, pin, lifetime,
                    acknowledgementTimeout: TimeSpan.FromMilliseconds(650), observe: samples.Add);
                using var observation = JsonDocument.Parse(
                    await core.ExecuteScriptAsync("window.lab.observation()").WaitAsync(lifetime));
                var sawKey = observation.RootElement.GetProperty("sawTrustedKey").GetBoolean();
                var clicked = observation.RootElement.GetProperty("clicked").GetBoolean();
                var physicalCodesMatch = observation.RootElement.GetProperty("physicalCodesMatch").GetBoolean();
                output.WriteLine(JsonSerializer.Serialize(new
                {
                    scenario.Mode, scenario.WaitForReady, scenario.ScanCode, scenario.KeyEvent, Result = result.ToString(),
                    input.Preparation,
                    Native = input.Native.Observation,
                    input.SendCalls, input.DispatchCompleted, input.SystemAccepted, SawTrustedKey = sawKey,
                    input.SubmitCalls, Clicked = clicked, PhysicalCodesMatch = physicalCodesMatch,
                    input.ReleaseCalls, States = samples
                }));
                Assert.Equal(scenario.Result, result);
                if (scenario.Mode == "never-ready")
                    Assert.Equal("SyntheticReadinessTimeout", input.Preparation);
                Assert.Equal(scenario.Send ? 1 : 0, input.SendCalls);
                Assert.Equal(scenario.Send, input.DispatchCompleted);
                if (scenario.KeyEvent) Assert.Null(input.SystemAccepted);
                Assert.Equal(scenario.Send, sawKey);
                Assert.Equal(scenario.Click ? 1 : 0, input.SubmitCalls);
                Assert.Equal(scenario.Click, clicked);
                Assert.Equal(1, input.ReleaseCalls);
                if ((scenario.ScanCode || scenario.KeyEvent) && scenario.Send) Assert.True(physicalCodesMatch);
                if (scenario.Mode == "partial")
                    Assert.Contains(samples, sample => sample.Outcome == "Partial");
                if (scenario.Send && !scenario.Click)
                    Assert.Contains(samples, sample => sample.Outcome == "TimedOut");
            }
        }
        finally
        {
            view.Dispose();
            window.Close();
            // A unique synthetic-only profile is retained for WebView's asynchronous
            // shutdown. Never open or delete the application's bank profile here.
        }
    }

    private static async Task LoadFixtureAsync(CoreWebView2 core, CancellationToken token)
    {
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler<CoreWebView2NavigationCompletedEventArgs> handler = (_, args) =>
        {
            if (args.IsSuccess) loaded.TrySetResult();
            else loaded.TrySetException(new InvalidOperationException(
                $"Local fixture navigation failed: {args.WebErrorStatus}."));
        };
        core.NavigationCompleted += handler;
        try
        {
            core.Navigate(LabAddress);
            await loaded.Task.WaitAsync(token);
        }
        finally { core.NavigationCompleted -= handler; }
    }

    private sealed record LabCase(string Mode, bool WaitForReady,
        CertificateLoginResult Result, bool Send, bool Click, bool ScanCode = false, bool KeyEvent = false);

    private sealed class LabInput : IPsbcPageLoginInput
    {
        private readonly WebView2 view;
        private readonly Window window;
        private readonly bool waitForReady;
        private readonly WindowsWebViewSecureInput _keyboard;
        private readonly WindowsWebViewEventInput? _events;
        public LabNative Native { get; }

        public LabInput(WebView2 view, Window window, bool waitForReady, bool scanCode, bool keyEvent)
        {
            this.view = view;
            this.window = window;
            this.waitForReady = waitForReady;
            Native = new LabNative(scanCode);
            _keyboard = new WindowsWebViewSecureInput(Native);
            _events = keyEvent ? new WindowsWebViewEventInput(Native, new WebViewEventNative()) : null;
        }

        private IntPtr _owner, _target;
        private uint _browserProcess;
        public int SendCalls { get; private set; }
        public int SubmitCalls { get; private set; }
        public int ReleaseCalls { get; private set; }
        public bool? SystemAccepted { get; private set; }
        public bool DispatchCompleted { get; private set; }
        public string Preparation { get; private set; } = "NotStarted";
        private bool Current => window.IsActive && view.CoreWebView2.Source == LabAddress &&
            _keyboard.IsCurrent(_owner, _browserProcess, _target);

        public async Task<bool> PrepareAsync(CancellationToken token)
        {
            Preparation = "HostNotReady";
            if (!window.IsActive || view.CoreWebView2.Source != LabAddress) return false;
            _owner = new WindowInteropHelper(window).Handle;
            _browserProcess = view.CoreWebView2.BrowserProcessId;
            view.Focus();
            Preparation = "DocumentNotFocused";
            var focusWait = Stopwatch.StartNew();
            while (await EvaluateAsync("document.hasFocus()", token) != "true")
            {
                if (!window.IsActive || focusWait.Elapsed > TimeSpan.FromSeconds(2)) return false;
                await Task.Delay(25, token);
            }
            Preparation = "ControlNotFocused";
            if (await EvaluateAsync("window.lab.prepare()", token) != "true") return false;
            Preparation = "NativePreparationFailed";
            _target = _keyboard.Prepare(_owner, _browserProcess);
            if (!Current) return false;
            Preparation = "Prepared";
            if (!waitForReady) return true;
            // This readiness signal belongs ONLY to our synthetic fixture.
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < TimeSpan.FromSeconds(2))
            {
                if (!Current)
                {
                    Preparation = "FocusLost";
                    return false;
                }
                if (await EvaluateAsync("window.lab.isReady()", token) == "true") return true;
                await Task.Delay(25, token);
            }
            Preparation = "SyntheticReadinessTimeout";
            return false;
        }

        public Task<string?> CheckAsync(int length, CancellationToken token) =>
            Current ? StatusAsync("window.lab.check()", token) : Task.FromResult<string?>("host-focus-lost");

        public bool Send(ClientCertificatePin pin, CancellationToken token)
        {
            SendCalls++;
            DispatchCompleted = Current && _keyboard.Send(_owner, _browserProcess, _target, pin, token);
            SystemAccepted = DispatchCompleted;
            return DispatchCompleted;
        }

        public async Task<bool> SendAsync(ClientCertificatePin pin, CancellationToken token)
        {
            if (_events is null) return Send(pin, token);
            SendCalls++;
            return DispatchCompleted = Current && await _events.SendAsync(
                _owner, _browserProcess, _target, pin, () => Current, token, async started =>
                {
                    var status = await CheckAsync(pin.AsMemory().Length, token);
                    return status == "empty" || started && status is "pending" or "filled";
                });
        }

        public Task<string?> SubmitAsync(int length, CancellationToken token)
        {
            SubmitCalls++;
            return Current ? StatusAsync("window.lab.submit()", token) :
                Task.FromResult<string?>("host-focus-lost");
        }

        public async Task ReleaseAsync()
        {
            ReleaseCalls++;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            if (view.CoreWebView2.Source == LabAddress)
                await EvaluateAsync("window.lab.release()", deadline.Token);
        }

        private Task<string> EvaluateAsync(string script, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return view.CoreWebView2.ExecuteScriptAsync(script).WaitAsync(token);
        }

        private async Task<string?> StatusAsync(string script, CancellationToken token) =>
            JsonSerializer.Deserialize<string>(await EvaluateAsync(script, token));
    }

    private sealed class LabNative(bool scanCode) : IWebViewSecureInputNative
    {
        private readonly WebViewSecureInputNative _native = new(scanCode);
        private bool? _focusCaptured, _modifiersReleased, _inputMethodPrepared, _inputMethodReady;
        private string? _focusFailure;
        private object? _foreground;
        public object Observation => new
        {
            FocusCaptured = _focusCaptured, FocusFailure = _focusFailure, ModifiersReleased = _modifiersReleased,
            InputMethodPrepared = _inputMethodPrepared, InputMethodReady = _inputMethodReady,
            Foreground = _foreground
        };
        public IntPtr CaptureFocus(IntPtr owner, uint browserProcessId)
        {
            var target = _native.CaptureFocus(owner, browserProcessId);
            _focusCaptured = target != IntPtr.Zero;
            _focusFailure = target == IntPtr.Zero ? InspectFocus(owner, browserProcessId) : null;
            _foreground = target == IntPtr.Zero ? InspectForeground(owner, browserProcessId) : null;
            return target;
        }
        private static object InspectForeground(IntPtr owner, uint browserProcessId)
        {
            var foreground = GetForegroundWindow();
            GetWindowThreadProcessId(foreground, out var process);
            var name = new StringBuilder(128);
            GetClassNameW(foreground, name, name.Capacity);
            var windowClass = name.ToString();
            return new
            {
                IsNull = foreground == IntPtr.Zero,
                IsOwner = foreground == owner,
                IsOwnerChild = IsChild(owner, foreground),
                RootIsOwner = GetAncestor(foreground, 2) == owner,
                RootOwnerIsOwner = GetAncestor(foreground, 3) == owner,
                ProcessKind = process == 0 ? "None" :
                    process == Environment.ProcessId ? "Lab" :
                    process == browserProcessId ? "Browser" : "Other",
                ClassKind = windowClass.StartsWith("Chrome_", StringComparison.Ordinal) ? "Chrome" :
                    windowClass.StartsWith("HwndWrapper", StringComparison.Ordinal) ? "Wpf" : "Other"
            };
        }
        // A separate read-only snapshot, not a replacement for the production guard.
        private static string InspectFocus(IntPtr owner, uint browserProcessId)
        {
            if (GetForegroundWindow() != owner) return "OwnerNotForeground";
            var thread = GetWindowThreadProcessId(owner, out var ownerProcess);
            if (ownerProcess != Environment.ProcessId) return "OwnerProcessMismatch";
            var info = new GuiThreadInfo { Size = (uint)Marshal.SizeOf<GuiThreadInfo>() };
            if (!GetGUIThreadInfo(thread, ref info)) return "ThreadQueryFailed";
            if (info.Focus == IntPtr.Zero) return "NoNativeFocus";
            if (!IsChild(owner, info.Focus)) return "FocusNotChild";
            GetWindowThreadProcessId(info.Focus, out var focusProcess);
            if (focusProcess != browserProcessId) return "FocusProcessMismatch";
            var name = new StringBuilder(128);
            GetClassNameW(info.Focus, name, name.Capacity);
            return name.ToString().StartsWith("Chrome_", StringComparison.Ordinal)
                ? "GuardChangedBetweenSnapshots" : "FocusClassMismatch";
        }
        public bool PrepareInputMethod(IntPtr target) =>
            (_inputMethodPrepared = _native.PrepareInputMethod(target)).Value;
        public bool IsInputMethodReady(IntPtr target) =>
            (_inputMethodReady = _native.IsInputMethodReady(target)).Value;
        public bool AreModifiersReleased() =>
            (_modifiersReleased = _native.AreModifiersReleased()).Value;
        public NativePromptInput[]? Build(ClearableSecretBuffer pin, IntPtr target) =>
            _native.Build(pin, target);
        public uint Send(NativePromptInput[] inputs) => _native.Send(inputs);

        [StructLayout(LayoutKind.Sequential)]
        private struct GuiThreadInfo
        {
            public uint Size, Flags;
            public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
            public int Left, Top, Right, Bottom;
        }
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
        [DllImport("user32.dll")] private static extern bool IsChild(IntPtr parent, IntPtr child);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassNameW(IntPtr window, StringBuilder name, int size);
    }
}

public sealed class InputLabFactAttribute : FactAttribute
{
    public InputLabFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("USB_WEB_LAUNCHER_RUN_INPUT_LAB") != "1")
            Skip = "Explicit synthetic desktop input lab opt-in required.";
    }
}
