using System.IO;
using System.Text.Json;

namespace UsbWebLauncher.App.Browser;

internal enum PsbcTraceEvent { ProcessStarted, Started, Navigation, State, ScriptUnavailable, Stopped, StaticScript }
internal enum PsbcTraceNavigationState { Unloaded, Navigating, Challenge, LoadFailed, ForeignDocument, WaitingForLogin, Ready }
internal enum PsbcTraceFieldState { Missing, Ambiguous, Present }
internal enum PsbcTraceMaskState { Unavailable, Empty, Nonempty, Invalid }

internal delegate void PsbcTraceWriter(PsbcTraceEvent eventName, long navigation = 0,
    PsbcTraceNavigationState navigationState = PsbcTraceNavigationState.Unloaded,
    PsbcInputTrace.Sample? sample = null, PsbcStaticScriptTrace.Sample? staticScript = null);

internal static class PsbcInputTrace
{
    private static readonly object LogSync = new();

    internal static bool ManualObservation { get; } =
        IsManualMode(Environment.GetEnvironmentVariable("USBWEBLAUNCHER_PSBC_INPUT_TRACE"));

    internal static bool IsManualMode(string? value) =>
        string.Equals(value, "manual", StringComparison.Ordinal);

    internal static void Write(PsbcTraceEvent eventName, long navigation = 0,
        PsbcTraceNavigationState navigationState = PsbcTraceNavigationState.Unloaded, Sample? sample = null,
        PsbcStaticScriptTrace.Sample? staticScript = null)
    {
        if (!ManualObservation) return;
        var line = Serialize(eventName, navigation, navigationState, sample, staticScript);
        if (line is null) return;
        lock (LogSync)
        {
            try
            {
                Directory.CreateDirectory(CertificateLoginDiagnostics.LogDirectory);
                var path = Path.Combine(CertificateLoginDiagnostics.LogDirectory,
                    $"psbc-real-input-{Environment.ProcessId}.jsonl");
                if (File.Exists(path) && new FileInfo(path).Length > 1024 * 1024) return;
                File.AppendAllText(path, line + Environment.NewLine);
            }
            catch { }
        }
    }

    internal sealed record Sample(PsbcTraceFieldState FieldState, PsbcTraceMaskState MaskState,
        bool DocumentFocused, bool FieldFocused, int Connected,
        int Stopped, int Busy);

    internal static string? Serialize(PsbcTraceEvent eventName, long navigation,
        PsbcTraceNavigationState navigationState, Sample? sample = null,
        PsbcStaticScriptTrace.Sample? staticScript = null)
    {
        if (!Enum.IsDefined(eventName) || !Enum.IsDefined(navigationState) || navigation < 0 ||
            (staticScript is not null && (eventName != PsbcTraceEvent.StaticScript ||
                navigationState != PsbcTraceNavigationState.Ready || sample is not null ||
                !Enum.IsDefined(staticScript.Script) || !Enum.IsDefined(staticScript.Result))) ||
            (eventName == PsbcTraceEvent.StaticScript && staticScript is null) ||
            (sample is not null && (!Enum.IsDefined(sample.FieldState) || !Enum.IsDefined(sample.MaskState) ||
                sample.Connected is < -1 or > 1 || sample.Stopped is < -1 or > 1 || sample.Busy is < -1 or > 1)))
            return null;
        return JsonSerializer.Serialize(new
        {
            time = DateTimeOffset.Now,
            eventName = eventName.ToString(),
            processId = Environment.ProcessId,
            navigation,
            navigationState = navigationState.ToString(),
            sample = sample is null ? null : new
            {
                FieldState = sample.FieldState.ToString(), MaskState = sample.MaskState.ToString(),
                sample.DocumentFocused, sample.FieldFocused, sample.Connected, sample.Stopped, sample.Busy
            },
            staticScript = staticScript is null ? null : new
            {
                Script = staticScript.Script.ToString(), Result = staticScript.Result.ToString()
            }
        });
    }

    // Reconstruct an allowlisted payload instead of ever logging page-supplied JSON.
    internal static IReadOnlyList<Sample> Parse(string json)
    {
        if (json.Length > 65536) return [];
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() > 128) return [];
            var samples = new List<Sample>();
            foreach (var item in root.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object ||
                    item.EnumerateObject().Count() != 7 ||
                    !FieldState(item, out var fieldState) ||
                    !MaskState(item, out var maskState) ||
                    !Boolean(item, "documentFocused", out var documentFocused) ||
                    !Boolean(item, "fieldFocused", out var fieldFocused) ||
                    !Integer(item, "connected", -1, 1, out var connected) ||
                    !Integer(item, "stopped", -1, 1, out var stopped) ||
                    !Integer(item, "busy", -1, 1, out var busy)) continue;
                samples.Add(new(fieldState, maskState, documentFocused,
                    fieldFocused, connected, stopped, busy));
            }
            return samples;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static bool FieldState(JsonElement item, out PsbcTraceFieldState state)
    {
        state = default;
        if (!item.TryGetProperty("fieldState", out var value) || value.ValueKind != JsonValueKind.String)
            return false;
        switch (value.GetString())
        {
            case "missing": state = PsbcTraceFieldState.Missing; return true;
            case "ambiguous": state = PsbcTraceFieldState.Ambiguous; return true;
            case "present": state = PsbcTraceFieldState.Present; return true;
            default: return false;
        }
    }

    private static bool MaskState(JsonElement item, out PsbcTraceMaskState state)
    {
        state = default;
        if (!item.TryGetProperty("maskState", out var value) || value.ValueKind != JsonValueKind.String)
            return false;
        switch (value.GetString())
        {
            case "unavailable": state = PsbcTraceMaskState.Unavailable; return true;
            case "empty": state = PsbcTraceMaskState.Empty; return true;
            case "nonempty": state = PsbcTraceMaskState.Nonempty; return true;
            case "invalid": state = PsbcTraceMaskState.Invalid; return true;
            default: return false;
        }
    }

    private static bool Integer(JsonElement item, string name, int min, int max, out int value)
    {
        value = 0;
        return item.TryGetProperty(name, out var property) &&
            property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out value) &&
            value >= min && value <= max;
    }

    private static bool Boolean(JsonElement item, string name, out bool value)
    {
        value = false;
        if (!item.TryGetProperty(name, out var property) ||
            property.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return false;
        value = property.GetBoolean();
        return true;
    }
}

internal sealed class PsbcInputTraceNavigation
{
    private ulong? _navigationId;
    private PsbcTraceNavigationState _state;

    internal void Starting(ulong navigationId)
    {
        _navigationId = navigationId;
        _state = PsbcTraceNavigationState.Navigating;
    }

    internal void Completed(ulong navigationId, bool success, int httpStatus, Uri? page)
    {
        if (_navigationId != navigationId) return;
        _state = httpStatus == 412 ? PsbcTraceNavigationState.Challenge :
            !success || httpStatus != 200 ? PsbcTraceNavigationState.LoadFailed :
            !PsbcNavigationContinuation.IsBankOrigin(page) ? PsbcTraceNavigationState.ForeignDocument :
            PsbcTraceNavigationState.Ready;
    }

    internal PsbcTraceNavigationState State(Uri? page) =>
        _state == PsbcTraceNavigationState.Ready && !WpfPsbcCertificateLoginPage.IsAllowedPage(page)
            ? PsbcTraceNavigationState.WaitingForLogin : _state;

    internal bool CanObserve(Uri? page) =>
        State(page) == PsbcTraceNavigationState.Ready;
}
